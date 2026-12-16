using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Layers.UI
{
    /// <summary>
    /// ポーズブレンドの UI（P2-LAY-09。レイヤーのパネルの中の折りたたみ）。別のポーズ（別のフレーム、別のクリップのフレーム、コピーしたポーズ、
    /// 拡張の入力元 <see cref="IPoseBlendSource"/>）を、ウェイトと部位マスクを指定して今のポーズに混ぜる。
    /// スライダーを動かすと仮ポーズが更新され（<see cref="PoseBlendPreview"/>。積み重ならない）、「キーにする」で現在のフレームのキーになる。
    /// </summary>
    public static class PoseBlendSection
    {
        public static VisualElement Create(PanelContext context)
        {
            var foldout = new Foldout { text = L10n.Get("features.poseBlend"), value = false, tooltip = FeatureUi.TooltipOf("features.poseBlend") };
            var session = context?.Session;
            if (session == null) return foldout;

            var preview = new PoseBlendPreview();
            var sources = PoseBlendSources.GetAvailable(session);
            var inputs = new List<IPoseBlendInput>();
            var labels = new List<string>();
            foreach (var s in sources)
            {
                labels.Add(L10n.Get(s.LabelKey));
                inputs.Add(s.CreateInput(context));
            }
            var source = new DropdownField(L10n.Get("features.poseBlend.source"), labels, 0) { tooltip = FeatureUi.TooltipOf("features.poseBlend.source") };
            var inputHost = new VisualElement();
            foldout.Add(source);
            foldout.Add(inputHost);
            void ShowInput()
            {
                inputHost.Clear();
                int i = source.index;
                if (i >= 0 && i < inputs.Count && inputs[i].Root != null) inputHost.Add(inputs[i].Root);
            }
            source.RegisterValueChangedCallback(_ => ShowInput());
            ShowInput();

            var weight = new Slider(L10n.Get("features.poseBlend.weight"), 0f, 1f) { value = 0.5f, showInputField = true, tooltip = FeatureUi.TooltipOf("features.poseBlend.weight") };
            foldout.Add(weight);

            // 部位マスク
            var mask = LayerMaskData.All;
            var maskFoldout = new Foldout { text = L10n.Get("features.poseBlend.mask"), value = false, tooltip = FeatureUi.TooltipOf("features.poseBlend.mask") };
            var partsRow = FeatureUi.Row();
            foreach (var part in LayerPanel.MaskParts())
            {
                var p = part;
                string partKey = "ui.part." + p;
                string partName = Dennokoworks.DenAni.Editor.UI.UiText.Get(partKey);
                if (partName == partKey) partName = UnityEditor.ObjectNames.NicifyVariableName(p.ToString());
                var t = new Toggle(partName) { value = true, tooltip = L10n.Format("features.layers.mask.part.tooltip", partName) };
                t.RegisterValueChangedCallback(e =>
                {
                    mask = LayerPanel.WithPart(mask, p, e.newValue);
                    if (preview.IsActive) Start();
                });
                partsRow.Add(t);
            }
            maskFoldout.Add(partsRow);
            var nonHumanoid = new Toggle(L10n.Get("features.layers.mask.nonHumanoid")) { value = true, tooltip = FeatureUi.TooltipOf("features.layers.mask.nonHumanoid") };
            nonHumanoid.RegisterValueChangedCallback(e =>
            {
                mask = LayerPanel.WithNonHumanoid(mask, e.newValue, null);
                if (preview.IsActive) Start();
            });
            maskFoldout.Add(nonHumanoid);
            foldout.Add(maskFoldout);

            void Start()
            {
                int i = source.index;
                if (i < 0 || i >= inputs.Count) return;
                if (!inputs[i].TrySample(out var pose, out var errorKey))
                {
                    context.Notify(L10n.Get(errorKey ?? "features.poseBlend.failed"));
                    return;
                }
                preview.Begin(session, pose, mask);
                preview.Update(session, weight.value);
                context.RequestSample();
            }

            weight.RegisterValueChangedCallback(e =>
            {
                if (!preview.IsActive) return;
                if (!preview.Update(session, e.newValue)) context.Notify(L10n.Get("features.poseBlend.frameChanged"));
                context.RequestSample();
            });

            foldout.Add(FeatureUi.Row(
                FeatureUi.Button("features.poseBlend.start", Start),
                FeatureUi.Button("features.poseBlend.key", () =>
                {
                    if (!preview.IsActive)
                    {
                        context.Notify(L10n.Get("features.poseBlend.notStarted"));
                        return;
                    }
                    context.Report(preview.Commit(session));
                    context.RequestSample();
                }),
                FeatureUi.Button("features.poseBlend.keep", () => preview.Keep(context.Session)),
                FeatureUi.Button("features.poseBlend.cancel", () =>
                {
                    preview.Cancel(session);
                    context.RequestSample();
                })));
            return foldout;
        }
    }
}
