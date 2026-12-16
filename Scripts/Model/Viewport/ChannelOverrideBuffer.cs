using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Viewport
{
    /// <summary>上書きバッファの層。</summary>
    [Flags]
    public enum OverrideLayers
    {
        None = 0,
        /// <summary>仮ポーズ。キー登録か破棄まで残る。</summary>
        Pending = 1,
        /// <summary>ドラッグ中の一時的な値。ドラッグを終えたら消える。</summary>
        Interaction = 2,
        All = Pending | Interaction,
    }

    /// <summary>上書きバッファの変更通知の引数。</summary>
    public sealed class OverrideChangedEventArgs : EventArgs
    {
        public OverrideChangedEventArgs(OverrideLayers layers, IReadOnlyCollection<ChannelId> channels)
        {
            Layers = layers;
            Channels = channels;
        }

        /// <summary>変わった層。</summary>
        public OverrideLayers Layers { get; }
        /// <summary>変わったチャンネル（上書き対象の集合が変わったかどうかの判定に使う）。</summary>
        public IReadOnlyCollection<ChannelId> Channels { get; }
    }

    /// <summary>
    /// ツール（FK、マッスルスライダー、BlendShape、IK、FBIK など）が上書き値を書く窓口。ツールはジョブやグラフを知らない。
    /// </summary>
    public interface IChannelOverrideSink
    {
        /// <summary>ドラッグ中の値を設定する。</summary>
        void SetInteraction(ChannelId channel, float value);
        /// <summary>ドラッグ中の値をまとめて設定する（既存の Interaction の値に重ねる）。</summary>
        void SetInteraction(IEnumerable<KeyValuePair<ChannelId, float>> values);
        /// <summary>ドラッグ中の値をすべて消す（操作の取り消し）。</summary>
        void ClearInteraction();
        /// <summary>ドラッグ中の値を仮ポーズへ移す（オートキー OFF でドラッグを終えたとき）。</summary>
        void CommitInteractionToPending();
        /// <summary>仮ポーズの値を設定する。</summary>
        void SetPending(ChannelId channel, float value);
        /// <summary>仮ポーズの値をまとめて設定する。</summary>
        void SetPending(IEnumerable<KeyValuePair<ChannelId, float>> values);
        /// <summary>仮ポーズを破棄する。</summary>
        void ClearPending();
    }

    /// <summary>
    /// ChannelId → float の上書き値を 2 層（Pending / Interaction）で持つ。評価順は「コンパイル結果 &lt; Pending &lt; Interaction」。
    /// Pending はドメインリロードをまたいで保持する（ジャーナルにも書く）。Interaction は保持しない。
    /// <see cref="BeginBatch"/> の間の変更は、最後に 1 回だけ通知する。
    /// </summary>
    [Serializable]
    public sealed class ChannelOverrideBuffer : IChannelOverrideSink
    {
        [SerializeField] private ChannelValues m_Pending = new ChannelValues();
        [NonSerialized] private ChannelValues m_Interaction = new ChannelValues();
        [NonSerialized] private int m_BatchDepth;
        [NonSerialized] private OverrideLayers m_BatchLayers;
        [NonSerialized] private HashSet<ChannelId> m_BatchChannels;

        /// <summary>仮ポーズの変化を Undo できるように記録する処理（CommandBus が設定する）。</summary>
        internal Func<string, int?, IDisposable> Recorder { get; set; }

        /// <summary>
        /// この後、戻り値を Dispose するまでの仮ポーズの変化を Undo の 1 件にする（<see cref="Commands.CommandBus.RecordPending"/>）。
        /// 履歴とつながっていないバッファでは何もしない（戻り値は null）。
        /// </summary>
        public IDisposable Record(string labelKey = null, int? frame = null) => Recorder?.Invoke(labelKey, frame);

        /// <summary>値が変わったとき。</summary>
        public event Action<OverrideChangedEventArgs> Changed;

        private ChannelValues PendingValues => m_Pending ?? (m_Pending = new ChannelValues());
        private ChannelValues InteractionValues => m_Interaction ?? (m_Interaction = new ChannelValues());

        public IReadOnlyChannelValues Pending => PendingValues;
        public IReadOnlyChannelValues Interaction => InteractionValues;
        public bool HasPending => PendingValues.Count > 0;
        public bool HasInteraction => InteractionValues.Count > 0;
        public bool IsEmpty => !HasPending && !HasInteraction;

        /// <summary>上書き値があれば返す（Interaction を優先）。</summary>
        public bool TryGetOverride(ChannelId channel, out float value, out OverrideLayers layer)
        {
            if (InteractionValues.TryGetValue(channel, out value)) { layer = OverrideLayers.Interaction; return true; }
            if (PendingValues.TryGetValue(channel, out value)) { layer = OverrideLayers.Pending; return true; }
            layer = OverrideLayers.None;
            return false;
        }

        /// <summary>上書き値があれば返す。</summary>
        public bool TryGetOverride(ChannelId channel, out float value) => TryGetOverride(channel, out value, out _);

        /// <summary>評価順に従って値を決める（上書きが無ければ baseValue）。</summary>
        public float Resolve(ChannelId channel, float baseValue) => TryGetOverride(channel, out var v) ? v : baseValue;

        /// <summary>target に Pending、次に Interaction を重ねる。</summary>
        public void ApplyTo(ChannelValues target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.SetAll(PendingValues);
            target.SetAll(InteractionValues);
        }

        /// <summary>上書きされているチャンネルをすべて集める。</summary>
        public void CollectChannels(ISet<ChannelId> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            foreach (var ch in PendingValues.Channels) result.Add(ch);
            foreach (var ch in InteractionValues.Channels) result.Add(ch);
        }

        /// <summary>有効な上書き値（Pending に Interaction を重ねたもの）の新しい集合。</summary>
        public ChannelValues GetEffectiveOverrides()
        {
            var v = new ChannelValues();
            ApplyTo(v);
            return v;
        }

        public void SetInteraction(ChannelId channel, float value)
        {
            InteractionValues.Set(channel, value);
            Notify(OverrideLayers.Interaction, channel);
        }

        public void SetInteraction(IEnumerable<KeyValuePair<ChannelId, float>> values)
        {
            if (values == null) return;
            using (BeginBatch())
                foreach (var kv in values) SetInteraction(kv.Key, kv.Value);
        }

        /// <summary>Interaction の値を 1 つ消す。</summary>
        public bool RemoveInteraction(ChannelId channel)
        {
            if (!InteractionValues.Remove(channel)) return false;
            Notify(OverrideLayers.Interaction, channel);
            return true;
        }

        public void ClearInteraction()
        {
            if (InteractionValues.Count == 0) return;
            var channels = new List<ChannelId>(InteractionValues.Channels);
            InteractionValues.Clear();
            Notify(OverrideLayers.Interaction, channels);
        }

        public void CommitInteractionToPending()
        {
            if (InteractionValues.Count == 0) return;
            var channels = new List<ChannelId>(InteractionValues.Channels);
            PendingValues.SetAll(InteractionValues);
            InteractionValues.Clear();
            Notify(OverrideLayers.All, channels);
        }

        public void SetPending(ChannelId channel, float value)
        {
            PendingValues.Set(channel, value);
            Notify(OverrideLayers.Pending, channel);
        }

        public void SetPending(IEnumerable<KeyValuePair<ChannelId, float>> values)
        {
            if (values == null) return;
            using (BeginBatch())
                foreach (var kv in values) SetPending(kv.Key, kv.Value);
        }

        /// <summary>Pending の値を 1 つ消す。</summary>
        public bool RemovePending(ChannelId channel)
        {
            if (!PendingValues.Remove(channel)) return false;
            Notify(OverrideLayers.Pending, channel);
            return true;
        }

        /// <summary>Pending の値を複数消す（キー登録で確定したチャンネルなど）。</summary>
        public int RemovePending(IEnumerable<ChannelId> channels)
        {
            if (channels == null) return 0;
            int n = 0;
            using (BeginBatch())
                foreach (var ch in channels) if (RemovePending(ch)) n++;
            return n;
        }

        public void ClearPending()
        {
            if (PendingValues.Count == 0) return;
            var channels = new List<ChannelId>(PendingValues.Channels);
            PendingValues.Clear();
            Notify(OverrideLayers.Pending, channels);
        }

        /// <summary>両方の層を消す。</summary>
        public void ClearAll()
        {
            using (BeginBatch())
            {
                ClearInteraction();
                ClearPending();
            }
        }

        /// <summary>変更の通知をまとめる。Dispose で 1 回だけ通知する（入れ子にできる）。</summary>
        public IDisposable BeginBatch()
        {
            m_BatchDepth++;
            return new BatchScope(this);
        }

        private void EndBatch()
        {
            if (m_BatchDepth <= 0) return;
            m_BatchDepth--;
            if (m_BatchDepth > 0 || m_BatchLayers == OverrideLayers.None) return;
            var layers = m_BatchLayers;
            var channels = m_BatchChannels != null ? new List<ChannelId>(m_BatchChannels) : new List<ChannelId>();
            m_BatchLayers = OverrideLayers.None;
            m_BatchChannels?.Clear();
            Changed?.Invoke(new OverrideChangedEventArgs(layers, channels));
        }

        private void Notify(OverrideLayers layers, ChannelId channel)
        {
            if (m_BatchDepth > 0)
            {
                m_BatchLayers |= layers;
                (m_BatchChannels ?? (m_BatchChannels = new HashSet<ChannelId>())).Add(channel);
                return;
            }
            Changed?.Invoke(new OverrideChangedEventArgs(layers, new[] { channel }));
        }

        private void Notify(OverrideLayers layers, List<ChannelId> channels)
        {
            if (m_BatchDepth > 0)
            {
                m_BatchLayers |= layers;
                (m_BatchChannels ?? (m_BatchChannels = new HashSet<ChannelId>())).UnionWith(channels);
                return;
            }
            Changed?.Invoke(new OverrideChangedEventArgs(layers, channels));
        }

        private sealed class BatchScope : IDisposable
        {
            private ChannelOverrideBuffer m_Owner;
            public BatchScope(ChannelOverrideBuffer owner) { m_Owner = owner; }
            public void Dispose()
            {
                m_Owner?.EndBatch();
                m_Owner = null;
            }
        }
    }
}
