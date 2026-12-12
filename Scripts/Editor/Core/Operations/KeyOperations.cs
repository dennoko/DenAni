using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>接線モードを設定する側。</summary>
    public enum TangentSide
    {
        Both = 0,
        Left = 1,
        Right = 2,
    }

    /// <summary>キーのクリップボード（チャンネルごとの相対時刻のキー）。</summary>
    public sealed class KeyClipboardData
    {
        internal KeyClipboardData(float frameRate, Dictionary<ChannelId, List<Key>> keys)
        {
            FrameRate = frameRate;
            Keys = keys;
        }

        /// <summary>コピー元の fps。</summary>
        public float FrameRate { get; }
        /// <summary>チャンネル → 先頭のキーを 0 とした相対時刻のキー。</summary>
        public IReadOnlyDictionary<ChannelId, List<Key>> Keys { get; }
        public int Count
        {
            get
            {
                int n = 0;
                foreach (var l in Keys.Values) n += l.Count;
                return n;
            }
        }
    }

    /// <summary>
    /// キー操作（P1-TL-04〜13、16）: 移動、拡大縮小、削除、複製、コピー＆ペースト、接線モード、Broken、フレームへスナップ、値の直接入力。
    /// どれもドキュメントを読んで差分を計算し、SetKeysCommand（必要なら AddTrackCommand との CompositeCommand）を返す。
    /// <list type="bullet">
    /// <item>新しい時刻にキーを作る操作は、ロック中のトラックでは拒否して警告する（P1-TL-13）</item>
    /// <item>Passthrough のトラックは変更しない</item>
    /// <item>移動先に別のキーがあれば、動かしたキーで置き換える</item>
    /// <item>変更したカーブは、Free 以外の接線を再計算する</item>
    /// </list>
    /// </summary>
    public static class KeyOperations
    {
        public const string MoveLabel = "cmd.moveKeys";
        public const string ScaleLabel = "cmd.scaleKeys";
        public const string DeleteLabel = "cmd.deleteKeys";
        public const string DuplicateLabel = "cmd.duplicateKeys";
        public const string PasteLabel = "cmd.pasteKeys";
        public const string TangentLabel = "cmd.setTangentMode";
        public const string BrokenLabel = "cmd.setBroken";
        public const string SnapLabel = "cmd.snapKeys";
        public const string ValueLabel = "cmd.setKeyValue";

        public const string LockedCode = CommitOverridesOperation.LockedCode;
        public const string PassthroughCode = CommitOverridesOperation.PassthroughCode;
        public const string NegativeTimeCode = "op.negativeTime";

        private static readonly KeyClipboardDataHolder s_Clipboard = new KeyClipboardDataHolder();

        private sealed class KeyClipboardDataHolder
        {
            public KeyClipboardData Data;
        }

        /// <summary>キーのクリップボード（無ければ null）。</summary>
        public static KeyClipboardData Clipboard => s_Clipboard.Data;

        // ---- 移動・拡大縮小・複製 ----

        /// <summary>キーを deltaFrames だけ動かす。</summary>
        public static OperationResult Move(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, int deltaFrames, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            float dt = FrameMath.FrameToTime(deltaFrames, document.FrameRate);
            return Retime(document, keys, t => t + dt, removeOriginals: true, MoveLabel, interactionId, deltaFrames == 0);
        }

        /// <summary>キーを pivotFrame を中心に factor 倍に拡大縮小する（新しい時刻はフレームにスナップする）。</summary>
        public static OperationResult Scale(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, int pivotFrame, float factor, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (!(factor > 0f) || float.IsInfinity(factor)) return OperationResult.Fail("op.invalidScale");
            float fps = document.FrameRate;
            float pivot = FrameMath.FrameToTime(pivotFrame, fps);
            return Retime(document, keys, t => FrameMath.SnapToFrame(pivot + (t - pivot) * factor, fps), removeOriginals: true, ScaleLabel, interactionId,
                Math.Abs(factor - 1f) < 1e-6f);
        }

        /// <summary>キーを deltaFrames だけずらした位置に複製する（元のキーは残す）。</summary>
        public static OperationResult Duplicate(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, int deltaFrames)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (deltaFrames == 0) return OperationResult.Fail("op.duplicateZero");
            float dt = FrameMath.FrameToTime(deltaFrames, document.FrameRate);
            return Retime(document, keys, t => t + dt, removeOriginals: false, DuplicateLabel, null, false);
        }

        private static OperationResult Retime(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, Func<float, float> map,
            bool removeOriginals, string label, string interactionId, bool identity)
        {
            var result = new OperationResult();
            if (identity) return result;
            var byTrack = GroupByTrack(document, keys, result);
            var cmd = new SetKeysCommand(label, interactionId);
            var newRefs = new List<KeyRef>();
            var oldRefs = new List<KeyRef>();
            var tracks = new List<TrackId>();
            foreach (var kv in byTrack)
            {
                var track = kv.Key;
                var indices = kv.Value;
                var curve = track.Curve.Clone();
                var moved = new List<Key>();
                foreach (int i in indices)
                {
                    var k = curve[i];
                    float t = map(k.Time);
                    if (t < -Curve.DefaultTimeTolerance) return OperationResult.Fail(NegativeTimeCode);
                    if (t < 0f) t = 0f;
                    moved.Add(k.WithTime(t));
                    oldRefs.Add(new KeyRef(track.Id, k.Time));
                }
                if (track.Locked)
                {
                    bool createsNew = false;
                    foreach (var k in moved)
                        if (track.Curve.FindKeyIndex(k.Time) < 0) { createsNew = true; break; }
                    if (createsNew)
                    {
                        result.Warn(LockedCode, track.Channel.ToString());
                        continue;
                    }
                }
                if (removeOriginals)
                {
                    var sorted = new List<int>(indices);
                    sorted.Sort();
                    for (int j = sorted.Count - 1; j >= 0; j--) curve.RemoveKey(sorted[j]);
                }
                foreach (var k in moved)
                {
                    curve.SetKey(k);
                    newRefs.Add(new KeyRef(track.Id, k.Time));
                }
                curve.UpdateAllTangents(includeFree: false);
                cmd.Add(document, track.Id, curve.Keys);
                tracks.Add(track.Id);
            }
            if (cmd.IsEmpty) return result;
            cmd.WithHints(ViewHint.Select(tracks, newRefs), ViewHint.Select(tracks, oldRefs));
            result.Command = cmd;
            return result;
        }

        // ---- 削除 ----

        /// <summary>キーを削除する。</summary>
        public static OperationResult Delete(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new OperationResult();
            var byTrack = GroupByTrack(document, keys, result);
            var cmd = new SetKeysCommand(DeleteLabel);
            var oldRefs = new List<KeyRef>();
            var tracks = new List<TrackId>();
            foreach (var kv in byTrack)
            {
                var curve = kv.Key.Curve.Clone();
                var sorted = new List<int>(kv.Value);
                sorted.Sort();
                for (int j = sorted.Count - 1; j >= 0; j--)
                {
                    oldRefs.Add(new KeyRef(kv.Key.Id, curve[sorted[j]].Time));
                    curve.RemoveKey(sorted[j]);
                }
                curve.UpdateAllTangents(includeFree: false);
                cmd.Add(document, kv.Key.Id, curve.Keys);
                tracks.Add(kv.Key.Id);
            }
            if (cmd.IsEmpty) return result;
            cmd.WithHints(ViewHint.Select(tracks), ViewHint.Select(tracks, oldRefs));
            result.Command = cmd;
            return result;
        }

        // ---- コピー＆ペースト ----

        /// <summary>キーをクリップボードにコピーする（先頭のキーの時刻を 0 にする）。コピーした数を返す。</summary>
        public static int Copy(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var dummy = new OperationResult();
            var byTrack = GroupByTrack(document, keys, dummy, allowPassthrough: true);
            float min = float.PositiveInfinity;
            foreach (var kv in byTrack)
                foreach (int i in kv.Value) min = Math.Min(min, kv.Key.Curve[i].Time);
            var data = new Dictionary<ChannelId, List<Key>>();
            int n = 0;
            foreach (var kv in byTrack)
            {
                var list = new List<Key>();
                foreach (int i in kv.Value) list.Add(kv.Key.Curve[i].WithTime(kv.Key.Curve[i].Time - min));
                list.Sort((a, b) => a.Time.CompareTo(b.Time));
                data[kv.Key.Channel] = list;
                n += list.Count;
            }
            s_Clipboard.Data = n > 0 ? new KeyClipboardData(document.FrameRate, data) : null;
            return n;
        }

        /// <summary>クリップボードを空にする。</summary>
        public static void ClearClipboard() => s_Clipboard.Data = null;

        /// <summary>
        /// クリップボードのキーを frame に貼り付ける（チャンネルで対応付け。トラックが無ければ追加する）。
        /// clipboard を省略すると <see cref="Clipboard"/> を使う。
        /// </summary>
        public static OperationResult Paste(IReadOnlyClipDocument document, int frame, KeyClipboardData clipboard = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            clipboard = clipboard ?? Clipboard;
            if (clipboard == null || clipboard.Count == 0) return OperationResult.Fail("op.clipboardEmpty");
            if (frame < 0) return OperationResult.Fail(NegativeTimeCode);
            var result = new OperationResult();
            float offset = FrameMath.FrameToTime(frame, document.FrameRate);
            var composite = new CompositeCommand(PasteLabel);
            var setKeys = new SetKeysCommand(PasteLabel);
            var channels = new List<ChannelId>(clipboard.Keys.Keys);
            channels.Sort();
            foreach (var ch in channels)
            {
                var src = clipboard.Keys[ch];
                if (document.TryGetTrackByChannel(ch, out var track))
                {
                    if (track.Passthrough) { result.Warn(PassthroughCode, ch.ToString()); continue; }
                    var curve = track.Curve.Clone();
                    bool createsNew = false;
                    foreach (var k in src)
                    {
                        var nk = k.WithTime(SnapIfNeeded(k.Time + offset, document.FrameRate, clipboard.FrameRate));
                        if (curve.FindKeyIndex(nk.Time) < 0) createsNew = true;
                        curve.SetKey(nk);
                    }
                    if (track.Locked && createsNew) { result.Warn(LockedCode, ch.ToString()); continue; }
                    curve.UpdateAllTangents(includeFree: false);
                    setKeys.Add(document, track.Id, curve.Keys);
                }
                else
                {
                    var curve = new Curve();
                    foreach (var k in src) curve.SetKey(k.WithTime(SnapIfNeeded(k.Time + offset, document.FrameRate, clipboard.FrameRate)));
                    curve.UpdateAllTangents(includeFree: false);
                    composite.Add(new AddTrackCommand(ch, curve));
                }
            }
            if (!setKeys.IsEmpty) composite.Add(setKeys);
            if (composite.IsEmpty) return result;
            composite.WithHints(ViewHint.MoveTo(offset), ViewHint.MoveTo(offset));
            result.Command = composite;
            return result;
        }

        private static float SnapIfNeeded(float time, float targetFps, float sourceFps) =>
            Math.Abs(targetFps - sourceFps) > 1e-4f ? FrameMath.SnapToFrame(time, targetFps) : time;

        // ---- 接線 ----

        /// <summary>接線モードを設定する（P1-TL-11）。Both なら Broken を解除し、Free なら左右の傾きを揃える。</summary>
        public static OperationResult SetTangentMode(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, TangentMode mode, TangentSide side = TangentSide.Both)
        {
            return ModifyKeys(document, keys, TangentLabel, (ref Key k) =>
            {
                switch (side)
                {
                    case TangentSide.Left:
                        k.LeftTangentMode = mode;
                        k.Broken = true;
                        break;
                    case TangentSide.Right:
                        k.RightTangentMode = mode;
                        k.Broken = true;
                        break;
                    default:
                        k.SetBothTangentModes(mode);
                        k.Broken = false;
                        if (mode == TangentMode.Free)
                        {
                            float avg = AverageTangent(k.InTangent, k.OutTangent);
                            k.InTangent = avg;
                            k.OutTangent = avg;
                        }
                        break;
                }
            });
        }

        /// <summary>Broken（左右の接線を別々にする）を設定する。解除するときは左右の傾きを揃える。</summary>
        public static OperationResult SetBroken(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, bool broken)
        {
            return ModifyKeys(document, keys, BrokenLabel, (ref Key k) =>
            {
                k.Broken = broken;
                if (!broken)
                {
                    if (k.LeftTangentMode != k.RightTangentMode) k.SetBothTangentModes(TangentMode.Free);
                    if (k.LeftTangentMode == TangentMode.Free)
                    {
                        float avg = AverageTangent(k.InTangent, k.OutTangent);
                        k.InTangent = avg;
                        k.OutTangent = avg;
                    }
                }
            });
        }

        private static float AverageTangent(float a, float b)
        {
            if (float.IsInfinity(a) || float.IsNaN(a)) return float.IsInfinity(b) || float.IsNaN(b) ? 0f : b;
            if (float.IsInfinity(b) || float.IsNaN(b)) return a;
            return (a + b) * 0.5f;
        }

        /// <summary>キーの値（と、指定があれば時刻）を設定する（P1-TL-16）。</summary>
        public static OperationResult SetKeyValue(IReadOnlyClipDocument document, KeyRef key, float value, int? frame = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (float.IsNaN(value) || float.IsInfinity(value)) return OperationResult.Fail("op.invalidValue");
            var result = new OperationResult();
            if (!document.TryGetTrack(key.Track, out var track)) return OperationResult.Fail("op.trackNotFound");
            if (track.Passthrough) { result.Warn(PassthroughCode, track.Channel.ToString()); return result; }
            int index = track.Curve.FindKeyIndex(key.Time);
            if (index < 0) return OperationResult.Fail("op.keyNotFound");
            var curve = track.Curve.Clone();
            var k = curve[index];
            k.Value = value;
            if (frame.HasValue)
            {
                if (frame.Value < 0) return OperationResult.Fail(NegativeTimeCode);
                float t = FrameMath.FrameToTime(frame.Value, document.FrameRate);
                if (track.Locked && curve.FindKeyIndex(t) < 0) { result.Warn(LockedCode, track.Channel.ToString()); return result; }
                curve.RemoveKey(index);
                k.Time = t;
            }
            curve.SetKey(k);
            curve.UpdateAllTangents(includeFree: false);
            var cmd = SetKeysCommand.Create(document, track.Id, curve.Keys, labelKey: ValueLabel);
            cmd.WithHints(ViewHint.Select(new[] { track.Id }, new[] { new KeyRef(track.Id, k.Time) }), ViewHint.Select(new[] { track.Id }, new[] { key }));
            result.Command = cmd;
            return result;
        }

        /// <summary>
        /// フレーム境界に乗っていないキーをフレームへスナップする（P1-TL-12）。keys が null なら全トラックの全キー。
        /// 同じフレームに重なったら、後のキーで置き換える。ロック中のトラックでも既存の時刻への移動ではないので拒否する。
        /// </summary>
        public static OperationResult SnapToFrame(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            float fps = document.FrameRate;
            IEnumerable<KeyRef> targets = keys ?? AllOffFrameKeys(document);
            return Retime(document, targets, t => FrameMath.SnapToFrame(t, fps), removeOriginals: true, SnapLabel, null, false);
        }

        /// <summary>フレーム境界に乗っていないキー。</summary>
        public static List<KeyRef> AllOffFrameKeys(IReadOnlyClipDocument document)
        {
            var list = new List<KeyRef>();
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough) continue;
                foreach (var k in t.Curve.Keys)
                    if (!FrameMath.IsOnFrame(k.Time, document.FrameRate)) list.Add(new KeyRef(t.Id, k.Time));
            }
            return list;
        }

        // ---- 共通 ----

        private delegate void KeyModifier(ref Key key);

        private static OperationResult ModifyKeys(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, string label, KeyModifier modify)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new OperationResult();
            var byTrack = GroupByTrack(document, keys, result);
            var cmd = new SetKeysCommand(label);
            foreach (var kv in byTrack)
            {
                var keysArray = kv.Key.Curve.ToArray();
                foreach (int i in kv.Value) modify(ref keysArray[i]);
                var curve = new Curve(keysArray) { PreWrapMode = kv.Key.Curve.PreWrapMode, PostWrapMode = kv.Key.Curve.PostWrapMode };
                curve.UpdateAllTangents(includeFree: false);
                cmd.Add(document, kv.Key.Id, curve.Keys);
            }
            if (cmd.IsEmpty) return result;
            result.Command = cmd;
            return result;
        }

        /// <summary>KeyRef をトラックごとのキーのインデックスにまとめる（見つからないキーは無視、Passthrough は警告して除く）。</summary>
        private static List<KeyValuePair<IReadOnlyTrack, List<int>>> GroupByTrack(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys,
            OperationResult result, bool allowPassthrough = false)
        {
            var map = new Dictionary<TrackId, (IReadOnlyTrack track, List<int> indices)>();
            var order = new List<TrackId>();
            var warned = new HashSet<TrackId>();
            if (keys == null) return new List<KeyValuePair<IReadOnlyTrack, List<int>>>();
            foreach (var r in keys)
            {
                if (!document.TryGetTrack(r.Track, out var track)) continue;
                if (track.Passthrough && !allowPassthrough)
                {
                    if (warned.Add(track.Id)) result.Warn(PassthroughCode, track.Channel.ToString());
                    continue;
                }
                int index = track.Curve.FindKeyIndex(r.Time);
                if (index < 0) continue;
                if (!map.TryGetValue(track.Id, out var entry))
                {
                    entry = (track, new List<int>());
                    map[track.Id] = entry;
                    order.Add(track.Id);
                }
                if (!entry.indices.Contains(index)) entry.indices.Add(index);
            }
            order.Sort();
            var list = new List<KeyValuePair<IReadOnlyTrack, List<int>>>();
            foreach (var id in order) list.Add(new KeyValuePair<IReadOnlyTrack, List<int>>(map[id].track, map[id].indices));
            return list;
        }
    }
}
