using System;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Layers.UI
{
    /// <summary>
    /// 平坦化の事前確認の UI（P2-LAY-11。レイヤーのパネルの中の折りたたみ）。保存や統合で増えるキー数と、キー削減でどれだけ戻せるかを、
    /// 実行前に表示する。計算は <see cref="LayerFlattenPreview"/>。キー削減そのものは「キー削減」のパネルで行う。
    /// </summary>
    public static class FlattenPreviewSection
    {
        public const int MaxRows = 8;

        public static VisualElement Create(PanelContext context)
        {
            var foldout = new Foldout { text = L10n.Get("features.layers.flatten"), value = false, tooltip = FeatureUi.TooltipOf("features.layers.flatten") };
            var session = context?.Session;
            if (session == null) return foldout;
            var output = new VisualElement();
            foldout.Add(FeatureUi.Button("features.layers.flattenCheck", () =>
            {
                output.Clear();
                try
                {
                    var compiled = session.Compiler.Compile(CompileMode.Preview);
                    var r = LayerFlattenPreview.Compute(session.Document, compiled, null, ReductionContext.FromAvatar(session.Avatar));
                    if (r.Channels.Count == 0)
                    {
                        output.Add(new Label(L10n.Get("features.layers.flattenNone")));
                        return;
                    }
                    output.Add(new Label(L10n.Format("features.layers.flattenSummary", r.KeysBefore, r.KeysAfter, r.Increase)));
                    if (r.SuggestReduction)
                        output.Add(FeatureUi.Help(L10n.Format("features.layers.flattenSuggest", r.KeysAfterReduction, r.Reducible), HelpBoxMessageType.Info));
                    int n = 0;
                    foreach (var c in r.Channels)
                    {
                        if (c.Increase <= 0) break;
                        if (n++ >= MaxRows) break;
                        output.Add(new Label("  " + c.Label + ": " + c.Before + " -> " + c.After));
                    }
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    output.Add(FeatureUi.Help(e.Message, HelpBoxMessageType.Error));
                }
            }));
            foldout.Add(output);
            return foldout;
        }
    }
}
