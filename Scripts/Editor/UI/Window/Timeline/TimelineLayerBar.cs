using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>タイムラインのレイヤーの切り替え（IM11）。レイヤーが無いときは表示しない。</summary>
    internal sealed class TimelineLayerBar : VisualElement
    {
        private readonly PanelContext m_Context;
        private readonly Dictionary<int, Button> m_Buttons = new Dictionary<int, Button>();
        private string m_Signature;
        private Slider m_Weight;
        private string m_WeightInteraction;

        public TimelineLayerBar(PanelContext context)
        {
            m_Context = context;
            style.flexDirection = FlexDirection.Row;
            style.flexWrap = Wrap.Wrap;
            style.alignItems = Align.Center;
            style.display = DisplayStyle.None;
        }

        public void Refresh()
        {
            var session = m_Context.Session;
            var target = session != null ? LayerEditView.TargetOf(session) : null;
            if (target == null || target.Layers.Count == 0)
            {
                if (m_Signature != string.Empty)
                {
                    m_Signature = string.Empty;
                    Clear();
                    m_Buttons.Clear();
                    style.display = DisplayStyle.None;
                }
                return;
            }
            // 重みの数値だけが変わったときは作り直さない（スライダーのドラッグを途切れさせない）
            var sb = new System.Text.StringBuilder();
            sb.Append(target.ActiveLayerId).Append('|');
            foreach (var l in target.Layers)
                sb.Append(l.Id).Append(':').Append(l.Name).Append(l.Muted ? 'm' : '-').Append(l.Solo ? 's' : '-').Append(l.Effective ? 'e' : '-')
                    .Append(l.Additive ? 'a' : '-').Append(l.HasWeightCurve ? 'c' : '-').Append(';');
            string signature = sb.ToString();
            if (signature != m_Signature)
            {
                m_Signature = signature;
                Build(target);
            }
            UpdateValues(target);
        }

        private void Build(IEditLayerTarget target)
        {
            Clear();
            m_Buttons.Clear();
            m_Weight = null;
            style.display = DisplayStyle.Flex;
            var caption = new Label(UiText.Get("ui.timeline.layer.label")) { tooltip = UiText.Get("ui.timeline.layer.label.tooltip") };
            caption.style.marginLeft = 4;
            caption.style.marginRight = 4;
            Add(caption);

            var baseButton = new Button(() => target.SetActiveLayer(EditLayerTargets.BaseLayerId))
            {
                text = UiText.Get("ui.timeline.layer.base"),
                tooltip = UiText.Get("ui.timeline.layer.base.tooltip"),
            };
            baseButton.style.backgroundColor = target.IsBase ? UiColors.ChipActive : new StyleColor(StyleKeyword.Null);
            Add(baseButton);

            foreach (var info in target.Layers)
            {
                var layer = info;
                var group = new VisualElement();
                group.style.flexDirection = FlexDirection.Row;
                group.style.marginLeft = 6;
                var chip = new Button(() => target.SetActiveLayer(layer.Id)) { tooltip = UiText.Get("ui.timeline.layer.chip.tooltip") };
                bool active = target.ActiveLayerId == layer.Id;
                chip.style.backgroundColor = active ? UiColors.ChipActive : new StyleColor(StyleKeyword.Null);
                chip.style.opacity = layer.Effective ? 1f : 0.55f;
                m_Buttons[layer.Id] = chip;
                group.Add(chip);
                var mute = new Button(() => m_Context.Run(target.SetMuted(layer.Id, !layer.Muted)))
                {
                    text = UiText.Get("ui.timeline.layer.mute"),
                    tooltip = UiText.Get("ui.timeline.layer.mute.tooltip"),
                };
                mute.style.backgroundColor = layer.Muted ? UiColors.ChipOn : new StyleColor(StyleKeyword.Null);
                group.Add(mute);
                var solo = new Button(() => m_Context.Run(target.SetSolo(layer.Id, !layer.Solo)))
                {
                    text = UiText.Get("ui.timeline.layer.solo"),
                    tooltip = UiText.Get("ui.timeline.layer.solo.tooltip"),
                };
                solo.style.backgroundColor = layer.Solo ? UiColors.ChipOn : new StyleColor(StyleKeyword.Null);
                group.Add(solo);
                Add(group);
            }

            if (target.IsBase) return;
            EditLayerInfo activeInfo = null;
            foreach (var l in target.Layers) if (l.Id == target.ActiveLayerId) activeInfo = l;
            if (activeInfo == null) return;
            int activeId = activeInfo.Id;
            var weightLabel = new Label(UiText.Get("ui.timeline.layer.weight")) { tooltip = UiText.Get("ui.timeline.layer.weight.tooltip") };
            weightLabel.style.marginLeft = 10;
            weightLabel.style.marginRight = 4;
            Add(weightLabel);
            m_Weight = new Slider(0f, 1f) { tooltip = UiText.Get("ui.timeline.layer.weight.tooltip") };
            m_Weight.style.width = 110;
            m_Weight.SetEnabled(!activeInfo.HasWeightCurve);
            m_Weight.RegisterCallback<PointerDownEvent>(_ => m_WeightInteraction = "tl-weight:" + activeId + ":" + Guid.NewGuid().ToString("N"), TrickleDown.TrickleDown);
            m_Weight.RegisterValueChangedCallback(e =>
            {
                string interaction = m_WeightInteraction ?? ("tl-weight:" + activeId);
                if (m_Context.Run(target.SetWeight(activeId, e.newValue, interaction))) m_Context.RequestSample();
            });
            Add(m_Weight);
            var key = new Button(() =>
            {
                var values = new ChannelValues();
                values.Set(EditLayerTargets.WeightChannel, target.GetWeightAt(activeId, m_Context.CurrentTime));
                if (m_Context.Run(target.SetKeys(values, m_Context.CurrentTime))) m_Context.RequestSample();
            })
            {
                text = UiText.Get("ui.timeline.layer.weightKey"),
                tooltip = UiText.Get("ui.timeline.layer.weightKey.tooltip"),
            };
            Add(key);
            if (activeInfo.HasWeightCurve)
            {
                var clear = new Button(() =>
                {
                    if (m_Context.Run(target.SetCurve(EditLayerTargets.WeightChannel, new Curve()))) m_Context.RequestSample();
                })
                {
                    text = UiText.Get("ui.timeline.layer.weightClear"),
                    tooltip = UiText.Get("ui.timeline.layer.weightClear.tooltip"),
                };
                Add(clear);
            }
            if (activeInfo.Additive || activeInfo.Weight < 1f || activeInfo.HasWeightCurve)
            {
                var note = new Label(UiText.Format("ui.timeline.layer.note", activeInfo.Name));
                note.style.marginLeft = 8;
                note.style.opacity = 0.7f;
                note.style.fontSize = 10;
                note.style.whiteSpace = WhiteSpace.Normal;
                Add(note);
            }
        }

        private void UpdateValues(IEditLayerTarget target)
        {
            foreach (var l in target.Layers)
            {
                if (!m_Buttons.TryGetValue(l.Id, out var chip)) continue;
                chip.text = l.HasWeightCurve ? l.Name + " ~" : l.Weight < 1f ? l.Name + " " + l.Weight.ToString("0.##") : l.Name;
            }
            if (m_Weight != null)
            {
                float w = target.GetWeightAt(target.ActiveLayerId, m_Context.CurrentTime);
                if (!Mathf.Approximately(m_Weight.value, w)) m_Weight.SetValueWithoutNotify(w);
            }
        }
    }
}
