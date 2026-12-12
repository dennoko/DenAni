using System;
using System.Collections.Generic;
using System.Globalization;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Serialization
{
    /// <summary>ジャーナルからの復元の結果。</summary>
    public sealed class JournalRestoreResult
    {
        internal JournalRestoreResult() { }

        public bool Success { get; internal set; }
        /// <summary>失敗したときの理由。</summary>
        public string Error { get; internal set; }
        public ClipDocument Document { get; internal set; }
        /// <summary>仮ポーズ。</summary>
        public ChannelValues Pending { get; internal set; }
        public AvatarRefDto Avatar { get; internal set; }
        public string SessionId { get; internal set; }
        public string SavedAtUtc { get; internal set; }
        /// <summary>読み飛ばした項目などの警告。</summary>
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// ClipDocument（と仮ポーズ、拡張）⇔ ジャーナルの DTO の変換。復元は例外を外に出さず、壊れた項目は読み飛ばして警告する。
    /// ObjectReference カーブ、イベントのオブジェクト参照、加算の参照ポーズのクリップは保存しない（元のアセットに残っている）。
    /// </summary>
    public static class JournalConverter
    {
        private const int kFinite = 0, kPosInf = 1, kNegInf = 2, kNaN = 3;

        /// <summary>ジャーナルを作る。</summary>
        public static RecoveryJournalDto CreateJournal(IReadOnlyClipDocument document, IReadOnlyChannelValues pending,
            AvatarRefDto avatar = null, string sessionId = null, DateTime? savedAtUtc = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var dto = new RecoveryJournalDto
            {
                schemaVersion = RecoveryJournalDto.CurrentSchemaVersion,
                appVersion = DenAniInfo.Version,
                unityVersion = Application.unityVersion,
                savedAtUtc = (savedAtUtc ?? DateTime.UtcNow).ToString("o", CultureInfo.InvariantCulture),
                sessionId = sessionId ?? string.Empty,
                avatar = avatar ?? new AvatarRefDto(),
                document = ToDto(document),
            };
            if (pending != null)
            {
                var list = new List<KeyValuePair<ChannelId, float>>(pending);
                list.Sort((a, b) => a.Key.CompareTo(b.Key));
                foreach (var kv in list) dto.pending.Add(new OverrideDto { channel = kv.Key.ToStableString(), value = kv.Value });
            }
            foreach (var ext in document.Extensions)
            {
                if (ext == null) continue;
                dto.extensions.Add(new ExtensionDto { typeId = ext.TypeId, version = ext.SchemaVersion, json = ext.ToJson() ?? string.Empty });
            }
            return dto;
        }

        /// <summary>ドキュメントを DTO にする（拡張は含まない。拡張は RecoveryJournalDto.extensions に入る）。</summary>
        public static DocumentDto ToDto(IReadOnlyClipDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var d = new DocumentDto
            {
                targetGuid = document.TargetGuid,
                originGuid = document.OriginGuid,
                name = document.Name,
                frameRate = document.FrameRate,
                lengthFrames = document.LengthFrames,
                nextTrackId = document is ClipDocument cd ? cd.NextTrackIdValue : 0,
                settings = ToDto(document.Settings),
            };
            foreach (var t in document.Tracks)
            {
                var td = new TrackDto
                {
                    id = t.Id.Value,
                    channel = t.Channel.ToStableString(),
                    locked = t.Locked,
                    passthrough = t.Passthrough,
                    group = t.CustomGroup.Value,
                    preWrap = (int)t.Curve.PreWrapMode,
                    postWrap = (int)t.Curve.PostWrapMode,
                };
                foreach (var k in t.Curve.Keys) td.keys.Add(ToDto(k));
                d.tracks.Add(td);
            }
            foreach (var m in document.Markers)
            {
                var md = new MarkerDto { id = m.Id, start = m.StartTime, end = m.EndTime, tag = m.Tag };
                foreach (var id in m.TrackIds) md.tracks.Add(id.Value);
                d.markers.Add(md);
            }
            foreach (var e in document.Events)
            {
                d.events.Add(new EventDto
                {
                    time = e.time,
                    functionName = e.functionName ?? string.Empty,
                    floatParameter = e.floatParameter,
                    intParameter = e.intParameter,
                    stringParameter = e.stringParameter ?? string.Empty,
                    messageOptions = e.messageOptions,
                });
            }
            return d;
        }

        public static ClipSettingsDto ToDto(ClipSettingsData s) => new ClipSettingsDto
        {
            loopTime = s.loopTime, loopBlend = s.loopBlend, cycleOffset = s.cycleOffset, startTime = s.startTime, stopTime = s.stopTime,
            orientationOffsetY = s.orientationOffsetY, level = s.level, keepOriginalOrientation = s.keepOriginalOrientation,
            keepOriginalPositionY = s.keepOriginalPositionY, keepOriginalPositionXZ = s.keepOriginalPositionXZ, heightFromFeet = s.heightFromFeet,
            mirror = s.mirror, loopBlendOrientation = s.loopBlendOrientation, loopBlendPositionY = s.loopBlendPositionY,
            loopBlendPositionXZ = s.loopBlendPositionXZ, hasAdditiveReferencePose = s.hasAdditiveReferencePose,
            additiveReferencePoseTime = s.additiveReferencePoseTime, wrapMode = (int)s.wrapMode, legacy = s.legacy,
        };

        public static ClipSettingsData FromDto(ClipSettingsDto s)
        {
            if (s == null) return ClipSettingsData.Default;
            return new ClipSettingsData
            {
                loopTime = s.loopTime, loopBlend = s.loopBlend, cycleOffset = s.cycleOffset, startTime = s.startTime, stopTime = s.stopTime,
                orientationOffsetY = s.orientationOffsetY, level = s.level, keepOriginalOrientation = s.keepOriginalOrientation,
                keepOriginalPositionY = s.keepOriginalPositionY, keepOriginalPositionXZ = s.keepOriginalPositionXZ, heightFromFeet = s.heightFromFeet,
                mirror = s.mirror, loopBlendOrientation = s.loopBlendOrientation, loopBlendPositionY = s.loopBlendPositionY,
                loopBlendPositionXZ = s.loopBlendPositionXZ, hasAdditiveReferencePose = s.hasAdditiveReferencePose,
                additiveReferencePoseTime = s.additiveReferencePoseTime, wrapMode = (WrapMode)s.wrapMode, legacy = s.legacy,
            };
        }

        /// <summary>キーを DTO にする（∞ と NaN は nonFinite のビットで表す）。</summary>
        public static KeyDto ToDto(Key k)
        {
            int flags = 0;
            var dto = new KeyDto
            {
                t = Encode(k.Time, 0, ref flags),
                v = Encode(k.Value, 1, ref flags),
                i = Encode(k.InTangent, 2, ref flags),
                o = Encode(k.OutTangent, 3, ref flags),
                iw = Encode(k.InWeight, 4, ref flags),
                ow = Encode(k.OutWeight, 5, ref flags),
                wm = (int)k.WeightedMode,
                lm = (int)k.LeftTangentMode,
                rm = (int)k.RightTangentMode,
                broken = k.Broken,
                ek = (int)k.Ease.Kind,
                ex1 = k.Ease.X1,
                ey1 = k.Ease.Y1,
                ex2 = k.Ease.X2,
                ey2 = k.Ease.Y2,
            };
            dto.nonFinite = flags;
            return dto;
        }

        /// <summary>DTO からキーを作る。</summary>
        public static Key FromDto(KeyDto d)
        {
            if (d == null) throw new ArgumentNullException(nameof(d));
            var k = new Key(Decode(d.t, 0, d.nonFinite), Decode(d.v, 1, d.nonFinite), Decode(d.i, 2, d.nonFinite), Decode(d.o, 3, d.nonFinite),
                ToTangentMode(d.lm), ToTangentMode(d.rm), d.broken)
            {
                InWeight = Decode(d.iw, 4, d.nonFinite),
                OutWeight = Decode(d.ow, 5, d.nonFinite),
                WeightedMode = (WeightedMode)(d.wm & 3),
                Ease = d.ek == (int)EaseKind.None ? KeyEase.None : new KeyEase((EaseKind)d.ek, d.ex1, d.ey1, d.ex2, d.ey2),
            };
            return k;
        }

        private static TangentMode ToTangentMode(int v) => v >= 0 && v <= (int)TangentMode.ClampedAuto ? (TangentMode)v : TangentMode.Free;

        private static float Encode(float value, int field, ref int flags)
        {
            int code;
            if (float.IsNaN(value)) code = kNaN;
            else if (float.IsPositiveInfinity(value)) code = kPosInf;
            else if (float.IsNegativeInfinity(value)) code = kNegInf;
            else return value;
            flags |= code << (field * 2);
            return 0f;
        }

        private static float Decode(float value, int field, int flags)
        {
            switch ((flags >> (field * 2)) & 3)
            {
                case kPosInf: return float.PositiveInfinity;
                case kNegInf: return float.NegativeInfinity;
                case kNaN: return float.NaN;
                default: return value;
            }
        }

        /// <summary>
        /// ジャーナルから復元する。例外は外に出さない。壊れたトラック（解析できないチャンネル、重複）は読み飛ばして警告する。
        /// 知らない拡張は <see cref="UnknownDocumentExtension"/> として保持する。
        /// </summary>
        public static JournalRestoreResult Restore(RecoveryJournalDto dto, IExtensionTypeResolver resolver = null)
        {
            var result = new JournalRestoreResult();
            try
            {
                if (dto == null) { result.Error = "Journal is null."; return result; }
                if (dto.document == null) { result.Error = "Journal has no document."; return result; }
                resolver = resolver ?? ReflectionExtensionTypeResolver.Default;

                result.Document = RestoreDocument(dto.document, result.Warnings);
                result.Avatar = dto.avatar ?? new AvatarRefDto();
                result.SessionId = dto.sessionId ?? string.Empty;
                result.SavedAtUtc = dto.savedAtUtc ?? string.Empty;

                result.Pending = new ChannelValues();
                if (dto.pending != null)
                {
                    foreach (var o in dto.pending)
                    {
                        if (o == null || !ChannelId.TryParse(o.channel, out var ch)) { result.Warnings.Add($"Skipped pending override with invalid channel '{o?.channel}'."); continue; }
                        result.Pending.Set(ch, o.value);
                    }
                }

                if (dto.extensions != null)
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var e in dto.extensions)
                    {
                        if (e == null || string.IsNullOrEmpty(e.typeId)) { result.Warnings.Add("Skipped extension without typeId."); continue; }
                        if (!seen.Add(e.typeId)) { result.Warnings.Add($"Skipped duplicate extension '{e.typeId}'."); continue; }
                        var ext = ExtensionRestorer.Restore(e.typeId, e.version, e.json, resolver, out var warning);
                        if (warning != null) result.Warnings.Add(warning);
                        if (ext != null && ext.TypeId == e.typeId) result.Document.SetExtension(ext);
                        else if (ext != null) result.Warnings.Add($"Extension '{e.typeId}' restored with mismatched TypeId '{ext.TypeId}'; skipped.");
                    }
                }

                result.Success = true;
                return result;
            }
            catch (Exception e)
            {
                result.Success = false;
                result.Error = "Failed to restore journal: " + e.Message;
                result.Document = null;
                return result;
            }
        }

        private static ClipDocument RestoreDocument(DocumentDto d, List<string> warnings)
        {
            var doc = new ClipDocument();
            doc.TargetGuid = d.targetGuid;
            doc.OriginGuid = d.originGuid;
            doc.Name = d.name;
            if (d.frameRate > 0f && !float.IsInfinity(d.frameRate)) doc.SetFrameRate(d.frameRate);
            else { doc.SetFrameRate(ClipDocument.DefaultFrameRate); warnings.Add($"Invalid frame rate {d.frameRate}; using {ClipDocument.DefaultFrameRate}."); }
            if (d.lengthFrames >= 0) doc.SetLength(d.lengthFrames);
            else { doc.SetLength(0); warnings.Add($"Invalid length {d.lengthFrames}; using 0."); }
            doc.SetSettings(FromDto(d.settings));

            var idMap = new Dictionary<int, TrackId>();
            var usedIds = new HashSet<int>();
            int maxId = Math.Max(0, d.nextTrackId - 1);
            if (d.tracks != null)
            {
                foreach (var td in d.tracks) if (td != null && td.id > maxId) maxId = td.id;
                int nextFree = maxId + 1;
                foreach (var td in d.tracks)
                {
                    if (td == null) { warnings.Add("Skipped null track."); continue; }
                    if (!ChannelId.TryParse(td.channel, out var ch)) { warnings.Add($"Skipped track with invalid channel '{td.channel}'."); continue; }
                    if (doc.ContainsChannel(ch)) { warnings.Add($"Skipped duplicate track for channel '{td.channel}'."); continue; }

                    int idValue = td.id;
                    if (idValue <= 0 || usedIds.Contains(idValue))
                    {
                        warnings.Add($"Track '{td.channel}' had invalid or duplicate id {td.id}; reassigned {nextFree}.");
                        idValue = nextFree++;
                    }
                    usedIds.Add(idValue);
                    if (td.id > 0 && !idMap.ContainsKey(td.id)) idMap[td.id] = new TrackId(idValue);

                    var keys = new List<Key>();
                    if (td.keys != null)
                    {
                        foreach (var kd in td.keys)
                        {
                            if (kd == null) continue;
                            var k = FromDto(kd);
                            if (float.IsNaN(k.Time) || float.IsInfinity(k.Time)) { warnings.Add($"Skipped key with invalid time in '{td.channel}'."); continue; }
                            keys.Add(k);
                        }
                    }
                    var curve = new Curve(keys) { PreWrapMode = (WrapMode)td.preWrap, PostWrapMode = (WrapMode)td.postWrap };
                    var track = new Track(new TrackId(idValue), ch, curve)
                    {
                        Locked = td.locked,
                        Passthrough = td.passthrough,
                        CustomGroup = new TrackGroupId(td.group),
                    };
                    doc.InsertTrack(doc.Tracks.Count, track);
                }
            }

            if (d.markers != null)
            {
                var markers = new List<RangeMarker>();
                var markerIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var md in d.markers)
                {
                    if (md == null || float.IsNaN(md.start) || float.IsNaN(md.end)) { warnings.Add("Skipped invalid marker."); continue; }
                    var ids = new List<TrackId>();
                    if (md.tracks != null)
                        foreach (var raw in md.tracks)
                        {
                            if (idMap.TryGetValue(raw, out var mapped)) ids.Add(mapped);
                            else warnings.Add($"Marker '{md.id}' referenced missing track {raw}.");
                        }
                    // 対象のトラックがすべて消えたマーカーは「全トラック」に広がらないよう捨てる
                    if (md.tracks != null && md.tracks.Count > 0 && ids.Count == 0) { warnings.Add($"Skipped marker '{md.id}' whose tracks are all missing."); continue; }
                    var marker = new RangeMarker(md.id, md.start, md.end, md.tag, ids);
                    if (!markerIds.Add(marker.Id)) { warnings.Add($"Skipped duplicate marker id '{marker.Id}'."); continue; }
                    markers.Add(marker);
                }
                doc.SetMarkers(markers);
            }

            if (d.events != null)
            {
                var events = new List<AnimationEventData>();
                foreach (var ed in d.events)
                {
                    if (ed == null) continue;
                    events.Add(new AnimationEventData
                    {
                        time = ed.time,
                        functionName = ed.functionName ?? string.Empty,
                        floatParameter = ed.floatParameter,
                        intParameter = ed.intParameter,
                        stringParameter = ed.stringParameter ?? string.Empty,
                        messageOptions = ed.messageOptions,
                    });
                }
                doc.SetEvents(events);
            }
            return doc;
        }
    }
}
