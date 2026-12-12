using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// 1 回のコマンドの適用（または Undo / Redo）で変わった内容。DocumentMutationContext が自動で記録する。
    /// 差分コンパイル、UI のキャッシュの無効化、自動保存、ジャーナルはこれを見て動く。
    /// 記録は保守的（同じトラックを追加して削除した場合も両方に残る）。
    /// </summary>
    public sealed class ChangeSet
    {
        private readonly HashSet<TrackId> m_KeysChanged = new HashSet<TrackId>();
        private readonly HashSet<TrackId> m_Added = new HashSet<TrackId>();
        private readonly HashSet<TrackId> m_Removed = new HashSet<TrackId>();
        private readonly HashSet<TrackId> m_FlagsChanged = new HashSet<TrackId>();
        private readonly HashSet<ChannelId> m_Channels = new HashSet<ChannelId>();
        private readonly HashSet<string> m_Extensions = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>キー（またはラップモード）が変わったトラック。</summary>
        public IReadOnlyCollection<TrackId> KeysChangedTracks => m_KeysChanged;
        /// <summary>追加されたトラック。</summary>
        public IReadOnlyCollection<TrackId> AddedTracks => m_Added;
        /// <summary>削除されたトラック。</summary>
        public IReadOnlyCollection<TrackId> RemovedTracks => m_Removed;
        /// <summary>ロックなどのフラグだけが変わったトラック（カーブは変わらない）。</summary>
        public IReadOnlyCollection<TrackId> FlagsChangedTracks => m_FlagsChanged;
        /// <summary>カーブの内容が変わりうるチャンネル（キーの変更、追加、削除）。差分コンパイルの入力。</summary>
        public IReadOnlyCollection<ChannelId> Channels => m_Channels;
        /// <summary>変更された（または追加・削除された）拡張の typeId。</summary>
        public IReadOnlyCollection<string> Extensions => m_Extensions;

        public bool LengthChanged { get; private set; }
        public bool FrameRateChanged { get; private set; }
        public bool MarkersChanged { get; private set; }
        public bool EventsChanged { get; private set; }
        public bool SettingsChanged { get; private set; }
        /// <summary>全体が置き換わった（読み込み直しなど）。差分ではなく全再コンパイルが必要。</summary>
        public bool IsFullReset { get; private set; }

        /// <summary>何も変わっていないか。</summary>
        public bool IsEmpty =>
            !IsFullReset && !LengthChanged && !FrameRateChanged && !MarkersChanged && !EventsChanged && !SettingsChanged &&
            m_KeysChanged.Count == 0 && m_Added.Count == 0 && m_Removed.Count == 0 && m_FlagsChanged.Count == 0 &&
            m_Channels.Count == 0 && m_Extensions.Count == 0;

        /// <summary>全体の置き換えを表す ChangeSet。</summary>
        public static ChangeSet FullReset()
        {
            var c = new ChangeSet();
            c.IsFullReset = true;
            return c;
        }

        public void RecordKeysChanged(TrackId id, ChannelId channel)
        {
            m_KeysChanged.Add(id);
            m_Channels.Add(channel);
        }

        public void RecordTrackAdded(TrackId id, ChannelId channel)
        {
            m_Added.Add(id);
            m_Channels.Add(channel);
        }

        public void RecordTrackRemoved(TrackId id, ChannelId channel)
        {
            m_Removed.Add(id);
            m_Channels.Add(channel);
        }

        /// <summary>
        /// トラックを介さずに、チャンネルのコンパイル結果が変わりうることを記録する（拡張データがステージの入力になる場合。
        /// 例: レイヤーのカーブやウェイトの変更）。差分コンパイルはこのチャンネルを作り直す。
        /// </summary>
        public void RecordChannelChanged(ChannelId channel)
        {
            if (channel.IsValid) m_Channels.Add(channel);
        }

        public void RecordFlagsChanged(TrackId id) => m_FlagsChanged.Add(id);
        public void RecordLengthChanged() => LengthChanged = true;
        public void RecordFrameRateChanged() => FrameRateChanged = true;
        public void RecordMarkersChanged() => MarkersChanged = true;
        public void RecordEventsChanged() => EventsChanged = true;
        public void RecordSettingsChanged() => SettingsChanged = true;
        public void RecordExtensionChanged(string typeId) { if (typeId != null) m_Extensions.Add(typeId); }
        public void RecordFullReset() => IsFullReset = true;

        /// <summary>トラックに関する変更があったか（キー、追加、削除、フラグ）。</summary>
        public bool AffectsTrack(TrackId id) =>
            IsFullReset || m_KeysChanged.Contains(id) || m_Added.Contains(id) || m_Removed.Contains(id) || m_FlagsChanged.Contains(id);

        /// <summary>チャンネルのカーブが変わりうるか。</summary>
        public bool AffectsChannel(ChannelId channel) => IsFullReset || m_Channels.Contains(channel);

        /// <summary>他の ChangeSet を合わせる（和集合）。</summary>
        public void UnionWith(ChangeSet other)
        {
            if (other == null) return;
            m_KeysChanged.UnionWith(other.m_KeysChanged);
            m_Added.UnionWith(other.m_Added);
            m_Removed.UnionWith(other.m_Removed);
            m_FlagsChanged.UnionWith(other.m_FlagsChanged);
            m_Channels.UnionWith(other.m_Channels);
            m_Extensions.UnionWith(other.m_Extensions);
            LengthChanged |= other.LengthChanged;
            FrameRateChanged |= other.FrameRateChanged;
            MarkersChanged |= other.MarkersChanged;
            EventsChanged |= other.EventsChanged;
            SettingsChanged |= other.SettingsChanged;
            IsFullReset |= other.IsFullReset;
        }

        public ChangeSet Clone()
        {
            var c = new ChangeSet();
            c.UnionWith(this);
            return c;
        }

        public override string ToString() =>
            IsFullReset ? "ChangeSet(full)" :
            $"ChangeSet(keys={m_KeysChanged.Count}, added={m_Added.Count}, removed={m_Removed.Count}, channels={m_Channels.Count}, " +
            $"length={LengthChanged}, markers={MarkersChanged}, events={EventsChanged}, settings={SettingsChanged}, ext={m_Extensions.Count})";
    }
}
