using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>縦軸（表示値 ⇄ ピクセルの y。上が大きい値）。</summary>
    public readonly struct CurveAxis
    {
        public CurveAxis(float min, float max, float height)
        {
            Min = min;
            Max = max;
            Height = Mathf.Max(1f, height);
        }

        public float Min { get; }
        public float Max { get; }
        public float Height { get; }
        public float Span => Mathf.Max(1e-6f, Max - Min);
        /// <summary>表示値 1 あたりのピクセル数。</summary>
        public float PixelsPerValue => Height / Span;

        public float ValueToY(float v) => (1f - (v - Min) / Span) * Height;
        public float YToValue(float y) => Min + (1f - y / Height) * Span;
    }

    /// <summary>トラックの値と表示値の対応（表示値 = (値 - Offset) * Scale）。正規化表示のために、トラックごとに持つ。</summary>
    public readonly struct TrackValueMap
    {
        public TrackValueMap(float offset, float scale)
        {
            Offset = offset;
            Scale = Mathf.Abs(scale) < 1e-9f ? 1f : scale;
        }

        public float Offset { get; }
        public float Scale { get; }
        public static TrackValueMap Identity => new TrackValueMap(0f, 1f);

        public float ToDisplay(float value) => (value - Offset) * Scale;
        public float FromDisplay(float display) => display / Scale + Offset;
        /// <summary>傾き（値/秒）の変換。</summary>
        public float SlopeToDisplay(float slope) => slope * Scale;
        public float SlopeFromDisplay(float slope) => slope / Scale;
    }

    /// <summary>
    /// カーブビューの座標変換と当たり判定（純粋な関数。UI Toolkit に依存しない。テストできる）。
    /// 横は <see cref="TimelineScale"/>（フレーム ⇄ x）、縦は <see cref="CurveAxis"/>、値の対応は <see cref="TrackValueMap"/>。
    /// </summary>
    public static class CurveViewMath
    {
        /// <summary>Muscle の可動域（正規化した値）の限界。これを越えると警告の赤で描く。</summary>
        public const float MuscleLimit = 1f;
        /// <summary>ハンドルの標準の長さ（ピクセル）。</summary>
        public const float HandleLength = 44f;
        /// <summary>キーとハンドルの当たりの半径（ピクセル）。</summary>
        public const float KeyHitRadius = 8f;
        public const float HandleHitRadius = 7f;
        /// <summary>傾き（値/秒）の絶対値の上限（ハンドルを真上に近づけたときの暴走を防ぐ）。</summary>
        public const float MaxSlope = 1e5f;

        /// <summary>Muscle のトラックで値が可動域を越えているか。</summary>
        public static bool IsOvershoot(ChannelId channel, float value) =>
            channel.Kind == ChannelKind.Muscle && (value > MuscleLimit + 1e-4f || value < -MuscleLimit - 1e-4f);

        /// <summary>
        /// トラックの値の対応。正規化しないとき、または Muscle（元から -1〜1）は恒等。
        /// 正規化するときは、キーの値の範囲が -1〜1 になるようにする（範囲が無ければ中央に寄せるだけ）。
        /// </summary>
        public static TrackValueMap ComputeMap(ChannelId channel, IReadOnlyCurve curve, bool normalize)
        {
            if (!normalize || channel.Kind == ChannelKind.Muscle || curve == null || curve.Count == 0) return TrackValueMap.Identity;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var k in curve.Keys)
            {
                if (float.IsNaN(k.Value) || float.IsInfinity(k.Value)) continue;
                min = Mathf.Min(min, k.Value);
                max = Mathf.Max(max, k.Value);
            }
            if (float.IsInfinity(min)) return TrackValueMap.Identity;
            float half = (max - min) * 0.5f;
            float center = (max + min) * 0.5f;
            return half < 1e-6f ? new TrackValueMap(center, 1f) : new TrackValueMap(center, 1f / half);
        }

        /// <summary>値の範囲に余白を足して縦軸の範囲にする（範囲が潰れていれば広げる。無効なら -1〜1）。</summary>
        public static void PadRange(ref float min, ref float max, float padFraction = 0.1f)
        {
            if (float.IsInfinity(min) || float.IsInfinity(max) || float.IsNaN(min) || float.IsNaN(max)) { min = -1f; max = 1f; }
            if (max - min < 1e-4f) { min -= 0.5f; max += 0.5f; }
            float pad = (max - min) * padFraction;
            min -= pad;
            max += pad;
        }

        public static float TimeToX(TimelineScale scale, float time, float fps) => scale.FrameToX((float)FrameMath.TimeToFrame(time, fps));
        public static float XToTime(TimelineScale scale, float x, float fps) => Mathf.Max(0f, scale.XToFrame(x)) / fps;

        /// <summary>キーのピクセル座標（表示値で）。</summary>
        public static Vector2 KeyPosition(TimelineScale scale, in CurveAxis axis, in TrackValueMap map, in Key key, float fps) =>
            new Vector2(TimeToX(scale, key.Time, fps), axis.ValueToY(map.ToDisplay(key.Value)));

        /// <summary>
        /// ハンドルの先端のキーからの差（ピクセル）。
        /// slope は傾き（値/秒、トラックの値）。length は先端までの長さ。重み付きなら weightDx（区間の横幅 × 重み）で横方向の長さを決める。
        /// 傾きが無限（Constant）なら null（ハンドルを出さない）。
        /// </summary>
        public static Vector2? HandleOffset(float slope, bool isOut, in TrackValueMap map, in CurveAxis axis, float pixelsPerSecond, float length, float? weightDx = null)
        {
            if (float.IsNaN(slope) || float.IsInfinity(slope) || pixelsPerSecond <= 0f) return null;
            float screenSlope = -map.SlopeToDisplay(slope) * axis.PixelsPerValue / pixelsPerSecond;
            float dx = weightDx.HasValue ? Mathf.Max(2f, weightDx.Value) : length / Mathf.Sqrt(1f + screenSlope * screenSlope);
            var off = new Vector2(dx, screenSlope * dx);
            return isOut ? off : -off;
        }

        /// <summary>
        /// ドラッグしているハンドルの先端（キーからの差 delta、ピクセル）から傾き（値/秒、トラックの値）を求める。
        /// out 側は右（x &gt; 0）、in 側は左（x &lt; 0）にあるものとして、反対側へ行ったら横を 1 ピクセルに丸める。
        /// </summary>
        public static float SlopeFromHandle(Vector2 delta, bool isOut, in TrackValueMap map, in CurveAxis axis, float pixelsPerSecond)
        {
            float dx = isOut ? Mathf.Max(1f, delta.x) : Mathf.Min(-1f, delta.x);
            float screenSlope = delta.y / dx;
            float displaySlope = -screenSlope * pixelsPerSecond / axis.PixelsPerValue;
            return Mathf.Clamp(map.SlopeFromDisplay(displaySlope), -MaxSlope, MaxSlope);
        }

        /// <summary>ハンドルの重み（0〜1）。横方向の長さ / 区間の横幅。</summary>
        public static float WeightFromHandle(Vector2 delta, bool isOut, float segmentWidthPixels)
        {
            if (segmentWidthPixels < 1f) return Key.DefaultWeight;
            float dx = isOut ? delta.x : -delta.x;
            return Mathf.Clamp(dx / segmentWidthPixels, 0.01f, 1f);
        }

        /// <summary>点 p に最も近い点（max 以内）の添字（無ければ -1）。</summary>
        public static int NearestPoint(IReadOnlyList<Vector2> points, Vector2 p, float max)
        {
            int best = -1;
            float bestD = max;
            for (int i = 0; i < points.Count; i++)
            {
                float d = Vector2.Distance(points[i], p);
                if (d <= bestD) { bestD = d; best = i; }
            }
            return best;
        }

        /// <summary>2 点で作る矩形（向きは問わない）。</summary>
        public static Rect RectFromPoints(Vector2 a, Vector2 b) =>
            Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        /// <summary>縦軸を factor 倍に拡大縮小する（pivotValue を中心に。factor &gt; 1 で広げる = 縮小表示）。</summary>
        public static void ZoomRange(ref float min, ref float max, float pivotValue, float factor)
        {
            min = pivotValue + (min - pivotValue) * factor;
            max = pivotValue + (max - pivotValue) * factor;
            if (max - min < 1e-4f) { float c = (min + max) * 0.5f; min = c - 5e-5f; max = c + 5e-5f; }
        }
    }
}
