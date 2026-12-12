using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>
    /// 編集モデル（唯一の正）。アバター、プレビュー用クリップ、.anim はすべてここから DocumentCompiler で導出する。
    /// <para>
    /// 公開の変更メソッドは、ClipReader などによる「構築」と、コマンドの実行（DocumentMutationContext）のためにある。
    /// セッション中は <see cref="IReadOnlyClipDocument"/> として公開し、変更は必ずコマンドを通すこと。
    /// </para>
    /// 1 つの ChannelId に対してトラックは 1 本まで。グループはトラックから導出する。
    /// </summary>
    [Serializable]
    public sealed class ClipDocument : IReadOnlyClipDocument, ISerializationCallbackReceiver
    {
        /// <summary>新規クリップの既定のフレームレート（D-17）。</summary>
        public const float DefaultFrameRate = 60f;

        [SerializeField] private string m_TargetGuid = string.Empty;
        [SerializeField] private string m_OriginGuid = string.Empty;
        [SerializeField] private string m_Name = string.Empty;
        [SerializeField] private float m_FrameRate = DefaultFrameRate;
        [SerializeField] private int m_LengthFrames = 60;
        [SerializeField] private ClipSettingsData m_Settings = ClipSettingsData.Default;
        [SerializeField] private List<AnimationEventData> m_Events = new List<AnimationEventData>();
        [SerializeField] private List<Track> m_Tracks = new List<Track>();
        [SerializeField] private List<RangeMarker> m_Markers = new List<RangeMarker>();
        [SerializeReference] private List<IDocumentExtension> m_Extensions = new List<IDocumentExtension>();
        [SerializeField] private List<ObjectReferenceTrack> m_ObjectReferenceTracks = new List<ObjectReferenceTrack>();
        [SerializeField] private int m_NextTrackId = 1;

        [NonSerialized] private Dictionary<TrackId, Track> m_ById;
        [NonSerialized] private Dictionary<ChannelId, Track> m_ByChannel;
        [NonSerialized] private Dictionary<TrackId, int> m_IndexOf;
        [NonSerialized] private List<TrackGroup> m_Groups;
        [NonSerialized] private Dictionary<TrackGroupId, TrackGroup> m_GroupById;
        [NonSerialized] private Dictionary<TrackId, TrackGroup> m_GroupOfTrack;
        [NonSerialized] private long m_Revision;

        public ClipDocument() { }

        /// <summary>フレームレートと長さを指定して作る。</summary>
        public ClipDocument(float frameRate, int lengthFrames)
        {
            SetFrameRate(frameRate);
            SetLength(lengthFrames);
        }

        // ---- 読み取り ----

        public string TargetGuid { get => m_TargetGuid ?? string.Empty; set { m_TargetGuid = value ?? string.Empty; Touch(); } }
        public string OriginGuid { get => m_OriginGuid ?? string.Empty; set { m_OriginGuid = value ?? string.Empty; Touch(); } }
        public string Name { get => m_Name ?? string.Empty; set { m_Name = value ?? string.Empty; Touch(); } }
        public float FrameRate => m_FrameRate;
        public int LengthFrames => m_LengthFrames;
        public float LengthSeconds => FrameMath.FrameToTime(m_LengthFrames, m_FrameRate);
        public ClipSettingsData Settings => m_Settings;
        public IReadOnlyList<AnimationEventData> Events => m_Events;
        /// <summary>トラック（変更可能な型。セッション中は IReadOnlyClipDocument.Tracks を使う）。</summary>
        public IReadOnlyList<Track> MutableTracks => m_Tracks;
        public IReadOnlyList<IReadOnlyTrack> Tracks => m_Tracks;
        public IReadOnlyList<RangeMarker> Markers => m_Markers;
        public IReadOnlyList<IDocumentExtension> Extensions => m_Extensions;
        public IReadOnlyList<ObjectReferenceTrack> ObjectReferenceTracks => m_ObjectReferenceTracks;
        public long Revision => m_Revision;
        /// <summary>次に割り当てるトラック ID の値。</summary>
        public int NextTrackIdValue => m_NextTrackId;

        public IReadOnlyList<TrackGroup> Groups
        {
            get
            {
                EnsureGroups();
                return m_Groups;
            }
        }

        public bool TryGetTrack(TrackId id, out IReadOnlyTrack track)
        {
            bool ok = TryGetMutableTrack(id, out var t);
            track = t;
            return ok;
        }

        /// <summary>変更可能なトラックを得る（コマンドの実装と構築用）。</summary>
        public bool TryGetMutableTrack(TrackId id, out Track track)
        {
            EnsureIndex();
            return m_ById.TryGetValue(id, out track);
        }

        public bool TryGetTrackByChannel(ChannelId channel, out IReadOnlyTrack track)
        {
            EnsureIndex();
            bool ok = m_ByChannel.TryGetValue(channel, out var t);
            track = t;
            return ok;
        }

        public bool ContainsChannel(ChannelId channel)
        {
            EnsureIndex();
            return m_ByChannel.ContainsKey(channel);
        }

        public int IndexOfTrack(TrackId id)
        {
            EnsureIndex();
            return m_IndexOf.TryGetValue(id, out int i) ? i : -1;
        }

        public bool TryGetGroup(TrackGroupId id, out TrackGroup group)
        {
            EnsureGroups();
            return m_GroupById.TryGetValue(id, out group);
        }

        public TrackGroup GetGroupOf(TrackId id)
        {
            EnsureGroups();
            return m_GroupOfTrack.TryGetValue(id, out var g) ? g : null;
        }

        public IDocumentExtension GetExtension(string typeId)
        {
            if (typeId == null) return null;
            foreach (var e in m_Extensions)
                if (e != null && string.Equals(e.TypeId, typeId, StringComparison.Ordinal)) return e;
            return null;
        }

        public T GetExtension<T>() where T : class, IDocumentExtension
        {
            foreach (var e in m_Extensions)
                if (e is T t) return t;
            return null;
        }

        // ---- 変更（構築とコマンド用） ----

        /// <summary>フレームレートを設定する（キーの時刻は変えない）。</summary>
        public void SetFrameRate(float frameRate)
        {
            if (!(frameRate > 0f) || float.IsInfinity(frameRate)) throw new ArgumentOutOfRangeException(nameof(frameRate));
            m_FrameRate = frameRate;
            Touch();
        }

        /// <summary>長さ（終端フレーム）を設定する。0 以上。</summary>
        public void SetLength(int lengthFrames)
        {
            if (lengthFrames < 0) throw new ArgumentOutOfRangeException(nameof(lengthFrames));
            m_LengthFrames = lengthFrames;
            Touch();
        }

        public void SetSettings(ClipSettingsData settings)
        {
            m_Settings = settings;
            Touch();
        }

        public void SetEvents(IEnumerable<AnimationEventData> events)
        {
            m_Events.Clear();
            if (events != null) m_Events.AddRange(events);
            m_Events.Sort((a, b) => a.time.CompareTo(b.time));
            Touch();
        }

        public void SetMarkers(IEnumerable<RangeMarker> markers)
        {
            m_Markers.Clear();
            if (markers != null)
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var m in markers)
                {
                    if (m == null) throw new ArgumentException("Marker must not be null.", nameof(markers));
                    if (!ids.Add(m.Id)) throw new ArgumentException($"Duplicate marker id '{m.Id}'.", nameof(markers));
                    m_Markers.Add(m);
                }
            }
            Touch();
        }

        public void SetObjectReferenceTracks(IEnumerable<ObjectReferenceTrack> tracks)
        {
            m_ObjectReferenceTracks.Clear();
            if (tracks != null)
                foreach (var t in tracks) if (t != null) m_ObjectReferenceTracks.Add(t);
            Touch();
        }

        /// <summary>新しいトラック ID を割り当てる。</summary>
        public TrackId AllocateTrackId()
        {
            EnsureIndex();
            var id = new TrackId(m_NextTrackId++);
            return id;
        }

        /// <summary>
        /// トラックを末尾に追加する。同じチャンネルのトラックがあれば InvalidOperationException。
        /// curve はそのまま保持する（コピーしない）。
        /// </summary>
        public Track AddTrack(ChannelId channel, Curve curve, TrackGroupId customGroup = default)
        {
            if (!channel.IsValid) throw new ArgumentException("Invalid channel.", nameof(channel));
            EnsureIndex();
            if (m_ByChannel.ContainsKey(channel)) throw new InvalidOperationException($"Track for channel {channel} already exists.");
            var track = new Track(AllocateTrackId(), channel, curve) { CustomGroup = customGroup };
            InsertTrackInternal(m_Tracks.Count, track);
            return track;
        }

        /// <summary>
        /// 完成したトラック（ID 付き）を index の位置に挿入する。ID かチャンネルが重複すれば InvalidOperationException。
        /// Undo / Redo とジャーナルからの復元で使う。
        /// </summary>
        public void InsertTrack(int index, Track track)
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            EnsureIndex();
            if (index < 0 || index > m_Tracks.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (m_ById.ContainsKey(track.Id)) throw new InvalidOperationException($"Track {track.Id} already exists.");
            if (m_ByChannel.ContainsKey(track.Channel)) throw new InvalidOperationException($"Track for channel {track.Channel} already exists.");
            if (track.Id.Value >= m_NextTrackId) m_NextTrackId = track.Id.Value + 1;
            InsertTrackInternal(index, track);
        }

        private void InsertTrackInternal(int index, Track track)
        {
            m_Tracks.Insert(index, track);
            InvalidateIndex();
            Touch();
        }

        /// <summary>トラックを削除する。無ければ KeyNotFoundException。削除したトラックと元の位置を返す。</summary>
        public Track RemoveTrack(TrackId id, out int index)
        {
            index = IndexOfTrack(id);
            if (index < 0) throw new KeyNotFoundException($"Track {id} not found.");
            var track = m_Tracks[index];
            m_Tracks.RemoveAt(index);
            InvalidateIndex();
            Touch();
            return track;
        }

        /// <summary>トラックのキーを置き換える（時刻で安定ソートする）。</summary>
        public void SetKeys(TrackId id, IEnumerable<Key> keys)
        {
            if (!TryGetMutableTrack(id, out var track)) throw new KeyNotFoundException($"Track {id} not found.");
            track.Curve.SetKeys(keys);
            Touch();
        }

        /// <summary>トラックのラップモードを設定する。</summary>
        public void SetWrapModes(TrackId id, WrapMode pre, WrapMode post)
        {
            if (!TryGetMutableTrack(id, out var track)) throw new KeyNotFoundException($"Track {id} not found.");
            track.Curve.PreWrapMode = pre;
            track.Curve.PostWrapMode = post;
            Touch();
        }

        /// <summary>トラックのキー増加防止ロックを設定する。</summary>
        public void SetTrackLocked(TrackId id, bool locked)
        {
            if (!TryGetMutableTrack(id, out var track)) throw new KeyNotFoundException($"Track {id} not found.");
            track.Locked = locked;
            Touch();
        }

        /// <summary>拡張を追加する（typeId の順に並ぶ）。同じ typeId があれば置き換えて、古いものを返す。</summary>
        public IDocumentExtension SetExtension(IDocumentExtension extension)
        {
            if (extension == null) throw new ArgumentNullException(nameof(extension));
            if (string.IsNullOrEmpty(extension.TypeId)) throw new ArgumentException("Extension TypeId must not be empty.", nameof(extension));
            for (int i = 0; i < m_Extensions.Count; i++)
            {
                if (m_Extensions[i] != null && string.Equals(m_Extensions[i].TypeId, extension.TypeId, StringComparison.Ordinal))
                {
                    var old = m_Extensions[i];
                    m_Extensions[i] = extension;
                    Touch();
                    return old;
                }
            }
            // typeId の順に保つ（履歴に依らず順序を決定的にするため）
            int insertAt = 0;
            while (insertAt < m_Extensions.Count &&
                   (m_Extensions[insertAt] == null || string.CompareOrdinal(m_Extensions[insertAt].TypeId, extension.TypeId) < 0))
                insertAt++;
            m_Extensions.Insert(insertAt, extension);
            Touch();
            return null;
        }

        /// <summary>拡張を削除する。削除したものを返す（無ければ null）。</summary>
        public IDocumentExtension RemoveExtension(string typeId)
        {
            for (int i = 0; i < m_Extensions.Count; i++)
            {
                if (m_Extensions[i] != null && string.Equals(m_Extensions[i].TypeId, typeId, StringComparison.Ordinal))
                {
                    var old = m_Extensions[i];
                    m_Extensions.RemoveAt(i);
                    Touch();
                    return old;
                }
            }
            return null;
        }

        /// <summary>トラック以外の変更（拡張データの内部変更など）を世代番号に反映する。</summary>
        public void Touch() => m_Revision++;

        // ---- 複製と比較 ----

        public ClipDocument Clone()
        {
            var c = new ClipDocument
            {
                m_TargetGuid = TargetGuid,
                m_OriginGuid = OriginGuid,
                m_Name = Name,
                m_FrameRate = m_FrameRate,
                m_LengthFrames = m_LengthFrames,
                m_Settings = m_Settings,
                m_NextTrackId = m_NextTrackId,
            };
            c.m_Events.AddRange(m_Events);
            foreach (var t in m_Tracks) c.m_Tracks.Add(t.Clone());
            c.m_Markers.AddRange(m_Markers); // RangeMarker は不変
            foreach (var e in m_Extensions) if (e != null) c.m_Extensions.Add(e.CloneDeep());
            foreach (var o in m_ObjectReferenceTracks) c.m_ObjectReferenceTracks.Add(o.Clone());
            return c;
        }

        /// <summary>
        /// 内容が一致するか（テストと検証用）。拡張は typeId、SchemaVersion、ToJson の一致で比べる。Revision は比べない。
        /// </summary>
        public bool ContentEquals(IReadOnlyClipDocument other) => ContentEquals(other, out _);

        /// <summary>内容が一致するか。違いがあれば最初の違いの説明を返す。</summary>
        public bool ContentEquals(IReadOnlyClipDocument other, out string difference)
        {
            difference = null;
            if (other == null) { difference = "other is null"; return false; }
            if (TargetGuid != other.TargetGuid || OriginGuid != other.OriginGuid || Name != other.Name) { difference = "header"; return false; }
            if (!m_FrameRate.Equals(other.FrameRate)) { difference = "frameRate"; return false; }
            if (m_LengthFrames != other.LengthFrames) { difference = "length"; return false; }
            if (!m_Settings.Equals(other.Settings)) { difference = "settings"; return false; }
            if (m_Events.Count != other.Events.Count) { difference = "events.count"; return false; }
            for (int i = 0; i < m_Events.Count; i++) if (!m_Events[i].Equals(other.Events[i])) { difference = $"events[{i}]"; return false; }
            if (m_Tracks.Count != other.Tracks.Count) { difference = "tracks.count"; return false; }
            for (int i = 0; i < m_Tracks.Count; i++)
                if (!m_Tracks[i].ContentEquals(other.Tracks[i])) { difference = $"tracks[{i}] ({m_Tracks[i].Channel})"; return false; }
            if (m_Markers.Count != other.Markers.Count) { difference = "markers.count"; return false; }
            for (int i = 0; i < m_Markers.Count; i++) if (!m_Markers[i].ContentEquals(other.Markers[i])) { difference = $"markers[{i}]"; return false; }
            if (m_Extensions.Count != other.Extensions.Count) { difference = "extensions.count"; return false; }
            for (int i = 0; i < m_Extensions.Count; i++)
            {
                var a = m_Extensions[i];
                var b = other.Extensions[i];
                if (a == null || b == null)
                {
                    if (a != b) { difference = $"extensions[{i}]"; return false; }
                    continue;
                }
                if (a.TypeId != b.TypeId || a.SchemaVersion != b.SchemaVersion || a.ToJson() != b.ToJson()) { difference = $"extensions[{i}] ({a.TypeId})"; return false; }
            }
            return true;
        }

        // ---- 索引 ----

        private void InvalidateIndex()
        {
            m_ById = null;
            m_ByChannel = null;
            m_IndexOf = null;
            m_Groups = null;
            m_GroupById = null;
            m_GroupOfTrack = null;
        }

        private void EnsureIndex()
        {
            if (m_ById != null) return;
            m_ById = new Dictionary<TrackId, Track>(m_Tracks.Count);
            m_ByChannel = new Dictionary<ChannelId, Track>(m_Tracks.Count);
            m_IndexOf = new Dictionary<TrackId, int>(m_Tracks.Count);
            int maxId = 0;
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                var t = m_Tracks[i];
                if (t == null) continue;
                m_ById[t.Id] = t;
                m_ByChannel[t.Channel] = t;
                m_IndexOf[t.Id] = i;
                if (t.Id.Value > maxId) maxId = t.Id.Value;
            }
            if (m_NextTrackId <= maxId) m_NextTrackId = maxId + 1;
        }

        private void EnsureGroups()
        {
            if (m_Groups != null) return;
            EnsureIndex();
            var members = new Dictionary<TrackGroupId, List<(int order, TrackId id)>>();
            var kinds = new Dictionary<TrackGroupId, TrackGroupKind>();
            for (int i = 0; i < m_Tracks.Count; i++)
            {
                var t = m_Tracks[i];
                if (t == null) continue;
                TrackGroupId gid;
                TrackGroupKind kind;
                int order;
                if (t.CustomGroup.IsValid)
                {
                    gid = t.CustomGroup;
                    kind = TrackGroupKind.Custom;
                    order = i;
                }
                else if (TrackGroupRules.TryClassify(t.Channel, out gid, out kind, out int slot))
                {
                    order = slot;
                }
                else continue;

                if (!members.TryGetValue(gid, out var list))
                {
                    list = new List<(int, TrackId)>();
                    members[gid] = list;
                    kinds[gid] = kind;
                }
                list.Add((order, t.Id));
            }

            var ids = new List<TrackGroupId>(members.Keys);
            ids.Sort();
            m_Groups = new List<TrackGroup>(ids.Count);
            m_GroupById = new Dictionary<TrackGroupId, TrackGroup>(ids.Count);
            m_GroupOfTrack = new Dictionary<TrackId, TrackGroup>();
            foreach (var gid in ids)
            {
                var list = members[gid];
                list.Sort((a, b) => a.order.CompareTo(b.order));
                var ordered = new List<TrackId>(list.Count);
                foreach (var m in list) ordered.Add(m.id);
                var g = new TrackGroup(gid, kinds[gid], ordered);
                m_Groups.Add(g);
                m_GroupById[gid] = g;
                foreach (var m in ordered) m_GroupOfTrack[m] = g;
            }
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            InvalidateIndex();
            if (m_Events == null) m_Events = new List<AnimationEventData>();
            if (m_Tracks == null) m_Tracks = new List<Track>();
            if (m_Markers == null) m_Markers = new List<RangeMarker>();
            if (m_Extensions == null) m_Extensions = new List<IDocumentExtension>();
            if (m_ObjectReferenceTracks == null) m_ObjectReferenceTracks = new List<ObjectReferenceTrack>();
        }
    }
}
