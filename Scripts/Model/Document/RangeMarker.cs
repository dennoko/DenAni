using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>よく使うマーカーのタグ。</summary>
    public static class RangeMarkerTags
    {
        /// <summary>区間ピン留めベイクが登録し、キーフレーム削減が読む保護区間。</summary>
        public const string Protected = "denani.protected";
    }

    /// <summary>
    /// タグ付きの時間範囲（不変）。IK のベイクと Features の削減などが、互いを参照せずに情報を受け渡すために使う。
    /// セッション内だけのデータで .anim には書かない（ジャーナルには含める）。
    /// </summary>
    [Serializable]
    public sealed class RangeMarker
    {
        [SerializeField] private string m_Id;
        [SerializeField] private float m_StartTime;
        [SerializeField] private float m_EndTime;
        [SerializeField] private string m_Tag;
        [SerializeField] private List<TrackId> m_TrackIds = new List<TrackId>();

        private RangeMarker() { }

        /// <summary>
        /// マーカーを作る。id が空なら新しい GUID を割り当てる。start &gt; end なら入れ替える。
        /// trackIds が null または空なら「すべてのトラック」を意味する。
        /// </summary>
        public RangeMarker(string id, float startTime, float endTime, string tag, IEnumerable<TrackId> trackIds = null)
        {
            if (float.IsNaN(startTime) || float.IsNaN(endTime)) throw new ArgumentException("Marker time must not be NaN.");
            m_Id = string.IsNullOrEmpty(id) ? Guid.NewGuid().ToString("N") : id;
            m_StartTime = Math.Min(startTime, endTime);
            m_EndTime = Math.Max(startTime, endTime);
            m_Tag = tag ?? string.Empty;
            if (trackIds != null) m_TrackIds.AddRange(trackIds);
        }

        public string Id => m_Id ?? string.Empty;
        public float StartTime => m_StartTime;
        public float EndTime => m_EndTime;
        public string Tag => m_Tag ?? string.Empty;
        /// <summary>対象のトラック。空なら全トラック。</summary>
        public IReadOnlyList<TrackId> TrackIds => m_TrackIds ?? (m_TrackIds = new List<TrackId>());
        /// <summary>全トラックが対象か。</summary>
        public bool AppliesToAllTracks => TrackIds.Count == 0;

        /// <summary>time が範囲内（両端を含む）か。</summary>
        public bool Contains(float time) => time >= m_StartTime && time <= m_EndTime;

        /// <summary>track がこのマーカーの対象か。</summary>
        public bool AppliesTo(TrackId track)
        {
            if (AppliesToAllTracks) return true;
            foreach (var t in TrackIds) if (t == track) return true;
            return false;
        }

        /// <summary>範囲だけを変えたコピー（ID とタグは同じ）。</summary>
        public RangeMarker WithRange(float start, float end) => new RangeMarker(Id, start, end, Tag, TrackIds);

        public bool ContentEquals(RangeMarker other)
        {
            if (other == null) return false;
            if (Id != other.Id || !m_StartTime.Equals(other.m_StartTime) || !m_EndTime.Equals(other.m_EndTime) || Tag != other.Tag) return false;
            if (TrackIds.Count != other.TrackIds.Count) return false;
            for (int i = 0; i < TrackIds.Count; i++) if (TrackIds[i] != other.TrackIds[i]) return false;
            return true;
        }

        public override string ToString() => $"Marker({Tag} {m_StartTime}-{m_EndTime})";
    }
}
