using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Extensibility
{
    /// <summary>パネルに通知する変化の種類。</summary>
    [Flags]
    public enum PanelChange
    {
        None = 0,
        /// <summary>ドキュメントが変わった（コマンド、Undo、読み直し）。</summary>
        Document = 1 << 0,
        /// <summary>現在フレームや再生状態が変わった。</summary>
        Time = 1 << 1,
        /// <summary>選択が変わった。</summary>
        Selection = 1 << 2,
        /// <summary>仮ポーズ（上書きバッファ）が変わった。</summary>
        Overrides = 1 << 3,
        /// <summary>履歴が変わった。</summary>
        History = 1 << 4,
        /// <summary>保存の状態が変わった。</summary>
        Save = 1 << 5,
        /// <summary>設定（オートキーなど）が変わった。</summary>
        Prefs = 1 << 6,
        /// <summary>作業モード（ブロッキング / 仕上げ）が変わった（<see cref="ViewportState.WorkModeChanged"/>）。</summary>
        WorkMode = 1 << 7,
        All = ~0,
    }

    /// <summary>
    /// パネル・ツールバーの項目に渡す文脈（ARCHITECTURE.md §11.1）。セッションへの入口と変化の通知を持つ。
    /// ドキュメントの変更は <see cref="Execute"/>（コマンド）か <see cref="Run"/>（オペレーションの結果）を通す。
    /// セッションが無いとき <see cref="Session"/> は null。
    /// </summary>
    public sealed class PanelContext : IDisposable
    {
        private readonly List<Action> m_Cleanups = new List<Action>();
        private readonly Action<string> m_Notify;
        private bool m_Disposed;

        /// <summary>
        /// 作る。notify はユーザーへの短い通知（null ならログ）。
        /// セッションの各イベントを購読し、<see cref="Changed"/> にまとめて流す。使い終わったら Dispose。
        /// </summary>
        public PanelContext(EditSession session, SessionRuntime runtime = null, Action<string> notify = null, KeyClipboard clipboard = null)
        {
            Clipboard = clipboard ?? new KeyClipboard();
            Session = session;
            Runtime = runtime;
            m_Notify = notify;
            if (session != null)
            {
                session.DocumentChanged += OnDocumentChanged;
                session.DocumentReplaced += OnDocumentReplaced;
                session.Viewport.Time.Changed += OnTimeChanged;
                session.Viewport.Selection.Changed += OnSelectionChanged;
                session.Overrides.Changed += OnOverridesChanged;
                session.History.Changed += OnHistoryChanged;
                session.Viewport.WorkModeChanged += OnWorkModeChanged;
                session.Viewport.StepInBlockingChanged += OnWorkModeChanged;
            }
            if (runtime != null) runtime.Saved += OnSaved;
            DenAniUserPrefs.Changed += OnPrefsChanged;
            if (session != null)
            {
                m_LayerTarget = EditLayerTargets.Get(session);
                if (m_LayerTarget != null)
                {
                    m_LastLayerId = m_LayerTarget.ActiveLayerId;
                    m_LayerTarget.Changed += OnEditLayerChanged;
                }
            }
        }

        private readonly IEditLayerTarget m_LayerTarget;
        private int m_LastLayerId;

        /// <summary>
        /// タイムラインとカーブビューが表示・編集するドキュメント（IM11）。ベースレイヤーならセッションのドキュメントそのもの、
        /// 別のレイヤーを編集しているときはそのレイヤーのトラックを並べた見せるだけのドキュメント。
        /// このドキュメントを元に作った編集の結果は <see cref="RunEdit"/> で実行する（<see cref="Run"/> ではない）。
        /// </summary>
        public IReadOnlyClipDocument EditDocument => Session != null ? Window.LayerEditView.Document(Session) : null;

        /// <summary>ベース以外のレイヤーを編集しているか。</summary>
        public bool IsEditingLayer => Session != null && Window.LayerEditView.IsLayerActive(Session);

        /// <summary><see cref="EditDocument"/> に対する編集の結果を実行する（レイヤー編集中はレイヤーへのコマンドに変換する。1 操作 1 Undo）。</summary>
        public bool RunEdit(OperationResult result, bool removePending = false) => Window.LayerEditView.Run(this, result, removePending);

        private void OnEditLayerChanged()
        {
            if (m_Disposed) return;
            var change = PanelChange.Document;
            if (m_LayerTarget != null && m_LayerTarget.ActiveLayerId != m_LastLayerId)
            {
                m_LastLayerId = m_LayerTarget.ActiveLayerId;
                // 編集するレイヤーが変わったので、トラックとキーの選択（TrackId が別のドキュメントのもの）を外す
                Session.Viewport.Selection.SetTracks(Array.Empty<TrackId>());
                Session.Viewport.Selection.ClearKeys();
                change |= PanelChange.Selection;
            }
            RaiseChanged(change);
        }

        /// <summary>編集セッション（無ければ null）。</summary>
        public EditSession Session { get; }
        /// <summary>キーのクリップボード（ウィンドウ内の全パネルで共有する）。</summary>
        public KeyClipboard Clipboard { get; }
        /// <summary>セッションの実行環境（保存、プレビュー。テストでは null のことがある）。</summary>
        public SessionRuntime Runtime { get; }
        public bool HasSession => Session != null;
        public IReadOnlyClipDocument Document => Session?.Document;
        public ChannelOverrideBuffer Overrides => Session?.Overrides;
        public int CurrentFrame => Session != null ? Session.Viewport.Time.CurrentFrame : 0;
        public float CurrentTime => Session != null ? Session.Viewport.Time.GetCurrentTime(Session.Document.FrameRate) : 0f;
        /// <summary>オートキー（ON なら操作の確定でキーを打つ。OFF なら仮ポーズ）。</summary>
        public bool AutoKey => DenAniUserPrefs.AutoKey;
        /// <summary>Humanoid の姿勢のサービス（Humanoid でなければ null）。</summary>
        public HumanoidPoseService Humanoid => Session != null ? HumanoidPoseService.Get(Session) : null;
        /// <summary>作業モード（セッションが無ければ Refine）。</summary>
        public WorkMode WorkMode => Session != null ? Session.Viewport.WorkMode : WorkMode.Refine;

        /// <summary>
        /// 作業モードに従ったドキュメントの評価器（ブロッキングならステップ評価。プレビューと同じ値になる）。
        /// スライダーの表示値や、操作の基準ポーズはこれで評価する。セッションが無ければ null。
        /// </summary>
        public IChannelSampler CreateSampler() => Session?.CreateSampler();

        /// <summary>変化があったとき（UI スレッドで、変化の種類ごとに即時に呼ぶ）。</summary>
        public event Action<PanelChange> Changed;

        /// <summary>コマンドを実行する（変化が無ければ false）。</summary>
        public bool Execute(IDocumentCommand command)
        {
            if (Session == null || command == null) return false;
            return Session.Execute(command);
        }

        /// <summary>
        /// オペレーションの結果を実行し、エラーや警告を通知する。実行したら true。
        /// removePending が true なら確定したチャンネルの仮ポーズを外す。
        /// </summary>
        public bool Run(OperationResult result, bool removePending = false)
        {
            if (Session == null || result == null) return false;
            using var record = Session.Overrides.Record();
            bool executed = OperationRunner.Run(Session, result);
            if (executed && removePending && result.CommittedChannels != null) Session.Overrides.RemovePending(result.CommittedChannels);
            Report(result);
            return executed;
        }

        /// <summary>結果のエラーと警告を通知する。</summary>
        public void Report(OperationResult result)
        {
            if (result == null) return;
            if (!string.IsNullOrEmpty(result.ErrorKey)) Notify(result.ErrorMessage);
            else if (result.Warnings != null && result.Warnings.Count > 0) Notify(result.Warnings[0].Message);
            else if (result.Notices.Count > 0) Notify(L10n.Get(result.Notices[0]));
        }

        /// <summary>ユーザーに短く通知する。</summary>
        public void Notify(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (m_Notify != null) m_Notify(message);
            else Debug.Log("[DenAni] " + message);
        }

        /// <summary>プレビューを次の更新でサンプリングする。</summary>
        public void RequestSample() => Runtime?.RequestSample();

        /// <summary>パネルを作り直すとき（または文脈が破棄されるとき）に呼ぶ後始末を登録する。</summary>
        public void RegisterCleanup(Action cleanup)
        {
            if (cleanup == null) return;
            if (m_Disposed) { cleanup(); return; }
            m_Cleanups.Add(cleanup);
        }

        /// <summary>変化を通知する（ホストやテスト用）。</summary>
        public void RaiseChanged(PanelChange change)
        {
            if (m_Disposed || change == PanelChange.None) return;
            Changed?.Invoke(change);
        }

        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            if (Session != null)
            {
                Session.DocumentChanged -= OnDocumentChanged;
                Session.DocumentReplaced -= OnDocumentReplaced;
                Session.Viewport.Time.Changed -= OnTimeChanged;
                Session.Viewport.Selection.Changed -= OnSelectionChanged;
                Session.Overrides.Changed -= OnOverridesChanged;
                Session.History.Changed -= OnHistoryChanged;
                Session.Viewport.WorkModeChanged -= OnWorkModeChanged;
                Session.Viewport.StepInBlockingChanged -= OnWorkModeChanged;
            }
            if (Runtime != null) Runtime.Saved -= OnSaved;
            DenAniUserPrefs.Changed -= OnPrefsChanged;
            if (m_LayerTarget != null) m_LayerTarget.Changed -= OnEditLayerChanged;
            for (int i = m_Cleanups.Count - 1; i >= 0; i--)
            {
                try { m_Cleanups[i](); }
                catch (Exception e) { Debug.LogException(e); }
            }
            m_Cleanups.Clear();
            Changed = null;
        }

        private void OnDocumentChanged(DocumentChangedEventArgs e) => RaiseChanged(PanelChange.Document);
        private void OnDocumentReplaced() => RaiseChanged(PanelChange.Document | PanelChange.History);
        private void OnTimeChanged() => RaiseChanged(PanelChange.Time);
        private void OnSelectionChanged() => RaiseChanged(PanelChange.Selection);
        private void OnOverridesChanged(OverrideChangedEventArgs e) => RaiseChanged(PanelChange.Overrides);
        private void OnHistoryChanged() => RaiseChanged(PanelChange.History);
        private void OnWorkModeChanged() => RaiseChanged(PanelChange.WorkMode);
        private void OnSaved(SessionSaveResult r) => RaiseChanged(PanelChange.Save);
        private void OnPrefsChanged(string key) => RaiseChanged(PanelChange.Prefs);
    }

    /// <summary>
    /// Scene ビューのツールに渡す文脈（ARCHITECTURE.md §11.4）。
    /// ツールの座標（ワールド）と、Humanoid の作業領域の座標（アバターのルートの親の空間）の変換を持つ。
    /// </summary>
    public sealed class ToolContext
    {
        public ToolContext(EditSession session, SessionRuntime runtime, SceneView sceneView)
        {
            Session = session ?? throw new ArgumentNullException(nameof(session));
            Runtime = runtime;
            SceneView = sceneView;
        }

        public EditSession Session { get; }
        public SessionRuntime Runtime { get; }
        /// <summary>描画中の Scene ビュー（テストでは null のことがある）。</summary>
        public SceneView SceneView { get; }
        public IReadOnlyClipDocument Document => Session.Document;
        public ChannelOverrideBuffer Overrides => Session.Overrides;
        public int CurrentFrame => Session.Viewport.Time.CurrentFrame;
        public float CurrentTime => Session.Viewport.Time.GetCurrentTime(Session.Document.FrameRate);
        public bool AutoKey => DenAniUserPrefs.AutoKey;
        public GameObject AvatarRoot => Session.Avatar != null ? Session.Avatar.Root : null;
        public Animator Animator => Session.Avatar != null ? Session.Avatar.Animator : null;
        /// <summary>Humanoid の姿勢のサービス（Humanoid でなければ null）。</summary>
        public HumanoidPoseService Humanoid => HumanoidPoseService.Get(Session);
        /// <summary>作業モード。</summary>
        public WorkMode WorkMode => Session.Viewport.WorkMode;

        /// <summary>作業モードに従ったドキュメントの評価器（ブロッキングならステップ評価。プレビューと同じ値になる）。</summary>
        public IChannelSampler CreateSampler() => Session.CreateSampler();

        /// <summary>コマンドを実行する。</summary>
        public bool Execute(IDocumentCommand command) => command != null && Session.Execute(command);

        /// <summary>オペレーションの結果を実行する。</summary>
        public bool Run(OperationResult result) => result != null && OperationRunner.Run(Session, result);

        /// <summary>Interaction 層の操作を確定する（オートキーなら キー、OFF なら仮ポーズ）。</summary>
        public OperationResult CompleteInteraction(string interactionId = null) => InteractionCommit.Complete(Session, AutoKey, interactionId);

        public void RequestSample() => Runtime?.RequestSample();

        public void Repaint()
        {
            if (SceneView != null) SceneView.Repaint();
            else SceneView.RepaintAll();
        }

        private Transform Space => AvatarRoot != null ? AvatarRoot.transform.parent : null;

        /// <summary>作業領域の位置をワールドへ。</summary>
        public Vector3 WorkspaceToWorld(Vector3 p) => Space != null ? Space.TransformPoint(p) : p;
        /// <summary>ワールドの位置を作業領域へ。</summary>
        public Vector3 WorldToWorkspace(Vector3 p) => Space != null ? Space.InverseTransformPoint(p) : p;
        /// <summary>作業領域の回転をワールドへ。</summary>
        public Quaternion WorkspaceToWorld(Quaternion q) => Space != null ? Space.rotation * q : q;
        /// <summary>ワールドの回転を作業領域へ。</summary>
        public Quaternion WorldToWorkspace(Quaternion q) => Space != null ? Quaternion.Inverse(Space.rotation) * q : q;

        /// <summary>アバターのルートからのパスの Transform（ルートは空文字）。</summary>
        public Transform FindBone(string path)
        {
            var root = AvatarRoot;
            if (root == null) return null;
            return string.IsNullOrEmpty(path) ? root.transform : root.transform.Find(path);
        }

        /// <summary>Transform のアバターのルートからのパス。</summary>
        public string GetPath(Transform t)
        {
            var root = AvatarRoot;
            if (root == null || t == null) return null;
            return AnimationUtility.CalculateTransformPath(t, root.transform);
        }
    }

    /// <summary>Scene ビューの補助描画の文脈。</summary>
    public sealed class SceneOverlayContext
    {
        public SceneOverlayContext(EditSession session, SceneView sceneView, ToolContext tool)
        {
            Session = session;
            SceneView = sceneView;
            Tool = tool;
        }

        public EditSession Session { get; }
        public SceneView SceneView { get; }
        /// <summary>座標の変換などに使うツールの文脈。</summary>
        public ToolContext Tool { get; }
    }
}
