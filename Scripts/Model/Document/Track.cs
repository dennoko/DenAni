using System;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>トラックの読み取り専用ビュー。</summary>
    public interface IReadOnlyTrack
    {
        TrackId Id { get; }
        ChannelId Channel { get; }
        IReadOnlyCurve Curve { get; }
        /// <summary>キー増加防止ロック（P1-TL-13）。ロック中は新しい時刻にキーを作らない。</summary>
        bool Locked { get; }
        /// <summary>読み取り専用で、保存時にそのまま書き戻すトラック。</summary>
        bool Passthrough { get; }
        /// <summary>明示的に指定したグループ（空なら <see cref="TrackGroupRules"/> による自動のグループ）。</summary>
        TrackGroupId CustomGroup { get; }
        Track Clone();
    }

    /// <summary>1 本のカーブ = 1 つの ChannelId に対応するトラック。</summary>
    [Serializable]
    public sealed class Track : IReadOnlyTrack
    {
        [SerializeField] private TrackId m_Id;
        [SerializeField] private ChannelId m_Channel;
        [SerializeField] private Curve m_Curve = new Curve();
        [SerializeField] private bool m_Locked;
        [SerializeField] private bool m_Passthrough;
        [SerializeField] private TrackGroupId m_CustomGroup;

        private Track() { }

        /// <summary>トラックを作る。curve が null なら空のカーブ。</summary>
        public Track(TrackId id, ChannelId channel, Curve curve = null)
        {
            if (!id.IsValid) throw new ArgumentException("TrackId must be valid.", nameof(id));
            if (!channel.IsValid) throw new ArgumentException("ChannelId must be valid.", nameof(channel));
            m_Id = id;
            m_Channel = channel;
            m_Curve = curve ?? new Curve();
        }

        public TrackId Id => m_Id;
        public ChannelId Channel => m_Channel;
        /// <summary>カーブ（ドキュメントに属するトラックのカーブはコマンド経由でだけ変更すること）。</summary>
        public Curve Curve => m_Curve ?? (m_Curve = new Curve());
        IReadOnlyCurve IReadOnlyTrack.Curve => Curve;
        public bool Locked { get => m_Locked; set => m_Locked = value; }
        public bool Passthrough { get => m_Passthrough; set => m_Passthrough = value; }
        public TrackGroupId CustomGroup { get => m_CustomGroup; set => m_CustomGroup = value; }

        /// <summary>深いコピー。</summary>
        public Track Clone()
        {
            return new Track(m_Id, m_Channel, Curve.Clone())
            {
                m_Locked = m_Locked,
                m_Passthrough = m_Passthrough,
                m_CustomGroup = m_CustomGroup,
            };
        }

        /// <summary>内容が完全に一致するか。</summary>
        public bool ContentEquals(IReadOnlyTrack other)
        {
            if (other == null) return false;
            return m_Id == other.Id && m_Channel == other.Channel && m_Locked == other.Locked &&
                   m_Passthrough == other.Passthrough && m_CustomGroup == other.CustomGroup &&
                   Curve.ContentEquals(other.Curve);
        }

        public override string ToString() => $"Track{m_Id} {m_Channel} ({Curve.Count} keys)";
    }
}
