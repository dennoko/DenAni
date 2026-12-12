using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Channels
{
    /// <summary>ChannelId → float の読み取り専用ビュー。</summary>
    public interface IReadOnlyChannelValues : IEnumerable<KeyValuePair<ChannelId, float>>
    {
        int Count { get; }
        bool Contains(ChannelId channel);
        bool TryGetValue(ChannelId channel, out float value);
        float this[ChannelId channel] { get; }
        IEnumerable<ChannelId> Channels { get; }
    }

    /// <summary>
    /// ChannelId → float の集合（ポーズ、上書き値、IK の出力など）。Unity でシリアライズできる。
    /// 列挙順は追加順（削除後の再追加は末尾ではない場合がある）に依存しないこと。
    /// </summary>
    [Serializable]
    public sealed class ChannelValues : IReadOnlyChannelValues, ISerializationCallbackReceiver
    {
        [NonSerialized] private Dictionary<ChannelId, float> m_Map = new Dictionary<ChannelId, float>();
        [SerializeField] private List<ChannelId> m_SerializedChannels = new List<ChannelId>();
        [SerializeField] private List<float> m_SerializedValues = new List<float>();

        public ChannelValues() { }

        /// <summary>他の集合をコピーして作る。</summary>
        public ChannelValues(IEnumerable<KeyValuePair<ChannelId, float>> source)
        {
            if (source == null) return;
            foreach (var kv in source) m_Map[kv.Key] = kv.Value;
        }

        private Dictionary<ChannelId, float> Map => m_Map ?? (m_Map = new Dictionary<ChannelId, float>());

        public int Count => Map.Count;
        public bool IsEmpty => Map.Count == 0;
        public IEnumerable<ChannelId> Channels => Map.Keys;

        /// <summary>値を取得する（無ければ KeyNotFoundException）、または設定する。</summary>
        public float this[ChannelId channel]
        {
            get => Map[channel];
            set => Set(channel, value);
        }

        public bool Contains(ChannelId channel) => Map.ContainsKey(channel);
        public bool TryGetValue(ChannelId channel, out float value) => Map.TryGetValue(channel, out value);

        /// <summary>値を返す。無ければ fallback。</summary>
        public float GetOrDefault(ChannelId channel, float fallback = 0f) => Map.TryGetValue(channel, out var v) ? v : fallback;

        /// <summary>値を設定する。無効なチャンネルは ArgumentException。</summary>
        public void Set(ChannelId channel, float value)
        {
            if (!channel.IsValid) throw new ArgumentException("Invalid ChannelId.", nameof(channel));
            Map[channel] = value;
        }

        public bool Remove(ChannelId channel) => Map.Remove(channel);
        public void Clear() => Map.Clear();

        /// <summary>他の集合の値を上書きで重ねる。</summary>
        public void SetAll(IEnumerable<KeyValuePair<ChannelId, float>> other)
        {
            if (other == null) return;
            foreach (var kv in other) Set(kv.Key, kv.Value);
        }

        /// <summary>内容を他の集合で置き換える。</summary>
        public void CopyFrom(IEnumerable<KeyValuePair<ChannelId, float>> other)
        {
            if (ReferenceEquals(other, this)) return;
            Map.Clear();
            SetAll(other);
        }

        public ChannelValues Clone() => new ChannelValues(Map);

        /// <summary>チャンネルと値が完全に一致するか（float はビット単位の比較）。</summary>
        public bool ContentEquals(IReadOnlyChannelValues other)
        {
            if (other == null || other.Count != Count) return false;
            foreach (var kv in Map)
            {
                if (!other.TryGetValue(kv.Key, out var v) || !v.Equals(kv.Value)) return false;
            }
            return true;
        }

        public Dictionary<ChannelId, float>.Enumerator GetEnumerator() => Map.GetEnumerator();
        IEnumerator<KeyValuePair<ChannelId, float>> IEnumerable<KeyValuePair<ChannelId, float>>.GetEnumerator() => Map.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => Map.GetEnumerator();

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
            m_SerializedChannels.Clear();
            m_SerializedValues.Clear();
            foreach (var kv in Map)
            {
                m_SerializedChannels.Add(kv.Key);
                m_SerializedValues.Add(kv.Value);
            }
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            var map = Map;
            map.Clear();
            int n = Math.Min(m_SerializedChannels.Count, m_SerializedValues.Count);
            for (int i = 0; i < n; i++)
            {
                if (m_SerializedChannels[i].IsValid) map[m_SerializedChannels[i]] = m_SerializedValues[i];
            }
        }
    }
}
