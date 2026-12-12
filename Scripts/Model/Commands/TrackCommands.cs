using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// トラックを追加するコマンド。最初の適用で ID を割り当て、やり直しでは同じ ID と位置で追加する
    /// （後続のコマンドがその ID を参照できるように）。
    /// </summary>
    [Serializable]
    public sealed class AddTrackCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.addTrack";

        [SerializeField] private ChannelId m_Channel;
        [SerializeField] private Curve m_Curve;
        [SerializeField] private TrackGroupId m_Group;
        [SerializeField] private bool m_Locked;
        [SerializeField] private TrackId m_AssignedId;
        [SerializeField] private int m_Index = -1;

        /// <summary>channel のトラックを、curve（コピーする）を初期値として追加する。group は明示的なグループ（省略で自動）。</summary>
        public AddTrackCommand(ChannelId channel, Curve curve = null, TrackGroupId group = default, bool locked = false, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, null)
        {
            if (!channel.IsValid) throw new ArgumentException("Invalid channel.", nameof(channel));
            m_Channel = channel;
            m_Curve = curve != null ? curve.Clone() : new Curve();
            m_Group = group;
            m_Locked = locked;
        }

        public ChannelId Channel => m_Channel;
        public IReadOnlyCurve InitialCurve => m_Curve;
        /// <summary>割り当てた ID（最初の適用の後に有効）。</summary>
        public TrackId AssignedTrackId => m_AssignedId;

        public override void Apply(IDocumentMutationContext ctx)
        {
            if (!m_AssignedId.IsValid)
            {
                m_AssignedId = ctx.AddTrack(m_Channel, m_Curve, m_Group.IsValid ? m_Group : (TrackGroupId?)null);
                m_Index = ctx.Document.IndexOfTrack(m_AssignedId);
                if (m_Locked) ctx.SetTrackLocked(m_AssignedId, true);
            }
            else
            {
                var track = new Track(m_AssignedId, m_Channel, m_Curve.Clone()) { CustomGroup = m_Group, Locked = m_Locked };
                int index = m_Index < 0 ? ctx.Document.Tracks.Count : Math.Min(m_Index, ctx.Document.Tracks.Count);
                ctx.InsertTrack(index, track);
            }
        }

        public override void Revert(IDocumentMutationContext ctx)
        {
            if (!m_AssignedId.IsValid) throw new InvalidOperationException("AddTrackCommand has not been applied.");
            ctx.RemoveTrack(m_AssignedId);
        }

        public override long EstimatedBytes => 128 + (long)m_Curve.Count * Key.EstimatedSize;
    }

    /// <summary>トラックを削除するコマンド。最初の適用で内容と位置を記録し、取り消しで同じ ID と位置に戻す。</summary>
    [Serializable]
    public sealed class RemoveTrackCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.removeTrack";

        [SerializeField] private TrackId m_TrackId;
        [SerializeField] private Track m_Removed;
        [SerializeField] private int m_Index = -1;
        [SerializeField] private bool m_Captured;

        public RemoveTrackCommand(TrackId trackId, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, null)
        {
            if (!trackId.IsValid) throw new ArgumentException("Invalid track id.", nameof(trackId));
            m_TrackId = trackId;
        }

        public TrackId TrackId => m_TrackId;

        public override void Apply(IDocumentMutationContext ctx)
        {
            var removed = ctx.RemoveTrack(m_TrackId);
            if (!m_Captured)
            {
                m_Removed = removed.Track;
                m_Index = removed.Index;
                m_Captured = true;
            }
        }

        public override void Revert(IDocumentMutationContext ctx)
        {
            if (!m_Captured) throw new InvalidOperationException("RemoveTrackCommand has not been applied.");
            ctx.InsertTrack(Math.Min(m_Index, ctx.Document.Tracks.Count), m_Removed);
        }

        public override long EstimatedBytes => 128 + (m_Removed != null ? (long)m_Removed.Curve.Count * Key.EstimatedSize : 0);
    }

    /// <summary>トラックのキー増加防止ロックを切り替えるコマンド（複数トラック可）。</summary>
    [Serializable]
    public sealed class SetTrackLockCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setTrackLock";

        [SerializeField] private List<TrackId> m_Tracks = new List<TrackId>();
        [SerializeField] private List<bool> m_Before = new List<bool>();
        [SerializeField] private bool m_After;

        /// <summary>tracks のロックを locked にする（前の状態はドキュメントから取る）。</summary>
        public SetTrackLockCommand(IReadOnlyClipDocument document, IEnumerable<TrackId> tracks, bool locked, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (tracks == null) throw new ArgumentNullException(nameof(tracks));
            foreach (var id in tracks)
            {
                if (!document.TryGetTrack(id, out var t)) throw new KeyNotFoundException($"Track {id} not found.");
                m_Tracks.Add(id);
                m_Before.Add(t.Locked);
            }
            m_After = locked;
        }

        public override void Apply(IDocumentMutationContext ctx)
        {
            foreach (var id in m_Tracks) ctx.SetTrackLocked(id, m_After);
        }

        public override void Revert(IDocumentMutationContext ctx)
        {
            for (int i = m_Tracks.Count - 1; i >= 0; i--) ctx.SetTrackLocked(m_Tracks[i], m_Before[i]);
        }

        public override long EstimatedBytes => 64 + m_Tracks.Count * 8L;
    }
}
