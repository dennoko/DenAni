using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// IDocumentMutationContext の実装。変更を ChangeSet に記録し、途中で例外が起きたときのために
    /// 取り消し手順（ロールバックのログ）も記録する。渡された値（カーブ、トラック、拡張）はコピーして保持するので、
    /// コマンドが持つ前後の状態がドキュメント側の変更で壊れることはない。
    /// </summary>
    public sealed class DocumentMutationContext : IDocumentMutationContext
    {
        private readonly ClipDocument m_Document;
        private readonly List<Action> m_Rollback = new List<Action>();
        private readonly HashSet<string> m_SnapshottedExtensions = new HashSet<string>(StringComparer.Ordinal);

        public DocumentMutationContext(ClipDocument document)
        {
            m_Document = document ?? throw new ArgumentNullException(nameof(document));
        }

        public IReadOnlyClipDocument Document => m_Document;

        /// <summary>これまでに記録した変更。</summary>
        public ChangeSet Changes { get; } = new ChangeSet();

        /// <summary>記録した変更をすべて元に戻す（例外の後始末用）。ChangeSet はそのまま残る。</summary>
        public void Rollback()
        {
            for (int i = m_Rollback.Count - 1; i >= 0; i--)
            {
                try { m_Rollback[i](); }
                catch (Exception e) { Debug.LogException(e); }
            }
            m_Rollback.Clear();
        }

        /// <summary>ロールバックのログを捨てる（成功した後に呼ぶ）。</summary>
        public void Commit() => m_Rollback.Clear();

        private Track RequireTrack(TrackId id)
        {
            if (!m_Document.TryGetMutableTrack(id, out var track)) throw new KeyNotFoundException($"Track {id} not found.");
            return track;
        }

        public void SetKeys(TrackId id, IReadOnlyList<Key> keys)
        {
            var track = RequireTrack(id);
            var before = track.Curve.ToArray();
            m_Document.SetKeys(id, keys ?? Array.Empty<Key>());
            m_Rollback.Add(() => m_Document.SetKeys(id, before));
            Changes.RecordKeysChanged(id, track.Channel);
        }

        public void SetWrapModes(TrackId id, WrapMode preWrap, WrapMode postWrap)
        {
            var track = RequireTrack(id);
            var pre = track.Curve.PreWrapMode;
            var post = track.Curve.PostWrapMode;
            m_Document.SetWrapModes(id, preWrap, postWrap);
            m_Rollback.Add(() => m_Document.SetWrapModes(id, pre, post));
            Changes.RecordKeysChanged(id, track.Channel);
        }

        public TrackId AddTrack(ChannelId channel, Curve curve, TrackGroupId? group = null)
        {
            var track = m_Document.AddTrack(channel, curve != null ? curve.Clone() : new Curve(), group ?? default);
            var id = track.Id;
            m_Rollback.Add(() => m_Document.RemoveTrack(id, out _));
            Changes.RecordTrackAdded(id, channel);
            return id;
        }

        public void InsertTrack(int index, Track track)
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            var copy = track.Clone();
            m_Document.InsertTrack(index, copy);
            var id = copy.Id;
            m_Rollback.Add(() => m_Document.RemoveTrack(id, out _));
            Changes.RecordTrackAdded(id, copy.Channel);
        }

        public RemovedTrack RemoveTrack(TrackId id)
        {
            var removed = m_Document.RemoveTrack(id, out int index);
            m_Rollback.Add(() => m_Document.InsertTrack(index, removed));
            Changes.RecordTrackRemoved(id, removed.Channel);
            return new RemovedTrack(removed.Clone(), index);
        }

        public void SetTrackLocked(TrackId id, bool locked)
        {
            var track = RequireTrack(id);
            bool before = track.Locked;
            m_Document.SetTrackLocked(id, locked);
            m_Rollback.Add(() => m_Document.SetTrackLocked(id, before));
            Changes.RecordFlagsChanged(id);
        }

        public void SetLength(int frames)
        {
            int before = m_Document.LengthFrames;
            m_Document.SetLength(frames);
            m_Rollback.Add(() => m_Document.SetLength(before));
            Changes.RecordLengthChanged();
        }

        public void SetMarkers(IReadOnlyList<RangeMarker> markers)
        {
            var before = new List<RangeMarker>(m_Document.Markers);
            m_Document.SetMarkers(markers);
            m_Rollback.Add(() => m_Document.SetMarkers(before));
            Changes.RecordMarkersChanged();
        }

        public void SetEvents(IReadOnlyList<AnimationEventData> events)
        {
            var before = new List<AnimationEventData>(m_Document.Events);
            m_Document.SetEvents(events);
            m_Rollback.Add(() => m_Document.SetEvents(before));
            Changes.RecordEventsChanged();
        }

        public void SetSettings(ClipSettingsData settings)
        {
            var before = m_Document.Settings;
            m_Document.SetSettings(settings);
            m_Rollback.Add(() => m_Document.SetSettings(before));
            Changes.RecordSettingsChanged();
        }

        public T GetExtension<T>() where T : class, IDocumentExtension
        {
            var ext = m_Document.GetExtension<T>();
            if (ext != null) PrepareExtensionForMutation(ext);
            return ext;
        }

        public IDocumentExtension GetExtension(string typeId)
        {
            var ext = m_Document.GetExtension(typeId);
            if (ext != null) PrepareExtensionForMutation(ext);
            return ext;
        }

        private void PrepareExtensionForMutation(IDocumentExtension ext)
        {
            string typeId = ext.TypeId;
            if (m_SnapshottedExtensions.Add(typeId))
            {
                var snapshot = ext.CloneDeep();
                m_Rollback.Add(() => m_Document.SetExtension(snapshot));
            }
            m_Document.Touch();
            Changes.RecordExtensionChanged(typeId);
        }

        public void SetExtension(string typeId, IDocumentExtension extension)
        {
            if (string.IsNullOrEmpty(typeId)) throw new ArgumentException("typeId must not be empty.", nameof(typeId));
            if (extension != null && !string.Equals(extension.TypeId, typeId, StringComparison.Ordinal))
                throw new ArgumentException($"Extension TypeId '{extension.TypeId}' does not match '{typeId}'.", nameof(extension));

            var before = m_Document.GetExtension(typeId);
            if (extension == null) m_Document.RemoveExtension(typeId);
            else m_Document.SetExtension(extension.CloneDeep());

            m_Rollback.Add(() =>
            {
                if (before == null) m_Document.RemoveExtension(typeId);
                else m_Document.SetExtension(before);
            });
            Changes.RecordExtensionChanged(typeId);
        }
    }
}
