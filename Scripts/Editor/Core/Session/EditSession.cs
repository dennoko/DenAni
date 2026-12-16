using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>編集対象の選び方（P1-SES-05、P1-SES-06）。</summary>
    public enum EditTargetMode
    {
        /// <summary>既存のクリップを直接編集する（GUID を維持）。</summary>
        Direct = 0,
        /// <summary>派生クリップ（新しい GUID）を作って編集する。</summary>
        Derived = 1,
        /// <summary>新規作成したクリップを編集する。</summary>
        NewClip = 2,
    }

    /// <summary>
    /// 1 体のアバターと 1 つの編集対象クリップの編集単位（ARCHITECTURE.md §4.1）。4 つの状態を束ねる合成ルート:
    /// <list type="bullet">
    /// <item>Document（ClipDocument。変更はコマンドだけ。外には読み取り専用で公開する）</item>
    /// <item>Viewport（選択、時刻、上書きバッファ、表示フィルタ）</item>
    /// <item>Avatar（AvatarContext）</item>
    /// <item>History（CommandBus が所有）</item>
    /// </list>
    /// SessionHost（ScriptableObject）の [SerializeField] に置いてドメインリロードをまたぐ。
    /// CommandBus と DocumentCompiler はシリアライズせず、<see cref="EnsureRuntime"/> で作り直す。
    /// </summary>
    [Serializable]
    public sealed class EditSession : ILifecycleState
    {
        [SerializeField] private string m_SessionId = string.Empty;
        [SerializeField] private ClipDocument m_Document = new ClipDocument();
        [SerializeField] private ViewportState m_Viewport = new ViewportState();
        [SerializeField] private AvatarContext m_Avatar;
        [SerializeField] private History m_History = new History();
        [SerializeField] private EditTargetMode m_TargetMode;
        [SerializeField] private AnimationClip m_TargetClip;
        [SerializeField] private SessionPhase m_Phase = SessionPhase.Idle;
        [SerializeField] private List<SuspendReason> m_SuspendReasons = new List<SuspendReason>();

        [NonSerialized] private CommandBus m_Bus;
        [NonSerialized] private DocumentCompiler m_Compiler;
        [NonSerialized] private ClipDocument m_BusDocument;

        private EditSession() { }

        /// <summary>セッションを作る。history を省略すると設定の上限で新しく作る。</summary>
        public EditSession(string sessionId, ClipDocument document, AvatarContext avatar, AnimationClip targetClip, EditTargetMode mode, History history = null)
        {
            m_SessionId = string.IsNullOrEmpty(sessionId) ? Guid.NewGuid().ToString("N") : sessionId;
            m_Document = document ?? throw new ArgumentNullException(nameof(document));
            m_Avatar = avatar;
            m_TargetClip = targetClip;
            m_TargetMode = mode;
            m_History = history ?? new History();
            EnsureRuntime();
        }

        /// <summary>ドキュメントが変わったとき（実行、Undo、Redo）。コンパイラへの通知の後に呼ばれる。</summary>
        public event Action<DocumentChangedEventArgs> DocumentChanged;
        /// <summary>ドキュメントが丸ごと置き換わったとき（バックアップからの復元など）。</summary>
        public event Action DocumentReplaced;

        public string SessionId => m_SessionId ?? string.Empty;
        /// <summary>ドキュメント（読み取り専用）。変更は <see cref="Commands"/> を通す。</summary>
        public IReadOnlyClipDocument Document => m_Document;
        public ViewportState Viewport => m_Viewport ?? (m_Viewport = new ViewportState());
        /// <summary>上書きバッファ（ツールの書き込み先）。</summary>
        public ChannelOverrideBuffer Overrides => Viewport.Overrides;
        public AvatarContext Avatar => m_Avatar;
        public History History => m_History ?? (m_History = new History());
        public EditTargetMode TargetMode => m_TargetMode;
        /// <summary>編集対象のクリップのアセット。</summary>
        public AnimationClip TargetClip => m_TargetClip;
        /// <summary>編集対象のアセットのパス（無ければ空）。</summary>
        public string TargetAssetPath => m_TargetClip != null ? AssetDatabase.GetAssetPath(m_TargetClip) : string.Empty;

        /// <summary>コマンドの窓口。</summary>
        public CommandBus Commands
        {
            get
            {
                EnsureRuntime();
                return m_Bus;
            }
        }

        /// <summary>このセッションのコンパイラ（[DenAniExtension] 付きの IBakeStage を含む）。</summary>
        public DocumentCompiler Compiler
        {
            get
            {
                EnsureRuntime();
                return m_Compiler;
            }
        }

        /// <summary>未保存の変更があるか。</summary>
        public bool IsDirty => History.IsDirty;

        SessionPhase ILifecycleState.Phase { get => m_Phase; set => m_Phase = value; }
        List<SuspendReason> ILifecycleState.SuspendReasons => m_SuspendReasons ?? (m_SuspendReasons = new List<SuspendReason>());

        /// <summary>ライフサイクルの状態。</summary>
        public SessionPhase Phase => m_Phase;

        /// <summary>
        /// CommandBus と DocumentCompiler を（無ければ）作る。ドメインリロードの後は SessionHost.OnEnable から呼ばれる。
        /// </summary>
        public void EnsureRuntime()
        {
            if (m_Document == null) m_Document = new ClipDocument();
            if (m_Bus != null && ReferenceEquals(m_BusDocument, m_Document)) return;
            if (m_Bus != null) m_Bus.DocumentChanged -= OnBusDocumentChanged;
            m_Bus = new CommandBus(m_Document, History) { Viewport = Viewport };
            m_BusDocument = m_Document;
            m_Bus.DocumentChanged += OnBusDocumentChanged;
            m_Compiler = DocumentCompiler.CreateDefault(m_Document, CollectExtensionStages());
        }

        /// <summary>作業モード（<see cref="ViewportState.WorkMode"/> の短縮）。</summary>
        public WorkMode WorkMode => Viewport.WorkMode;

        /// <summary>
        /// 作業モードに従ったチャンネルの評価器（ブロッキングならステップ評価。UI_UX_PLAN.md §4.5）。
        /// FK / IK の基準ポーズ、K の「今の値」、スライダーの表示など、プレビューと同じ基準で値を読むところは必ずこれを使う。
        /// ドキュメントが変わっても作り直す必要は無い（評価のたびにドキュメントを読む）。
        /// </summary>
        public IChannelSampler CreateSampler() => new DocumentChannelSampler(Document, Viewport.IsStepEvaluation);

        /// <summary>モードに関係なく評価方法を指定した評価器（step が false なら通常の補間）。</summary>
        public IChannelSampler CreateSampler(bool step) => new DocumentChannelSampler(Document, step);

        /// <summary>コマンドを実行する（Commands.Execute の短縮）。</summary>
        public bool Execute(IDocumentCommand command, bool allowMerge = true) => Commands.Execute(command, allowMerge);

        /// <summary>
        /// ドキュメントを丸ごと置き換える（バックアップからの復元、読み直し）。clearHistory なら履歴を消して保存済みにする。
        /// コンパイラのキャッシュは捨てる。
        /// </summary>
        public void ReplaceDocument(ClipDocument document, bool clearHistory = true, bool markSaved = true)
        {
            m_Document = document ?? throw new ArgumentNullException(nameof(document));
            if (clearHistory) History.Clear(markSaved);
            if (m_Bus != null) m_Bus.DocumentChanged -= OnBusDocumentChanged;
            m_Bus = null;
            EnsureRuntime();
            Viewport.Selection.PruneMissing(m_Document);
            Raise(DocumentReplaced);
        }

        /// <summary>編集対象を別のアセットに切り替える（別名保存で「切り替える」を選んだとき）。</summary>
        public void SwitchTarget(AnimationClip clip, EditTargetMode mode)
        {
            m_TargetClip = clip;
            m_TargetMode = mode;
            if (clip != null) m_Document.TargetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
        }

        private void OnBusDocumentChanged(DocumentChangedEventArgs e)
        {
            m_Compiler?.NotifyChanged(e.Changes);
            var handler = DocumentChanged;
            if (handler == null) return;
            foreach (Action<DocumentChangedEventArgs> h in handler.GetInvocationList())
            {
                try { h(e); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        private static void Raise(Action action)
        {
            if (action == null) return;
            foreach (Action h in action.GetInvocationList())
            {
                try { h(); }
                catch (Exception ex) { Debug.LogException(ex); }
            }
        }

        private static IEnumerable<IBakeStage> CollectExtensionStages()
        {
            var list = new List<IBakeStage>();
            foreach (var s in ExtensionRegistry.GetAll<IBakeStage>())
            {
                if (s is SourceStage || s is FinalizeStage || s is EaseBakeStage) continue;
                list.Add(s);
            }
            return list;
        }
    }
}
