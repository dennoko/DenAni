using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Export;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// VRC 向け書き出しのパネル（P1-VRC-01〜03）。Core の <see cref="ExportService"/> だけを使う（VRC SDK に依存しない）。
    /// プロファイル、フォルダ、ファイル名、対象外のチャンネルの除外を選んで書き出し、検査の結果と書いたファイルを表示する。
    /// </summary>
    [DenAniExtension("denani.panel.export", Order = 45)]
    public sealed class ExportPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.export";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Output;
        public string TitleKey => "ui.panel.export";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 45;
        public bool IsAvailable(EditSession session) => session != null;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            if (session == null) return root;
            var profiles = new List<IExportProfile>(ExportService.Profiles);
            var names = new List<string>();
            foreach (var p in profiles) names.Add(L10n.Get(p.DisplayNameKey));
            if (profiles.Count == 0)
            {
                root.Add(new HelpBox(L10n.Get("export.noProfile"), HelpBoxMessageType.Warning));
                return root;
            }
            var profile = new DropdownField(UiText.Get("ui.export.profile"), names, 0) { tooltip = UiText.Get("ui.export.profile.tooltip") };
            root.Add(profile);

            string targetPath = session.TargetAssetPath;
            string defaultFolder = string.IsNullOrEmpty(targetPath) ? "Assets" : Path.GetDirectoryName(targetPath)?.Replace('\\', '/');
            var folder = new TextField(UiText.Get("ui.export.folder")) { value = defaultFolder, tooltip = UiText.Get("ui.export.folder.tooltip") };
            var browse = new Button(() =>
            {
                string abs = EditorUtility.OpenFolderPanel(UiText.Get("ui.export.folder"), folder.value, string.Empty);
                if (string.IsNullOrEmpty(abs)) return;
                string project = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/');
                abs = abs.Replace('\\', '/');
                if (abs.StartsWith(project + "/", StringComparison.OrdinalIgnoreCase)) folder.value = abs.Substring(project.Length + 1);
            }) { text = UiText.Get("ui.export.browse"), tooltip = UiText.Get("ui.export.browse.tooltip") };
            folder.style.flexGrow = 1;
            root.Add(PanelUtil.Row(folder, browse));
            var baseName = new TextField(UiText.Get("ui.export.baseName")) { value = session.TargetClip != null ? session.TargetClip.name : session.Document.Name, tooltip = UiText.Get("ui.export.baseName.tooltip") };
            root.Add(baseName);
            var excludeForeign = new Toggle(UiText.Get("ui.export.excludeForeign")) { value = true, tooltip = UiText.Get("ui.export.excludeForeign.tooltip") };
            root.Add(excludeForeign);

            var output = new VisualElement();
            root.Add(new Button(() =>
            {
                output.Clear();
                int i = profile.index;
                if (i < 0 || i >= profiles.Count) return;
                ExportResult result;
                try
                {
                    result = ExportService.ExportSession(session, profiles[i], folder.value, baseName.value, excludeForeign.value);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    output.Add(new HelpBox(e.Message, HelpBoxMessageType.Error));
                    return;
                }
                if (!string.IsNullOrEmpty(result.ErrorKey)) output.Add(new HelpBox(L10n.Get(result.ErrorKey), HelpBoxMessageType.Error));
                foreach (var issue in result.Issues) output.Add(IssueBox(issue));
                if (result.Success)
                {
                    output.Add(new Label(UiText.Format("ui.export.done", result.WrittenPaths.Count)));
                    foreach (var p in result.WrittenPaths) output.Add(new Label("  " + p));
                }
            }) { text = UiText.Get("ui.export.run"), tooltip = UiText.Get("ui.export.run.tooltip") });
            root.Add(output);
            return root;
        }

        internal static HelpBox IssueBox(ValidationIssue issue)
        {
            var type = issue.Severity == ValidationSeverity.Error ? HelpBoxMessageType.Error
                : issue.Severity == ValidationSeverity.Warning ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info;
            string text = issue.Message;
            if (issue.Channel.IsValid) text += " (" + issue.Channel + ")";
            return new HelpBox(text, type);
        }
    }
}
