using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>レイヤーの合成方法（P2-LAY-01）。</summary>
    public enum LayerBlendMode
    {
        /// <summary>下の結果をこのレイヤーの値へ、ウェイトで線形補間する（クォータニオンは slerp）。</summary>
        Override = 0,
        /// <summary>このレイヤーの「参照時刻の値からの差」をウェイト倍して加える（クォータニオンは base * (ref⁻¹ * layer)^w）。</summary>
        Additive = 1,
    }

    /// <summary>
    /// レイヤーの部位マスク（P2-LAY-01。全身図で指定する部位）。Humanoid のチャンネルは <see cref="HumanPart"/> のビットで、
    /// それ以外（Transform、BlendShape など）は <see cref="IncludeNonHumanoid"/> と除外するパスの接頭辞で選ぶ。
    /// </summary>
    [Serializable]
    public sealed class LayerMaskData
    {
        /// <summary>すべての部位のビット。</summary>
        public const int AllHumanParts = (1 << 10) - 1;

        [SerializeField] private int m_HumanParts = AllHumanParts;
        [SerializeField] private bool m_IncludeNonHumanoid = true;
        [SerializeField] private List<string> m_ExcludedPaths = new List<string>();

        public LayerMaskData() { }

        public LayerMaskData(int humanParts, bool includeNonHumanoid, IEnumerable<string> excludedPaths = null)
        {
            m_HumanParts = humanParts & AllHumanParts;
            m_IncludeNonHumanoid = includeNonHumanoid;
            if (excludedPaths != null) m_ExcludedPaths.AddRange(excludedPaths);
        }

        /// <summary>全身を含むマスク（既定）。</summary>
        public static LayerMaskData All => new LayerMaskData();

        /// <summary>指定した部位だけを含むマスク（Humanoid 以外は含まない）。</summary>
        public static LayerMaskData Parts(params HumanPart[] parts)
        {
            int bits = 0;
            if (parts != null) foreach (var p in parts) bits |= Bit(p);
            return new LayerMaskData(bits, false);
        }

        /// <summary>部位のビット。</summary>
        public static int Bit(HumanPart part) => 1 << (int)part;

        /// <summary>含む Humanoid の部位のビット。</summary>
        public int HumanParts => m_HumanParts;
        /// <summary>Humanoid 以外のチャンネルを含むか。</summary>
        public bool IncludeNonHumanoid => m_IncludeNonHumanoid;
        /// <summary>除外するバインディングのパス（接頭辞。"Armature/Hair" なら配下も除外）。</summary>
        public IReadOnlyList<string> ExcludedPaths => m_ExcludedPaths ?? (m_ExcludedPaths = new List<string>());

        /// <summary>すべてを含むか。</summary>
        public bool IsAll => (m_HumanParts & AllHumanParts) == AllHumanParts && m_IncludeNonHumanoid && ExcludedPaths.Count == 0;

        public bool IncludesPart(HumanPart part) => (m_HumanParts & Bit(part)) != 0;

        /// <summary>チャンネルがマスクに含まれるか。</summary>
        public bool Includes(ChannelId channel)
        {
            if (!channel.IsValid) return false;
            if (channel.IsHumanoid)
            {
                return HumanChannels.TryGetPart(channel, out var part) && IncludesPart(part);
            }
            if (!m_IncludeNonHumanoid) return false;
            string path = channel.Binding.Path ?? string.Empty;
            foreach (var p in ExcludedPaths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (path == p || path.StartsWith(p + "/", StringComparison.Ordinal)) return false;
            }
            return true;
        }

        /// <summary>部位を含めた（または外した）コピー。</summary>
        public LayerMaskData WithPart(HumanPart part, bool included)
        {
            var c = Clone();
            if (included) c.m_HumanParts |= Bit(part);
            else c.m_HumanParts &= ~Bit(part);
            return c;
        }

        public LayerMaskData Clone() => new LayerMaskData(m_HumanParts, m_IncludeNonHumanoid, ExcludedPaths);

        public bool ContentEquals(LayerMaskData other)
        {
            if (other == null) return false;
            if (m_HumanParts != other.m_HumanParts || m_IncludeNonHumanoid != other.m_IncludeNonHumanoid) return false;
            if (ExcludedPaths.Count != other.ExcludedPaths.Count) return false;
            for (int i = 0; i < ExcludedPaths.Count; i++) if (ExcludedPaths[i] != other.ExcludedPaths[i]) return false;
            return true;
        }
    }

    /// <summary>レイヤーの設定（トラック以外）。不変として扱う（変更は With* でコピーを作る）。</summary>
    [Serializable]
    public sealed class LayerProperties
    {
        [SerializeField] private string m_Name = "Layer";
        [SerializeField] private LayerBlendMode m_Mode = LayerBlendMode.Override;
        [SerializeField] private float m_Weight = 1f;
        [SerializeField] private bool m_Muted;
        [SerializeField] private bool m_Solo;
        [SerializeField] private LayerMaskData m_Mask = new LayerMaskData();
        [SerializeField] private float m_AdditiveReferenceTime;
        // 時間で変わるウェイト（IM11）。キーが無ければ使わず、m_Weight の固定値になる（古いデータとの互換）。
        [SerializeField] private Curve m_WeightCurve = new Curve();

        public LayerProperties() { }

        public LayerProperties(string name, LayerBlendMode mode, float weight = 1f, bool muted = false, bool solo = false,
            LayerMaskData mask = null, float additiveReferenceTime = 0f, IReadOnlyCurve weightCurve = null)
        {
            m_WeightCurve = weightCurve != null && weightCurve.Count > 0 ? weightCurve.Clone() : new Curve();
            m_Name = name ?? string.Empty;
            m_Mode = mode;
            m_Weight = Clamp01(weight);
            m_Muted = muted;
            m_Solo = solo;
            m_Mask = mask != null ? mask.Clone() : new LayerMaskData();
            m_AdditiveReferenceTime = float.IsNaN(additiveReferenceTime) ? 0f : additiveReferenceTime;
        }

        public string Name => m_Name ?? string.Empty;
        public LayerBlendMode Mode => m_Mode;
        /// <summary>ウェイト（0..1）。</summary>
        public float Weight => Clamp01(m_Weight);
        /// <summary>時間で変わるウェイトのカーブ（キーが無ければ null。あれば <see cref="Weight"/> の固定値の代わりに使う）。</summary>
        public IReadOnlyCurve WeightCurve => m_WeightCurve != null && m_WeightCurve.Count > 0 ? m_WeightCurve : null;
        /// <summary>時間で変わるウェイトのカーブを持つか。</summary>
        public bool HasWeightCurve => m_WeightCurve != null && m_WeightCurve.Count > 0;
        /// <summary>time でのウェイト（0..1。カーブがあれば評価値、なければ固定値）。</summary>
        public float WeightAt(float time) => HasWeightCurve ? Clamp01(m_WeightCurve.Evaluate(time)) : Clamp01(m_Weight);
        /// <summary>どの時刻でもウェイトが 0 か（カーブがあれば、すべてのキーの値が 0 以下）。</summary>
        public bool IsWeightZero
        {
            get
            {
                if (!HasWeightCurve) return Weight <= 0f;
                for (int i = 0; i < m_WeightCurve.Count; i++) if (m_WeightCurve[i].Value > 0f) return false;
                return true;
            }
        }
        public bool Muted => m_Muted;
        public bool Solo => m_Solo;
        public LayerMaskData Mask => m_Mask ?? (m_Mask = new LayerMaskData());
        /// <summary>Additive の参照時刻（秒）。このレイヤーのこの時刻の値を「差分 0」とする（既定 0）。</summary>
        public float AdditiveReferenceTime => m_AdditiveReferenceTime;

        public LayerProperties WithName(string name) => Copy(p => p.m_Name = name ?? string.Empty);
        public LayerProperties WithMode(LayerBlendMode mode) => Copy(p => p.m_Mode = mode);
        public LayerProperties WithWeight(float weight) => Copy(p => p.m_Weight = Clamp01(weight));
        public LayerProperties WithMuted(bool muted) => Copy(p => p.m_Muted = muted);
        public LayerProperties WithSolo(bool solo) => Copy(p => p.m_Solo = solo);
        public LayerProperties WithMask(LayerMaskData mask) => Copy(p => p.m_Mask = mask != null ? mask.Clone() : new LayerMaskData());
        /// <summary>ウェイトのカーブを置き換えたコピー（null かキー無しで解除して固定値に戻す）。</summary>
        public LayerProperties WithWeightCurve(IReadOnlyCurve curve) => Copy(p => p.m_WeightCurve = curve != null && curve.Count > 0 ? curve.Clone() : new Curve());
        public LayerProperties WithAdditiveReferenceTime(float time) => Copy(p => p.m_AdditiveReferenceTime = float.IsNaN(time) ? 0f : time);

        public LayerProperties Clone() => new LayerProperties(Name, m_Mode, m_Weight, m_Muted, m_Solo, Mask, m_AdditiveReferenceTime, m_WeightCurve);

        public bool ContentEquals(LayerProperties other)
        {
            if (other == null) return false;
            return Name == other.Name && m_Mode == other.m_Mode && Weight.Equals(other.Weight) && m_Muted == other.m_Muted &&
                   m_Solo == other.m_Solo && m_AdditiveReferenceTime.Equals(other.m_AdditiveReferenceTime) && Mask.ContentEquals(other.Mask) &&
                   WeightCurveEquals(other);
        }

        private bool WeightCurveEquals(LayerProperties other)
        {
            if (HasWeightCurve != other.HasWeightCurve) return false;
            return !HasWeightCurve || m_WeightCurve.ContentEquals(other.m_WeightCurve);
        }

        private LayerProperties Copy(Action<LayerProperties> change)
        {
            var c = Clone();
            change(c);
            return c;
        }

        private static float Clamp01(float v) => float.IsNaN(v) ? 0f : v < 0f ? 0f : v > 1f ? 1f : v;
    }

    /// <summary>レイヤーの 1 本のカーブ。</summary>
    [Serializable]
    public sealed class LayerTrack
    {
        [SerializeField] private ChannelId m_Channel;
        [SerializeField] private Curve m_Curve = new Curve();

        private LayerTrack() { }

        public LayerTrack(ChannelId channel, Curve curve)
        {
            if (!channel.IsValid) throw new ArgumentException("Invalid channel.", nameof(channel));
            m_Channel = channel;
            m_Curve = curve ?? new Curve();
        }

        public ChannelId Channel => m_Channel;
        public Curve Curve => m_Curve ?? (m_Curve = new Curve());

        public LayerTrack Clone() => new LayerTrack(m_Channel, Curve.Clone());
    }

    /// <summary>
    /// 追加のアニメーションレイヤー（ベースレイヤーはドキュメントのトラックそのもの）。ID はレイヤー集合の中で一意。
    /// 変更はコマンド（<see cref="LayerStructureCommand"/>、<see cref="LayerPropertiesCommand"/>、<see cref="LayerTrackKeysCommand"/>）で行う。
    /// </summary>
    [Serializable]
    public sealed class AnimationLayer
    {
        [SerializeField] private int m_Id;
        [SerializeField] private LayerProperties m_Properties = new LayerProperties();
        [SerializeField] private List<LayerTrack> m_Tracks = new List<LayerTrack>();

        private AnimationLayer() { }

        public AnimationLayer(int id, LayerProperties properties, IEnumerable<LayerTrack> tracks = null)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id), "Layer id must be positive.");
            m_Id = id;
            m_Properties = properties != null ? properties.Clone() : new LayerProperties();
            if (tracks != null) foreach (var t in tracks) if (t != null) SetCurve(t.Channel, t.Curve.Clone());
        }

        public int Id => m_Id;
        public LayerProperties Properties => m_Properties ?? (m_Properties = new LayerProperties());
        public IReadOnlyList<LayerTrack> Tracks => m_Tracks ?? (m_Tracks = new List<LayerTrack>());

        /// <summary>このレイヤーのチャンネル。</summary>
        public IEnumerable<ChannelId> Channels
        {
            get { foreach (var t in Tracks) yield return t.Channel; }
        }

        public bool HasChannel(ChannelId channel) => IndexOf(channel) >= 0;

        public bool TryGetCurve(ChannelId channel, out IReadOnlyCurve curve)
        {
            int i = IndexOf(channel);
            curve = i >= 0 ? m_Tracks[i].Curve : null;
            return curve != null;
        }

        /// <summary>このレイヤーの値（カーブが無ければ null）。</summary>
        public float? Evaluate(ChannelId channel, float time) => TryGetCurve(channel, out var c) && c.Count > 0 ? c.Evaluate(time) : (float?)null;

        internal void SetProperties(LayerProperties properties) => m_Properties = properties != null ? properties.Clone() : new LayerProperties();

        /// <summary>カーブを設定する（null なら削除）。チャンネルの順に並べて保持する（決定的な出力のため）。</summary>
        internal void SetCurve(ChannelId channel, Curve curve)
        {
            int i = IndexOf(channel);
            if (curve == null)
            {
                if (i >= 0) m_Tracks.RemoveAt(i);
                return;
            }
            if (i >= 0)
            {
                m_Tracks[i] = new LayerTrack(channel, curve);
                return;
            }
            int at = 0;
            while (at < m_Tracks.Count && m_Tracks[at].Channel.CompareTo(channel) < 0) at++;
            m_Tracks.Insert(at, new LayerTrack(channel, curve));
        }

        private int IndexOf(ChannelId channel)
        {
            var list = Tracks;
            for (int i = 0; i < list.Count; i++) if (list[i].Channel == channel) return i;
            return -1;
        }

        public AnimationLayer Clone()
        {
            var c = new AnimationLayer { m_Id = m_Id, m_Properties = Properties.Clone() };
            foreach (var t in Tracks) c.m_Tracks.Add(t.Clone());
            return c;
        }

        public bool ContentEquals(AnimationLayer other)
        {
            if (other == null) return false;
            if (m_Id != other.m_Id || !Properties.ContentEquals(other.Properties) || Tracks.Count != other.Tracks.Count) return false;
            for (int i = 0; i < Tracks.Count; i++)
            {
                if (Tracks[i].Channel != other.Tracks[i].Channel || !Tracks[i].Curve.ContentEquals(other.Tracks[i].Curve)) return false;
            }
            return true;
        }

        public override string ToString() => $"Layer#{m_Id} '{Properties.Name}' {Properties.Mode} w={Properties.Weight} ({Tracks.Count} tracks)";
    }
}
