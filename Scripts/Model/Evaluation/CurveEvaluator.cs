using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Evaluation
{
    /// <summary>
    /// UnityEngine.AnimationCurve.Evaluate と同じ規則でカーブを評価する。
    /// <list type="bullet">
    /// <item>キーが無ければ 0、1 つならその値</item>
    /// <item>範囲外: PreWrapMode / PostWrapMode が Loop / PingPong なら時刻を折り返し、それ以外は端のキーの値</item>
    /// <item>区間: 左キーの out 接線か右キーの in 接線が無限大なら左キーの値（Constant）</item>
    /// <item>左キーの out か右キーの in が重み付きなら 3 次ベジェ（時間方向を解く）。それ以外はエルミート</item>
    /// </list>
    /// 区間の左キーに KeyEase があれば、正規化時刻 t を ease(t)（<see cref="EaseMath"/>）に置き換えてから同じ評価をする。
    /// </summary>
    public static class CurveEvaluator
    {
        /// <summary>カーブを評価する。</summary>
        public static float Evaluate(IReadOnlyCurve curve, float time)
        {
            if (curve == null) throw new ArgumentNullException(nameof(curve));
            return Evaluate(curve.Keys, time, curve.PreWrapMode, curve.PostWrapMode);
        }

        /// <summary>キー列を評価する（キーは時刻順であること）。</summary>
        public static float Evaluate(IReadOnlyList<Key> keys, float time, WrapMode preWrap = WrapMode.ClampForever, WrapMode postWrap = WrapMode.ClampForever)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            int n = keys.Count;
            if (n == 0) return 0f;
            if (n == 1) return keys[0].Value;

            float start = keys[0].Time;
            float end = keys[n - 1].Time;
            if (float.IsNaN(time)) return keys[0].Value;

            if (time < start)
            {
                if (!TryWrap(preWrap, start, end, ref time)) return keys[0].Value;
            }
            else if (time > end || (time == end && postWrap == WrapMode.Loop))
            {
                // Loop は終端の時刻ちょうどで先頭に戻る（AnimationCurve.Evaluate と同じ）
                if (!TryWrap(postWrap, start, end, ref time)) return keys[n - 1].Value;
            }

            int i = FindSegment(keys, time);
            if (i >= n - 1) return keys[n - 1].Value;
            return EvaluateSegment(keys[i], keys[i + 1], time);
        }

        /// <summary>
        /// ステップ評価で、キーの時刻とみなす許容差（秒）。評価する時刻の直後（この範囲内）にキーがあれば、そのキーの値を返す
        /// （フレームの時刻とキーの時刻の丸め誤差で、キーの上なのに前のキーの値になるのを防ぐ）。
        /// </summary>
        public const float StepTimeTolerance = 1e-5f;

        /// <summary>
        /// ステップ評価（ブロッキングの表示用。UI_UX_PLAN.md §4.5）: キーの間は前のキーの値を保つ。キーの上ではそのキーの値。
        /// 先頭より前と末尾より後、ラップモードの扱いは <see cref="Evaluate(IReadOnlyCurve, float)"/> と同じ。保存するカーブは変えない。
        /// </summary>
        public static float EvaluateStep(IReadOnlyCurve curve, float time)
        {
            if (curve == null) throw new ArgumentNullException(nameof(curve));
            return EvaluateStep(curve.Keys, time, curve.PreWrapMode, curve.PostWrapMode);
        }

        /// <summary>キー列をステップ評価する（キーは時刻順であること）。</summary>
        public static float EvaluateStep(IReadOnlyList<Key> keys, float time, WrapMode preWrap = WrapMode.ClampForever, WrapMode postWrap = WrapMode.ClampForever)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            int n = keys.Count;
            if (n == 0) return 0f;
            if (n == 1) return keys[0].Value;

            float start = keys[0].Time;
            float end = keys[n - 1].Time;
            if (float.IsNaN(time)) return keys[0].Value;

            if (time < start)
            {
                if (start - time <= StepTimeTolerance) return keys[0].Value;
                if (!TryWrap(preWrap, start, end, ref time)) return keys[0].Value;
            }
            else if (time > end || (time == end && postWrap == WrapMode.Loop))
            {
                if (!TryWrap(postWrap, start, end, ref time)) return keys[n - 1].Value;
            }

            return keys[FindSegment(keys, time + StepTimeTolerance)].Value;
        }

        /// <summary>step なら <see cref="EvaluateStep(IReadOnlyCurve, float)"/>、そうでなければ <see cref="Evaluate(IReadOnlyCurve, float)"/>。</summary>
        public static float Evaluate(IReadOnlyCurve curve, float time, bool step) => step ? EvaluateStep(curve, time) : Evaluate(curve, time);

        /// <summary>time を含む区間の左キーのインデックス（keys[i].Time &lt;= time となる最大の i）。time が先頭より前なら 0。</summary>
        public static int FindSegment(IReadOnlyList<Key> keys, float time)
        {
            int lo = 0, hi = keys.Count - 1, result = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (keys[mid].Time <= time)
                {
                    result = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }
            return result;
        }

        /// <summary>2 つのキーの間の区間を評価する。</summary>
        public static float EvaluateSegment(in Key k0, in Key k1, float time)
        {
            float dt = k1.Time - k0.Time;
            if (!(dt > 0f)) return k0.Value;
            if (float.IsInfinity(k0.OutTangent) || float.IsInfinity(k1.InTangent)) return k0.Value;

            float t = (time - k0.Time) / dt;
            if (t < 0f) t = 0f;
            else if (t > 1f) t = 1f;
            if (!k0.Ease.IsNone) t = EaseMath.Remap(k0.Ease, t);

            float m0 = k0.OutTangent * dt;
            float m1 = k1.InTangent * dt;

            if (k0.IsOutWeighted || k1.IsInWeighted)
            {
                float w0 = k0.IsOutWeighted ? k0.OutWeight : Key.DefaultWeight;
                float w1 = k1.IsInWeighted ? k1.InWeight : Key.DefaultWeight;
                return WeightedBezier(t, k0.Value, m0, w0, k1.Value, m1, w1);
            }
            return Hermite(t, k0.Value, m0, m1, k1.Value);
        }

        /// <summary>3 次エルミート補間（m0, m1 は区間長で掛けた接線）。</summary>
        public static float Hermite(float t, float v0, float m0, float m1, float v1)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            float a = 2f * t3 - 3f * t2 + 1f;
            float b = t3 - 2f * t2 + t;
            float c = t3 - t2;
            float d = -2f * t3 + 3f * t2;
            return a * v0 + b * m0 + c * m1 + d * v1;
        }

        /// <summary>
        /// 重み付き接線の区間を評価する。制御点は時間方向 (0, w0, 1 - w1, 1)、値方向 (v0, v0 + w0·m0, v1 − w1·m1, v1)。
        /// 時間方向の 3 次式を t について解いてから値を求める。重みは 0..1 に制限する。
        /// </summary>
        public static float WeightedBezier(float t, float v0, float m0, float w0, float v1, float m1, float w1)
        {
            w0 = Clamp01(w0);
            w1 = Clamp01(w1);
            double u = SolveBezierParameter(t, w0, 1.0 - w1);
            double iu = 1.0 - u;
            double p1 = v0 + w0 * (double)m0;
            double p2 = v1 - w1 * (double)m1;
            double y = iu * iu * iu * v0 + 3.0 * iu * iu * u * p1 + 3.0 * iu * u * u * p2 + u * u * u * v1;
            return (float)y;
        }

        /// <summary>x(u) = 3·x1·u(1−u)² + 3·x2·u²(1−u) + u³ = x を u ∈ [0, 1] について解く（ニュートン法と二分法）。</summary>
        public static double SolveBezierParameter(double x, double x1, double x2)
        {
            if (x <= 0.0) return 0.0;
            if (x >= 1.0) return 1.0;
            double lo = 0.0, hi = 1.0, u = x;
            for (int iter = 0; iter < 64; iter++)
            {
                double iu = 1.0 - u;
                double fx = 3.0 * x1 * u * iu * iu + 3.0 * x2 * u * u * iu + u * u * u - x;
                if (Math.Abs(fx) < 1e-10) break;
                if (fx > 0) hi = u; else lo = u;
                double d = 3.0 * x1 * iu * iu + 6.0 * (x2 - x1) * u * iu + 3.0 * (1.0 - x2) * u * u;
                double next = d > 1e-12 ? u - fx / d : 0.5 * (lo + hi);
                if (next <= lo || next >= hi) next = 0.5 * (lo + hi);
                if (Math.Abs(next - u) < 1e-14) { u = next; break; }
                u = next;
            }
            return u;
        }

        /// <summary>ラップモードで時刻を [start, end] に折り返す。折り返さないモードなら false。</summary>
        public static bool TryWrap(WrapMode mode, float start, float end, ref float time)
        {
            float length = end - start;
            if (!(length > 0f)) return false;
            switch (mode)
            {
                case WrapMode.Loop:
                    time = start + Repeat(time - start, length);
                    return true;
                case WrapMode.PingPong:
                    time = start + PingPong(time - start, length);
                    return true;
                default:
                    return false;
            }
        }

        private static float Repeat(float t, float length)
        {
            float r = t - (float)Math.Floor(t / length) * length;
            if (r < 0f) r = 0f;
            if (r > length) r = length;
            return r;
        }

        private static float PingPong(float t, float length)
        {
            t = Repeat(t, length * 2f);
            return length - Math.Abs(t - length);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
