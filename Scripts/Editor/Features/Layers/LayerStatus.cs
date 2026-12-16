using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>レイヤーが今の合成に寄与しているか（寄与しない理由）。</summary>
    public enum LayerStatusKind
    {
        /// <summary>合成に寄与している。</summary>
        Active = 0,
        /// <summary>ミュート。</summary>
        Muted = 1,
        /// <summary>別のレイヤーがソロ。</summary>
        SoloElsewhere = 2,
        /// <summary>ウェイトが 0。</summary>
        ZeroWeight = 3,
    }

    /// <summary>合成の表示（P2-LAY-10）: ミュート、ソロ、ウェイトから、レイヤーごとの状態と全体の要約を求める（パネルの表示用。UI を持たない）。</summary>
    public static class LayerStatus
    {
        /// <summary>レイヤーの状態（ミュートを最優先で、次にソロの外、ウェイト 0 の順）。</summary>
        public static LayerStatusKind KindOf(LayerSetExtension ext, AnimationLayer layer)
        {
            if (layer == null) return LayerStatusKind.Muted;
            var p = layer.Properties;
            if (p.Muted) return LayerStatusKind.Muted;
            if (ext != null && ext.HasSolo && !p.Solo) return LayerStatusKind.SoloElsewhere;
            if (p.IsWeightZero) return LayerStatusKind.ZeroWeight;
            return LayerStatusKind.Active;
        }

        /// <summary>状態の表示名のキー（"layers.status.*"）。</summary>
        public static string LabelKey(LayerStatusKind kind)
        {
            switch (kind)
            {
                case LayerStatusKind.Muted: return "layers.status.muted";
                case LayerStatusKind.SoloElsewhere: return "layers.status.soloElsewhere";
                case LayerStatusKind.ZeroWeight: return "layers.status.zeroWeight";
                default: return "layers.status.active";
            }
        }

        /// <summary>寄与するレイヤーの数。</summary>
        public static int CountActive(LayerSetExtension ext)
        {
            int n = 0;
            if (ext == null) return 0;
            foreach (var l in ext.Layers) if (ext.IsEffective(l)) n++;
            return n;
        }

        /// <summary>ソロのレイヤーの数。</summary>
        public static int CountSolo(LayerSetExtension ext)
        {
            int n = 0;
            if (ext == null) return 0;
            foreach (var l in ext.Layers) if (l.Properties.Solo) n++;
            return n;
        }

        /// <summary>UI（タイムラインなど）に渡すレイヤーの情報（下の段から）。</summary>
        public static List<EditLayerInfo> BuildInfos(IReadOnlyClipDocument document)
        {
            var result = new List<EditLayerInfo>();
            var ext = document?.GetExtension<LayerSetExtension>();
            if (ext == null) return result;
            foreach (var l in ext.Layers)
            {
                var p = l.Properties;
                result.Add(new EditLayerInfo(l.Id, p.Name, p.Weight, p.Muted, p.Solo, ext.IsEffective(l), p.Mode == LayerBlendMode.Additive, l.Tracks.Count, p.HasWeightCurve));
            }
            return result;
        }
    }
}
