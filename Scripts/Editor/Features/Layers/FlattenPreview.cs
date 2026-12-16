using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>レイヤーが絡むチャンネル 1 つのキー数の変化。</summary>
    public sealed class FlattenChannelChange
    {
        public FlattenChannelChange(ChannelId channel, int before, int after)
        {
            Channel = channel;
            Before = before;
            After = after;
        }

        public ChannelId Channel { get; }
        /// <summary>ベースのトラックのキー数（トラックが無ければ 0）。</summary>
        public int Before { get; }
        /// <summary>合成後（保存・統合で書かれる）のキー数。</summary>
        public int After { get; }
        public int Increase => After - Before;
        public string Label => PoseDiff.Label(Channel);
    }

    /// <summary>平坦化の事前確認の結果。</summary>
    public sealed class FlattenPreviewResult
    {
        public List<FlattenChannelChange> Channels { get; } = new List<FlattenChannelChange>();
        /// <summary>ベースのキー数（レイヤーが絡むチャンネルだけ）。</summary>
        public int KeysBefore { get; internal set; }
        /// <summary>合成後のキー数。</summary>
        public int KeysAfter { get; internal set; }
        /// <summary>キー削減（既定の設定）をかけた後の見込み。</summary>
        public int KeysAfterReduction { get; internal set; }
        public int Increase => KeysAfter - KeysBefore;
        /// <summary>キー削減で減らせる見込みのキー数。</summary>
        public int Reducible => KeysAfter - KeysAfterReduction;
        /// <summary>キー削減を提案するか（キーが増えていて、減らせる見込みが 1 割以上）。</summary>
        public bool SuggestReduction => Increase > 0 && KeysAfter > 0 && Reducible >= Math.Max(1, KeysAfter / 10);
    }

    /// <summary>
    /// 平坦化の事前確認（P2-LAY-11）。保存や統合でレイヤーが 1 本のカーブになると、どれだけキーが増えるか、キー削減でどれだけ戻せるかを、
    /// ドキュメントを変えずに計算する。合成後のカーブはコンパイル結果（<see cref="CompiledClip"/>。レイヤーのステージは全モードで同じ結果）から読む。
    /// </summary>
    public static class LayerFlattenPreview
    {
        /// <summary>
        /// document のレイヤーが絡むチャンネルについて、キー数の変化を求める。compiled は同じドキュメントのコンパイル結果
        /// （レイヤーのステージを通ったもの）。レイヤーが無ければ空の結果。
        /// </summary>
        public static FlattenPreviewResult Compute(IReadOnlyClipDocument document, CompiledClip compiled,
            ReductionSettings settings = null, ReductionContext context = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new FlattenPreviewResult();
            var ext = document.GetExtension<LayerSetExtension>();
            if (ext == null || ext.Count == 0 || compiled == null) return result;

            var channels = new HashSet<ChannelId>();
            ext.CollectChannels(channels);
            var sorted = new List<ChannelId>(channels);
            sorted.Sort();
            var temp = new ClipDocument(document.FrameRate, document.LengthFrames);
            foreach (var ch in sorted)
            {
                if (!compiled.TryGetCurve(ch, out var curve) || curve.IsPassthrough) continue;
                int before = document.TryGetTrackByChannel(ch, out var t) && !t.Passthrough ? t.Curve.Count : 0;
                result.Channels.Add(new FlattenChannelChange(ch, before, curve.Count));
                result.KeysBefore += before;
                result.KeysAfter += curve.Count;
                temp.AddTrack(ch, curve.ToCurve());
            }
            result.Channels.Sort((a, b) => b.Increase.CompareTo(a.Increase));
            var reduced = ReduceOperation.Preview(temp, settings, context);
            result.KeysAfterReduction = result.KeysAfter - (reduced.TotalKeysBefore - reduced.TotalKeysAfter);
            return result;
        }
    }
}
