using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// アニメーション編集ウィンドウ（dennokoworks/DenAni。ARCHITECTURE.md §11、P1-UI-01、UI_UX_PLAN.md §4.7）。
    /// セッションが無ければ対象の選択、あれば次の構成:
    /// <list type="bullet">
    /// <item>ツールバー: [クリップ名] ●保存の状態 │ [ブロッキング | 仕上げ] [オートキー] │ ↶ ↷ │（右寄せ）[拡張の項目] [保存] [▼] [⋮]</item>
    /// <item>左: タイムライン、カーブビュー（折りたためる。作業モードに連動）、トランスポート</item>
    /// <item>右: 上段にグループ（作る / 整える / 出力）、下段にそのグループのタブ。履歴とバックアップは ⋮ から開く</item>
    /// <item>ステータスバー: 通知（しばらく優先）か、状態に応じた次の操作のヒント（<see cref="StatusHints"/>）</item>
    /// </list>
    /// UI は UI Toolkit を C# で組み立てる（UXML のカスタムコントロールは使わない）。
    /// パネルは <see cref="IPanelProvider"/>、ツールバーの項目は <see cref="IToolbarItemProvider"/> から作る。
    /// </summary>
    public sealed class DenAniWindow : EditorWindow
    {
        private const string KeyPrefix = "Dennokoworks.DenAni.Window.";
        private const string SelectedGroupKey = KeyPrefix + "SelectedGroup";
        private const string SelectedPanelKeyPrefix = KeyPrefix + "SelectedPanel.";
        private const string UtilityPanelKey = KeyPrefix + "UtilityPanel";
        private const string CurveChoiceKey = KeyPrefix + "CurveChoice";
        /// <summary>ツールバーの名前（テスト用）。</summary>
        public const string ToolbarName = "denani-toolbar";
        /// <summary>右パネルのグループとタブの入れ物の名前（テスト用）。</summary>
        public const string PanelHeaderName = "denani-panel-header";

        private readonly TimelineScale m_Scale = new TimelineScale();
        private PanelContext m_Context;
        private PanelContext m_PanelContext;
        private readonly List<PanelContext> m_ExtraPanelContexts = new List<PanelContext>();
        private VisualElement m_PanelHost;
        private VisualElement m_GroupBar;
        private VisualElement m_TabBar;
        private VisualElement m_UtilityHeader;
        private Label m_UtilityTitle;
        private readonly List<ToolbarToggle> m_GroupToggles = new List<ToolbarToggle>();
        private readonly List<string> m_TabIds = new List<string>();
        private DenAniStatusBar m_Status;
        private DenAniToolbar m_Toolbar;
        private VisualElement m_TimelineHost;
        private TwoPaneSplitView m_LeftSplit;
        private VisualElement m_CurvePane;
        private float m_CurveHeight = 140f;
        private VisualElement m_CurveHeader;
        private VisualElement m_CurveCollapsedBar;
        private TimelineView m_Timeline;
        private EditSession m_BuiltFor;
        private SessionRuntime m_BuiltRuntime;
        private bool m_CurveOpen = true;
        [NonSerialized] private EditSession m_ShownAtDisable;
        private static bool s_Quitting;

        [MenuItem("dennokoworks/DenAni")]
        public static DenAniWindow Open()
        {
            var w = GetWindow<DenAniWindow>();
            w.titleContent = new GUIContent(UiText.Get("ui.window.title"));
            w.Show();
            return w;
        }

        /// <summary>今のセッションに対して作った UI のセッション（テスト用）。</summary>
        public EditSession BuiltFor => m_BuiltFor;

        /// <summary>選んでいるグループ（SessionState に保存する。既定は「作る」）。</summary>
        public PanelCategory SelectedGroup
        {
            get
            {
                int v = SessionState.GetInt(SelectedGroupKey, (int)PanelTabs.DefaultGroup);
                var g = (PanelCategory)v;
                return Array.IndexOf(PanelTabs.Groups, g) >= 0 ? g : PanelTabs.DefaultGroup;
            }
        }

        /// <summary>今のグループで選んでいるタブの ID（パネルの ID）。</summary>
        public string SelectedPanelId => SessionState.GetString(SelectedPanelKeyPrefix + SelectedGroup, string.Empty);

        /// <summary>⋮ から開いている「その他」のパネルの ID（無ければ空）。</summary>
        public string UtilityPanelId => SessionState.GetString(UtilityPanelKey, string.Empty);

        /// <summary>今出しているタブの ID（テスト用）。</summary>
        public IReadOnlyList<string> CurrentTabIds => m_TabIds;

        /// <summary>カーブビューを開いているか。</summary>
        public bool IsCurveOpen => m_CurveOpen;

        /// <summary>タイムライン（テスト用。セッションが無ければ null）。</summary>
        public TimelineView Timeline => m_Timeline;

        private static int s_OpenCount;

        /// <summary>DenAni のウィンドウが開いているか（タブが裏に隠れていても開いている）。Scene ビューの UI はこの間だけ出す。</summary>
        public static bool IsOpen => s_OpenCount > 0;

        private void OnEnable()
        {
            s_OpenCount++;
            m_ShownAtDisable = null;
            titleContent = new GUIContent(UiText.Get("ui.window.title"));
            SessionHost.CurrentChanged += OnSessionChanged;
            L10n.Changed += OnLanguageChanged;
        }

        private void OnDisable()
        {
            // OnDestroy の前に OnDisable が UI を片付けるので、出していたセッションを覚えておく
            m_ShownAtDisable = m_BuiltFor;
            SessionHost.CurrentChanged -= OnSessionChanged;
            L10n.Changed -= OnLanguageChanged;
            DisposeContexts();
            s_OpenCount--;
            EditorApplication.delayCall += SceneView.RepaintAll;
        }

        /// <summary>
        /// タブを閉じた（ウィンドウが破棄された）ときは、出していたセッションを終了する。
        /// ドメインリロードでは OnDisable だけが呼ばれ、OnDestroy は呼ばれないので、セッションは続く。
        /// </summary>
        private void OnDestroy()
        {
            var shown = m_ShownAtDisable;
            m_ShownAtDisable = null;
            if (s_Quitting) return; // エディタの終了は LifecycleEventHub が EditorQuit で閉じる
            EndSessionForClosedWindow(shown, () => EditorApplication.delayCall += ReopenIfSessionOpen);
        }

        [InitializeOnLoadMethod]
        private static void HookQuitting()
        {
            EditorApplication.quitting -= OnEditorQuitting;
            EditorApplication.quitting += OnEditorQuitting;
        }

        private static void OnEditorQuitting() => s_Quitting = true;

        private static void ReopenIfSessionOpen()
        {
            if (SessionService.Current != null && !HasOpenInstances<DenAniWindow>()) Open();
        }

        /// <summary>
        /// ウィンドウを閉じたときの処理。shown が今のセッションなら、ユーザーが閉じたものとして終了する
        /// （未保存なら保存 / 破棄 / キャンセルを確認する）。キャンセルされたら reopen を呼んで
        /// ウィンドウを開き直し、セッションに戻れるようにする。
        /// テストなどで今のセッション以外を出していたウィンドウでは何もしない。
        /// </summary>
        /// <returns>セッションを終了したら true。</returns>
        public static bool EndSessionForClosedWindow(EditSession shown, Action reopen)
        {
            if (shown == null || !ReferenceEquals(shown, SessionService.Current)) return false;
            if (SessionService.Close(CloseReason.User)) return true;
            reopen?.Invoke();
            return false;
        }

        private void CreateGUI()
        {
            // 何も無い所をクリックしてもキー入力を受けられるように、ルートをフォーカス可能にする
            rootVisualElement.focusable = true;
            rootVisualElement.RegisterCallback<KeyDownEvent>(Scene.DenAniShortcuts.HandleWindowEscape);
            Rebuild();
        }

        private void OnSessionChanged(EditSession session) => Rebuild();

        private void OnLanguageChanged()
        {
            titleContent = new GUIContent(UiText.Get("ui.window.title"));
            Rebuild();
        }

        private void DisposePanelContexts()
        {
            m_PanelContext?.Dispose();
            m_PanelContext = null;
            foreach (var c in m_ExtraPanelContexts) c.Dispose();
            m_ExtraPanelContexts.Clear();
        }

        private void DisposeContexts()
        {
            DisposePanelContexts();
            m_Context?.Dispose();
            m_Context = null;
            if (m_BuiltRuntime != null)
            {
                m_BuiltRuntime.Notified -= OnNotified;
                m_BuiltRuntime.Saved -= OnSaved;
            }
            if (m_BuiltFor != null)
            {
                m_BuiltFor.DocumentChanged -= OnDocumentChanged;
                m_BuiltFor.Viewport.WorkModeChanged -= OnWorkModeChanged;
            }
            m_BuiltRuntime = null;
            m_BuiltFor = null;
            m_Timeline = null;
            m_Toolbar = null;
            m_GroupToggles.Clear();
            m_TabIds.Clear();
        }

        /// <summary>UI を作り直す（今のセッション）。</summary>
        public void Rebuild() => RebuildFor(SessionService.Current, SessionService.CurrentRuntime);

        /// <summary>UI を session に対して作り直す（テストでは SessionService を通さずに組み立てる）。</summary>
        public void RebuildFor(EditSession session, SessionRuntime runtime)
        {
            var root = rootVisualElement;
            if (root == null) return;
            DisposeContexts();
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            if (m_Status == null) m_Status = new DenAniStatusBar(); // 直前の通知は作り直しても残す

            if (session == null)
            {
                var select = new TargetSelectView(Notify);
                select.style.flexGrow = 1;
                root.Add(select);
                root.Add(m_Status);
                UpdateStatus();
                return;
            }

            m_BuiltFor = session;
            m_Context = new PanelContext(session, runtime, Notify, EditActions.KeyClipboard);
            m_Context.Changed += OnContextChanged;
            m_BuiltRuntime = runtime;
            if (runtime != null)
            {
                runtime.Notified += OnNotified;
                runtime.Saved += OnSaved;
            }
            session.DocumentChanged += OnDocumentChanged;
            session.Viewport.WorkModeChanged += OnWorkModeChanged;

            m_Toolbar = new DenAniToolbar(m_Context, Notify, () => UtilityPanelId, OpenUtilityPanel);
            root.Add(m_Toolbar);

            var main = new TwoPaneSplitView(1, 340f, TwoPaneSplitViewOrientation.Horizontal);
            main.style.flexGrow = 1;

            var left = new VisualElement();
            left.style.flexGrow = 1;
            left.style.minWidth = 300;
            m_TimelineHost = new VisualElement();
            m_TimelineHost.style.flexGrow = 1;
            m_Timeline = new TimelineView(m_Context, m_Scale);
            m_Timeline.style.minHeight = 80;
            m_CurvePane = new VisualElement();
            m_CurvePane.style.minHeight = 60;
            m_CurvePane.style.flexGrow = 1;
            m_CurveHeader = MakeCurveHeader(open: true);
            m_CurvePane.Add(m_CurveHeader);
            var curve = new CurveView(m_Context, m_Scale);
            m_CurvePane.Add(curve);
            m_LeftSplit = null;
            left.Add(m_TimelineHost);
            m_CurveCollapsedBar = MakeCurveHeader(open: false);
            left.Add(m_CurveCollapsedBar);
            left.Add(new TransportBar(m_Context));
            main.Add(left);

            var right = new VisualElement();
            right.style.minWidth = 220;
            var header = new VisualElement { name = PanelHeaderName };
            m_GroupBar = new Toolbar();
            header.Add(m_GroupBar);
            m_TabBar = new VisualElement();
            m_TabBar.style.flexDirection = FlexDirection.Row;
            m_TabBar.style.flexWrap = Wrap.Wrap;
            m_TabBar.style.marginTop = 2;
            header.Add(m_TabBar);
            m_UtilityHeader = new VisualElement();
            m_UtilityHeader.style.flexDirection = FlexDirection.Row;
            m_UtilityHeader.style.alignItems = Align.Center;
            m_UtilityTitle = new Label();
            m_UtilityTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            m_UtilityTitle.style.flexGrow = 1;
            m_UtilityTitle.style.paddingLeft = 4;
            m_UtilityHeader.Add(m_UtilityTitle);
            m_UtilityHeader.Add(new Button(CloseUtilityPanel) { text = "×", tooltip = UiText.Get("ui.panel.utility.close.tooltip") });
            header.Add(m_UtilityHeader);
            right.Add(header);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            m_PanelHost = scroll;
            right.Add(scroll);
            main.Add(right);
            root.Add(main);

            root.Add(m_Status);
            BuildGroupBar();
            BuildTabs();
            ApplyCurveOpen();
            m_Toolbar?.UpdateState();
            UpdateStatus();
            m_Toolbar.schedule.Execute(() =>
            {
                m_Toolbar?.UpdateState();
                UpdateStatus();
            }).Every(500);
        }


        private VisualElement MakeCurveHeader(bool open)
        {
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.height = 18;
            bar.style.backgroundColor = UiColors.CurveHeader;
            var b = new Button(() => SetCurveOpen(!m_CurveOpen))
            {
                text = (open ? "▾ " : "▸ ") + UiText.Get("ui.curve.title"),
                tooltip = UiText.Get(open ? "ui.curve.collapse.tooltip" : "ui.curve.expand.tooltip"),
            };
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.style.borderTopWidth = 0;
            b.style.borderBottomWidth = 0;
            b.style.borderLeftWidth = 0;
            b.style.borderRightWidth = 0;
            b.style.backgroundColor = Color.clear;
            b.style.marginLeft = 0;
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            bar.Add(b);
            return bar;
        }

        private void UpdateStatus() => m_Status?.Refresh(m_Context);

        private void OnContextChanged(PanelChange change)
        {
            if ((change & (PanelChange.History | PanelChange.Document | PanelChange.Save | PanelChange.Prefs | PanelChange.WorkMode)) != 0) m_Toolbar?.UpdateState();
            if ((change & (PanelChange.Document | PanelChange.Overrides | PanelChange.Time | PanelChange.WorkMode | PanelChange.Selection)) != 0) UpdateStatus();
        }

        private void OnWorkModeChanged()
        {
            // 作業モードを切り替えたら、カーブビューの開閉は既定に戻す（タイムラインのトラックの開閉は TimelineView が戻す）
            SessionState.SetInt(CurveChoiceKey, WorkModeViewRules.NoChoice);
            ApplyCurveOpen();
            m_Toolbar?.SyncModeToggles();
        }

        private void OnDocumentChanged(DocumentChangedEventArgs e)
        {
            // Undo / Redo のヒントのうち、キーの選択だけを反映する（時刻は反映しない。フレームの移動は仮ポーズの破棄を起こすため）
            if (e == null || m_BuiltFor == null) return;
            ViewHintApplier.ApplySelection(m_BuiltFor.Viewport.Selection, m_BuiltFor.Document, e.Origin, e.Hint);
        }

        private void OnSaved(SessionSaveResult result) => m_Toolbar?.UpdateState();

        private void OnNotified(ValidationIssue issue)
        {
            if (issue != null) Notify(issue.Message);
        }

        /// <summary>ステータスバーに短く表示する（しばらくはヒントより優先する）。</summary>
        public void Notify(string message)
        {
            if (m_Status == null) m_Status = new DenAniStatusBar();
            m_Status.Notify(message);
        }

        // ---------------- カーブビュー ----------------

        /// <summary>カーブビューを開閉する（ユーザーの操作。作業モードを切り替えるまで優先する）。</summary>
        public void SetCurveOpen(bool open)
        {
            SessionState.SetInt(CurveChoiceKey, open ? 1 : 0);
            ApplyCurveOpen();
        }

        /// <summary>
        /// カーブビューの開閉を反映する。開いているときはタイムラインとカーブを上下の分割に入れ、閉じたときはタイムラインだけを置く
        /// （TwoPaneSplitView の CollapseChild は配置の前に呼ぶと効かないことがあるため、分割ごと作り直す）。
        /// </summary>
        private void ApplyCurveOpen()
        {
            var session = m_Context?.Session;
            if (session == null || m_TimelineHost == null) return;
            bool open = WorkModeViewRules.IsCurveOpen(session.Viewport.WorkMode, SessionState.GetInt(CurveChoiceKey, WorkModeViewRules.NoChoice));
            bool built = m_LeftSplit != null || m_Timeline.parent == m_TimelineHost;
            if (built && open == m_CurveOpen) return;
            m_CurveOpen = open;
            if (open)
            {
                m_LeftSplit = new TwoPaneSplitView(1, m_CurveHeight, TwoPaneSplitViewOrientation.Vertical);
                m_LeftSplit.style.flexGrow = 1;
                m_LeftSplit.Add(m_Timeline);
                m_LeftSplit.Add(m_CurvePane);
                m_TimelineHost.Clear();
                m_TimelineHost.Add(m_LeftSplit);
            }
            else
            {
                float h = m_CurvePane.resolvedStyle.height;
                if (!float.IsNaN(h) && h >= 60f) m_CurveHeight = h;
                m_TimelineHost.Clear();
                m_TimelineHost.Add(m_Timeline);
                m_LeftSplit = null;
            }
            m_CurveCollapsedBar.style.display = open ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ---------------- パネル ----------------

        private void BuildGroupBar()
        {
            m_GroupBar.Clear();
            m_GroupToggles.Clear();
            foreach (var g in PanelTabs.Groups)
            {
                var group = g;
                var toggle = new ToolbarToggle
                {
                    text = UiText.Get("ui.group." + group),
                    tooltip = UiText.Get("ui.group." + group + ".tooltip"),
                    userData = group,
                };
                toggle.style.flexGrow = 1;
                toggle.style.unityTextAlign = TextAnchor.MiddleCenter;
                toggle.RegisterValueChangedCallback(e => SelectGroup(group));
                m_GroupBar.Add(toggle);
                m_GroupToggles.Add(toggle);
            }
        }

        private void SyncGroupToggles()
        {
            bool utility = !string.IsNullOrEmpty(UtilityPanelId);
            foreach (var t in m_GroupToggles)
                t.SetValueWithoutNotify(!utility && (PanelCategory)t.userData == SelectedGroup);
        }

        /// <summary>グループを切り替える（「その他」のパネルを開いていれば閉じる）。</summary>
        public void SelectGroup(PanelCategory group)
        {
            if (Array.IndexOf(PanelTabs.Groups, group) < 0) group = PanelTabs.DefaultGroup;
            SessionState.SetInt(SelectedGroupKey, (int)group);
            SessionState.EraseString(UtilityPanelKey);
            if (m_Context != null) BuildTabs();
        }

        /// <summary>
        /// パネルを開く。そのパネルのグループへ切り替えて、そのタブを選ぶ（「その他」のパネルなら <see cref="OpenUtilityPanel"/>）。
        /// </summary>
        public void SelectPanel(string id)
        {
            var panel = UiRegistry.FindPanel(id);
            if (panel != null)
            {
                var category = UiRegistry.GetCategory(panel);
                if (category == PanelCategory.Utility)
                {
                    OpenUtilityPanel(id);
                    return;
                }
                // 埋め込みのパネルはホストのタブを選ぶ
                string host = UiRegistry.GetHostPanelId(panel);
                if (host != null && UiRegistry.FindPanel(host) != null) id = host;
                SessionState.SetInt(SelectedGroupKey, (int)category);
            }
            SessionState.SetString(SelectedPanelKeyPrefix + SelectedGroup, id ?? string.Empty);
            SessionState.EraseString(UtilityPanelKey);
            if (m_Context != null) BuildTabs();
        }

        /// <summary>「その他」のパネル（履歴、バックアップ）を右パネルに開く。</summary>
        public void OpenUtilityPanel(string id)
        {
            SessionState.SetString(UtilityPanelKey, id ?? string.Empty);
            if (m_Context != null) BuildTabs();
        }

        /// <summary>「その他」のパネルを閉じて、グループのタブに戻る。</summary>
        public void CloseUtilityPanel()
        {
            SessionState.EraseString(UtilityPanelKey);
            if (m_Context != null) BuildTabs();
        }

        private void BuildTabs()
        {
            m_TabBar.Clear();
            m_TabIds.Clear();
            SyncGroupToggles();
            var session = m_Context.Session;

            string utilityId = UtilityPanelId;
            if (!string.IsNullOrEmpty(utilityId))
            {
                var utility = UiRegistry.FindPanel(utilityId);
                if (utility != null && SafeAvailable(utility, session))
                {
                    m_TabBar.style.display = DisplayStyle.None;
                    m_UtilityHeader.style.display = DisplayStyle.Flex;
                    m_UtilityTitle.text = SafeTitle(utility);
                    ShowPanels(new List<IPanelProvider> { utility });
                    return;
                }
                SessionState.EraseString(UtilityPanelKey);
                SyncGroupToggles();
            }
            m_TabBar.style.display = DisplayStyle.Flex;
            m_UtilityHeader.style.display = DisplayStyle.None;

            var group = SelectedGroup;
            var tabs = PanelTabs.Build(session, group);
            string selected = SelectedPanelId;
            var current = PanelTabs.Find(tabs, selected);
            if (current == null && tabs.Count > 0) current = tabs[0];
            foreach (var t in tabs)
            {
                var tab = t;
                m_TabIds.Add(tab.Id);
                string title = SafeTitle(tab.Host);
                var button = new Button(() => SelectPanel(tab.Id)) { text = title, tooltip = TabTooltip(tab.Host, title) };
                button.style.marginLeft = 1;
                button.style.marginRight = 1;
                if (tab == current)
                {
                    button.style.unityFontStyleAndWeight = FontStyle.Bold;
                    button.style.borderBottomColor = UiColors.Accent;
                    button.style.borderBottomWidth = 2;
                }
                m_TabBar.Add(button);
            }
            if (tabs.Count == 0) m_TabBar.Add(new Label(UiText.Get("ui.group.empty")));
            ShowPanels(current != null ? current.Members : null);
        }

        private static string TabTooltip(IPanelProvider p, string title)
        {
            string key = string.IsNullOrEmpty(p.TitleKey) ? null : p.TitleKey + ".tooltip";
            if (key != null && L10n.Contains(key)) return UiText.Get(key);
            return title;
        }

        private static bool SafeAvailable(IPanelProvider p, EditSession session)
        {
            try { return p.IsAvailable(session); }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        internal static string SafeTitle(IPanelProvider p)
        {
            string key = p.TitleKey;
            return string.IsNullOrEmpty(key) ? p.Id : UiText.Get(key);
        }

        private void ShowPanels(List<IPanelProvider> panels)
        {
            DisposePanelContexts();
            m_PanelHost.Clear();
            if (panels == null || panels.Count == 0) return;
            for (int i = 0; i < panels.Count; i++)
            {
                var provider = panels[i];
                var context = new PanelContext(m_Context.Session, m_Context.Runtime, Notify, EditActions.KeyClipboard);
                if (i == 0) m_PanelContext = context;
                else
                {
                    m_ExtraPanelContexts.Add(context);
                    m_PanelHost.Add(PanelHeader(SafeTitle(provider)));
                }
                try
                {
                    var content = provider.Create(context);
                    if (content != null) m_PanelHost.Add(content);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    m_PanelHost.Add(new HelpBox(e.Message, HelpBoxMessageType.Error));
                }
            }
        }

        private static Label PanelHeader(string text)
        {
            var l = new Label(text);
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.marginTop = 10;
            l.style.paddingTop = 4;
            l.style.borderTopWidth = 1;
            l.style.borderTopColor = UiColors.Separator;
            return l;
        }
    }
}
