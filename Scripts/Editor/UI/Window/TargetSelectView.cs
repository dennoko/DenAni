using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// 編集対象の選択（P1-SES-01〜03）。アバター、クリップ（コントローラーのクリップか任意のクリップ）、
    /// 編集のしかた（直接 / 派生 / 新規）と保存先を選び、事前の検査結果を見てから開始する。復旧できるジャーナルがあれば復旧ボタンを出す。
    /// </summary>
    public sealed class TargetSelectView : VisualElement
    {
        private readonly ObjectField m_Avatar;
        private readonly DropdownField m_Sources;
        private readonly ObjectField m_Clip;
        private readonly DropdownField m_Mode;
        private readonly TextField m_Path;
        private readonly VisualElement m_Issues;
        private readonly Button m_Start;
        private readonly Action<string> m_Notify;
        private List<ClipSource> m_ClipSources = new List<ClipSource>();
        private bool m_PathEdited;

        private static readonly EditTargetMode[] s_Modes = { EditTargetMode.Direct, EditTargetMode.Derived, EditTargetMode.NewClip };

        public TargetSelectView(Action<string> notify)
        {
            m_Notify = notify;
            style.paddingLeft = 8;
            style.paddingRight = 8;
            style.paddingTop = 8;
            var title = new Label(UiText.Get("ui.target.title"));
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 6;
            Add(title);

            m_Avatar = new ObjectField(UiText.Get("ui.target.avatar")) { objectType = typeof(GameObject), allowSceneObjects = true };
            m_Avatar.RegisterValueChangedCallback(e =>
            {
                var root = SessionService.ResolveAvatarRoot(e.newValue as GameObject);
                if (root != e.newValue) m_Avatar.SetValueWithoutNotify(root);
                UpdateSources();
                UpdateIssues();
            });
            Add(m_Avatar);

            m_Sources = new DropdownField(UiText.Get("ui.target.fromController"));
            m_Sources.RegisterValueChangedCallback(e =>
            {
                int i = m_Sources.index;
                if (i >= 0 && i < m_ClipSources.Count) m_Clip.value = m_ClipSources[i].Clip;
            });
            Add(m_Sources);

            m_Clip = new ObjectField(UiText.Get("ui.target.clip")) { objectType = typeof(AnimationClip), allowSceneObjects = false };
            m_Clip.RegisterValueChangedCallback(_ =>
            {
                if (!m_PathEdited) m_Path.SetValueWithoutNotify(DefaultPath());
                UpdateIssues();
            });
            Add(m_Clip);

            var modeChoices = new List<string>();
            foreach (var m in s_Modes) modeChoices.Add(UiText.Get("ui.target.mode." + m));
            m_Mode = new DropdownField(UiText.Get("ui.target.mode"), modeChoices, 0);
            m_Mode.RegisterValueChangedCallback(_ =>
            {
                if (!m_PathEdited) m_Path.SetValueWithoutNotify(DefaultPath());
                UpdatePathVisibility();
                UpdateIssues();
            });
            Add(m_Mode);

            m_Path = new TextField(UiText.Get("ui.target.path"));
            m_Path.RegisterValueChangedCallback(_ => m_PathEdited = true);
            Add(m_Path);

            m_Issues = new VisualElement();
            m_Issues.style.marginTop = 6;
            m_Issues.style.marginBottom = 6;
            Add(m_Issues);

            m_Start = new Button(StartSession) { text = UiText.Get("ui.target.start") };
            m_Start.style.height = 28;
            Add(m_Start);

            AddRecovery();

            var initial = Selection.activeGameObject != null ? SessionService.ResolveAvatarRoot(Selection.activeGameObject) : null;
            if (initial != null) m_Avatar.value = initial;
            UpdatePathVisibility();
            UpdateIssues();
        }

        public GameObject Avatar
        {
            get => m_Avatar.value as GameObject;
            set => m_Avatar.value = value;
        }

        public AnimationClip Clip
        {
            get => m_Clip.value as AnimationClip;
            set => m_Clip.value = value;
        }

        public EditTargetMode Mode
        {
            get => m_Mode.index >= 0 && m_Mode.index < s_Modes.Length ? s_Modes[m_Mode.index] : EditTargetMode.Direct;
            set => m_Mode.index = Array.IndexOf(s_Modes, value);
        }

        private string DefaultPath()
        {
            switch (Mode)
            {
                case EditTargetMode.Derived: return Clip != null ? SessionService.DefaultDerivedPath(Clip) : string.Empty;
                case EditTargetMode.NewClip: return SessionService.DefaultDerivedPath(null);
                default: return string.Empty;
            }
        }

        private void UpdatePathVisibility()
        {
            m_Path.style.display = Mode == EditTargetMode.Direct ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void UpdateSources()
        {
            m_ClipSources = Avatar != null ? SessionService.GetClipSources(Avatar) : new List<ClipSource>();
            var labels = new List<string>();
            foreach (var s in m_ClipSources) labels.Add(string.IsNullOrEmpty(s.LayerName) ? s.Label : s.LayerName + " / " + s.Label);
            m_Sources.choices = labels;
            m_Sources.SetValueWithoutNotify(string.Empty);
            m_Sources.style.display = labels.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void UpdateIssues()
        {
            m_Issues.Clear();
            List<ValidationIssue> issues;
            try { issues = SessionService.Inspect(Avatar, Mode == EditTargetMode.NewClip ? null : Clip, Mode); }
            catch (Exception e)
            {
                issues = new List<ValidationIssue>();
                Debug.LogException(e);
            }
            bool hasError = false;
            foreach (var issue in issues)
            {
                var type = issue.Severity == ValidationSeverity.Error ? HelpBoxMessageType.Error
                    : issue.Severity == ValidationSeverity.Warning ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info;
                m_Issues.Add(new HelpBox(issue.Message, type));
                hasError |= issue.IsError;
            }
            if (issues.Count == 0) m_Issues.Add(new Label(UiText.Get("ui.target.issuesNone")));
            m_Start.SetEnabled(!hasError);
        }

        private void StartSession()
        {
            var request = new SessionStartRequest
            {
                Avatar = Avatar,
                Clip = Mode == EditTargetMode.NewClip ? null : Clip,
                Mode = Mode,
                TargetPath = Mode == EditTargetMode.Direct ? null : m_Path.value,
            };
            var result = SessionService.Start(request);
            if (!result.Success)
            {
                string message = L10n.Get(result.ErrorKey);
                if (!string.IsNullOrEmpty(result.ErrorDetail)) message += " (" + result.ErrorDetail + ")";
                m_Notify?.Invoke(message);
                UpdateIssues();
            }
        }

        private void AddRecovery()
        {
            List<string> journals;
            try { journals = SessionService.FindRecoverableJournals(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                return;
            }
            if (journals == null || journals.Count == 0) return;
            var box = new VisualElement();
            box.style.marginTop = 12;
            box.Add(new Label(UiText.Get("ui.target.recover")) { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            foreach (var path in journals)
            {
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                row.Add(new Label(Path.GetFileName(path)) { style = { flexGrow = 1 } });
                string p = path;
                row.Add(new Button(() =>
                {
                    var r = SessionService.Recover(p);
                    if (!r.Success) m_Notify?.Invoke(L10n.Get(r.ErrorKey));
                }) { text = UiText.Get("ui.target.recoverButton") });
                box.Add(row);
            }
            Add(box);
        }
    }
}
