using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Localization;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.Core.Settings
{
    /// <summary>
    /// Project Settings と Preferences の DenAni ページ（最小限。UI Toolkit で C# から組み立てる）。
    /// </summary>
    internal static class DenAniSettingsProvider
    {
        [SettingsProvider]
        public static SettingsProvider CreateProjectProvider()
        {
            return new SettingsProvider("Project/DenAni", SettingsScope.Project)
            {
                label = "DenAni",
                activateHandler = (search, root) => BuildProjectPage(root),
                keywords = new HashSet<string>(new[] { "DenAni", "Backup", "AutoSave", "Export", "Mirror" }),
            };
        }

        [SettingsProvider]
        public static SettingsProvider CreateUserProvider()
        {
            return new SettingsProvider("Preferences/DenAni", SettingsScope.User)
            {
                label = "DenAni",
                activateHandler = (search, root) => BuildUserPage(root),
                keywords = new HashSet<string>(new[] { "DenAni", "Language", "AutoKey", "Blocking", "Refine", "WorkMode" }),
            };
        }

        private static void BuildProjectPage(VisualElement root)
        {
            var settings = DenAniProjectSettings.instance;
            settings.hideFlags &= ~HideFlags.NotEditable;
            var so = new SerializedObject(settings);
            root.Add(new Label("DenAni") { style = { unityFontStyleAndWeight = FontStyle.Bold, fontSize = 18, marginLeft = 8, marginTop = 4 } });
            var container = new VisualElement { style = { marginLeft = 8, marginRight = 8 } };
            root.Add(container);

            var it = so.GetIterator();
            bool enterChildren = true;
            while (it.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (it.propertyPath == "m_Script") continue;
                string key = ProjectKey(it.propertyPath);
                var field = L10n.Contains(key) ? new PropertyField(it.Copy(), L10n.Get(key)) : new PropertyField(it.Copy());
                if (L10n.Contains(key + ".tooltip")) field.tooltip = L10n.Get(key + ".tooltip");
                field.Bind(so);
                container.Add(field);
            }

            container.TrackSerializedObjectValue(so, _ => settings.SaveSettings());
        }

        private static void BuildUserPage(VisualElement root)
        {
            root.Add(new Label("DenAni") { style = { unityFontStyleAndWeight = FontStyle.Bold, fontSize = 18, marginLeft = 8, marginTop = 4 } });
            var container = new VisualElement { style = { marginLeft = 8, marginRight = 8 } };
            root.Add(container);

            var language = new EnumField(L10n.Get("settings.language"), DenAniUserPrefs.Language) { tooltip = L10n.Get("settings.language.tooltip") };
            language.RegisterValueChangedCallback(e => DenAniUserPrefs.Language = (LanguagePreference)e.newValue);
            container.Add(language);

            AddToggle(container, "settings.autoKey", () => DenAniUserPrefs.AutoKey, v => DenAniUserPrefs.AutoKey = v, "autoKey");
            AddToggle(container, "settings.autoSave", () => DenAniUserPrefs.AutoSave, v => DenAniUserPrefs.AutoSave = v);
            AddToggle(container, "settings.showBones", () => DenAniUserPrefs.ShowBones, v => DenAniUserPrefs.ShowBones = v);
            AddToggle(container, "settings.showIkDetails", () => DenAniUserPrefs.ShowIkDetails, v => DenAniUserPrefs.ShowIkDetails = v);
            AddToggle(container, "settings.onlyKeyedTracks", () => DenAniUserPrefs.OnlyKeyedTracks, v => DenAniUserPrefs.OnlyKeyedTracks = v);
            AddToggle(container, "settings.showSeconds", () => DenAniUserPrefs.ShowSeconds, v => DenAniUserPrefs.ShowSeconds = v);

            var discard = new EnumField(L10n.Get("settings.pendingDiscard"), DenAniUserPrefs.PendingDiscard)
            {
                tooltip = L10n.GetWithTerms("settings.pendingDiscard.tooltip", "pending"),
            };
            discard.RegisterValueChangedCallback(e => DenAniUserPrefs.PendingDiscard = (PendingDiscardBehavior)e.newValue);
            container.Add(discard);

            var workMode = new EnumField(L10n.Get("settings.defaultWorkMode"), DenAniUserPrefs.DefaultWorkMode)
            {
                tooltip = L10n.GetWithTerms("settings.defaultWorkMode.tooltip", "blocking", "refine"),
            };
            workMode.RegisterValueChangedCallback(e => DenAniUserPrefs.DefaultWorkMode = (WorkMode)e.newValue);
            container.Add(workMode);
            AddToggle(container, "settings.stepInBlocking", () => DenAniUserPrefs.StepInBlocking, v => DenAniUserPrefs.StepInBlocking = v, "blocking");
        }

        /// <summary>トグルを足す。ツールチップは "&lt;labelKey&gt;.tooltip"（terms があれば用語集の説明を後ろに足す）。</summary>
        private static Toggle AddToggle(VisualElement parent, string labelKey, Func<bool> get, Action<bool> set, params string[] terms)
        {
            var toggle = new Toggle(L10n.Get(labelKey)) { value = get(), tooltip = L10n.GetWithTerms(labelKey + ".tooltip", terms) };
            toggle.RegisterValueChangedCallback(e => set(e.newValue));
            parent.Add(toggle);
            return toggle;
        }

        /// <summary>Project Settings の項目の文字列のキー（"settings.project.&lt;m_ を除いたフィールド名&gt;"）。</summary>
        internal static string ProjectKey(string propertyPath)
        {
            if (string.IsNullOrEmpty(propertyPath)) return "settings.project.";
            return "settings.project." + (propertyPath.StartsWith("m_", StringComparison.Ordinal) ? propertyPath.Substring(2) : propertyPath);
        }

        /// <summary>Preferences のページを組み立てる（テスト用）。</summary>
        internal static VisualElement BuildUserPageForTests()
        {
            var root = new VisualElement();
            BuildUserPage(root);
            return root;
        }

        /// <summary>Project Settings のページを組み立てる（テスト用）。</summary>
        internal static VisualElement BuildProjectPageForTests()
        {
            var root = new VisualElement();
            BuildProjectPage(root);
            return root;
        }
    }
}
