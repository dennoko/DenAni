using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// 1 本以上のトラックのキー集合を、前の状態から後の状態へ置き換えるコマンド。
    /// 同じ操作 ID の連続したコマンドは 1 件にまとめる（最初の「前」と最後の「後」を残す）。
    /// </summary>
    [Serializable]
    public sealed class SetKeysCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setKeys";

        /// <summary>1 本のトラックの前後のキー。</summary>
        [Serializable]
        public sealed class TrackChange
        {
            [SerializeField] private TrackId m_Track;
            [SerializeField] private Key[] m_Before;
            [SerializeField] private Key[] m_After;

            public TrackChange(TrackId track, Key[] before, Key[] after)
            {
                m_Track = track;
                m_Before = before ?? Array.Empty<Key>();
                m_After = after ?? Array.Empty<Key>();
            }

            public TrackId Track => m_Track;
            public IReadOnlyList<Key> Before => m_Before ?? Array.Empty<Key>();
            public IReadOnlyList<Key> After => m_After ?? Array.Empty<Key>();
            internal void SetAfter(Key[] after) => m_After = after ?? Array.Empty<Key>();
        }

        [SerializeField] private List<TrackChange> m_Changes = new List<TrackChange>();

        public SetKeysCommand(string labelKey = DefaultLabelKey, string interactionId = null)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
        }

        /// <summary>1 本のトラックのキーを after に置き換えるコマンドを作る（前の状態はドキュメントから取る）。</summary>
        public static SetKeysCommand Create(IReadOnlyClipDocument document, TrackId track, IEnumerable<Key> after, string interactionId = null, string labelKey = DefaultLabelKey)
        {
            var cmd = new SetKeysCommand(labelKey, interactionId);
            cmd.Add(document, track, after);
            return cmd;
        }

        public IReadOnlyList<TrackChange> Changes => m_Changes;
        public bool IsEmpty => m_Changes.Count == 0;

        /// <summary>トラックの変更を加える（前の状態はドキュメントから取る）。トラックが無ければ KeyNotFoundException。</summary>
        public SetKeysCommand Add(IReadOnlyClipDocument document, TrackId track, IEnumerable<Key> after)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (!document.TryGetTrack(track, out var t)) throw new KeyNotFoundException($"Track {track} not found.");
            return Add(track, t.Curve.ToArray(), after);
        }

        /// <summary>トラックの変更を加える。同じトラックが既にあれば、「後」だけを置き換える。</summary>
        public SetKeysCommand Add(TrackId track, IEnumerable<Key> before, IEnumerable<Key> after)
        {
            if (!track.IsValid) throw new ArgumentException("Invalid track id.", nameof(track));
            var afterArray = SortedCopy(after);
            foreach (var c in m_Changes)
            {
                if (c.Track == track)
                {
                    c.SetAfter(afterArray);
                    return this;
                }
            }
            m_Changes.Add(new TrackChange(track, SortedCopy(before), afterArray));
            return this;
        }

        public override void Apply(IDocumentMutationContext ctx)
        {
            foreach (var c in m_Changes) ctx.SetKeys(c.Track, c.After);
        }

        public override void Revert(IDocumentMutationContext ctx)
        {
            for (int i = m_Changes.Count - 1; i >= 0; i--) ctx.SetKeys(m_Changes[i].Track, m_Changes[i].Before);
        }

        protected override bool TryMergeCore(DocumentCommandBase next)
        {
            if (!(next is SetKeysCommand other)) return false;
            MergeFrom(other);
            return true;
        }

        /// <summary>子としては、next のトラックがすべて自分に含まれるときだけまとめる（新しいトラックの追加との順序を壊さないため）。</summary>
        protected internal override bool TryMergeAsChild(DocumentCommandBase next)
        {
            if (!(next is SetKeysCommand other)) return false;
            foreach (var oc in other.m_Changes)
            {
                bool found = false;
                foreach (var c in m_Changes) if (c.Track == oc.Track) { found = true; break; }
                if (!found) return false;
            }
            MergeFrom(other);
            return true;
        }

        private void MergeFrom(SetKeysCommand other)
        {
            foreach (var oc in other.m_Changes)
            {
                TrackChange mine = null;
                foreach (var c in m_Changes) if (c.Track == oc.Track) { mine = c; break; }
                if (mine != null) mine.SetAfter(ToArray(oc.After));
                else m_Changes.Add(new TrackChange(oc.Track, ToArray(oc.Before), ToArray(oc.After)));
            }
        }

        public override long EstimatedBytes
        {
            get
            {
                long sum = 64;
                foreach (var c in m_Changes) sum += 48 + (long)(c.Before.Count + c.After.Count) * Key.EstimatedSize;
                return sum;
            }
        }

        private static Key[] SortedCopy(IEnumerable<Key> keys)
        {
            if (keys == null) return Array.Empty<Key>();
            var c = new Curve(keys); // 時刻で安定ソート
            return c.ToArray();
        }

        private static Key[] ToArray(IReadOnlyList<Key> keys)
        {
            var a = new Key[keys.Count];
            for (int i = 0; i < a.Length; i++) a[i] = keys[i];
            return a;
        }
    }
}
