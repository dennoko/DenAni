using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Viewport
{
    /// <summary>
    /// キーの間の移動の計算（UI_UX_PLAN.md §4.5、§4.6、§5）。前後のキー、前後のキーの中間フレーム、スクラブバーの ◆ の一覧。
    /// Unity に依存しない純粋な計算。キーの時刻は最も近いフレームに丸めて扱う。
    /// <list type="bullet">
    /// <item>対象のトラック: null か空なら全トラック（Passthrough を除く）。作業モードと選択からの振り分けは <see cref="ResolveTargetTracks(WorkMode, IReadOnlyList{TrackId})"/></item>
    /// <item>前 / 次のキー: 今のフレームより厳密に前 / 後の、最も近いキー</item>
    /// <item>中間: 前後のキーのちょうど中間（端数は切り捨てて前のキー側）。前後のキーが隣り合っていて間が無ければ null。
    ///   今のフレームがキーの上なら、そのキーと次のキーの中間（次が無ければ前のキーとの中間）</item>
    /// </list>
    /// </summary>
    public static class KeyNavigation
    {
        // ---------------- 対象のトラック ----------------

        /// <summary>
        /// 前後キーの移動とスクラブバーの対象のトラック。ブロッキングは全体（null）、仕上げは選んだトラック（選んだボーンのトラック）。
        /// 何も選んでいなければ全体（null）。
        /// </summary>
        public static IReadOnlyList<TrackId> ResolveTargetTracks(WorkMode mode, IReadOnlyList<TrackId> selectedTracks)
        {
            if (mode == WorkMode.Blocking) return null;
            if (selectedTracks == null || selectedTracks.Count == 0) return null;
            return selectedTracks;
        }

        /// <summary>ビューポートの作業モードと選択から対象のトラックを決める（null は全体）。</summary>
        public static IReadOnlyList<TrackId> ResolveTargetTracks(ViewportState viewport)
        {
            if (viewport == null) return null;
            return ResolveTargetTracks(viewport.WorkMode, viewport.Selection.Tracks);
        }

        // ---------------- キーのフレームの一覧 ----------------

        /// <summary>
        /// 対象トラックのキーのフレーム（重複を除いた昇順）。tracks が null か空なら全トラック（Passthrough を除く）。
        /// [minFrame, maxFrame] の範囲だけを返す（スクラブバーの表示範囲での絞り込み）。
        /// </summary>
        public static List<int> CollectKeyFrames(IReadOnlyClipDocument document, IEnumerable<TrackId> tracks = null,
            int minFrame = int.MinValue, int maxFrame = int.MaxValue)
        {
            var result = new List<int>();
            CollectKeyFrames(document, tracks, result, minFrame, maxFrame);
            return result;
        }

        /// <summary><see cref="CollectKeyFrames(IReadOnlyClipDocument, IEnumerable{TrackId}, int, int)"/> の結果を result に入れる（result は先に空にする）。</summary>
        public static void CollectKeyFrames(IReadOnlyClipDocument document, IEnumerable<TrackId> tracks, List<int> result,
            int minFrame = int.MinValue, int maxFrame = int.MaxValue)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (result == null) throw new ArgumentNullException(nameof(result));
            result.Clear();
            float fps = document.FrameRate;
            var set = new HashSet<int>();
            bool any = false;
            if (tracks != null)
            {
                foreach (var id in tracks)
                {
                    any = true;
                    if (document.TryGetTrack(id, out var track)) AddFrames(track, fps, set, minFrame, maxFrame);
                }
            }
            if (!any)
            {
                foreach (var track in document.Tracks) AddFrames(track, fps, set, minFrame, maxFrame);
            }
            result.AddRange(set);
            result.Sort();
        }

        private static void AddFrames(IReadOnlyTrack track, float fps, HashSet<int> set, int minFrame, int maxFrame)
        {
            if (track == null || track.Passthrough) return;
            var keys = track.Curve.Keys;
            for (int i = 0; i < keys.Count; i++)
            {
                int f = FrameMath.TimeToNearestFrame(keys[i].Time, fps);
                if (f < minFrame || f > maxFrame) continue;
                set.Add(f);
            }
        }

        // ---------------- 純粋な計算（昇順のフレーム列） ----------------

        /// <summary>frame より厳密に前の、最も近いキーのフレーム（無ければ null）。sortedFrames は昇順。</summary>
        public static int? FindPrevious(IReadOnlyList<int> sortedFrames, int frame)
        {
            if (sortedFrames == null) return null;
            int lo = 0, hi = sortedFrames.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (sortedFrames[mid] < frame)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }
            return found >= 0 ? sortedFrames[found] : (int?)null;
        }

        /// <summary>frame より厳密に後の、最も近いキーのフレーム（無ければ null）。sortedFrames は昇順。</summary>
        public static int? FindNext(IReadOnlyList<int> sortedFrames, int frame)
        {
            if (sortedFrames == null) return null;
            int lo = 0, hi = sortedFrames.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (sortedFrames[mid] > frame)
                {
                    found = mid;
                    hi = mid - 1;
                }
                else lo = mid + 1;
            }
            return found >= 0 ? sortedFrames[found] : (int?)null;
        }

        /// <summary>frame のちょうど上にキーがあるか。</summary>
        public static bool ContainsFrame(IReadOnlyList<int> sortedFrames, int frame)
        {
            if (sortedFrames == null) return false;
            int lo = 0, hi = sortedFrames.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int v = sortedFrames[mid];
                if (v == frame) return true;
                if (v < frame) lo = mid + 1;
                else hi = mid - 1;
            }
            return false;
        }

        /// <summary>frame を挟む前後のキー（どちらも frame とは異なる）。片方でも無ければ false。</summary>
        public static bool TryGetSurroundingKeys(IReadOnlyList<int> sortedFrames, int frame, out int previous, out int next)
        {
            var p = FindPrevious(sortedFrames, frame);
            var n = FindNext(sortedFrames, frame);
            previous = p ?? 0;
            next = n ?? 0;
            return p.HasValue && n.HasValue;
        }

        /// <summary>
        /// previous と next のちょうど中間のフレーム。端数は切り捨てる（前のキー側）。間にフレームが無ければ（next - previous &lt; 2）null。
        /// </summary>
        public static int? Middle(int previous, int next)
        {
            if (next < previous) (previous, next) = (next, previous);
            if (next - previous < 2) return null;
            return previous + (next - previous) / 2;
        }

        /// <summary>
        /// 中間フレームへの移動先（`/` キー）。frame がキーの上でなければ、frame を挟む前後のキーの中間。
        /// frame がキーの上なら、そのキーと次のキーの中間（次が無ければ前のキーとの中間）。どれも無ければ null。
        /// </summary>
        public static int? FindMiddle(IReadOnlyList<int> sortedFrames, int frame)
        {
            if (sortedFrames == null || sortedFrames.Count == 0) return null;
            if (ContainsFrame(sortedFrames, frame))
            {
                var next = FindNext(sortedFrames, frame);
                if (next.HasValue) return Middle(frame, next.Value);
                var prev = FindPrevious(sortedFrames, frame);
                return prev.HasValue ? Middle(prev.Value, frame) : null;
            }
            return TryGetSurroundingKeys(sortedFrames, frame, out int p, out int n) ? Middle(p, n) : null;
        }

        // ---------------- ドキュメントからの便利メソッド ----------------

        /// <summary>前のキーのフレーム（Alt+,）。tracks が null か空なら全トラック。</summary>
        public static int? FindPreviousKeyFrame(IReadOnlyClipDocument document, int frame, IEnumerable<TrackId> tracks = null) =>
            FindPrevious(CollectKeyFrames(document, tracks), frame);

        /// <summary>次のキーのフレーム（Alt+.）。tracks が null か空なら全トラック。</summary>
        public static int? FindNextKeyFrame(IReadOnlyClipDocument document, int frame, IEnumerable<TrackId> tracks = null) =>
            FindNext(CollectKeyFrames(document, tracks), frame);

        /// <summary>中間フレーム（/）。tracks が null か空なら全トラック。</summary>
        public static int? FindMiddleFrame(IReadOnlyClipDocument document, int frame, IEnumerable<TrackId> tracks = null) =>
            FindMiddle(CollectKeyFrames(document, tracks), frame);

        /// <summary>frame を挟む前後のキー（中割りの区間）。tracks が null か空なら全トラック。</summary>
        public static bool TryGetSurroundingKeys(IReadOnlyClipDocument document, int frame, IEnumerable<TrackId> tracks, out int previous, out int next) =>
            TryGetSurroundingKeys(CollectKeyFrames(document, tracks), frame, out previous, out next);
    }
}
