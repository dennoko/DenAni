using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>セッションの実行時の部品の差し替え（テスト用。null なら既定）。</summary>
    public sealed class SessionRuntimeOptions
    {
        public BackupService Backup { get; set; }
        public RecoveryJournal Journal { get; set; }
        public ITimeSource Time { get; set; }
        public ISessionPrompt Prompt { get; set; }
        /// <summary>EditorApplication.update に Tick をつなぐか（テストでは false にして Tick を手で呼ぶ）。</summary>
        public bool HookEditorUpdate { get; set; } = true;
        /// <summary>プレビュー（AnimationMode）を使うか（false ならアバターに触れない）。</summary>
        public bool EnablePreview { get; set; } = true;
        /// <summary>自動保存の ON / OFF（null ならユーザー設定）。</summary>
        public bool? AutoSaveOverride { get; set; }
        /// <summary>PlayableGraph の持ち主のタグ。</summary>
        public string OwnerTag { get; set; } = ManagedPlayableGraph.SessionOwnerTag;
        /// <summary>フレーム移動時の仮ポーズの扱い（null ならユーザー設定。P1-POSE-03）。</summary>
        public PendingDiscardBehavior? PendingDiscardOverride { get; set; }

        public static SessionRuntimeOptions Default => new SessionRuntimeOptions();
    }

    /// <summary>保存の結果。</summary>
    public sealed class SessionSaveResult
    {
        public bool Success { get; internal set; }
        public bool IsAuto { get; internal set; }
        /// <summary>失敗の理由のローカライズキー。</summary>
        public string ErrorKey { get; internal set; }
        public string ErrorDetail { get; internal set; }
        public ClipWriteResult Write { get; internal set; }
        /// <summary>保存時の検査の結果（保存は止めない）。</summary>
        public List<ValidationIssue> Issues { get; } = new List<ValidationIssue>();
    }

    /// <summary>
    /// セッションの実行時の資源と処理（ISessionRuntime の実装）。シリアライズしない。ドメインリロードの後は SessionHost が作り直す。
    /// <list type="bullet">
    /// <item>プレビュー（PreviewDriver）。サンプリングは 1 フレームに 1 回にまとめる</item>
    /// <item>実時間の再生（PlaybackClock）</item>
    /// <item>保存（DocumentCompiler → CompiledClip → ClipWriter / CompiledClipApplier の 1 本の経路）と自動保存</item>
    /// <item>復旧ジャーナル、定期スナップショット</item>
    /// <item>ライフサイクル（SessionLifecycleController）</item>
    /// </list>
    /// </summary>
    public sealed class SessionRuntime : ISessionRuntime, IDisposable
    {
        private readonly EditSession m_Session;
        private readonly SessionRuntimeOptions m_Options;
        private readonly ITimeSource m_Time;
        private readonly ClipWriter m_Writer = new ClipWriter();
        private readonly PlaybackClock m_Clock = new PlaybackClock();
        private PreviewDriver m_Preview;
        private bool m_SampleRequested;
        private bool m_Attached;
        private bool m_UpdateHooked;
        private bool m_Released;
        private (float speed, int start, int end, bool loop) m_ClockParams;
        private int m_LastFrame;
        private bool m_RestoringFrame;

        public SessionRuntime(EditSession session, SessionRuntimeOptions options = null)
        {
            m_Session = session ?? throw new ArgumentNullException(nameof(session));
            m_Options = options ?? SessionRuntimeOptions.Default;
            m_Time = m_Options.Time ?? EditorTimeSource.Instance;
            Backup = m_Options.Backup ?? new BackupService(null, m_Time);
            Journal = m_Options.Journal ?? new RecoveryJournal();
            Prompt = m_Options.Prompt ?? DialogSessionPrompt.Instance;
            AutoSave = new AutoSaveScheduler(m_Time);
            JournalScheduler = new JournalScheduler(m_Time);
            Snapshots = new SnapshotTimer(m_Time);
            Lifecycle = new SessionLifecycleController(this, session);
            Attach();
        }

        public EditSession Session => m_Session;
        public SessionLifecycleController Lifecycle { get; }
        public BackupService Backup { get; }
        public RecoveryJournal Journal { get; }
        public ISessionPrompt Prompt { get; }
        public AutoSaveScheduler AutoSave { get; }
        public JournalScheduler JournalScheduler { get; }
        public SnapshotTimer Snapshots { get; }
        public SessionRuntimeOptions Options => m_Options;
        /// <summary>プレビュー（無ければ null）。</summary>
        public PreviewDriver Preview => m_Preview;
        /// <summary>最後の保存の結果。</summary>
        public SessionSaveResult LastSave { get; private set; }

        /// <summary>保存したとき（成功・失敗とも）。</summary>
        public event Action<SessionSaveResult> Saved;
        /// <summary>ユーザーに知らせること（保存の失敗、バックアップの失敗など）。</summary>
        public event Action<ValidationIssue> Notified;

        /// <summary>自動保存が ON か。</summary>
        public bool AutoSaveEnabled => m_Options.AutoSaveOverride ?? DenAniUserPrefs.AutoSave;

        /// <summary>フレーム移動時の仮ポーズの扱い（P1-POSE-03）。</summary>
        public PendingDiscardBehavior PendingDiscardBehavior => m_Options.PendingDiscardOverride ?? DenAniUserPrefs.PendingDiscard;

        /// <summary>表示用の保存の状態。</summary>
        public SaveStatus SaveStatus => AutoSave.GetStatus(AutoSaveEnabled, IsDirty);

        // ---- ISessionRuntime ----

        public bool IsAvatarAlive => m_Session.Avatar != null && m_Session.Avatar.IsAlive;
        public bool IsDirty => m_Session.IsDirty;

        public void CommitAutoSave()
        {
            if (AutoSave.ShouldCommitNow(BuildAutoSaveInputs(true))) Save(true);
        }

        public void WriteJournal()
        {
            JournalScheduler.Clear();
            if (!IsDirty && !m_Session.Overrides.HasPending)
            {
                Journal.Delete(m_Session.SessionId);
                return;
            }
            try
            {
                Journal.Write(m_Session.SessionId, m_Session.Document, m_Session.Overrides.Pending, m_Session.Avatar?.ToRefDto(), m_Time.UtcNow);
            }
            catch (Exception e)
            {
                Notify(new ValidationIssue(ValidationSeverity.Warning, "journal.writeFailed", "journal.writeFailed", e.Message));
            }
        }

        public void DeleteJournal()
        {
            JournalScheduler.Clear();
            Journal.Delete(m_Session.SessionId);
        }

        public void StopAnimationMode(bool ownDriverOnly)
        {
            // 自分のドライバしか止めない（ownDriverOnly は常に満たす）
            m_Preview?.Stop();
        }

        public void DisposePreview()
        {
            m_Clock.Stop();
            if (m_Preview != null)
            {
                m_Preview.Dispose();
                m_Preview = null;
            }
        }

        public void DisposeAvatarServices() => m_Session.Avatar?.DisposeServices();

        public void BuildAvatarServices() => m_Session.Avatar?.BuildServices(ExtensionRegistry.GetAll<IAvatarServiceFactory>());

        public void StartPreview()
        {
            Snapshots.Start(AutoSave.SaveCount);
            if (!m_Options.EnablePreview || !m_Session.Viewport.Time.PreviewEnabled || !IsAvatarAlive) return;
            SampleNow();
        }

        public UnsavedChangesChoice ConfirmUnsaved() => Prompt.ConfirmUnsaved(m_Session.TargetClip != null ? m_Session.TargetClip.name : m_Session.Document.Name);

        bool ISessionRuntime.Save() => Save(false).Success;

        public void ReleaseAll()
        {
            if (m_Released) return;
            m_Released = true;
            Detach();
            DisposePreview();
            DisposeAvatarServices();
            Snapshots.Stop();
            AutoSave.Cancel();
            ManagedPlayableGraph.DisposeAll(m_Options.OwnerTag);
        }

        /// <summary>イベントの購読をやめる（ドメインリロードの前に SessionHost が呼ぶ）。資源は Lifecycle が破棄する。</summary>
        public void Dispose() => Detach();

        // ---- 保存 ----

        /// <summary>
        /// 上書き保存する（P1-BAK-04、06、12）。DocumentCompiler（Save）→ CompiledClip → ClipWriter の経路だけを使う。
        /// 直接編集で開始時バックアップが無ければ先に取る。失敗したら自動保存を一時停止して通知する。
        /// </summary>
        public SessionSaveResult Save(bool isAuto = false)
        {
            var result = new SessionSaveResult { IsAuto = isAuto };
            var target = m_Session.TargetClip;
            if (target == null)
            {
                result.ErrorKey = "save.noTarget";
                return FinishSave(result);
            }
            if (!ClipWriter.IsWritable(target, out var reason))
            {
                result.ErrorKey = reason;
                return FinishSave(result);
            }
            try
            {
                if (m_Session.TargetMode == EditTargetMode.Direct && !Backup.HasStartBackup(TargetGuid, m_Session.SessionId))
                    Backup.Backup(target, BackupReason.SessionStart, m_Session.SessionId);
            }
            catch (Exception e)
            {
                result.ErrorKey = "backup.failed";
                result.ErrorDetail = e.Message;
                return FinishSave(result);
            }

            CompiledClip compiled;
            try { compiled = m_Session.Compiler.Compile(CompileMode.Save); }
            catch (Exception e)
            {
                result.ErrorKey = "save.compileFailed";
                result.ErrorDetail = e.Message;
                return FinishSave(result);
            }

            var ctx = new ValidationContext(ValidationStage.Save)
            {
                AvatarRoot = m_Session.Avatar?.Root,
                Avatar = m_Session.Avatar,
                Clip = target,
                Compiled = compiled,
                OwnAnimationModeActive = m_Preview != null && m_Preview.IsAnimationModeActive,
            };
            result.Issues.AddRange(ValidationRunner.Run(FilterValidators(ValidationStage.Save), ctx));

            var write = m_Writer.Write(target, compiled);
            result.Write = write;
            if (!write.Success)
            {
                result.ErrorKey = write.ErrorKey;
                result.ErrorDetail = write.ErrorDetail;
                return FinishSave(result);
            }
            m_Session.Commands.MarkSaved();
            result.Success = true;
            return FinishSave(result);
        }

        /// <summary>
        /// 別名で保存する（P1-BAK-05）。assetPath（"Assets/....anim"）に新しいクリップを作って書く。
        /// switchTarget なら編集対象を新しいアセットに切り替える（既定）。作ったクリップを返す（失敗したら null）。
        /// </summary>
        public AnimationClip SaveAs(string assetPath, bool switchTarget = true)
        {
            if (string.IsNullOrEmpty(assetPath)) throw new ArgumentException("assetPath is required.", nameof(assetPath));
            CompiledClip compiled;
            AnimationClip clip;
            try
            {
                compiled = m_Session.Compiler.Compile(CompileMode.Save);
                clip = new AnimationClip();
                CompiledClipApplier.WriteFull(clip, compiled);
                var path = AssetDatabase.GenerateUniqueAssetPath(assetPath);
                AssetDatabase.CreateAsset(clip, path);
                AssetDatabase.SaveAssetIfDirty(clip);
            }
            catch (Exception e)
            {
                Notify(new ValidationIssue(ValidationSeverity.Error, "save.failed", "save.failed", e.Message));
                return null;
            }
            if (switchTarget)
            {
                m_Session.SwitchTarget(clip, EditTargetMode.Derived);
                m_Writer.Reset();
                m_Session.Commands.MarkSaved();
                AutoSave.Unpause();
                AutoSave.NotifySaved();
            }
            return clip;
        }

        private SessionSaveResult FinishSave(SessionSaveResult result)
        {
            LastSave = result;
            if (result.Success)
            {
                AutoSave.NotifySaved();
                if (!result.IsAuto) AutoSave.Unpause();
                if (!m_Session.Overrides.HasPending) DeleteJournal();
            }
            else
            {
                AutoSave.NotifySaveFailed();
                Notify(new ValidationIssue(ValidationSeverity.Error, result.ErrorKey ?? "save.failed", result.ErrorKey ?? "save.failed", result.ErrorDetail ?? string.Empty));
            }
            try { Saved?.Invoke(result); }
            catch (Exception e) { Debug.LogException(e); }
            return result;
        }

        private string TargetGuid
        {
            get
            {
                var path = m_Session.TargetAssetPath;
                return string.IsNullOrEmpty(path) ? m_Session.Document.TargetGuid : AssetDatabase.AssetPathToGUID(path);
            }
        }

        internal static IEnumerable<IValidator> FilterValidators(ValidationStage stage)
        {
            foreach (var v in ExtensionRegistry.GetAll<IValidator>())
                if ((v.Stages & stage) != 0) yield return v;
        }

        // ---- 毎フレームの処理 ----

        /// <summary>次の Tick でサンプリングする。</summary>
        public void RequestSample() => m_SampleRequested = true;

        /// <summary>
        /// 毎フレームの処理: 再生、プレビューのサンプリング、自動保存、ジャーナル、定期スナップショット。
        /// EditorApplication.update から呼ばれる（テストでは手で呼ぶ）。
        /// </summary>
        public void Tick()
        {
            if (m_Released || !Lifecycle.IsActive) return;
            try
            {
                TickPlayback();
                if (m_SampleRequested) SampleNow();
                if (AutoSave.ShouldSave(BuildAutoSaveInputs(Lifecycle.IsActive))) Save(true);
                if (JournalScheduler.Tick()) WriteJournal();
                if (Snapshots.Tick(IsDirty, AutoSave.SaveCount)) TakeSnapshot();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        /// <summary>今すぐプレビューをサンプリングする。</summary>
        public void SampleNow()
        {
            m_SampleRequested = false;
            if (!m_Options.EnablePreview || !IsAvatarAlive) return;
            var time = m_Session.Viewport.Time;
            if (!time.PreviewEnabled)
            {
                m_Preview?.Stop();
                return;
            }
            if (m_Preview == null) m_Preview = new PreviewDriver(m_Session.Avatar.Root, m_Options.OwnerTag);
            var compiled = m_Session.Compiler.Compile(CompileMode.Preview);
            // ブロッキングはステップ表示（UI_UX_PLAN.md §4.5）。キーの時刻の丸め誤差で前のキーの値にならないよう、
            // ステップ評価（DocumentChannelSampler）と同じ許容差だけ後ろでサンプリングする（クリップの終端を越えない範囲で）
            bool step = m_Session.Viewport.IsStepEvaluation;
            m_Preview.StepInterpolation = step;
            float t = time.GetCurrentTime(m_Session.Document.FrameRate);
            if (step && t + CurveEvaluator.StepTimeTolerance < m_Session.Document.LengthSeconds) t += CurveEvaluator.StepTimeTolerance;
            m_Preview.Sample(compiled, m_Session.Overrides, t);
            SceneView.RepaintAll();
        }

        private void TickPlayback()
        {
            var time = m_Session.Viewport.Time;
            if (!time.IsPlaying)
            {
                if (m_Clock.IsRunning) m_Clock.Stop();
                return;
            }
            time.GetEffectiveRange(m_Session.Document.LengthFrames, out int start, out int end);
            var p = (time.PlaybackSpeed, start, end, time.Loop);
            if (!m_Clock.IsRunning || !p.Equals(m_ClockParams))
            {
                m_Clock.Start(m_Time.Now, time.CurrentFrame);
                m_ClockParams = p;
            }
            int frame = m_Clock.Advance(m_Time.Now, m_Session.Document.FrameRate, time.PlaybackSpeed, start, end, time.Loop, out bool reachedEnd);
            time.SetFrame(frame);
            if (reachedEnd) time.SetPlaying(false);
        }

        private void TakeSnapshot()
        {
            var target = m_Session.TargetClip;
            if (target == null) return;
            try { Backup.Backup(target, BackupReason.Periodic, m_Session.SessionId); }
            catch (Exception e)
            {
                Notify(new ValidationIssue(ValidationSeverity.Warning, "backup.failed", "backup.failed", e.Message));
            }
        }

        private AutoSaveInputs BuildAutoSaveInputs(bool sessionActive)
        {
            var o = m_Session.Overrides;
            return new AutoSaveInputs(AutoSaveEnabled, sessionActive, IsDirty, o.HasPending, o.HasInteraction);
        }

        // ---- イベント ----

        private void Attach()
        {
            if (m_Attached) return;
            m_Attached = true;
            m_Session.DocumentChanged += OnDocumentChanged;
            m_Session.DocumentReplaced += OnDocumentReplaced;
            m_Session.Overrides.Changed += OnOverridesChanged;
            m_Session.Viewport.Time.Changed += OnTimeChanged;
            m_Session.Viewport.WorkModeChanged += OnWorkModeChanged;
            m_Session.Viewport.StepInBlockingChanged += OnWorkModeChanged;
            m_LastFrame = m_Session.Viewport.Time.CurrentFrame;
            if (m_Options.HookEditorUpdate)
            {
                EditorApplication.update += Tick;
                m_UpdateHooked = true;
            }
        }

        private void Detach()
        {
            if (!m_Attached) return;
            m_Attached = false;
            m_Session.DocumentChanged -= OnDocumentChanged;
            m_Session.DocumentReplaced -= OnDocumentReplaced;
            m_Session.Overrides.Changed -= OnOverridesChanged;
            m_Session.Viewport.Time.Changed -= OnTimeChanged;
            m_Session.Viewport.WorkModeChanged -= OnWorkModeChanged;
            m_Session.Viewport.StepInBlockingChanged -= OnWorkModeChanged;
            if (m_UpdateHooked)
            {
                EditorApplication.update -= Tick;
                m_UpdateHooked = false;
            }
        }

        private void OnDocumentChanged(DocumentChangedEventArgs e)
        {
            AutoSave.NotifyCommitted();
            JournalScheduler.MarkChanged();
            RequestSample();
        }

        private void OnDocumentReplaced()
        {
            m_Writer.Reset();
            m_Preview?.DisposeGraph();
            JournalScheduler.MarkChanged();
            RequestSample();
        }

        private void OnOverridesChanged(OverrideChangedEventArgs e)
        {
            if ((e.Layers & OverrideLayers.Pending) != 0) JournalScheduler.MarkChanged();
            RequestSample();
        }

        private void OnWorkModeChanged() => RequestSample();

        private void OnTimeChanged()
        {
            RequestSample();
            int frame = m_Session.Viewport.Time.CurrentFrame;
            if (frame == m_LastFrame) return;
            int previous = m_LastFrame;
            m_LastFrame = frame;
            // コマンドの Undo / Redo（破棄の取り消しでフレームを戻すなど）の途中では何もしない
            if (m_RestoringFrame || m_Released || !m_Session.Overrides.HasPending || m_Session.Commands.IsBusy) return;
            try { HandlePendingOnFrameChange(previous); }
            catch (Exception e) { Debug.LogException(e); }
        }

        /// <summary>
        /// 仮ポーズがある状態でフレームが変わったときの処理（P1-POSE-03）。既定は破棄（Undo で戻せる。UI_UX_PLAN.md C-15）。
        /// 設定が「確認」なら、破棄 / 元のフレームにキー登録 / 移動の取り消し を尋ねる。
        /// </summary>
        private void HandlePendingOnFrameChange(int previousFrame)
        {
            var choice = PendingFrameChangeChoice.Discard;
            if (PendingDiscardBehavior == PendingDiscardBehavior.Confirm) choice = Prompt.ConfirmPendingFrameChange();
            if (choice == PendingFrameChangeChoice.Cancel)
            {
                var time = m_Session.Viewport.Time;
                m_RestoringFrame = true;
                try
                {
                    time.SetPlaying(false);
                    time.SetFrame(previousFrame);
                    m_LastFrame = time.CurrentFrame;
                }
                finally
                {
                    m_RestoringFrame = false;
                }
                return;
            }
            if (choice == PendingFrameChangeChoice.Key)
            {
                var result = KeyPoseOperation.Run(m_Session, KeyScope.Default, previousFrame);
                if (!result.Success) Notify(new ValidationIssue(ValidationSeverity.Warning, result.ErrorKey, result.ErrorKey, result.ErrorArgs));
                if (!m_Session.Overrides.HasPending) return;
                // ロック中などでキーにできずに残った分は破棄する（Undo で戻せる）
            }
            DiscardPending(previousFrame);
        }

        /// <summary>
        /// 仮ポーズを破棄する（Undo で戻せる。UI_UX_PLAN.md §4.4）。破棄したら「未登録の変更を破棄しました（Ctrl+Z で戻せます）」を通知する。
        /// frame は仮ポーズを作っていたフレーム（Undo で戻る先。省略すると今のフレーム）。
        /// </summary>
        public OperationResult DiscardPending(int? frame = null)
        {
            var result = DiscardPendingOperation.Run(m_Session, frame);
            if (result.Executed) Notify(new ValidationIssue(ValidationSeverity.Info, DiscardPendingOperation.NoticeKey, DiscardPendingOperation.NoticeKey));
            return result;
        }

        /// <summary>
        /// ユーザーに知らせる（<see cref="Notified"/> を発行する。ウィンドウはステータスバーに出す）。Info 以外はコンソールにも出す。
        /// </summary>
        public void Notify(ValidationIssue issue)
        {
            if (issue == null) return;
            if (issue.Severity != ValidationSeverity.Info) Debug.LogWarning("[DenAni] " + issue);
            try { Notified?.Invoke(issue); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
