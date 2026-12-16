using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.VrcLink.UI
{
    /// <summary>
    /// VRC 向けの表情・手の形のパネル（IM9。BlendShape のタブの中）: BlendShape の一覧から選んで現在のフレームのキーにする（FX 用の表情クリップの開始）と、
    /// Gesture の手の形のプリセット（指の Muscle）。計算は <see cref="ExpressionStart"/> と <see cref="GesturePresets"/>。
    /// 手の形は指のプリセットと同じく、オートキーならキーになり、そうでなければ仮ポーズになる。
    /// </summary>
    [DenAniExtension(PanelId, Order = 25)]
    public sealed class VrcExpressionPanel : IPanelProvider, IPanelCategory, IEmbeddedPanel
    {
        public const string PanelId = "denani.panel.vrcExpression";

        public string Id => PanelId;
        public PanelCategory Category => PanelCategory.Create;
        /// <summary>「BlendShape」タブの中に並べる。</summary>
        public string HostPanelId => BlendShapePanel.PanelId;
        public string TitleKey => "features.panel.vrcExpression";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 25;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsAlive;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context?.Session;
            var avatarRoot = session?.Avatar?.Root;
            if (avatarRoot == null) return root;

            // ---- 表情の開始 ----
            root.Add(FeatureUi.Header("features.vrcExpression.start"));
            var sources = ExpressionStart.ListSources(avatarRoot);
            if (sources.Count == 0)
            {
                root.Add(FeatureUi.Help(L10n.Get("features.vrcExpression.none"), HelpBoxMessageType.Info));
            }
            else
            {
                var labels = new List<string>();
                foreach (var s in sources) labels.Add(s.DisplayName);
                var renderer = new DropdownField(L10n.Get("features.vrcExpression.renderer"), labels, DefaultIndex(sources)) { tooltip = FeatureUi.TooltipOf("features.vrcExpression.renderer") };
                root.Add(renderer);
                var search = new TextField(L10n.Get("features.vrcExpression.search")) { tooltip = FeatureUi.TooltipOf("features.vrcExpression.search") };
                root.Add(search);
                var scroll = new ScrollView { style = { maxHeight = 180 } };
                root.Add(scroll);
                var selected = new HashSet<string>();
                var shown = new List<string>();

                void Rebuild()
                {
                    scroll.Clear();
                    shown.Clear();
                    var source = sources[renderer.index];
                    foreach (var name in ExpressionStart.Filter(source.Names, search.value))
                    {
                        shown.Add(name);
                        string n = name;
                        var toggle = new Toggle(n) { value = selected.Contains(n), tooltip = FeatureUi.TooltipOf("features.vrcExpression.item") };
                        toggle.RegisterValueChangedCallback(e =>
                        {
                            if (e.newValue) selected.Add(n);
                            else selected.Remove(n);
                        });
                        scroll.Add(toggle);
                    }
                }
                renderer.RegisterValueChangedCallback(_ =>
                {
                    selected.Clear();
                    Rebuild();
                });
                search.RegisterValueChangedCallback(_ => Rebuild());
                Rebuild();

                root.Add(FeatureUi.Row(
                    FeatureUi.Button("features.vrcExpression.selectShown", () =>
                    {
                        foreach (var n in shown) selected.Add(n);
                        Rebuild();
                    }),
                    FeatureUi.Button("features.vrcExpression.clear", () =>
                    {
                        selected.Clear();
                        Rebuild();
                    }),
                    FeatureUi.Button("features.vrcExpression.addKeys", () =>
                    {
                        var r = ExpressionStart.Build(session, sources[renderer.index], selected);
                        if (context.Run(r)) context.RequestSample();
                    })));
            }

            // ---- 手の形 ----
            root.Add(FeatureUi.Header("features.vrcExpression.gesture"));
            var left = new Toggle(L10n.Get("features.vrcExpression.left")) { value = true, tooltip = FeatureUi.TooltipOf("features.vrcExpression.left") };
            var right = new Toggle(L10n.Get("features.vrcExpression.right")) { value = true, tooltip = FeatureUi.TooltipOf("features.vrcExpression.right") };
            root.Add(FeatureUi.Row(left, right));
            var buttons = FeatureUi.Row();
            foreach (var g in GesturePresets.All)
            {
                var gesture = g;
                var b = new Button(() =>
                {
                    var values = GesturePresets.GetValues(left.value ? gesture : (VrcGesture?)null, right.value ? gesture : (VrcGesture?)null);
                    if (values.Count == 0) return;
                    PanelUtil.SetAndCommit(context, values);
                    context.RequestSample();
                })
                { text = L10n.Get("features.vrcExpression.gesture." + gesture), tooltip = L10n.Get("features.vrcExpression.gesture.tooltip") };
                buttons.Add(b);
            }
            root.Add(buttons);
            return root;
        }

        private static int DefaultIndex(List<BlendShapeSource> sources)
        {
            // 顔のメッシュ（名前が Body か Face のもの）を先頭にする
            for (int i = 0; i < sources.Count; i++)
            {
                string n = sources[i].RendererName;
                if (n.Equals("Body", System.StringComparison.OrdinalIgnoreCase) || n.Equals("Face", System.StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }
    }
}
