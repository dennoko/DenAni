using System;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>
    /// XPBD の計算カーネル（ARCHITECTURE.md §10.6）。static メソッドで、Span / ReadOnlySpan だけを受け取る。
    /// ガウス・ザイデル型で、静的な解なので Δt = 1（α̃ = α）。更新式:
    /// <code>Δλ = (−C − α λ) / (Σ w_k |∇_k C|² + α);  x_k += w_k ∇_k C Δλ;  λ += Δλ</code>
    /// アロケーションをしない。lambda は拘束と同じ長さであること。
    /// </summary>
    public static class XpbdKernels
    {
        private const float Epsilon = 1e-9f;

        /// <summary>距離の拘束。</summary>
        public static void SolveDistance(Span<Vector3> x, ReadOnlySpan<float> w, ReadOnlySpan<DistanceConstraint> c, Span<float> lambda)
        {
            for (int i = 0; i < c.Length; i++)
            {
                var k = c[i];
                float wa = w[k.A], wb = w[k.B];
                float wsum = wa + wb;
                if (wsum <= 0f) continue;
                Vector3 d = x[k.A] - x[k.B];
                float len = Length(d);
                if (len < Epsilon) continue;
                Vector3 n = d / len;
                float C = len - k.RestLength;
                float dl = (-C - k.Compliance * lambda[i]) / (wsum + k.Compliance);
                lambda[i] += dl;
                x[k.A] += n * (wa * dl);
                x[k.B] -= n * (wb * dl);
            }
        }

        /// <summary>点の拘束（エフェクタ、姿勢保持）。</summary>
        public static void SolvePoint(Span<Vector3> x, ReadOnlySpan<float> w, ReadOnlySpan<PointConstraint> c, Span<float> lambda)
        {
            for (int i = 0; i < c.Length; i++)
            {
                var k = c[i];
                float wp = w[k.Particle];
                if (wp <= 0f) continue;
                Vector3 d = x[k.Particle] - k.Target;
                float len = Length(d);
                if (len < Epsilon) continue;
                Vector3 n = d / len;
                float dl = (-len - k.Compliance * lambda[i]) / (wp + k.Compliance);
                lambda[i] += dl;
                x[k.Particle] += n * (wp * dl);
            }
        }

        /// <summary>曲げ方向の拘束（不等式。違反しているときだけ中間の関節を曲げ方向の側へ押し出す）。</summary>
        public static void SolveHinge(Span<Vector3> x, ReadOnlySpan<float> w, ReadOnlySpan<HingeConstraint> c)
        {
            for (int i = 0; i < c.Length; i++)
            {
                var k = c[i];
                float wm = w[k.Mid];
                if (wm <= 0f) continue;
                Vector3 a = x[k.Root];
                Vector3 axis = x[k.End] - a;
                float axisLen = Length(axis);
                if (axisLen < Epsilon) continue;
                Vector3 u = axis / axisLen;
                Vector3 v = x[k.Mid] - a;
                Vector3 perp = v - u * Dot(v, u);
                Vector3 pole = k.Pole - u * Dot(k.Pole, u);
                float poleLen = Length(pole);
                if (poleLen < Epsilon) continue;
                pole /= poleLen;
                float margin = k.Margin * Length(v);
                float C = Dot(perp, pole) - margin;
                if (C >= 0f) continue;
                x[k.Mid] += pole * (-C);
            }
        }

        /// <summary>円錐制限。違反しているとき、末端 c を円錐の境界の方向へ動かす。</summary>
        public static void SolveCone(Span<Vector3> x, ReadOnlySpan<float> w, ReadOnlySpan<ConeConstraint> c, Span<float> lambda)
        {
            for (int i = 0; i < c.Length; i++)
            {
                var k = c[i];
                float wc = w[k.C];
                if (wc <= 0f) continue;
                Vector3 d1 = x[k.B] - x[k.A];
                float l1 = Length(d1);
                Vector3 d2 = x[k.C] - x[k.B];
                float l2 = Length(d2);
                if (l1 < Epsilon || l2 < Epsilon) continue;
                d1 /= l1;
                Vector3 d2n = d2 / l2;
                float cos = Dot(d1, d2n);
                if (cos >= k.CosMax) continue;
                Vector3 side = d2n - d1 * cos;
                float sideLen = Length(side);
                Vector3 sn = sideLen > Epsilon ? side / sideLen : AnyPerpendicular(d1);
                float sinMax = (float)Math.Sqrt(Math.Max(0f, 1f - k.CosMax * k.CosMax));
                Vector3 target = x[k.B] + (d1 * k.CosMax + sn * sinMax) * l2;
                Vector3 diff = x[k.C] - target;
                float len = Length(diff);
                if (len < Epsilon) continue;
                Vector3 n = diff / len;
                float dl = (-len - k.Compliance * lambda[i]) / (wc + k.Compliance);
                lambda[i] += dl;
                x[k.C] += n * (wc * dl);
            }
        }

        /// <summary>接触（不等式）。</summary>
        public static void SolveContact(Span<Vector3> x, ReadOnlySpan<float> w, ReadOnlySpan<ContactConstraint> c, Span<float> lambda)
        {
            for (int i = 0; i < c.Length; i++)
            {
                var k = c[i];
                float wp = w[k.Particle];
                if (wp <= 0f) continue;
                float C = Dot(k.Normal, x[k.Particle] - k.Point) - k.Radius;
                if (C >= 0f) continue;
                float dl = (-C - k.Compliance * lambda[i]) / (wp + k.Compliance);
                if (lambda[i] + dl < 0f) dl = -lambda[i];
                lambda[i] += dl;
                x[k.Particle] += k.Normal * (wp * dl);
            }
        }

        /// <summary>接触の違反量の最大値（診断とテスト用）。</summary>
        public static float MaxContactViolation(ReadOnlySpan<Vector3> x, ReadOnlySpan<ContactConstraint> c)
        {
            float worst = 0f;
            for (int i = 0; i < c.Length; i++)
            {
                if (c[i].Compliance > 0f) continue;
                float C = Dot(c[i].Normal, x[c[i].Particle] - c[i].Point) - c[i].Radius;
                if (-C > worst) worst = -C;
            }
            return worst;
        }

        /// <summary>距離の拘束の誤差の最大値（診断とテスト用）。</summary>
        public static float MaxDistanceError(ReadOnlySpan<Vector3> x, ReadOnlySpan<DistanceConstraint> c, bool rigidOnly = true)
        {
            float worst = 0f;
            for (int i = 0; i < c.Length; i++)
            {
                if (rigidOnly && c[i].Compliance > 0f) continue;
                float e = Math.Abs(Length(x[c[i].A] - x[c[i].B]) - c[i].RestLength);
                if (e > worst) worst = e;
            }
            return worst;
        }

        private static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static float Length(Vector3 v) => (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        private static Vector3 AnyPerpendicular(Vector3 n)
        {
            Vector3 other = Math.Abs(n.x) < 0.9f ? new Vector3(1f, 0f, 0f) : new Vector3(0f, 1f, 0f);
            Vector3 p = new Vector3(n.y * other.z - n.z * other.y, n.z * other.x - n.x * other.z, n.x * other.y - n.y * other.x);
            float l = Length(p);
            return l > Epsilon ? p / l : new Vector3(0f, 0f, 1f);
        }
    }
}
