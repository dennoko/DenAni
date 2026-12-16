using System;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// ウィンドウのツールバー: [クリップ名] ●保存の状態 │ [ブロッキング | 仕上げ] [オートキー] │ ↶ ↷ │（右寄せ）[拡張の項目] [保存] [▼] [⋮]。
    /// セッションがあるときだけ作る。
    /// </summary>
    internal sealed class DenAniToolbar : Toolbar
    {
        private readonly PanelContext m_Context;
        private readonly Action<string> m_Notify;
        private readonly Func<string> m_UtilityPanelId;
        private readonly Action<string> m_OpenUtilityPanel;
        private readonly VisualElement m_SaveDot;
        private readonly ToolbarButton m_Undo;
        private readonly ToolbarButton m_Redo;
        private readonly ToolbarToggle m_ModeBlocking;
        private readonly ToolbarToggle m_ModeRefine;
        private readonly ToolbarToggle m_StepToggle;
        private readonly ToolbarToggle m_AutoKey;

        public DenAniToolbar(PanelContext context, Action<string> notify, Func<string> utilityPanelId, Action<string> openUtilityPanel)
        {
            m_Context = context;
            m_Notify = notify;
            m_UtilityPanelId = utilityPanelId;
            m_OpenUtilityPanel = openUtilityPanel;
            this.name = DenAniWindow.ToolbarName;
            var session = m_Context.Session;

            // クリップ名と保存の状態
            var name = new Label(session.TargetClip != null ? session.TargetClip.name : session.Document.Name);
            name.style.unityTextAlign = TextAnchor.MiddleLeft;
            name.style.unityFontStyleAndWeight = FontStyle.Bold;
            name.style.marginLeft = 4;
            name.style.marginRight = 4;
            string path = string.IsNullOrEmpty(session.TargetAssetPath) ? UiText.Get("ui.toolbar.clip.unsavedPath") : session.TargetAssetPath;
            name.tooltip = UiText.Format("ui.toolbar.clip.tooltip", path, UiText.Get("ui.target.mode." + session.TargetMode));
            Add(name);
            m_SaveDot = new VisualElement { name = "denani-save-state" };
            m_SaveDot.style.width = 9;
            m_SaveDot.style.height = 9;
            m_SaveDot.style.alignSelf = Align.Center;
            m_SaveDot.style.marginRight = 6;
            m_SaveDot.style.borderTopLeftRadius = 4.5f;
            m_SaveDot.style.borderTopRightRadius = 4.5f;
            m_SaveDot.style.borderBottomLeftRadius = 4.5f;
            m_SaveDot.style.borderBottomRightRadius = 4.5f;
            Add(m_SaveDot);
            Add(new ToolbarSpacer());

            // 作業モードとオートキー
            m_ModeBlocking = new ToolbarToggle { text = UiText.Get("workMode.Blocking"), tooltip = UiText.Get("ui.toolbar.mode.blocking.tooltip") };
            m_ModeBlocking.RegisterValueChangedCallback(e => SetWorkModeFromToolbar(WorkMode.Blocking));
            m_ModeRefine = new ToolbarToggle { text = UiText.Get("workMode.Refine"), tooltip = UiText.Get("ui.toolbar.mode.refine.tooltip") };
            m_ModeRefine.RegisterValueChangedCallback(e => SetWorkModeFromToolbar(WorkMode.Refine));
            Add(m_ModeBlocking);
            Add(m_ModeRefine);
            // ブロッキングの階段表示（既定 OFF = ブロッキングでもキーの間を補間する）。ブロッキングのときだけ出す
            m_StepToggle = new ToolbarToggle { name = "denani-step-toggle", text = UiText.Get("ui.toolbar.step"), tooltip = UiText.Get("ui.toolbar.step.tooltip") };
            m_StepToggle.RegisterValueChangedCallback(e =>
            {
                var s = m_Context?.Session;
                if (s != null && s.Viewport.StepInBlocking != e.newValue) EditActions.ToggleStepInBlocking(s, m_Context.Runtime);
                SyncModeToggles();
            });
            Add(m_StepToggle);
            m_AutoKey = new ToolbarToggle { text = UiText.Get("ui.toolbar.autoKey"), value = DenAniUserPrefs.AutoKey, tooltip = UiText.Get("ui.toolbar.autoKey.tooltip") };
            m_AutoKey.RegisterValueChangedCallback(e => DenAniUserPrefs.AutoKey = e.newValue);
            Add(m_AutoKey);
            Add(new ToolbarSpacer());

            // Undo / Redo
            m_Undo = new ToolbarButton(() => session.Commands.Undo()) { text = "↶", tooltip = UiText.Get("ui.toolbar.undo.tooltip") };
            m_Redo = new ToolbarButton(() => session.Commands.Redo()) { text = "↷", tooltip = UiText.Get("ui.toolbar.redo.tooltip") };
            Add(m_Undo);
            Add(m_Redo);

            Add(new ToolbarSpacer { flex = true });

            // 右寄せ: 拡張の項目、保存、▼、⋮
            AddToolbarItems(ToolbarSection.Left);
            AddToolbarItems(ToolbarSection.Right);
            var save = new ToolbarButton(Save) { text = UiText.Get("ui.toolbar.save"), tooltip = UiText.Get("ui.toolbar.save.tooltip") };
            save.style.unityFontStyleAndWeight = FontStyle.Bold;
            Add(save);
            var saveMenu = new ToolbarMenu { tooltip = UiText.Get("ui.toolbar.saveMenu.tooltip") };
            saveMenu.menu.AppendAction(UiText.Get("ui.toolbar.saveAs") + "…", _ => SaveAs());
            saveMenu.menu.AppendAction(UiText.Get("ui.toolbar.autoSave"), _ => DenAniUserPrefs.AutoSave = !DenAniUserPrefs.AutoSave,
                _ => DenAniUserPrefs.AutoSave ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            Add(saveMenu);
            var more = new ToolbarMenu { text = "⋮", tooltip = UiText.Get("ui.toolbar.more.tooltip") };
            PopulateMoreMenu(more.menu);
            Add(more);
        }

        public void UpdateState()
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

        private void PopulateMoreMenu(DropdownMenu menu)
        {
            var session = m_Context.Session;
            foreach (var p in UiRegistry.GetPanels(PanelCategory.Utility, session, filterAvailable: true))
            {
                var panel = p;
                menu.AppendAction(DenAniWindow.SafeTitle(panel), _ => m_OpenUtilityPanel(panel.Id),
                    _ => m_UtilityPanelId() == panel.Id ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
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

        private void AddToolbarItems(ToolbarSection section)
        {
            foreach (var item in UiRegistry.GetToolbarItems(section))
            {
                try
                {
                    var e = item.Create(m_Context);
                    if (e != null) Add(e);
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
                m_Notify(UiText.Format("workMode.changed", UiText.Get("workMode." + mode)));
            }
            SyncModeToggles();
        }

        public void SyncModeToggles()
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

        private void Save()
        {
            var runtime = m_Context?.Runtime;
            if (runtime == null) return;
            var result = runtime.Save();
            if (result.Success) m_Notify(UiText.Get("ui.status.saved"));
            else m_Notify(L10n.Get(result.ErrorKey) + (string.IsNullOrEmpty(result.ErrorDetail) ? string.Empty : " (" + result.ErrorDetail + ")"));
            UpdateState();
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
                if (runtime.SaveAs(path) != null) m_Notify(UiText.Get("ui.status.saved"));
                else m_Notify(L10n.Get(runtime.LastSave?.ErrorKey ?? "save.failed"));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                m_Notify(L10n.Get("save.failed"));
            }
        }
    }
}
