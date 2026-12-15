using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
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
    /// アニメーション編集ウィンドウ（Tools/DenAni/Animation Editor。ARCHITECTURE.md §11、P1-UI-01、UI_UX_PLAN.md §4.7）。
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
        private Label m_Status;
        private VisualElement m_SaveDot;
        private ToolbarButton m_Undo;
        private ToolbarButton m_Redo;
        private ToolbarToggle m_ModeBlocking;
        private ToolbarToggle m_ModeRefine;
        private ToolbarToggle m_StepToggle;
        private ToolbarToggle m_AutoKey;
        private VisualElement m_TimelineHost;
        private TwoPaneSplitView m_LeftSplit;
        private VisualElement m_CurvePane;
        private float m_CurveHeight = 140f;
        private VisualElement m_CurveHeader;
        private VisualElement m_CurveCollapsedBar;
        private TimelineView m_Timeline;
        private EditSession m_BuiltFor;
        private SessionRuntime m_BuiltRuntime;
        private string m_LastMessage;
        private double m_LastMessageTime = double.NegativeInfinity;
        private bool m_CurveOpen = true;
        [NonSerialized] private EditSession m_ShownAtDisable;
        private static bool s_Quitting;

        [MenuItem("Tools/DenAni/Animation Editor")]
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

        private void OnEnable()
        {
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

        private void CreateGUI() => Rebuild();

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

            if (session == null)
            {
                var select = new TargetSelectView(Notify);
                select.style.flexGrow = 1;
                root.Add(select);
                root.Add(MakeStatusBar());
                UpdateStatus();
                return;
            }

            m_BuiltFor = session;
            m_Context = new PanelContext(session, runtime, Notify);
            m_Context.Changed += OnContextChanged;
            m_BuiltRuntime = runtime;
            if (runtime != null)
            {
                runtime.Notified += OnNotified;
                runtime.Saved += OnSaved;
            }
            session.DocumentChanged += OnDocumentChanged;
            session.Viewport.WorkModeChanged += OnWorkModeChanged;

            var toolbar = MakeToolbar();
            root.Add(toolbar);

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

            root.Add(MakeStatusBar());
            BuildGroupBar();
            BuildTabs();
            ApplyCurveOpen();
            UpdateToolbarState();
            UpdateStatus();
            toolbar.schedule.Execute(() =>
            {
                UpdateToolbarState();
                UpdateStatus();
            }).Every(500);
        }

        // ---------------- ツールバー ----------------

        private VisualElement MakeToolbar()
        {
            var session = m_Context.Session;
            var bar = new Toolbar { name = ToolbarName };

            // クリップ名と保存の状態
            var name = new Label(session.TargetClip != null ? session.TargetClip.name : session.Document.Name);
            name.style.unityTextAlign = TextAnchor.MiddleLeft;
            name.style.unityFontStyleAndWeight = FontStyle.Bold;
            name.style.marginLeft = 4;
            name.style.marginRight = 4;
            string path = string.IsNullOrEmpty(session.TargetAssetPath) ? UiText.Get("ui.toolbar.clip.unsavedPath") : session.TargetAssetPath;
            name.tooltip = UiText.Format("ui.toolbar.clip.tooltip", path, UiText.Get("ui.target.mode." + session.TargetMode));
            bar.Add(name);
            m_SaveDot = new VisualElement { name = "denani-save-state" };
            m_SaveDot.style.width = 9;
            m_SaveDot.style.height = 9;
            m_SaveDot.style.alignSelf = Align.Center;
            m_SaveDot.style.marginRight = 6;
            m_SaveDot.style.borderTopLeftRadius = 4.5f;
            m_SaveDot.style.borderTopRightRadius = 4.5f;
            m_SaveDot.style.borderBottomLeftRadius = 4.5f;
            m_SaveDot.style.borderBottomRightRadius = 4.5f;
            bar.Add(m_SaveDot);
            bar.Add(new ToolbarSpacer());

            // 作業モードとオートキー
            m_ModeBlocking = new ToolbarToggle { text = UiText.Get("workMode.Blocking"), tooltip = UiText.Get("ui.toolbar.mode.blocking.tooltip") };
            m_ModeBlocking.RegisterValueChangedCallback(e => SetWorkModeFromToolbar(WorkMode.Blocking));
            m_ModeRefine = new ToolbarToggle { text = UiText.Get("workMode.Refine"), tooltip = UiText.Get("ui.toolbar.mode.refine.tooltip") };
            m_ModeRefine.RegisterValueChangedCallback(e => SetWorkModeFromToolbar(WorkMode.Refine));
            bar.Add(m_ModeBlocking);
            bar.Add(m_ModeRefine);
            // ブロッキングの階段表示（既定 OFF = ブロッキングでもキーの間を補間する）。ブロッキングのときだけ出す
            m_StepToggle = new ToolbarToggle { name = "denani-step-toggle", text = UiText.Get("ui.toolbar.step"), tooltip = UiText.Get("ui.toolbar.step.tooltip") };
            m_StepToggle.RegisterValueChangedCallback(e =>
            {
                var s = m_Context?.Session;
                if (s != null && s.Viewport.StepInBlocking != e.newValue) EditActions.ToggleStepInBlocking(s, m_Context.Runtime);
                SyncModeToggles();
            });
            bar.Add(m_StepToggle);
            m_AutoKey = new ToolbarToggle { text = UiText.Get("ui.toolbar.autoKey"), value = DenAniUserPrefs.AutoKey, tooltip = UiText.Get("ui.toolbar.autoKey.tooltip") };
            m_AutoKey.RegisterValueChangedCallback(e => DenAniUserPrefs.AutoKey = e.newValue);
            bar.Add(m_AutoKey);
            bar.Add(new ToolbarSpacer());

            // Undo / Redo
            m_Undo = new ToolbarButton(() => session.Commands.Undo()) { text = "↶", tooltip = UiText.Get("ui.toolbar.undo.tooltip") };
            m_Redo = new ToolbarButton(() => session.Commands.Redo()) { text = "↷", tooltip = UiText.Get("ui.toolbar.redo.tooltip") };
            bar.Add(m_Undo);
            bar.Add(m_Redo);

            bar.Add(new ToolbarSpacer { flex = true });

            // 右寄せ: 拡張の項目、保存、▼、⋮
            AddToolbarItems(bar, ToolbarSection.Left);
            AddToolbarItems(bar, ToolbarSection.Right);
            var save = new ToolbarButton(Save) { text = UiText.Get("ui.toolbar.save"), tooltip = UiText.Get("ui.toolbar.save.tooltip") };
            save.style.unityFontStyleAndWeight = FontStyle.Bold;
            bar.Add(save);
            var saveMenu = new ToolbarMenu { tooltip = UiText.Get("ui.toolbar.saveMenu.tooltip") };
            saveMenu.menu.AppendAction(UiText.Get("ui.toolbar.saveAs") + "…", _ => SaveAs());
            saveMenu.menu.AppendAction(UiText.Get("ui.toolbar.autoSave"), _ => DenAniUserPrefs.AutoSave = !DenAniUserPrefs.AutoSave,
                _ => DenAniUserPrefs.AutoSave ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            bar.Add(saveMenu);
            var more = new ToolbarMenu { text = "⋮", tooltip = UiText.Get("ui.toolbar.more.tooltip") };
            PopulateMoreMenu(more.menu);
            bar.Add(more);
            return bar;
        }

        private VisualElement MakeCurveHeader(bool open)
        {
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.height = 18;
            bar.style.backgroundColor = new Color(0f, 0f, 0f, 0.12f);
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

        private void PopulateMoreMenu(DropdownMenu menu)
        {
            var session = m_Context.Session;
            foreach (var p in UiRegistry.GetPanels(PanelCategory.Utility, session, filterAvailable: true))
            {
                var panel = p;
                menu.AppendAction(SafeTitle(panel), _ => OpenUtilityPanel(panel.Id),
                    _ => UtilityPanelId == panel.Id ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            }
            menu.AppendSeparator();
            menu.AppendAction(UiText.Get("ui.toolbar.settings") + "…", _ => SettingsService.OpenUserPreferences("Preferences/DenAni"));
            AppendLanguage(menu, LanguagePreference.Auto, "ui.toolbar.language.auto");
            AppendLanguage(menu, LanguagePreference.Japanese, "ui.toolbar.language.ja");
            AppendLanguage(menu, LanguagePreference.English, "ui.toolbar.language.en");
            menu.AppendSeparator();
            menu.AppendAction(UiText.Get("ui.toolbar.closeSession"), _ => SessionService.Close(CloseReason.User));
        }

        private static void AppendLanguage(DropdownMenu menu, LanguagePreference language, string key)
        {
            menu.AppendAction(UiText.Get("ui.toolbar.language") + "/" + UiText.Get(key), _ => DenAniUserPrefs.Language = language,
                _ => DenAniUserPrefs.Language == language ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
        }

        private void AddToolbarItems(Toolbar bar, ToolbarSection section)
        {
            foreach (var item in UiRegistry.GetToolbarItems(section))
            {
                try
                {
                    var e = item.Create(m_Context);
                    if (e != null) bar.Add(e);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private void SetWorkModeFromToolbar(WorkMode mode)
        {
            var session = m_Context?.Session;
            if (session == null) return;
            if (session.Viewport.SetWorkMode(mode))
            {
                m_Context.RequestSample();
                Notify(UiText.Format("workMode.changed", UiText.Get("workMode." + mode)));
            }
            SyncModeToggles();
        }

        private void SyncModeToggles()
        {
            var session = m_Context?.Session;
            if (session == null || m_ModeBlocking == null) return;
            m_ModeBlocking.SetValueWithoutNotify(session.Viewport.WorkMode == WorkMode.Blocking);
            m_ModeRefine.SetValueWithoutNotify(session.Viewport.WorkMode == WorkMode.Refine);
            if (m_StepToggle != null)
            {
                m_StepToggle.SetValueWithoutNotify(session.Viewport.StepInBlocking);
                m_StepToggle.style.display = session.Viewport.WorkMode == WorkMode.Blocking ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        private VisualElement MakeStatusBar()
        {
            m_Status = new Label(m_LastMessage ?? string.Empty) { name = "denani-status" };
            m_Status.style.height = 18;
            m_Status.style.unityTextAlign = TextAnchor.MiddleLeft;
            m_Status.style.paddingLeft = 4;
            m_Status.style.borderTopWidth = 1;
            m_Status.style.borderTopColor = new Color(0f, 0f, 0f, 0.3f);
            m_Status.style.overflow = Overflow.Hidden;
            return m_Status;
        }

        private void UpdateToolbarState()
        {
            var session = m_Context?.Session;
            if (session == null) return;
            m_Undo?.SetEnabled(session.Commands.CanUndo);
            m_Redo?.SetEnabled(session.Commands.CanRedo);
            m_AutoKey?.SetValueWithoutNotify(DenAniUserPrefs.AutoKey);
            SyncModeToggles();
            var runtime = m_Context.Runtime;
            if (m_SaveDot != null)
            {
                var status = runtime != null ? runtime.SaveStatus : (session.IsDirty ? SaveStatus.Unsaved : SaveStatus.Saved);
                bool suspended = runtime != null && runtime.Lifecycle.IsSuspended;
                string reason = null;
                if (suspended && runtime.Lifecycle.SuspendReasons.Count > 0)
                    reason = L10n.Get("lifecycle.suspended." + runtime.Lifecycle.SuspendReasons[0]);
                m_SaveDot.style.backgroundColor = SaveIndicator.GetColor(status, suspended);
                m_SaveDot.tooltip = SaveIndicator.GetTooltip(status, suspended, reason);
            }
        }

        private void UpdateStatus()
        {
            if (m_Status == null) return;
            string hint = StatusHints.GetHint(StatusHints.Capture(m_Context?.Session, m_Context?.Runtime));
            double age = EditorApplication.timeSinceStartup - m_LastMessageTime;
            m_Status.text = StatusHints.Choose(m_LastMessage, age, hint);
        }

        private void OnContextChanged(PanelChange change)
        {
            if ((change & (PanelChange.History | PanelChange.Document | PanelChange.Save | PanelChange.Prefs | PanelChange.WorkMode)) != 0) UpdateToolbarState();
            if ((change & (PanelChange.Document | PanelChange.Overrides | PanelChange.Time | PanelChange.WorkMode | PanelChange.Selection)) != 0) UpdateStatus();
        }

        private void OnWorkModeChanged()
        {
            // 作業モードを切り替えたら、カーブビューの開閉は既定に戻す（タイムラインのトラックの開閉は TimelineView が戻す）
            SessionState.SetInt(CurveChoiceKey, WorkModeViewRules.NoChoice);
            ApplyCurveOpen();
            SyncModeToggles();
        }

        private void OnDocumentChanged(DocumentChangedEventArgs e)
        {
            // Undo / Redo のヒントのうち、キーの選択だけを反映する（時刻は反映しない。フレームの移動は仮ポーズの破棄を起こすため）
            if (e == null || m_BuiltFor == null) return;
            ViewHintApplier.ApplySelection(m_BuiltFor.Viewport.Selection, m_BuiltFor.Document, e.Origin, e.Hint);
        }

        private void Save()
        {
            var runtime = m_Context?.Runtime;
            if (runtime == null) return;
            var result = runtime.Save();
            if (result.Success) Notify(UiText.Get("ui.status.saved"));
            else Notify(L10n.Get(result.ErrorKey) + (string.IsNullOrEmpty(result.ErrorDetail) ? string.Empty : " (" + result.ErrorDetail + ")"));
            UpdateToolbarState();
        }

        private void SaveAs()
        {
            var runtime = m_Context?.Runtime;
            var session = m_Context?.Session;
            if (runtime == null || session == null) return;
            string current = session.TargetAssetPath;
            string folder = string.IsNullOrEmpty(current) ? "Assets" : Path.GetDirectoryName(current)?.Replace('\\', '/');
            string name = session.TargetClip != null ? session.TargetClip.name : session.Document.Name;
            string path = EditorUtility.SaveFilePanelInProject(UiText.Get("ui.saveAs.title"), name, "anim", UiText.Get("ui.saveAs.message"), folder);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (runtime.SaveAs(path) != null) Notify(UiText.Get("ui.status.saved"));
                else Notify(L10n.Get(runtime.LastSave?.ErrorKey ?? "save.failed"));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Notify(L10n.Get("save.failed"));
            }
        }

        private void OnSaved(SessionSaveResult result) => UpdateToolbarState();

        private void OnNotified(ValidationIssue issue)
        {
            if (issue != null) Notify(issue.Message);
        }

        /// <summary>ステータスバーに短く表示する（しばらくはヒントより優先する）。</summary>
        public void Notify(string message)
        {
            m_LastMessage = message;
            m_LastMessageTime = EditorApplication.timeSinceStartup;
            if (m_Status != null) m_Status.text = message ?? string.Empty;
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

        private static string SafeTitle(IPanelProvider p)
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
                var context = new PanelContext(m_Context.Session, m_Context.Runtime, Notify);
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
            l.style.borderTopColor = new Color(0f, 0f, 0f, 0.35f);
            return l;
        }
    }

    /// <summary>
    /// コマンドの <see cref="ViewHint"/> の反映（Undo / Redo のとき、キーの選択だけを戻す）。
    /// 時刻のヒントは反映しない（フレームの移動は仮ポーズの破棄（P1-POSE-03）を起こすため）。
    /// </summary>
    public static class ViewHintApplier
    {
        /// <summary>ヒントのキーの選択を反映する（反映したら true）。ドキュメントに無いキーは除く。</summary>
        public static bool ApplySelection(SelectionState selection, Model.Document.IReadOnlyClipDocument document, DocumentChangeOrigin origin, ViewHint hint)
        {
            if (selection == null || document == null || hint == null) return false;
            if (origin != DocumentChangeOrigin.Undo && origin != DocumentChangeOrigin.Redo) return false;
            if (hint.SelectKeys == null || hint.SelectKeys.Count == 0) return false;
            var keys = new List<Model.Document.KeyRef>();
            foreach (var k in hint.SelectKeys)
                if (document.TryGetTrack(k.Track, out var t) && t.Curve.FindKeyIndex(k.Time) >= 0) keys.Add(k);
            if (keys.Count == 0) return false;
            selection.SetKeys(keys);
            return true;
        }
    }
}
