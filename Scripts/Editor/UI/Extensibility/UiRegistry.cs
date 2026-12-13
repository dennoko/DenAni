using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.UI.Extensibility
{
    /// <summary>
    /// UI の拡張の一覧（ARCHITECTURE.md §11）。見つけ方は Core の <see cref="ExtensionRegistry"/>
    /// （TypeCache で <c>[DenAniExtension]</c> の付いた実装を探し、引数なしのコンストラクタで 1 つ作る）。
    /// テストでは <c>ExtensionRegistry.Override&lt;IPanelProvider&gt;(...)</c> で差し替える。
    /// </summary>
    public static class UiRegistry
    {
        /// <summary>パネル（Order、Id の順）。session を渡すと IsAvailable のものだけ。</summary>
        public static List<IPanelProvider> GetPanels(EditSession session = null, bool filterAvailable = false)
        {
            var list = new List<IPanelProvider>();
            foreach (var p in ExtensionRegistry.GetAll<IPanelProvider>())
            {
                if (filterAvailable && !SafeAvailable(p, session)) continue;
                list.Add(p);
            }
            list.Sort((a, b) => Compare(a.Order, b.Order, a.Id, b.Id));
            return list;
        }

        /// <summary>パネルのグループ（<see cref="IPanelCategory"/> を実装していなければ <see cref="PanelCategory.Refine"/>）。</summary>
        public static PanelCategory GetCategory(IPanelProvider panel)
        {
            if (!(panel is IPanelCategory c)) return PanelCategory.Refine;
            try
            {
                var category = c.Category;
                return Enum.IsDefined(typeof(PanelCategory), category) ? category : PanelCategory.Refine;
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
                return PanelCategory.Refine;
            }
        }

        /// <summary>グループのパネル（Order、Id の順）。session を渡すと IsAvailable のものだけ。</summary>
        public static List<IPanelProvider> GetPanels(PanelCategory category, EditSession session = null, bool filterAvailable = false)
        {
            var list = GetPanels(session, filterAvailable);
            list.RemoveAll(p => GetCategory(p) != category);
            return list;
        }

        /// <summary>ほかのパネルのタブに並べるときのホストの ID（<see cref="IEmbeddedPanel"/> を実装していなければ null）。</summary>
        public static string GetHostPanelId(IPanelProvider panel)
        {
            if (!(panel is IEmbeddedPanel e)) return null;
            try { return string.IsNullOrEmpty(e.HostPanelId) ? null : e.HostPanelId; }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogException(ex);
                return null;
            }
        }

        /// <summary>ID のパネル（無ければ null）。</summary>
        public static IPanelProvider FindPanel(string id)
        {
            foreach (var p in ExtensionRegistry.GetAll<IPanelProvider>())
                if (string.Equals(p.Id, id, StringComparison.Ordinal)) return p;
            return null;
        }

        /// <summary>ツールバーの項目（区画ごと、Order の順）。</summary>
        public static List<IToolbarItemProvider> GetToolbarItems(ToolbarSection section)
        {
            var list = new List<IToolbarItemProvider>();
            foreach (var p in ExtensionRegistry.GetAll<IToolbarItemProvider>())
                if (p.Section == section) list.Add(p);
            list.Sort((a, b) => Compare(a.Order, b.Order, a.Id, b.Id));
            return list;
        }

        /// <summary>Scene ビューのツール（Order の順）。</summary>
        public static List<ISceneTool> GetSceneTools()
        {
            var list = new List<ISceneTool>(ExtensionRegistry.GetAll<ISceneTool>());
            list.Sort((a, b) => Compare(a.Order, b.Order, a.Id, b.Id));
            return list;
        }

        /// <summary>ID のツール（無ければ null）。</summary>
        public static ISceneTool FindSceneTool(string id)
        {
            foreach (var t in ExtensionRegistry.GetAll<ISceneTool>())
                if (string.Equals(t.Id, id, StringComparison.Ordinal)) return t;
            return null;
        }

        /// <summary>Scene ビューの補助描画（Order の順）。</summary>
        public static List<ISceneOverlay> GetSceneOverlays()
        {
            var list = new List<ISceneOverlay>(ExtensionRegistry.GetAll<ISceneOverlay>());
            list.Sort((a, b) => Compare(a.Order, b.Order, a.Id, b.Id));
            return list;
        }

        /// <summary>トラックの表示を受け持つもの（最初に CanPresent が true のもの。無ければ null）。</summary>
        public static ITrackPresenter FindTrackPresenter(IReadOnlyTrack track, TrackGroup group)
        {
            foreach (var p in ExtensionRegistry.GetAll<ITrackPresenter>())
            {
                try
                {
                    if (p.CanPresent(track, group)) return p;
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogException(e);
                }
            }
            return null;
        }

        private static bool SafeAvailable(IPanelProvider p, EditSession session)
        {
            try { return p.IsAvailable(session); }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
                return false;
            }
        }

        private static int Compare(int orderA, int orderB, string idA, string idB)
        {
            int c = orderA.CompareTo(orderB);
            return c != 0 ? c : string.CompareOrdinal(idA, idB);
        }
    }
}
