using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using WeightedMode = UnityEngine.WeightedMode;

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
    /// キーのクリップボード。持ち主（ウィンドウ）が 1 つ作り、パネルの文脈に渡して共有する。
    /// セッションをまたいで保持するので、別のクリップへ貼り付けられる。
    /// </summary>
    public sealed class KeyClipboard
    {
        /// <summary>コピーされているキー（無ければ null）。</summary>
        public KeyClipboardData Data { get; private set; }

        /// <summary>キーをコピーする。コピーした数を返す（0 なら中身は空になる）。</summary>
        public int Copy(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys)
        {
            Data = KeyOperations.Copy(document, keys);
            return Data?.Count ?? 0;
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
        public const string TangentsLabel = "cmd.setTangents";
        public const string ReverseLabel = "cmd.reverseKeys";
        public const string RepeatLabel = "cmd.repeatKeys";
        public const string EaseLabel = "cmd.setEase";
        public const string MoveValueLabel = "cmd.moveKeysValue";

        public const string LockedCode = CommitOverridesOperation.LockedCode;
        public const string PassthroughCode = CommitOverridesOperation.PassthroughCode;
        public const string NegativeTimeCode = "op.negativeTime";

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

        /// <summary>
        /// キーを deltaFrames（時間）と deltaValue（値）だけ同時に動かす（カーブビューのドラッグ）。
        /// 値は Free 以外の接線を再計算する。どちらも 0 なら何もしない。
        /// </summary>
        public static OperationResult MoveWithValue(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, int deltaFrames, float deltaValue, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (float.IsNaN(deltaValue) || float.IsInfinity(deltaValue)) return OperationResult.Fail("op.invalidValue");
            float dt = FrameMath.FrameToTime(deltaFrames, document.FrameRate);
            return Retime(document, keys, t => t + dt, removeOriginals: true, MoveValueLabel, interactionId,
                deltaFrames == 0 && deltaValue == 0f, deltaValue);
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
            bool removeOriginals, string label, string interactionId, bool identity, float valueDelta = 0f)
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
                    var nk = k.WithTime(t);
                    if (valueDelta != 0f) nk.Value = k.Value + valueDelta;
                    moved.Add(nk);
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

        /// <summary>
        /// キーを貼り付け用のデータにする（先頭のキーの時刻を 0 にする）。キーが無ければ null。
        /// 保持するのは呼び出し側（<see cref="KeyClipboard"/>）。
        /// </summary>
        public static KeyClipboardData Copy(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys)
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
            return n > 0 ? new KeyClipboardData(document.FrameRate, data) : null;
        }

        /// <summary>
        /// クリップボードのキーを frame に貼り付ける（チャンネルで対応付け。トラックが無ければ追加する）。
        /// </summary>
        public static OperationResult Paste(IReadOnlyClipDocument document, int frame, KeyClipboardData clipboard)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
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
                if (broken) FreeAutoTangents(ref k);
                else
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

        /// <summary>
        /// 自動の接線（Auto / ClampedAuto）を、今の傾きのまま Free にする。自動の側が片方でも残っていると、
        /// 接線の再計算で左右の両方が書き換わり（<see cref="TangentRules"/>）、左右を別々に扱えないため。
        /// </summary>
        private static void FreeAutoTangents(ref Key k)
        {
            if (IsAuto(k.LeftTangentMode)) k.LeftTangentMode = TangentMode.Free;
            if (IsAuto(k.RightTangentMode)) k.RightTangentMode = TangentMode.Free;
        }

        private static bool IsAuto(TangentMode mode) => mode == TangentMode.Auto || mode == TangentMode.ClampedAuto;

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

        /// <summary>
        /// 接線の傾きを設定する（カーブビューのハンドルのドラッグ。interactionId が同じ連続操作は Undo 1 件にまとまる）。
        /// 指定した側は Free になる。Broken でないキーは左右が連動するので、どちらか一方を指定しても両側に同じ傾きを入れる。
        /// 両方を指定して値が違えば Broken にする。inWeight / outWeight（0〜1）を指定するとその側を重み付きにする。
        /// </summary>
        public static OperationResult SetTangents(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, float? inSlope, float? outSlope,
            string interactionId = null, float? inWeight = null, float? outWeight = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (IsBad(inSlope) || IsBad(outSlope) || IsBad(inWeight) || IsBad(outWeight)) return OperationResult.Fail("op.invalidValue");
            var result = new OperationResult();
            if (!inSlope.HasValue && !outSlope.HasValue && !inWeight.HasValue && !outWeight.HasValue) return result;
            var byTrack = GroupByTrack(document, keys, result);
            var cmd = new SetKeysCommand(TangentsLabel, interactionId);
            foreach (var kv in byTrack)
            {
                var keysArray = kv.Key.Curve.ToArray();
                foreach (int i in kv.Value)
                {
                    ref Key k = ref keysArray[i];
                    if (inSlope.HasValue && outSlope.HasValue)
                    {
                        k.InTangent = inSlope.Value;
                        k.OutTangent = outSlope.Value;
                        k.SetBothTangentModes(TangentMode.Free);
                        k.Broken = !inSlope.Value.Equals(outSlope.Value);
                    }
                    else if (inSlope.HasValue || outSlope.HasValue)
                    {
                        float v = inSlope ?? outSlope.Value;
                        if (k.Broken)
                        {
                            FreeAutoTangents(ref k);
                            if (inSlope.HasValue) { k.InTangent = v; k.LeftTangentMode = TangentMode.Free; }
                            else { k.OutTangent = v; k.RightTangentMode = TangentMode.Free; }
                        }
                        else
                        {
                            k.InTangent = v;
                            k.OutTangent = v;
                            k.SetBothTangentModes(TangentMode.Free);
                        }
                    }
                    if (inWeight.HasValue)
                    {
                        k.InWeight = Clamp01(inWeight.Value);
                        k.WeightedMode |= WeightedMode.In;
                    }
                    if (outWeight.HasValue)
                    {
                        k.OutWeight = Clamp01(outWeight.Value);
                        k.WeightedMode |= WeightedMode.Out;
                    }
                }
                var curve = new Curve(keysArray) { PreWrapMode = kv.Key.Curve.PreWrapMode, PostWrapMode = kv.Key.Curve.PostWrapMode };
                curve.UpdateAllTangents(includeFree: false);
                cmd.Add(document, kv.Key.Id, curve.Keys);
            }
            if (cmd.IsEmpty) return result;
            result.Command = cmd;
            return result;
        }

        private static bool IsBad(float? v) => v.HasValue && (float.IsNaN(v.Value) || float.IsInfinity(v.Value));
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        // ---- 反転・ループ複製 ----

        /// <summary>
        /// 選んだキーの範囲を時間方向に反転する（ループ用の逆再生）。範囲の先頭と末尾の時刻は変わらない。
        /// 接線の左右と符号、モードも入れ替える（Linear / Constant などの計算で決まるモードは再計算する）。
        /// 選んだキーが 2 つ未満なら何もしない。
        /// </summary>
        public static OperationResult Reverse(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new OperationResult();
            var byTrack = GroupByTrack(document, keys, result);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            int count = 0;
            foreach (var kv in byTrack)
                foreach (int i in kv.Value)
                {
                    float t = kv.Key.Curve[i].Time;
                    min = Math.Min(min, t);
                    max = Math.Max(max, t);
                    count++;
                }
            if (count < 2 || !(max - min > Curve.DefaultTimeTolerance)) return result;
            float sum = min + max;
            float fps = document.FrameRate;
            bool onFrames = FrameMath.IsOnFrame(min, fps) && FrameMath.IsOnFrame(max, fps);
            var cmd = new SetKeysCommand(ReverseLabel);
            var newRefs = new List<KeyRef>();
            var oldRefs = new List<KeyRef>();
            var tracks = new List<TrackId>();
            foreach (var kv in byTrack)
            {
                var track = kv.Key;
                var curve = track.Curve.Clone();
                var moved = new List<Key>();
                var sorted = new List<int>(kv.Value);
                sorted.Sort();
                var sortedSet = new HashSet<int>(sorted);
                int lastIndex = sorted[sorted.Count - 1];
                foreach (int i in sorted)
                {
                    var k = curve[i];
                    float t = sum - k.Time;
                    if (onFrames) t = FrameMath.SnapToFrame(t, fps);
                    oldRefs.Add(new KeyRef(track.Id, k.Time));
                    var flipped = Flip(k).WithTime(t);
                    // 区間が反転する: 反転後に右側の区間になるのは、元の左側の区間（i-1 → i）。範囲の外にはみ出す区間のイーズは捨てる。
                    // 反転後の末尾のキーは、範囲の外へ続く区間のイーズ（元の末尾のキーのもの）を引き継ぐ。
                    if (i == sorted[0]) flipped.Ease = curve[lastIndex].Ease;
                    else flipped.Ease = sortedSet.Contains(i - 1) ? curve[i - 1].Ease.Reversed() : KeyEase.None;
                    moved.Add(flipped);
                }
                for (int j = sorted.Count - 1; j >= 0; j--) curve.RemoveKey(sorted[j]);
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

        private static Key Flip(Key k)
        {
            var f = k;
            f.InTangent = -k.OutTangent;
            f.OutTangent = -k.InTangent;
            f.InWeight = k.OutWeight;
            f.OutWeight = k.InWeight;
            var wm = WeightedMode.None;
            if ((k.WeightedMode & WeightedMode.In) != 0) wm |= WeightedMode.Out;
            if ((k.WeightedMode & WeightedMode.Out) != 0) wm |= WeightedMode.In;
            f.WeightedMode = wm;
            f.LeftTangentMode = k.RightTangentMode;
            f.RightTangentMode = k.LeftTangentMode;
            return f;
        }

        /// <summary>
        /// 選んだキーの範囲 [先頭, 末尾] を count 回繰り返して貼る（元のキーは残す。周期は範囲の長さ。
        /// 繰り返しの継ぎ目では、前のコピーの末尾のキーを次のコピーの先頭のキーが置き換える）。
        /// 範囲の長さが 0（キーが 1 つの時刻だけ）か count が 1 未満ならエラー。
        /// </summary>
        public static OperationResult Repeat(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, int count)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (count < 1) return OperationResult.Fail("op.repeatCount");
            var result = new OperationResult();
            var byTrack = GroupByTrack(document, keys, result);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var kv in byTrack)
                foreach (int i in kv.Value)
                {
                    float t = kv.Key.Curve[i].Time;
                    min = Math.Min(min, t);
                    max = Math.Max(max, t);
                }
            if (float.IsInfinity(min)) return result;
            float period = max - min;
            if (!(period > Curve.DefaultTimeTolerance)) return OperationResult.Fail("op.repeatZeroRange");
            float fps = document.FrameRate;
            var cmd = new SetKeysCommand(RepeatLabel);
            var newRefs = new List<KeyRef>();
            var tracks = new List<TrackId>();
            foreach (var kv in byTrack)
            {
                var track = kv.Key;
                var curve = track.Curve.Clone();
                bool createsNew = false;
                for (int n = 1; n <= count; n++)
                {
                    foreach (int i in kv.Value)
                    {
                        var k = track.Curve[i];
                        float t = k.Time + period * n;
                        if (FrameMath.IsOnFrame(k.Time, fps) && FrameMath.IsOnFrame(period, fps)) t = FrameMath.SnapToFrame(t, fps);
                        if (curve.FindKeyIndex(t) < 0) createsNew = true;
                        curve.SetKey(k.WithTime(t));
                        newRefs.Add(new KeyRef(track.Id, t));
                    }
                }
                if (track.Locked && createsNew)
                {
                    result.Warn(LockedCode, track.Channel.ToString());
                    continue;
                }
                curve.UpdateAllTangents(includeFree: false);
                cmd.Add(document, track.Id, curve.Keys);
                tracks.Add(track.Id);
            }
            if (cmd.IsEmpty) return result;
            cmd.WithHints(ViewHint.Select(tracks, newRefs), ViewHint.Select(tracks));
            result.Command = cmd;
            return result;
        }

        // ---- イーズ（緩急。IM3） ----

        /// <summary>
        /// 選んだキーの右側の区間のイーズを設定する（<see cref="KeyEase.None"/> で解除）。最後のキー（右に区間が無い）は変えない。
        /// 制御点は <see cref="KeyEase.Sanitized"/> で有効な範囲に収める。同じ interactionId の連続実行（パネルのドラッグ）は Undo 1 件にまとまる。
        /// 値が変わるキーが無ければ何もしない。
        /// </summary>
        public static OperationResult SetEase(IReadOnlyClipDocument document, IEnumerable<KeyRef> keys, KeyEase ease, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            ease = ease.Sanitized();
            var result = new OperationResult();
            var byTrack = GroupByTrack(document, keys, result);
            var cmd = new SetKeysCommand(EaseLabel, interactionId);
            foreach (var kv in byTrack)
            {
                var keysArray = kv.Key.Curve.ToArray();
                bool changed = false;
                foreach (int i in kv.Value)
                {
                    if (i >= keysArray.Length - 1) continue;
                    if (keysArray[i].Ease.Equals(ease)) continue;
                    keysArray[i].Ease = ease;
                    changed = true;
                }
                if (!changed) continue;
                var curve = new Curve(keysArray) { PreWrapMode = kv.Key.Curve.PreWrapMode, PostWrapMode = kv.Key.Curve.PostWrapMode };
                cmd.Add(document, kv.Key.Id, curve.Keys);
            }
            if (cmd.IsEmpty) return result;
            result.Command = cmd;
            return result;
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
