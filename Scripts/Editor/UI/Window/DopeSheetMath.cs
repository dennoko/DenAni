using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>ドープシートの矩形選択の計算（純粋な関数。テストできる）。</summary>
    public static class DopeSheetMath
    {
        /// <summary>
        /// 行の範囲 [rowFrom, rowTo] とフレームの範囲 [frameFrom, frameTo] に入るキーを result に入れる（重複なし）。
        /// まとめ行とグループの行は、メンバーのキーすべてを対象にする（その列をまとめて選ぶ）。
        /// </summary>
        public static void KeysInRect(IReadOnlyClipDocument document, IReadOnlyList<TrackRow> rows, int rowFrom, int rowTo,
            float frameFrom, float frameTo, List<KeyRef> result)
        {
            result.Clear();
            if (document == null || rows == null || rows.Count == 0) return;
            if (rowFrom > rowTo) (rowFrom, rowTo) = (rowTo, rowFrom);
            if (frameFrom > frameTo) (frameFrom, frameTo) = (frameTo, frameFrom);
            rowFrom = Mathf.Max(0, rowFrom);
            rowTo = Mathf.Min(rows.Count - 1, rowTo);
            float fps = document.FrameRate;
            const float tolerance = 0.01f;
            var seen = new HashSet<KeyRef>();
            for (int i = rowFrom; i <= rowTo; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                foreach (var id in row.Members)
                {
                    if (!document.TryGetTrack(id, out var track)) continue;
                    foreach (var k in track.Curve.Keys)
                    {
                        float f = (float)FrameMath.TimeToFrame(k.Time, fps);
                        if (f < frameFrom - tolerance) continue;
                        if (f > frameTo + tolerance) break; // キーは時刻順なので、範囲を過ぎたら残りは見ない（IM10）
                        var r = new KeyRef(id, k.Time);
                        if (seen.Add(r)) result.Add(r);
                    }
                }
            }
        }

        /// <summary>元の選択と矩形の中のキーを、モード（0 = 置き換え、1 = 追加、2 = 反転）で合わせる。</summary>
        public static List<KeyRef> Combine(IReadOnlyList<KeyRef> baseSelection, IReadOnlyList<KeyRef> inside, int mode)
        {
            var result = new List<KeyRef>();
            if (mode == 1)
            {
                result.AddRange(baseSelection);
                foreach (var k in inside) if (!result.Contains(k)) result.Add(k);
            }
            else if (mode == 2)
            {
                var insideSet = new HashSet<KeyRef>(inside);
                var baseSet = new HashSet<KeyRef>(baseSelection);
                foreach (var k in baseSelection) if (!insideSet.Contains(k)) result.Add(k);
                foreach (var k in inside) if (!baseSet.Contains(k)) result.Add(k);
            }
            else result.AddRange(inside);
            return result;
        }
    }
}
