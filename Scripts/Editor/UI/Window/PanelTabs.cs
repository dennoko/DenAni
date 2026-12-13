using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>右パネルの 1 つのタブ（ホストのパネルと、その中に並べるパネル）。</summary>
    public sealed class PanelTab
    {
        public PanelTab(IPanelProvider host)
        {
            Host = host ?? throw new ArgumentNullException(nameof(host));
            Members.Add(host);
        }

        /// <summary>タブの ID（ホストのパネルの ID）。</summary>
        public string Id => Host.Id;
        /// <summary>タブの名前と最初の中身になるパネル。</summary>
        public IPanelProvider Host { get; }
        /// <summary>タブに縦に並べるパネル（先頭はホスト。後ろは <see cref="IEmbeddedPanel"/> のパネル）。</summary>
        public List<IPanelProvider> Members { get; } = new List<IPanelProvider>();
    }

    /// <summary>
    /// 右パネルのグループとタブの組み立て（UI_UX_PLAN.md §4.7、§8。UI に依存しないのでテストできる）。
    /// <list type="bullet">
    /// <item>グループは <see cref="UiRegistry.GetCategory"/>。<see cref="PanelCategory.Utility"/> はタブに出さない（ツールバーの ⋮ から開く）</item>
    /// <item><see cref="IEmbeddedPanel"/> のパネルは、ホストが同じグループで使えるときはホストのタブに入る。使えなければ自分のタブ</item>
    /// </list>
    /// </summary>
    public static class PanelTabs
    {
        /// <summary>タブに出すグループ（上段のセグメントの順）。</summary>
        public static readonly PanelCategory[] Groups = { PanelCategory.Create, PanelCategory.Refine, PanelCategory.Output };

        /// <summary>既定のグループ。</summary>
        public const PanelCategory DefaultGroup = PanelCategory.Create;

        /// <summary>グループのタブ（パネルは Order の順に並べたもの）。Utility なら空。</summary>
        public static List<PanelTab> Build(IEnumerable<IPanelProvider> panels, PanelCategory group)
        {
            var tabs = new List<PanelTab>();
            if (panels == null || group == PanelCategory.Utility) return tabs;
            var inGroup = new List<IPanelProvider>();
            foreach (var p in panels)
                if (p != null && UiRegistry.GetCategory(p) == group) inGroup.Add(p);
            var byId = new Dictionary<string, PanelTab>(StringComparer.Ordinal);
            var embedded = new List<IPanelProvider>();
            foreach (var p in inGroup)
            {
                string host = UiRegistry.GetHostPanelId(p);
                if (host != null && host != p.Id && inGroup.Exists(h => h.Id == host && UiRegistry.GetHostPanelId(h) == null))
                {
                    embedded.Add(p);
                    continue;
                }
                var tab = new PanelTab(p);
                tabs.Add(tab);
                byId[p.Id] = tab;
            }
            foreach (var p in embedded)
            {
                if (byId.TryGetValue(UiRegistry.GetHostPanelId(p), out var tab)) tab.Members.Add(p);
                else tabs.Add(new PanelTab(p));
            }
            return tabs;
        }

        /// <summary>セッションで使えるパネルからグループのタブを作る。</summary>
        public static List<PanelTab> Build(EditSession session, PanelCategory group) =>
            Build(UiRegistry.GetPanels(session, filterAvailable: true), group);

        /// <summary>id のパネルを含むタブ（無ければ null）。</summary>
        public static PanelTab Find(List<PanelTab> tabs, string id)
        {
            if (tabs == null || string.IsNullOrEmpty(id)) return null;
            foreach (var t in tabs)
                foreach (var m in t.Members)
                    if (m.Id == id) return t;
            return null;
        }
    }
}
