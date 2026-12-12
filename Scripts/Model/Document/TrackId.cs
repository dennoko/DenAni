using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>ドキュメント内でトラックを識別する ID（1 以上。0 は無効）。削除したトラックの ID は再利用しない。</summary>
    [Serializable]
    public struct TrackId : IEquatable<TrackId>, IComparable<TrackId>
    {
        [SerializeField] private int m_Value;

        public TrackId(int value) { m_Value = value; }

        /// <summary>無効な ID。</summary>
        public static TrackId None => default;

        public int Value => m_Value;
        public bool IsValid => m_Value > 0;

        public bool Equals(TrackId other) => m_Value == other.m_Value;
        public override bool Equals(object obj) => obj is TrackId other && Equals(other);
        public override int GetHashCode() => m_Value;
        public int CompareTo(TrackId other) => m_Value.CompareTo(other.m_Value);
        public static bool operator ==(TrackId a, TrackId b) => a.m_Value == b.m_Value;
        public static bool operator !=(TrackId a, TrackId b) => a.m_Value != b.m_Value;
        public override string ToString() => "#" + m_Value;
    }

    /// <summary>キーの参照（トラックと時刻）。選択やビューのヒントに使う。</summary>
    [Serializable]
    public struct KeyRef : IEquatable<KeyRef>
    {
        [SerializeField] private TrackId m_Track;
        [SerializeField] private float m_Time;

        public KeyRef(TrackId track, float time)
        {
            m_Track = track;
            m_Time = time;
        }

        public TrackId Track => m_Track;
        public float Time => m_Time;

        public bool Equals(KeyRef other) => m_Track == other.m_Track && m_Time.Equals(other.m_Time);
        public override bool Equals(object obj) => obj is KeyRef other && Equals(other);
        public override int GetHashCode() => unchecked(m_Track.GetHashCode() * 397 ^ m_Time.GetHashCode());
        public static bool operator ==(KeyRef a, KeyRef b) => a.Equals(b);
        public static bool operator !=(KeyRef a, KeyRef b) => !a.Equals(b);
        public override string ToString() => $"{m_Track}@{m_Time}";
    }
}
