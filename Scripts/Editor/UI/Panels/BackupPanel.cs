using System;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Persistence;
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
    /// バックアップブラウザ（P1-BAK-08）: 編集対象のバックアップの一覧と、復元・別ファイルへの取り出し・削除。
    /// 復元は <see cref="BackupOperations.RestoreToTarget"/>（ファイルを置き換えてドキュメントを読み直す。Undo の履歴は消える）。
    /// </summary>
    [DenAniExtension("denani.panel.backup", Order = 60)]
    public sealed class BackupPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.backup";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Utility;
        public string TitleKey => "ui.panel.backup";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 60;
        public bool IsAvailable(EditSession session) => session != null;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var runtime = context.Runtime;
            var session = context.Session;
            if (runtime == null || session == null) return root;
            var list = new VisualElement();
            void Refresh()
            {
                list.Clear();
                var entries = runtime.Backup.List(session.Document.TargetGuid);
                if (entries.Count == 0) list.Add(new Label(UiText.Get("ui.backup.none")));
                foreach (var entry in entries)
                {
                    var e = entry;
                    var box = new VisualElement();
                    box.style.marginBottom = 4;
                    box.Add(new Label($"{e.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {L10n.Get("backup.reason." + e.Reason)}"));
                    box.Add(PanelUtil.Row(
                        new Button(() =>
                        {
                            if (!EditorUtility.DisplayDialog(UiText.Get("ui.backup.restore"), UiText.Get("ui.backup.confirmRestore"),
                                    L10n.Get("dialog.ok"), L10n.Get("dialog.cancel"))) return;
                            if (BackupOperations.RestoreToTarget(runtime, e, out string error)) context.Notify(UiText.Get("ui.backup.restored"));
                            else context.Notify(L10n.Get(error));
                            Refresh();
                        }) { text = UiText.Get("ui.backup.restore"), tooltip = UiText.Get("ui.backup.restore.tooltip") },
                        new Button(() =>
                        {
                            string name = string.IsNullOrEmpty(e.ClipName) ? "Backup" : e.ClipName + "_backup";
                            string path = EditorUtility.SaveFilePanelInProject(UiText.Get("ui.backup.extract"), name, "anim", string.Empty);
                            if (string.IsNullOrEmpty(path)) return;
                            try { runtime.Backup.ExtractAsNew(e, path); }
                            catch (Exception ex)
                            {
                                Debug.LogException(ex);
                                context.Notify(ex.Message);
                            }
                        }) { text = UiText.Get("ui.backup.extract"), tooltip = UiText.Get("ui.backup.extract.tooltip") },
                        new Button(() =>
                        {
                            if (!EditorUtility.DisplayDialog(UiText.Get("ui.backup.delete"), UiText.Get("ui.backup.confirmDelete"),
                                    L10n.Get("dialog.ok"), L10n.Get("dialog.cancel"))) return;
                            runtime.Backup.Delete(e);
                            Refresh();
                        }) { text = UiText.Get("ui.backup.delete"), tooltip = UiText.Get("ui.backup.delete.tooltip") }));
                    box.tooltip = Path.GetFileName(e.FilePath);
                    list.Add(box);
                }
            }
            root.Add(new Button(Refresh) { text = UiText.Get("ui.backup.refresh"), tooltip = UiText.Get("ui.backup.refresh.tooltip") });
            root.Add(list);
            Refresh();
            return root;
        }
    }
}
