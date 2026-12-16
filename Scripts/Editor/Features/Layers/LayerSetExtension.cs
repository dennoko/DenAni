using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// レイヤー構造のドキュメント拡張（P2-LAY。typeId "layers"）。ベースレイヤーはドキュメントのトラックで、
    /// ここには追加のレイヤーを下から順に持つ。セッション内だけのデータで、保存時は LayerFlattenStage で合成結果だけを書く。
    /// ジャーナルには含まれる（<see cref="ToJson"/> / <see cref="RestoreFromJson"/>）。
    /// </summary>
    [Serializable]
    [DenAniTypeId(TypeIdValue)]
    public sealed class LayerSetExtension : IRestorableDocumentExtension
    {
        public const string TypeIdValue = "layers";
        public const int CurrentSchemaVersion = 1;

        [SerializeField] private List<AnimationLayer> m_Layers = new List<AnimationLayer>();

        public LayerSetExtension() { }

        public string TypeId => TypeIdValue;
        public int SchemaVersion => CurrentSchemaVersion;

        /// <summary>追加のレイヤー（下から順。index 0 がベースの直上）。</summary>
        public IReadOnlyList<AnimationLayer> Layers => m_Layers ?? (m_Layers = new List<AnimationLayer>());

        public int Count => Layers.Count;

        /// <summary>ソロのレイヤーがあるか（あれば、ソロでない追加のレイヤーは評価しない。ベースは常に評価する）。</summary>
        public bool HasSolo
        {
            get
            {
                foreach (var l in Layers) if (l.Properties.Solo) return true;
                return false;
            }
        }

        /// <summary>次に使えるレイヤー ID（既存の最大 + 1）。</summary>
        public int NextLayerId
        {
            get
            {
                int max = 0;
                foreach (var l in Layers) if (l.Id > max) max = l.Id;
                return max + 1;
            }
        }

        public AnimationLayer Find(int id)
        {
            foreach (var l in Layers) if (l.Id == id) return l;
            return null;
        }

        public int IndexOf(int id)
        {
            for (int i = 0; i < Layers.Count; i++) if (Layers[i].Id == id) return i;
            return -1;
        }

        /// <summary>レイヤーが合成に寄与するか（ミュートでなく、ウェイトが 0 でなく、ソロの条件を満たす）。</summary>
        public bool IsEffective(AnimationLayer layer) =>
            layer != null && !layer.Properties.Muted && !layer.Properties.IsWeightZero && (!HasSolo || layer.Properties.Solo);

        /// <summary>すべてのレイヤーのチャンネルを result に加える。</summary>
        public void CollectChannels(ISet<ChannelId> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            foreach (var l in Layers) foreach (var ch in l.Channels) result.Add(ch);
        }

        internal void Insert(int index, AnimationLayer layer)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (Find(layer.Id) != null) throw new InvalidOperationException($"Layer id {layer.Id} already exists.");
            if (index < 0 || index > Layers.Count) index = Layers.Count;
            m_Layers.Insert(index, layer);
        }

        internal AnimationLayer RemoveAt(int index)
        {
            if (index < 0 || index >= Layers.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var l = m_Layers[index];
            m_Layers.RemoveAt(index);
            return l;
        }

        public IDocumentExtension CloneDeep()
        {
            var c = new LayerSetExtension();
            foreach (var l in Layers) c.m_Layers.Add(l.Clone());
            return c;
        }

        /// <summary>内容が一致するか。</summary>
        public bool ContentEquals(LayerSetExtension other)
        {
            if (other == null || Layers.Count != other.Layers.Count) return false;
            for (int i = 0; i < Layers.Count; i++) if (!Layers[i].ContentEquals(other.Layers[i])) return false;
            return true;
        }

        // ---- ジャーナル ----

        public string ToJson()
        {
            var dto = new LayerSetDto();
            foreach (var l in Layers)
            {
                var p = l.Properties;
                var ld = new LayerDto
                {
                    id = l.Id,
                    name = p.Name,
                    mode = (int)p.Mode,
                    weightBits = Bits(p.Weight),
                    muted = p.Muted,
                    solo = p.Solo,
                    humanParts = p.Mask.HumanParts,
                    includeNonHumanoid = p.Mask.IncludeNonHumanoid,
                    excludedPaths = new List<string>(p.Mask.ExcludedPaths),
                    additiveReferenceTimeBits = Bits(p.AdditiveReferenceTime),
                };
                if (p.HasWeightCurve)
                {
                    ld.weightPreWrap = (int)p.WeightCurve.PreWrapMode;
                    ld.weightPostWrap = (int)p.WeightCurve.PostWrapMode;
                    foreach (var k in p.WeightCurve.Keys) WriteKey(k, ld.weightKeys);
                }
                foreach (var t in l.Tracks)
                {
                    var td = new LayerTrackDto
                    {
                        channel = t.Channel.ToStableString(),
                        preWrap = (int)t.Curve.PreWrapMode,
                        postWrap = (int)t.Curve.PostWrapMode,
                    };
                    foreach (var k in t.Curve.Keys) WriteKey(k, td.keys);
                    ld.tracks.Add(td);
                }
                dto.layers.Add(ld);
            }
            return JsonUtility.ToJson(dto);
        }

        /// <summary>
        /// JSON から復元する。解釈できないチャンネルのトラックと、ID の重複したレイヤーは捨てる（例外は投げない）。
        /// 壊れた JSON は例外になる（ExtensionRestorer が UnknownDocumentExtension として保持する）。
        /// </summary>
        public void RestoreFromJson(string json, int schemaVersion)
        {
            m_Layers = new List<AnimationLayer>();
            if (string.IsNullOrEmpty(json)) return;
            var dto = JsonUtility.FromJson<LayerSetDto>(json);
            if (dto?.layers == null) return;
            foreach (var ld in dto.layers)
            {
                if (ld == null || ld.id <= 0 || Find(ld.id) != null) continue;
                var mode = Enum.IsDefined(typeof(LayerBlendMode), ld.mode) ? (LayerBlendMode)ld.mode : LayerBlendMode.Override;
                Curve weightCurve = null;
                if (ld.weightKeys != null && ld.weightKeys.Count >= KeyInts)
                {
                    var wk = new List<Key>();
                    for (int i = 0; i + KeyInts <= ld.weightKeys.Count; i += KeyInts) wk.Add(ReadKey(ld.weightKeys, i));
                    weightCurve = new Curve(wk) { PreWrapMode = (WrapMode)ld.weightPreWrap, PostWrapMode = (WrapMode)ld.weightPostWrap };
                }
                var props = new LayerProperties(ld.name, mode, Float(ld.weightBits), ld.muted, ld.solo,
                    new LayerMaskData(ld.humanParts, ld.includeNonHumanoid, ld.excludedPaths), Float(ld.additiveReferenceTimeBits), weightCurve);
                var layer = new AnimationLayer(ld.id, props);
                if (ld.tracks != null)
                {
                    foreach (var td in ld.tracks)
                    {
                        if (td == null || !ChannelId.TryParse(td.channel, out var ch)) continue;
                        var keys = new List<Key>();
                        if (td.keys != null)
                            for (int i = 0; i + KeyInts <= td.keys.Count; i += KeyInts) keys.Add(ReadKey(td.keys, i));
                        var curve = new Curve(keys) { PreWrapMode = (WrapMode)td.preWrap, PostWrapMode = (WrapMode)td.postWrap };
                        layer.SetCurve(ch, curve);
                    }
                }
                m_Layers.Add(layer);
            }
        }

        // キーは float のビット列で書く（JSON の小数の往復で値が変わらないように。∞ と NaN もそのまま書ける）
        private const int KeyInts = 15;

        private static int Bits(float v) => BitConverter.ToInt32(BitConverter.GetBytes(v), 0);
        private static float Float(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);

        private static void WriteKey(Key k, List<int> o)
        {
            o.Add(Bits(k.Time));
            o.Add(Bits(k.Value));
            o.Add(Bits(k.InTangent));
            o.Add(Bits(k.OutTangent));
            o.Add(Bits(k.InWeight));
            o.Add(Bits(k.OutWeight));
            o.Add((int)k.WeightedMode);
            o.Add((int)k.LeftTangentMode);
            o.Add((int)k.RightTangentMode);
            o.Add(k.Broken ? 1 : 0);
            o.Add((int)k.Ease.Kind);
            o.Add(Bits(k.Ease.X1));
            o.Add(Bits(k.Ease.Y1));
            o.Add(Bits(k.Ease.X2));
            o.Add(Bits(k.Ease.Y2));
        }

        private static Key ReadKey(List<int> d, int i)
        {
            var k = new Key(Float(d[i]), Float(d[i + 1]), Float(d[i + 2]), Float(d[i + 3]), Mode(d[i + 7]), Mode(d[i + 8]), d[i + 9] != 0)
            {
                InWeight = Float(d[i + 4]),
                OutWeight = Float(d[i + 5]),
                WeightedMode = (WeightedMode)(d[i + 6] & 3),
            };
            var ek = (EaseKind)d[i + 10];
            k.Ease = ek == EaseKind.None ? KeyEase.None : new KeyEase(ek, Float(d[i + 11]), Float(d[i + 12]), Float(d[i + 13]), Float(d[i + 14]));
            return k;
        }

        private static TangentMode Mode(int v) => v >= 0 && v <= (int)TangentMode.ClampedAuto ? (TangentMode)v : TangentMode.Free;

        [Serializable]
        private sealed class LayerSetDto
        {
            public List<LayerDto> layers = new List<LayerDto>();
        }

        [Serializable]
        private sealed class LayerDto
        {
            public int id;
            public string name;
            public int mode;
            public int weightBits;
            public bool muted;
            public bool solo;
            public int humanParts;
            public bool includeNonHumanoid;
            public List<string> excludedPaths = new List<string>();
            public int additiveReferenceTimeBits;
            // 時間で変わるウェイト（IM11。無ければ空。古いジャーナルには無い）
            public int weightPreWrap;
            public int weightPostWrap;
            public List<int> weightKeys = new List<int>();
            public List<LayerTrackDto> tracks = new List<LayerTrackDto>();
        }

        [Serializable]
        private sealed class LayerTrackDto
        {
            public string channel;
            public int preWrap;
            public int postWrap;
            public List<int> keys = new List<int>();
        }
    }
}
