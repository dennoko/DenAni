using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// アニメーション編集ウィンドウ（Tools/DenAni/Animation Editor。ARCHITECTURE.md §11、P1-UI-01）。
    /// セッションが無ければ対象の選択、あればツールバー・タイムライン・カーブ・トランスポート・パネルのタブを出す。
    /// UI は UI Toolkit を C# で組み立てる（UXML のカスタムコントロールは使わない）。
    /// パネルは <see cref="IPanelProvider"/>、ツールバーの項目は <see cref="IToolbarItemProvider"/> から作る。
    /// </summary>
    public sealed class DenAniWindow : EditorWindow
    {
        private const string SelectedPanelKey = "Dennokoworks.DenAni.Window.SelectedPanel";

        private readonly TimelineScale m_Scale = new TimelineScale();
        private PanelContext m_Context;
        private PanelContext m_PanelContext;
        private VisualElement m_PanelHost;
        private VisualElement m_TabBar;
        private Label m_Status;
        private Label m_SaveStatus;
        private ToolbarButton m_Undo;
        private ToolbarButton m_Redo;
        private EditSession m_BuiltFor;
        private SessionRuntime m_BuiltRuntime;
        private string m_LastMessage;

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
        /// <summary>今のパネルの ID（テスト用）。</summary>
        public string SelectedPanelId => SessionState.GetString(SelectedPanelKey, string.Empty);

        private void OnEnable()
        {
            titleContent = new GUIContent(UiText.Get("ui.window.title"));
            SessionHost.CurrentChanged += OnSessionChanged;
            L10n.Changed += OnLanguageChanged;
        }

        private void OnDisable()
        {
            SessionHost.CurrentChanged -= OnSessionChanged;
            L10n.Changed -= OnLanguageChanged;
            DisposeContexts();
        }

        private void CreateGUI() => Rebuild();

        private void OnSessionChanged(EditSession session) => Rebuild();

        private void OnLanguageChanged()
        {
            titleContent = new GUIContent(UiText.Get("ui.window.title"));
            Rebuild();
        }

        private void DisposeContexts()
        {
            m_PanelContext?.Dispose();
            m_PanelContext = null;
            m_Context?.Dispose();
            m_Context = null;
            if (m_BuiltRuntime != null)
            {
                m_BuiltRuntime.Notified -= OnNotified;
                m_BuiltRuntime.Saved -= OnSaved;
            }
            m_BuiltRuntime = null;
            m_BuiltFor = null;
        }

        /// <summary>UI を作り直す。</summary>
        public void Rebuild()
        {
            var root = rootVisualElement;
            if (root == null) return;
            DisposeContexts();
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;

            var session = SessionService.Current;
            var runtime = SessionService.CurrentRuntime;
            if (session == null)
            {
                var select = new TargetSelectView(Notify);
                select.style.flexGrow = 1;
                root.Add(select);
                root.Add(MakeStatusBar());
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

            var toolbar = MakeToolbar();
            root.Add(toolbar);

            var main = new TwoPaneSplitView(1, 340f, TwoPaneSplitViewOrientation.Horizontal);
            main.style.flexGrow = 1;

            var left = new VisualElement();
            left.style.flexGrow = 1;
            left.style.minWidth = 300;
            var split = new TwoPaneSplitView(1, 140f, TwoPaneSplitViewOrientation.Vertical);
            split.style.flexGrow = 1;
            var timeline = new TimelineView(m_Context, m_Scale);
            timeline.style.minHeight = 80;
            split.Add(timeline);
            var curve = new CurveView(m_Context, m_Scale);
            curve.style.minHeight = 60;
            split.Add(curve);
            left.Add(split);
            left.Add(new TransportBar(m_Context));
            main.Add(left);

            var right = new VisualElement();
            right.style.minWidth = 220;
            m_TabBar = new VisualElement();
            m_TabBar.style.flexDirection = FlexDirection.Row;
            m_TabBar.style.flexWrap = Wrap.Wrap;
            right.Add(m_TabBar);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            m_PanelHost = scroll;
            right.Add(scroll);
            main.Add(right);
            root.Add(main);

            root.Add(MakeStatusBar());
            BuildTabs();
            UpdateToolbarState();
            toolbar.schedule.Execute(UpdateToolbarState).Every(500);
        }

        // ---------------- ツールバー ----------------

        private VisualElement MakeToolbar()
        {
            var session = m_Context.Session;
            var runtime = m_Context.Runtime;
            var bar = new Toolbar();
            var name = new Label((session.TargetClip != null ? session.TargetClip.name : session.Document.Name) + "  [" + session.TargetMode + "]");
            name.style.unityTextAlign = TextAnchor.MiddleLeft;
            name.style.unityFontStyleAndWeight = FontStyle.Bold;
            name.style.marginRight = 8;
            name.tooltip = session.TargetAssetPath;
            bar.Add(name);
            bar.Add(new ToolbarButton(Save) { text = UiText.Get("ui.toolbar.save") });
            bar.Add(new ToolbarButton(SaveAs) { text = UiText.Get("ui.toolbar.saveAs") });
            var autoSave = new ToolbarToggle { text = UiText.Get("ui.toolbar.autoSave"), value = DenAniUserPrefs.AutoSave };
            autoSave.RegisterValueChangedCallback(e => DenAniUserPrefs.AutoSave = e.newValue);
            bar.Add(autoSave);
            var autoKey = new ToolbarToggle { text = UiText.Get("ui.toolbar.autoKey"), value = DenAniUserPrefs.AutoKey };
            autoKey.RegisterValueChangedCallback(e => DenAniUserPrefs.AutoKey = e.newValue);
            bar.Add(autoKey);
            m_Undo = new ToolbarButton(() => session.Commands.Undo()) { text = UiText.Get("ui.toolbar.undo") };
            m_Redo = new ToolbarButton(() => session.Commands.Redo()) { text = UiText.Get("ui.toolbar.redo") };
            bar.Add(m_Undo);
            bar.Add(m_Redo);
            AddToolbarItems(bar, ToolbarSection.Left);
            bar.Add(new ToolbarSpacer { flex = true });
            AddToolbarItems(bar, ToolbarSection.Right);
            m_SaveStatus = new Label();
            m_SaveStatus.style.unityTextAlign = TextAnchor.MiddleRight;
            m_SaveStatus.style.marginRight = 6;
            bar.Add(m_SaveStatus);
            bar.Add(new ToolbarButton(() => SessionService.Close(CloseReason.User)) { text = UiText.Get("ui.toolbar.close") });
            return bar;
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

        private VisualElement MakeStatusBar()
        {
            m_Status = new Label(m_LastMessage ?? string.Empty);
            m_Status.style.height = 18;
            m_Status.style.unityTextAlign = TextAnchor.MiddleLeft;
            m_Status.style.paddingLeft = 4;
            m_Status.style.borderTopWidth = 1;
            m_Status.style.borderTopColor = new Color(0f, 0f, 0f, 0.3f);
            return m_Status;
        }

        private void UpdateToolbarState()
        {
            var session = m_Context?.Session;
            if (session == null) return;
            m_Undo?.SetEnabled(session.Commands.CanUndo);
            m_Redo?.SetEnabled(session.Commands.CanRedo);
            var runtime = m_Context.Runtime;
            if (m_SaveStatus != null)
            {
                string text = runtime != null ? L10n.Get("save.status." + runtime.SaveStatus.ToString().ToLowerInvariant()) : string.Empty;
                if (runtime != null && runtime.Lifecycle.IsSuspended) text = L10n.Get("lifecycle.suspended") + "  " + text;
                m_SaveStatus.text = text;
            }
        }

        private void OnContextChanged(PanelChange change)
        {
            if ((change & (PanelChange.History | PanelChange.Document | PanelChange.Save)) != 0) UpdateToolbarState();
        }

        private void Save()
        {
            var runtime = m_Context?.Runtime;
            if (runtime == null) return;
            var result = runtime.Save();
            if (result.Success) Notify(UiText.Get("ui.status.saved"));
            else Notify(L10n.Get(result.ErrorKey) + (string.IsNullOrEmpty(result.ErrorDetail) ? string.Empty : " (" + result.ErrorDetail + ")"));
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

        /// <summary>ステータスバーに短く表示する。</summary>
        public void Notify(string message)
        {
            m_LastMessage = message;
            if (m_Status != null) m_Status.text = message ?? string.Empty;
        }

        // ---------------- パネル ----------------

        private void BuildTabs()
        {
            m_TabBar.Clear();
            var panels = UiRegistry.GetPanels(m_Context.Session, filterAvailable: true);
            string selected = SelectedPanelId;
            if (panels.Count > 0 && panels.FindIndex(p => p.Id == selected) < 0) selected = panels[0].Id;
            foreach (var p in panels)
            {
                var provider = p;
                var button = new Button(() => SelectPanel(provider.Id)) { text = SafeTitle(provider) };
                button.style.marginLeft = 1;
                button.style.marginRight = 1;
                if (provider.Id == selected) button.style.unityFontStyleAndWeight = FontStyle.Bold;
                m_TabBar.Add(button);
            }
            ShowPanel(panels.Find(p => p.Id == selected));
        }

        private static string SafeTitle(IPanelProvider p)
        {
            string key = p.TitleKey;
            return string.IsNullOrEmpty(key) ? p.Id : UiText.Get(key);
        }

        /// <summary>パネルを切り替える。</summary>
        public void SelectPanel(string id)
        {
            SessionState.SetString(SelectedPanelKey, id ?? string.Empty);
            if (m_Context != null) BuildTabs();
        }

        private void ShowPanel(IPanelProvider provider)
        {
            m_PanelContext?.Dispose();
            m_PanelContext = null;
            m_PanelHost.Clear();
            if (provider == null) return;
            m_PanelContext = new PanelContext(m_Context.Session, m_Context.Runtime, Notify);
            try
            {
                var content = provider.Create(m_PanelContext);
                if (content != null) m_PanelHost.Add(content);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                m_PanelHost.Add(new HelpBox(e.Message, HelpBoxMessageType.Error));
            }
        }
    }
}
