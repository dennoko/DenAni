using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// 履歴のパネル（P1-HIS-02）: DenAni の履歴（コマンドの一覧）。行をクリックするとその状態まで戻す・進める（<c>CommandBus.MoveTo</c>）。
    /// </summary>
    [DenAniExtension("denani.panel.history", Order = 50)]
    public sealed class HistoryPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.history";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Utility;
        public string TitleKey => "ui.panel.history";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 50;
        public bool IsAvailable(EditSession session) => session != null;

        /// <summary>行の表示名（index 0 は最初の状態、i は i 番目のコマンドの後）。</summary>
        public static List<string> BuildLabels(EditSession session)
        {
            var list = new List<string> { UiText.Get("ui.history.initial") };
            foreach (var cmd in session.History.Commands)
                list.Add(string.IsNullOrEmpty(cmd.LabelKey) ? cmd.GetType().Name : L10n.Get(cmd.LabelKey));
            return list;
        }

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            if (session == null) return root;
            var labels = new List<string>();
            var list = new ListView(labels, 18, () => new Label(), (e, i) =>
            {
                var label = (Label)e;
                int cursor = session.History.Cursor;
                label.text = (i == cursor ? "> " : "   ") + labels[i];
                label.style.color = i > cursor ? new StyleColor(new Color(0.55f, 0.55f, 0.55f)) : new StyleColor(StyleKeyword.Null);
            })
            {
                selectionType = SelectionType.Single,
            };
            list.tooltip = UiText.Get("ui.history.list.tooltip");
            list.style.minHeight = 200;
            list.style.flexGrow = 1;
            list.selectionChanged += _ =>
            {
                int i = list.selectedIndex;
                if (i >= 0 && i != session.History.Cursor) session.Commands.MoveTo(i);
                list.SetSelectionWithoutNotify(new int[0]);
            };
            void Refresh()
            {
                labels.Clear();
                labels.AddRange(BuildLabels(session));
                list.RefreshItems();
            }
            context.Changed += c =>
            {
                if ((c & (PanelChange.History | PanelChange.Document)) != 0) Refresh();
            };
            Refresh();
            root.Add(list);
            return root;
        }
    }
}
