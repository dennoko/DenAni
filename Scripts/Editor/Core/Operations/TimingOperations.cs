using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// フレームの挿入（UI_UX_PLAN.md §4.5「フレームの挿入と削除」）。atFrame 以降（atFrame を含む）のキー、イベント、マーカーの端を count フレーム後ろへずらし、
    /// 長さを count だけ延ばす（atFrame が長さ以下のとき）。全体を 1 つのコマンド（Undo 1 件）にする。
    /// <list type="bullet">
    /// <item>「再生ヘッドの後ろに入れる」なら atFrame = 今のフレーム + 1、「再生ヘッドの位置に入れる（今のキーも動かす）」なら今のフレーム</item>
    /// <item>ロック中のトラックも動かす（キーの数は増えないので P1-TL-13 のロックに反しない。動かさないと他のトラックとずれる）</item>
    /// <item>Passthrough のトラック、ObjectReference のカーブ、拡張データ（レイヤーなど）は動かさない（Passthrough と ObjectReference は該当するキーがあれば警告）</item>
    /// <item>マーカーは atFrame 以降にある端だけを動かす（atFrame をまたぐ範囲は延びる）</item>
    /// </list>
    /// </summary>
    public static class InsertFramesOperation
    {
        public const string LabelKey = "cmd.insertFrames";
        /// <summary>動かさなかった Passthrough のトラック（引数: チャンネル）。</summary>
        public const string PassthroughNotShiftedCode = "op.timing.passthroughNotShifted";
        /// <summary>動かさなかった ObjectReference のカーブ（引数: 件数）。</summary>
        public const string ObjectReferenceNotShiftedCode = "op.timing.objectReferenceNotShifted";

        /// <summary>atFrame に count フレームを挿入するコマンドを作る。count が 0 以下か atFrame が負なら失敗（op.invalidRange）。</summary>
        public static OperationResult Build(IReadOnlyClipDocument document, int atFrame, int count)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (count <= 0 || atFrame < 0) return OperationResult.Fail("op.invalidRange");
            float fps = document.FrameRate;
            float tol = Curve.DefaultTimeTolerance;
            float at = FrameMath.FrameToTime(atFrame, fps);
            float dt = FrameMath.FrameToTime(count, fps);
            Func<float, float> map = t => t >= at - tol ? t + dt : t;
            var result = new OperationResult();
            var composite = new CompositeCommand(LabelKey);

            TimingCommon.ShiftKeys(document, LabelKey, composite, result, t => t >= at - tol, null, map, PassthroughNotShiftedCode);
            TimingCommon.ShiftEvents(document, composite, t => false, map);
            TimingCommon.ShiftMarkers(document, composite, null, map);
            if (atFrame <= document.LengthFrames)
                composite.Add(new SetLengthCommand(document.LengthFrames, document.LengthFrames + count, null, LabelKey));
            TimingCommon.WarnObjectReferences(document, result, ObjectReferenceNotShiftedCode, t => t >= at - tol);

            if (composite.IsEmpty) return result;
            composite.WithHints(ViewHint.MoveTo(at), ViewHint.MoveTo(at));
            result.Command = composite;
            return result;
        }

        /// <summary>セッションで実行する。</summary>
        public static OperationResult Run(EditSession session, int atFrame, int count)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var result = Build(session.Document, atFrame, count);
            OperationRunner.Run(session, result, allowMerge: false);
            return result;
        }
    }

    /// <summary>
    /// フレームの削除（UI_UX_PLAN.md §4.5）。[startFrame, startFrame + count) のキーとイベントを消し、それより後ろのキー、イベント、マーカーの端を
    /// count フレーム前へ詰める。長さも詰める。全体を 1 つのコマンド（Undo 1 件）にする。
    /// <list type="bullet">
    /// <item>ロック中のトラックも同じように詰める（キーの数は増えない）</item>
    /// <item>マーカーの端が削除範囲の中にあれば startFrame に寄せる。範囲全体が削除範囲の中にあるマーカーは消す</item>
    /// <item>Passthrough のトラック、ObjectReference のカーブ、拡張データは変えない（該当するキーがあれば警告）</item>
    /// </list>
    /// </summary>
    public static class DeleteFramesOperation
    {
        public const string LabelKey = "cmd.deleteFrames";

        /// <summary>[startFrame, startFrame + count) を削除するコマンドを作る。count が 0 以下か startFrame が負なら失敗（op.invalidRange）。</summary>
        public static OperationResult Build(IReadOnlyClipDocument document, int startFrame, int count)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (count <= 0 || startFrame < 0) return OperationResult.Fail("op.invalidRange");
            float fps = document.FrameRate;
            float tol = Curve.DefaultTimeTolerance;
            float s = FrameMath.FrameToTime(startFrame, fps);
            float e = FrameMath.FrameToTime(startFrame + count, fps);
            float dt = e - s;
            Func<float, bool> inRange = t => t >= s - tol && t < e - tol;
            Func<float, float> map = t => t >= e - tol ? Math.Max(s, t - dt) : (t >= s - tol ? s : t);
            var result = new OperationResult();
            var composite = new CompositeCommand(LabelKey);

            TimingCommon.ShiftKeys(document, LabelKey, composite, result, t => t >= s - tol, inRange, map, InsertFramesOperation.PassthroughNotShiftedCode);
            TimingCommon.ShiftEvents(document, composite, inRange, map);
            TimingCommon.ShiftMarkers(document, composite, m => inRange(m.StartTime) && inRange(m.EndTime), map);
            int length = document.LengthFrames;
            int newLength = length >= startFrame + count ? length - count : (length > startFrame ? startFrame : length);
            if (newLength != length) composite.Add(new SetLengthCommand(length, Math.Max(0, newLength), null, LabelKey));
            TimingCommon.WarnObjectReferences(document, result, InsertFramesOperation.ObjectReferenceNotShiftedCode, t => t >= s - tol);

            if (composite.IsEmpty) return result;
            composite.WithHints(ViewHint.MoveTo(s), ViewHint.MoveTo(s));
            result.Command = composite;
            return result;
        }

        /// <summary>セッションで実行する。</summary>
        public static OperationResult Run(EditSession session, int startFrame, int count)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var result = Build(session.Document, startFrame, count);
            OperationRunner.Run(session, result, allowMerge: false);
            return result;
        }
    }

    /// <summary>
    /// ポーズの列の移動（UI_UX_PLAN.md §4.5「このポーズを 5F 遅らせる」）。fromFrame にある全トラック（tracks を指定するとその中）のキーを toFrame へ動かす。
    /// <list type="bullet">
    /// <item>移動先にキーがあれば、動かしたキーで上書きする（<see cref="KeyOperations.Move"/> の規則）</item>
    /// <item>ロック中のトラックは移動先が新しい時刻になるので動かさず警告する（P1-TL-13）。Passthrough のトラックは対象外</item>
    /// <item>Undo 1 件</item>
    /// </list>
    /// </summary>
    public static class MovePoseColumnOperation
    {
        public const string LabelKey = "cmd.movePoseColumn";
        /// <summary>fromFrame にキーが無い。</summary>
        public const string NoKeysCode = "op.noKeysAtFrame";

        /// <summary>移動するコマンドを作る。fromFrame == toFrame なら変更なし。toFrame が負なら op.negativeTime。</summary>
        public static OperationResult Build(IReadOnlyClipDocument document, int fromFrame, int toFrame, IEnumerable<TrackId> tracks = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (toFrame < 0) return OperationResult.Fail(KeyOperations.NegativeTimeCode);
            if (fromFrame == toFrame) return OperationResult.Empty();
            HashSet<TrackId> filter = null;
            if (tracks != null)
            {
                filter = new HashSet<TrackId>(tracks);
                if (filter.Count == 0) filter = null;
            }
            float fps = document.FrameRate;
            var refs = new List<KeyRef>();
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough || t.Curve.Count == 0) continue;
                if (filter != null && !filter.Contains(t.Id)) continue;
                foreach (var k in t.Curve.Keys)
                {
                    if (FrameMath.TimeToNearestFrame(k.Time, fps) == fromFrame) refs.Add(new KeyRef(t.Id, k.Time));
                }
            }
            if (refs.Count == 0) return OperationResult.Fail(NoKeysCode);
            float to = FrameMath.FrameToTime(toFrame, fps);
            float dt = FrameMath.FrameToTime(toFrame - fromFrame, fps);
            var result = KeyOperations.Move(document, refs, toFrame - fromFrame);
            if (result.Command is SetKeysCommand cmd)
            {
                var snapped = new SetKeysCommand(LabelKey);
                foreach (var change in cmd.Changes)
                {
                    // 動かしたキー（元の時刻 + dt）は toFrame ちょうどに寄せ、そのフレームにあった他のキーは上書きする
                    float? movedTime = null;
                    foreach (var r in refs)
                        if (r.Track == change.Track) { movedTime = r.Time + dt; break; }
                    var keys = new List<Key>(change.After.Count);
                    foreach (var k in change.After)
                    {
                        bool isMoved = movedTime.HasValue && Math.Abs(k.Time - movedTime.Value) <= Curve.DefaultTimeTolerance;
                        if (isMoved) keys.Add(k.WithTime(to));
                        else if (movedTime.HasValue && FrameMath.TimeToNearestFrame(k.Time, fps) == toFrame) continue;
                        else keys.Add(k);
                    }
                    var curve = new Curve();
                    curve.SetKeys(keys);
                    curve.UpdateAllTangents(includeFree: false);
                    snapped.Add(change.Track, change.Before, curve.Keys);
                }
                snapped.WithHints(cmd.AfterApply, cmd.AfterRevert);
                result.Command = snapped;
            }
            return result;
        }

        /// <summary>セッションで実行する。tracks を省略すると全トラック。</summary>
        public static OperationResult Run(EditSession session, int fromFrame, int toFrame, IEnumerable<TrackId> tracks = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var result = Build(session.Document, fromFrame, toFrame, tracks);
            OperationRunner.Run(session, result, allowMerge: false);
            return result;
        }
    }

    internal static class TimingCommon
    {
        /// <summary>
        /// トラックのキーを動かす。affected はそのキーが変わるか（Passthrough の警告の判定）、remove は消すか、map は新しい時刻。
        /// </summary>
        public static void ShiftKeys(IReadOnlyClipDocument document, string label, CompositeCommand composite, OperationResult result,
            Func<float, bool> affected, Func<float, bool> remove, Func<float, float> map, string passthroughCode)
        {
            var setKeys = new SetKeysCommand(label);
            foreach (var track in document.Tracks)
            {
                bool any = false;
                foreach (var k in track.Curve.Keys) if (affected(k.Time)) { any = true; break; }
                if (!any) continue;
                if (track.Passthrough)
                {
                    result.Warn(passthroughCode, track.Channel.ToString());
                    continue;
                }
                var keys = new List<Key>(track.Curve.Count);
                foreach (var k in track.Curve.Keys)
                {
                    if (remove != null && remove(k.Time)) continue;
                    keys.Add(k.WithTime(map(k.Time)));
                }
                var curve = new Curve();
                curve.SetKeys(keys);
                curve.PreWrapMode = track.Curve.PreWrapMode;
                curve.PostWrapMode = track.Curve.PostWrapMode;
                curve.UpdateAllTangents(includeFree: false);
                if (curve.ContentEquals(track.Curve)) continue;
                setKeys.Add(document, track.Id, curve.Keys);
            }
            if (!setKeys.IsEmpty) composite.Add(setKeys);
        }

        public static void ShiftEvents(IReadOnlyClipDocument document, CompositeCommand composite, Func<float, bool> remove, Func<float, float> map)
        {
            bool changed = false;
            var after = new List<AnimationEventData>(document.Events.Count);
            foreach (var e in document.Events)
            {
                if (remove(e.time)) { changed = true; continue; }
                var moved = e;
                moved.time = map(e.time);
                if (!moved.time.Equals(e.time)) changed = true;
                after.Add(moved);
            }
            if (changed) composite.Add(new SetEventsCommand(document.Events, after));
        }

        public static void ShiftMarkers(IReadOnlyClipDocument document, CompositeCommand composite, Func<RangeMarker, bool> remove, Func<float, float> map)
        {
            bool changed = false;
            var after = new List<RangeMarker>(document.Markers.Count);
            foreach (var m in document.Markers)
            {
                if (remove != null && remove(m)) { changed = true; continue; }
                float s = map(m.StartTime), e = map(m.EndTime);
                if (s.Equals(m.StartTime) && e.Equals(m.EndTime)) { after.Add(m); continue; }
                changed = true;
                after.Add(m.WithRange(s, Math.Max(s, e)));
            }
            if (changed) composite.Add(new SetMarkersCommand(document.Markers, after));
        }

        public static void WarnObjectReferences(IReadOnlyClipDocument document, OperationResult result, string code, Func<float, bool> affected)
        {
            int n = 0;
            foreach (var track in document.ObjectReferenceTracks)
            {
                foreach (var k in track.Keys)
                    if (affected(k.time)) { n++; break; }
            }
            if (n > 0) result.Warn(code, n);
        }
    }
}
