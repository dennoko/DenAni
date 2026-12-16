using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>ドープシートの行に対応するキーの集め方。</summary>
    internal static class TimelineRowKeys
    {
        /// <summary>行の時刻ごとのキー（Group・Summary はメンバーの時刻をまとめる）。</summary>
        public static void CollectKeyTimes(IReadOnlyClipDocument doc, TrackRow row, List<float> times)
        {
            times.Clear();
            if (doc == null || row == null) return;
            foreach (var id in row.Members)
            {
                if (!doc.TryGetTrack(id, out var track)) continue;
                foreach (var k in track.Curve.Keys) times.Add(k.Time);
            }
            if (row.Members.Count > 1)
            {
                times.Sort();
                int w = 0;
                for (int i = 0; i < times.Count; i++)
                    if (w == 0 || times[i] - times[w - 1] > Curve.DefaultTimeTolerance) times[w++] = times[i];
                times.RemoveRange(w, times.Count - w);
            }
        }

        /// <summary>行の中で time にあるキー（メンバーのトラックごと）。</summary>
        public static void CollectKeysAt(IReadOnlyClipDocument doc, IReadOnlyList<TrackId> members, float time, float tolerance, List<KeyRef> result)
        {
            foreach (var id in members)
            {
                if (!doc.TryGetTrack(id, out var track)) continue;
                int i = track.Curve.FindKeyIndex(time, tolerance);
                if (i >= 0) result.Add(new KeyRef(id, track.Curve[i].Time));
            }
        }
    }
}
