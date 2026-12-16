using System;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Evaluation
{
    /// <summary>
    /// <see cref="KeyEase"/> の評価（区間の正規化時刻 t ∈ [0, 1] → ease(t)）。
    /// 4 点ベジェは P0=(0,0)、P1=(x1,y1)、P2=(x2,y2)、P3=(1,1)。X(u) = t を解いてから Y(u) を返す
    /// （重み付き接線と同じ <see cref="CurveEvaluator.SolveBezierParameter"/>）。
    /// </summary>
    public static class EaseMath
    {
        /// <summary>ease を掛けた時刻 ease(t)。None は t のまま。t は 0..1 に制限する。Hold は t &lt; 1 の間 0。</summary>
        public static float Remap(in KeyEase ease, float t) => (float)RemapD(ease, t);

        /// <summary><see cref="Remap"/> の倍精度版（焼き込みの接線計算用）。</summary>
        public static double RemapD(in KeyEase ease, double t)
        {
            switch (ease.Kind)
            {
                case EaseKind.CubicBezier:
                {
                    if (t <= 0.0) return 0.0;
                    if (t >= 1.0) return 1.0;
                    double u = CurveEvaluator.SolveBezierParameter(t, Clamp01(ease.X1), Clamp01(ease.X2));
                    return BezierY(u, ease.Y1, ease.Y2);
                }
                case EaseKind.Hold:
                    return t >= 1.0 ? 1.0 : 0.0;
                default:
                    return t < 0.0 ? 0.0 : (t > 1.0 ? 1.0 : t);
            }
        }

        /// <summary>
        /// d ease / d t（Hold と、制御点が端で垂直な場合は有限の差分で近似）。None は 1。
        /// </summary>
        public static float Slope(in KeyEase ease, float t)
        {
            if (ease.Kind == EaseKind.None) return 1f;
            if (ease.Kind == EaseKind.Hold) return 0f;
            const float h = 1e-3f;
            float a = t - h < 0f ? 0f : t - h;
            float b = t + h > 1f ? 1f : t + h;
            if (!(b > a)) return 1f;
            return (Remap(ease, b) - Remap(ease, a)) / (b - a);
        }

        private static double BezierY(double u, double y1, double y2)
        {
            double iu = 1.0 - u;
            return 3.0 * iu * iu * u * y1 + 3.0 * iu * u * u * y2 + u * u * u;
        }

        private static double Clamp01(double v) => double.IsNaN(v) ? 0.0 : (v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v));
    }
}
