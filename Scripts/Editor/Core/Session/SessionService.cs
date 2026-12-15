using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>セッションの開始の要求。</summary>
    public sealed class SessionStartRequest
    {
        /// <summary>アバター（ルートでなくてもよい。IAvatarRootResolver でルートを求める）。</summary>
        public GameObject Avatar { get; set; }
        /// <summary>編集するクリップ（NewClip なら null でよい）。</summary>
        public AnimationClip Clip { get; set; }
        public EditTargetMode Mode { get; set; } = EditTargetMode.Direct;
        /// <summary>派生クリップ、新規クリップのパス（"Assets/....anim"。null なら既定）。</summary>
        public string TargetPath { get; set; }
        /// <summary>新規クリップの fps。</summary>
        public float NewClipFrameRate { get; set; } = ClipDocument.DefaultFrameRate;
        /// <summary>実行時の部品の差し替え（テスト用）。</summary>
        public SessionRuntimeOptions Options { get; set; }
        /// <summary>既存のセッションを確認なしで閉じる（未保存の変更は破棄。テスト用）。</summary>
        public bool ForceCloseExisting { get; set; }
        /// <summary>作業モード（null ならユーザー設定の既定値 <see cref="DenAniUserPrefs.DefaultWorkMode"/>）。</summary>
        public WorkMode? WorkMode { get; set; }
        /// <summary>ブロッキングの階段表示（null ならユーザー設定 <see cref="DenAniUserPrefs.StepInBlocking"/>）。</summary>
        public bool? StepInBlocking { get; set; }
    }

    /// <summary>セッションの開始の結果。</summary>
    public sealed class SessionStartResult
    {
        public bool Success { get; internal set; }
        /// <summary>失敗の理由のローカライズキー。</summary>
        public string ErrorKey { get; internal set; }
        public string ErrorDetail { get; internal set; }
        /// <summary>開始時の検査と読み込みの結果（警告を含む）。</summary>
        public List<ValidationIssue> Issues { get; } = new List<ValidationIssue>();
        public EditSession Session { get; internal set; }
        public SessionRuntime Runtime { get; internal set; }
        /// <summary>開始時バックアップ（直接編集のとき）。</summary>
        public BackupEntry StartBackup { get; internal set; }
    }

    /// <summary>
    /// セッションの開始と終了の窓口（ARCHITECTURE.md §5.1）。
    /// 開始: 検査 → 既存のセッションを閉じる → 編集対象の決定（直接 / 派生 / 新規）→ 開始時バックアップ →
    /// 初期値の記録（AnimationMode の前）→ クリップの読み込み → SessionHost に置いてライフサイクルを開始。
    /// </summary>
    public static class SessionService
    {
        /// <summary>現在のセッション（無ければ null）。</summary>
        public static EditSession Current => SessionHost.CurrentSession;
        /// <summary>現在のセッションの実行時（無ければ null）。</summary>
        public static SessionRuntime CurrentRuntime => SessionHost.CurrentRuntime;

        /// <summary>
        /// アバターのルートを求める。IAvatarRootResolver を Priority の大きい順に試す。
        /// </summary>
        public static GameObject ResolveAvatarRoot(GameObject candidate)
        {
            if (candidate == null) return null;
            var resolvers = new List<IAvatarRootResolver>(ExtensionRegistry.GetAll<IAvatarRootResolver>());
            resolvers.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            foreach (var r in resolvers)
            {
                try
                {
                    if (r.TryResolve(candidate, out var root) && root != null) return root;
                }
                catch (Exception e) { Debug.LogException(e); }
            }
            return AnimatorAvatarRootResolver.FindNearestAnimatorRoot(candidate);
        }

        /// <summary>アバターのクリップの候補（IClipSourceProvider の Priority の大きい順。重複は除く）。</summary>
        public static List<ClipSource> GetClipSources(GameObject avatarRoot)
        {
            var result = new List<ClipSource>();
            if (avatarRoot == null) return result;
            var seen = new HashSet<AnimationClip>();
            var providers = new List<IClipSourceProvider>(ExtensionRegistry.GetAll<IClipSourceProvider>());
            providers.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            foreach (var p in providers)
            {
                IEnumerable<ClipSource> clips;
                try { clips = p.GetClips(avatarRoot); }
                catch (Exception e) { Debug.LogException(e); continue; }
                if (clips == null) continue;
                foreach (var c in clips)
                    if (c != null && c.Clip != null && seen.Add(c.Clip)) result.Add(c);
            }
            return result;
        }

        /// <summary>
        /// 開始できるかを検査する（P1-SES-04、08、P1-BAK-13、NFR-REL-03）。Error があれば開始できない。
        /// </summary>
        public static List<ValidationIssue> Inspect(GameObject avatarRoot, AnimationClip clip, EditTargetMode mode)
        {
            var issues = new List<ValidationIssue>();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "start.playMode", "start.playMode"));
            if (avatarRoot == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "start.noAvatar", "start.noAvatar"));
                return issues;
            }
            if (avatarRoot.GetComponent<Animator>() == null)
            {
                issues.Add(new ValidationIssue(ValidationSeverity.Error, "start.noAnimator", "start.noAnimator", avatarRoot.name) { Context = avatarRoot });
                return issues;
            }
            if (mode != EditTargetMode.NewClip)
            {
                if (clip == null) issues.Add(new ValidationIssue(ValidationSeverity.Error, "start.noClip", "start.noClip"));
                else if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(clip)))
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "start.clipNotAsset", "start.clipNotAsset", clip.name) { Context = clip });
                else if (mode == EditTargetMode.Direct && !ClipWriter.IsWritable(clip, out var reason))
                    issues.Add(new ValidationIssue(ValidationSeverity.Error, "start.readOnlyClip", "start.readOnlyClip", clip.name, L10nKey(reason)) { Context = clip });
            }
            var ctx = new ValidationContext(ValidationStage.Start)
            {
                AvatarRoot = avatarRoot,
                Clip = clip,
                OwnAnimationModeActive = false,
            };
            issues.AddRange(ValidationRunner.Run(SessionRuntime.FilterValidators(ValidationStage.Start), ctx));
            return issues;
        }

        private static string L10nKey(string key) => Localization.L10n.Get(key ?? string.Empty);

        /// <summary>派生クリップの既定のパス（元と同じフォルダの &lt;name&gt;_DenAni.anim。Assets の外なら Assets 直下）。</summary>
        public static string DefaultDerivedPath(AnimationClip source)
        {
            var name = source != null ? source.name : "NewClip";
            var folder = "Assets";
            if (source != null)
            {
                var path = AssetDatabase.GetAssetPath(source);
                if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal))
                    folder = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "Assets";
            }
            return folder + "/" + BackupService.SanitizeFileName(name + DenAniProjectSettings.instance.DerivedSuffix) + ".anim";
        }

        /// <summary>セッションを開始する。</summary>
        public static SessionStartResult Start(SessionStartRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var result = new SessionStartResult();
            var root = ResolveAvatarRoot(request.Avatar);

            result.Issues.AddRange(Inspect(root, request.Clip, request.Mode));
            if (ValidationRunner.HasErrors(result.Issues)) return Fail(result, "start.inspectionFailed");

            // 既存のセッションを閉じる
            var existing = Current;
            if (existing != null)
            {
                var rt = CurrentRuntime;
                bool closed;
                if (request.ForceCloseExisting || rt == null)
                {
                    if (rt != null) existing.History.MarkSaved();
                    closed = rt == null || rt.Lifecycle.Close(CloseReason.SwitchTarget);
                }
                else closed = SessionCloseGuards.Confirm(existing, CloseReason.SwitchTarget, rt.Prompt) && rt.Lifecycle.Close(CloseReason.SwitchTarget);
                if (!closed) return Fail(result, "start.switchCancelled");
                SessionHost.Instance?.Clear();
            }

            var options = request.Options ?? SessionRuntimeOptions.Default;
            var backup = options.Backup ?? new BackupService(null, options.Time);
            options.Backup = backup;
            var sessionId = Guid.NewGuid().ToString("N");

            // 編集対象を決める
            AnimationClip target;
            string originGuid = request.Clip != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(request.Clip)) : string.Empty;
            try
            {
                switch (request.Mode)
                {
                    case EditTargetMode.Direct:
                        target = request.Clip;
                        break;
                    case EditTargetMode.Derived:
                        target = CreateDerivedClip(request.Clip, string.IsNullOrEmpty(request.TargetPath) ? DefaultDerivedPath(request.Clip) : request.TargetPath);
                        break;
                    default:
                        target = CreateNewClip(string.IsNullOrEmpty(request.TargetPath) ? DefaultDerivedPath(null) : request.TargetPath, request.NewClipFrameRate);
                        break;
                }
            }
            catch (Exception e)
            {
                return Fail(result, "start.createTargetFailed", e.Message);
            }
            if (target == null) return Fail(result, "start.createTargetFailed");

            // 開始時バックアップ（直接編集だけ。派生・新規では元のファイルを変えない）
            if (request.Mode == EditTargetMode.Direct)
            {
                try { result.StartBackup = backup.Backup(target, BackupReason.SessionStart, sessionId); }
                catch (Exception e) { return Fail(result, "backup.failed", e.Message); }
            }

            // 初期値を記録してから読み込む（AnimationMode の前）
            AvatarContext avatar;
            ClipReadResult read;
            try
            {
                avatar = AvatarContext.Capture(root);
                read = ClipReader.Read(target, root);
            }
            catch (Exception e)
            {
                return Fail(result, "start.readFailed", e.Message);
            }
            result.Issues.AddRange(read.Issues);
            var doc = read.Document;
            doc.TargetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(target));
            doc.OriginGuid = string.IsNullOrEmpty(originGuid) ? doc.TargetGuid : originGuid;

            var history = new History(DenAniProjectSettings.instance.HistoryMaxCount, History.DefaultMaxBytes);
            var session = new EditSession(sessionId, doc, avatar, target, request.Mode, history);
            // 新しいセッションの作業モードはユーザー設定の既定値（UI_UX_PLAN.md §4.5）
            session.Viewport.SetWorkMode(request.WorkMode ?? DenAniUserPrefs.DefaultWorkMode);
            session.Viewport.SetStepInBlocking(request.StepInBlocking ?? DenAniUserPrefs.StepInBlocking);
            var host = SessionHost.GetOrCreate();
            try
            {
                result.Runtime = host.Begin(session, options);
            }
            catch (Exception e)
            {
                return Fail(result, "start.failed", e.Message);
            }
            result.Session = session;
            result.Success = true;
            return result;
        }

        /// <summary>
        /// 現在のセッションを閉じる。キャンセルされたら false。
        /// 確認を出す理由（User / SwitchTarget）では、先に <see cref="ISessionCloseGuard"/> の警告を確認する（WP5b）。
        /// </summary>
        public static bool Close(CloseReason reason = CloseReason.User)
        {
            var rt = CurrentRuntime;
            if (rt == null) return true;
            if (!rt.Lifecycle.IsClosed && !SessionCloseGuards.Confirm(Current, reason, rt.Prompt)) return false;
            return rt.Lifecycle.Close(reason);
        }

        /// <summary>
        /// 派生クリップを作る（.anim のメインアセットならコピー、それ以外（FBX のサブアセットなど）は複製して保存）。
        /// </summary>
        public static AnimationClip CreateDerivedClip(AnimationClip source, string assetPath)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            // フォルダを先に作る（GenerateUniqueAssetPath は存在しないフォルダでは空を返す）
            var requested = EnsureAnimExtension(assetPath);
            EnsureFolder(Path.GetDirectoryName(requested)?.Replace('\\', '/'));
            var path = AssetDatabase.GenerateUniqueAssetPath(requested);
            if (string.IsNullOrEmpty(path)) throw new IOException("Invalid asset path: " + requested);
            var sourcePath = AssetDatabase.GetAssetPath(source);
            if (AssetDatabase.IsMainAsset(source) && sourcePath.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
            {
                if (!AssetDatabase.CopyAsset(sourcePath, path)) throw new IOException("CopyAsset failed: " + sourcePath + " -> " + path);
                return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            }
            var copy = UnityEngine.Object.Instantiate(source);
            copy.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(copy, path);
            AssetDatabase.SaveAssetIfDirty(copy);
            return copy;
        }

        /// <summary>新規クリップを作る。</summary>
        public static AnimationClip CreateNewClip(string assetPath, float frameRate)
        {
            // フォルダを先に作る（GenerateUniqueAssetPath は存在しないフォルダでは空を返す）
            var requested = EnsureAnimExtension(assetPath);
            EnsureFolder(Path.GetDirectoryName(requested)?.Replace('\\', '/'));
            var path = AssetDatabase.GenerateUniqueAssetPath(requested);
            if (string.IsNullOrEmpty(path)) throw new IOException("Invalid asset path: " + requested);
            var clip = new AnimationClip { frameRate = frameRate > 0f ? frameRate : ClipDocument.DefaultFrameRate };
            AssetDatabase.CreateAsset(clip, path);
            AssetDatabase.SaveAssetIfDirty(clip);
            return clip;
        }

        /// <summary>残っている復旧ジャーナル（P1-BAK-10）。</summary>
        public static List<string> FindRecoverableJournals(RecoveryJournal journal = null) =>
            (journal ?? new RecoveryJournal()).ListPending();

        /// <summary>
        /// ジャーナルから復旧してセッションを再開する（P1-BAK-10）。アバターは GlobalObjectId で探し、見つからなければ avatarOverride を使う。
        /// ジャーナルが読めなければ .corrupt に改名して失敗を返す（NFR-REL-04）。
        /// </summary>
        public static SessionStartResult Recover(string journalPath, GameObject avatarOverride = null, SessionRuntimeOptions options = null)
        {
            var result = new SessionStartResult();
            var journal = options?.Journal ?? new RecoveryJournal(Path.GetDirectoryName(journalPath));
            var load = journal.Load(journalPath);
            if (!load.Success) return Fail(result, "recovery.unreadable", load.Error);

            var restored = load.Restored;
            var avatar = avatarOverride;
            if (avatar == null && restored.Avatar != null) avatar = ObjectIdCompat.ResolveGlobalId(restored.Avatar.globalObjectId) as GameObject;
            if (avatar == null) return Fail(result, "recovery.avatarNotFound", restored.Avatar?.name);

            var guid = restored.Document.TargetGuid;
            var clip = string.IsNullOrEmpty(guid) ? null : AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (clip == null) return Fail(result, "recovery.clipNotFound", guid);

            var start = Start(new SessionStartRequest { Avatar = avatar, Clip = clip, Mode = EditTargetMode.Direct, Options = options });
            if (!start.Success) return start;

            // 読み込んだ内容をジャーナルの内容で置き換える（未保存の状態にする）
            var session = start.Session;
            session.ReplaceDocument(restored.Document, clearHistory: true, markSaved: false);
            session.History.MarkSavedStateUnreachable();
            if (restored.Pending != null && restored.Pending.Count > 0) session.Overrides.SetPending(restored.Pending);
            start.Runtime?.RequestSample();
            journal.Delete(restored.SessionId);
            return start;
        }

        private static string EnsureAnimExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) path = "Assets/NewClip.anim";
            path = path.Replace('\\', '/');
            return path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) ? path : path + ".anim";
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static SessionStartResult Fail(SessionStartResult result, string key, string detail = null)
        {
            result.Success = false;
            result.ErrorKey = key;
            result.ErrorDetail = detail;
            return result;
        }
    }
}
