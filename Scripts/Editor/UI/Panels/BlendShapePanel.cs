using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// BlendShape のパネル（P1-BS-01 の最小版）: アバターの SkinnedMeshRenderer ごとに BlendShape のスライダー（0〜100）。
    /// 名前で絞り込める。スライダーの操作はポーズのパネルと同じ（Interaction → 確定）。
    /// </summary>
    [DenAniExtension("denani.panel.blendShape", Order = 20)]
    public sealed class BlendShapePanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.blendShape";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Create;
        public string TitleKey => "ui.panel.blendShape";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 20;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsAlive;

        /// <summary>BlendShape のチャンネル。</summary>
        public static ChannelId Channel(string path, string blendShapeName) =>
            ChannelId.ForBinding(path, typeof(SkinnedMeshRenderer), "blendShape." + blendShapeName);

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            var avatarRoot = session?.Avatar?.Root;
            if (avatarRoot == null) return root;
            var search = new ToolbarSearchField { tooltip = UiText.Get("ui.bs.search.tooltip") };
            search.style.width = StyleKeyword.Auto;
            root.Add(search);
            var list = new VisualElement();
            root.Add(list);

            var renderers = avatarRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            int count = 0;
            foreach (var r in renderers)
            {
                var mesh = r.sharedMesh;
                if (mesh == null || mesh.blendShapeCount == 0) continue;
                count++;
                string path = AnimationUtility.CalculateTransformPath(r.transform, avatarRoot.transform);
                var foldout = new Foldout { text = string.IsNullOrEmpty(path) ? r.name : path, value = false };
                var renderer = r;
                bool built = false;
                void Build()
                {
                    if (built) return;
                    built = true;
                    for (int i = 0; i < mesh.blendShapeCount; i++)
                    {
                        string name = mesh.GetBlendShapeName(i);
                        var ch = Channel(path, name);
                        float initial = session.Avatar.InitialValues.TryGetValue(ch.Binding, out float iv) ? iv : 0f;
                        var slider = new Slider(name, 0f, 100f) { showInputField = true, name = name, tooltip = UiText.Get("ui.bs.slider.tooltip") };
                        slider.labelElement.style.minWidth = 140;
                        PanelUtil.BindSlider(context, slider, () => PanelUtil.CurrentValue(context, ch, initial), v => PanelUtil.Single(ch, v));
                        foldout.Add(slider);
                    }
                    ApplyFilter(foldout, search.value);
                }
                foldout.RegisterValueChangedCallback(e =>
                {
                    if (e.target == foldout && e.newValue) Build();
                });
                list.Add(foldout);
            }
            if (count == 0) root.Add(new HelpBox(UiText.Get("ui.bs.none"), HelpBoxMessageType.Info));
            search.RegisterValueChangedCallback(e =>
            {
                foreach (var child in list.Children())
                    if (child is Foldout f) ApplyFilter(f, e.newValue);
            });
            return root;
        }

        private static void ApplyFilter(Foldout foldout, string text)
        {
            foreach (var child in foldout.Children())
            {
                if (!(child is Slider s)) continue;
                bool show = string.IsNullOrEmpty(text) || s.name.IndexOf(text, System.StringComparison.OrdinalIgnoreCase) >= 0;
                s.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
    }
}
