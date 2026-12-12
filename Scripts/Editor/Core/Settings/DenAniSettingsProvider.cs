using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Localization;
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
                keywords = new HashSet<string>(new[] { "DenAni", "Language", "AutoKey" }),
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
                var field = new PropertyField(it.Copy());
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

            var language = new EnumField(L10n.Get("settings.language"), DenAniUserPrefs.Language);
            language.RegisterValueChangedCallback(e => DenAniUserPrefs.Language = (LanguagePreference)e.newValue);
            container.Add(language);

            AddToggle(container, "settings.autoKey", () => DenAniUserPrefs.AutoKey, v => DenAniUserPrefs.AutoKey = v);
            AddToggle(container, "settings.autoSave", () => DenAniUserPrefs.AutoSave, v => DenAniUserPrefs.AutoSave = v);
            AddToggle(container, "settings.showBones", () => DenAniUserPrefs.ShowBones, v => DenAniUserPrefs.ShowBones = v);
            AddToggle(container, "settings.onlyKeyedTracks", () => DenAniUserPrefs.OnlyKeyedTracks, v => DenAniUserPrefs.OnlyKeyedTracks = v);
            AddToggle(container, "settings.showSeconds", () => DenAniUserPrefs.ShowSeconds, v => DenAniUserPrefs.ShowSeconds = v);

            var discard = new EnumField(L10n.Get("settings.pendingDiscard"), DenAniUserPrefs.PendingDiscard);
            discard.RegisterValueChangedCallback(e => DenAniUserPrefs.PendingDiscard = (PendingDiscardBehavior)e.newValue);
            container.Add(discard);
        }

        private static void AddToggle(VisualElement parent, string labelKey, Func<bool> get, Action<bool> set)
        {
            var toggle = new Toggle(L10n.Get(labelKey)) { value = get() };
            toggle.RegisterValueChangedCallback(e => set(e.newValue));
            parent.Add(toggle);
        }
    }
}
