using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>
    /// KeyEase 付きの区間をサンプリングして追加キー（Free の接線付き）に焼く純粋な計算。
    /// 保存する .anim は Unity の接線表現にしか載せられないので、書き出し用のカーブだけをこれで作る（編集モデルには戻さない）。
    /// <list type="bullet">
    /// <item>誤差の許容は <c>tolerance × max(カーブのキー値の幅, その区間の値の幅, 1e-4)</c>。区間を二分しながら、エルミートの近似が許容に入るまで細かくする（最大 <see cref="MaxDepth"/> 段）</item>
    /// <item>Hold は追加キー無しで、左キーの out を Constant（+∞）にする</item>
    /// <item>左キーの out か右キーの in が無限大の区間は、評価でも ease を無視するので焼かない</item>
    /// <item>焼いた区間の両端のキーは接線を Free に固定し（後段の接線の再計算で変わらないように）、その側の重みは外す。出力のキーの Ease はすべて None</item>
    /// </list>
    /// </summary>
    public static class EaseBaker
    {
        /// <summary>既定の誤差の許容（値の幅に対する比。0.5%）。</summary>
        public const float DefaultTolerance = 0.005f;

        /// <summary>1 区間の二分の最大の段数（最大 2^MaxDepth 分割）。</summary>
        public const int MaxDepth = 7;

        /// <summary>焼く必要があるか（最後のキー以外に ease 付きのキーがある）。</summary>
        public static bool HasEase(IReadOnlyList<Key> keys)
        {
            if (keys == null) return false;
            for (int i = 0; i < keys.Count - 1; i++) if (!keys[i].Ease.IsNone) return true;
            return false;
        }

        /// <summary>キー列を焼く（ease が無ければ null）。</summary>
        public static Key[] Bake(IReadOnlyList<Key> keys, float tolerance = DefaultTolerance)
        {
            if (!HasEase(keys)) return null;
            return Bake(keys, PlanSamples(keys, tolerance));
        }

        /// <summary>
        /// 各区間の中間のサンプルの位置（区間内の正規化時刻 0..1、昇順）を決める。区間 i は keys[i] → keys[i+1]。
        /// 焼かない区間と、中間のキーが要らない区間は null。
        /// </summary>
        public static List<double>[] PlanSamples(IReadOnlyList<Key> keys, float tolerance = DefaultTolerance)
        {
            int n = keys.Count;
            var plan = new List<double>[Math.Max(0, n - 1)];
            if (n < 2) return plan;
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            foreach (var k in keys)
            {
                if (float.IsNaN(k.Value) || float.IsInfinity(k.Value)) continue;
                lo = Math.Min(lo, k.Value);
                hi = Math.Max(hi, k.Value);
            }
            double curveRange = hi >= lo ? hi - lo : 0.0;
            for (int i = 0; i < n - 1; i++)
            {
                var k0 = keys[i];
                var k1 = keys[i + 1];
                if (!NeedsSampling(k0, k1)) continue;
                var list = new List<double>();
                double segLo = double.PositiveInfinity, segHi = double.NegativeInfinity;
                for (int s = 0; s <= 16; s++)
                {
                    double v = Value(k0, k1, s / 16.0);
                    segLo = Math.Min(segLo, v);
                    segHi = Math.Max(segHi, v);
                }
                double absTol = Math.Max(1e-7, tolerance) * Math.Max(1e-4, Math.Max(curveRange, segHi - segLo));
                Refine(k0, k1, 0.0, 1.0, 0, absTol, list);
                if (list.Count > 0) plan[i] = list;
            }
            return plan;
        }

        /// <summary>
        /// 計画（<see cref="PlanSamples"/>）に従って焼く。interior[i] は区間 i の中間のサンプル（無ければ null）。
        /// 同じ時刻のキーを持つ複数のカーブ（クォータニオンの成分）に同じ計画の和集合を渡すと、焼いた後も時刻が揃う。
        /// </summary>
        public static Key[] Bake(IReadOnlyList<Key> keys, IReadOnlyList<List<double>> interior)
        {
            int n = keys.Count;
            var output = new List<Key>(n + 8);
            // 先に各キーの in / out の接線を決める
            var work = new Key[n];
            for (int i = 0; i < n; i++) work[i] = keys[i];
            var baked = new bool[Math.Max(0, n - 1)];
            for (int i = 0; i < n - 1; i++)
            {
                var k0 = keys[i];
                var k1 = keys[i + 1];
                var forced = interior != null && i < interior.Count ? interior[i] : null;
                bool hasForced = forced != null && forced.Count > 0;
                if (k0.Ease.IsNone && !hasForced) continue;
                if (k0.Ease.Kind == EaseKind.Hold && NeedsHold(k0, k1))
                {
                    work[i].OutTangent = float.PositiveInfinity;
                    work[i].RightTangentMode = TangentMode.Constant;
                    work[i].Broken = true;
                    work[i].WeightedMode &= ~WeightedMode.Out;
                    continue;
                }
                if (!CanSample(k0, k1) || (k0.Ease.Kind != EaseKind.CubicBezier && !hasForced)) continue;
                baked[i] = true;
                double dt = k1.Time - k0.Time;
                work[i].OutTangent = (float)(Slope(k0, k1, 0.0) / dt);
                work[i + 1].InTangent = (float)(Slope(k0, k1, 1.0) / dt);
                work[i].WeightedMode &= ~WeightedMode.Out;
                work[i + 1].WeightedMode &= ~WeightedMode.In;
            }
            // 焼いた区間に隣り合うキーは接線を Free に固定する
            for (int i = 0; i < n; i++)
            {
                bool touched = (i > 0 && baked[i - 1]) || (i < n - 1 && baked[i]);
                if (!touched) continue;
                work[i].LeftTangentMode = TangentMode.Free;
                if (work[i].RightTangentMode != TangentMode.Constant) work[i].RightTangentMode = TangentMode.Free;
                work[i].Broken = !work[i].InTangent.Equals(work[i].OutTangent);
            }

            for (int i = 0; i < n; i++)
            {
                var k = work[i];
                k.Ease = KeyEase.None;
                output.Add(k);
                if (i >= n - 1 || !baked[i]) continue;
                var list = interior != null && i < interior.Count ? interior[i] : null;
                if (list == null) continue;
                var k0 = keys[i];
                var k1 = keys[i + 1];
                double dt = k1.Time - k0.Time;
                float last = k0.Time;
                foreach (double tau in list)
                {
                    float time = (float)(k0.Time + tau * dt);
                    if (!(time > last) || !(time < k1.Time)) continue;
                    float v = (float)Value(k0, k1, tau);
                    float s = (float)(Slope(k0, k1, tau) / dt);
                    var ik = new Key(time, v, s, s, TangentMode.Free, TangentMode.Free, false);
                    output.Add(ik);
                    last = time;
                }
            }
            return output.ToArray();
        }

        /// <summary>焼く（ease を解く）対象の区間か。None / Hold / 無限大の接線の区間は false。</summary>
        public static bool NeedsSampling(in Key k0, in Key k1) => k0.Ease.Kind == EaseKind.CubicBezier && CanSample(k0, k1);

        private static bool CanSample(in Key k0, in Key k1) =>
            k1.Time > k0.Time && !float.IsInfinity(k0.OutTangent) && !float.IsInfinity(k1.InTangent);

        private static bool NeedsHold(in Key k0, in Key k1) => k1.Time > k0.Time;

        private static void Refine(in Key k0, in Key k1, double a, double b, int depth, double absTol, List<double> output)
        {
            double fa = Value(k0, k1, a), fb = Value(k0, k1, b);
            double sa = Slope(k0, k1, a), sb = Slope(k0, k1, b);
            double d = b - a;
            double worst = 0.0;
            for (int j = 1; j < 8; j++)
            {
                double s = j / 8.0;
                double approx = CurveEvaluator.Hermite((float)s, (float)fa, (float)(sa * d), (float)(sb * d), (float)fb);
                double truth = Value(k0, k1, a + s * d);
                worst = Math.Max(worst, Math.Abs(approx - truth));
            }
            if (worst <= absTol || depth >= MaxDepth) return;
            double m = (a + b) * 0.5;
            Refine(k0, k1, a, m, depth + 1, absTol, output);
            output.Add(m);
            Refine(k0, k1, m, b, depth + 1, absTol, output);
        }

        /// <summary>区間内の正規化時刻 tau（ease 適用前）での値。<see cref="CurveEvaluator.EvaluateSegment"/> と同じ式（倍精度）。</summary>
        public static double Value(in Key k0, in Key k1, double tau)
        {
            double dt = k1.Time - k0.Time;
            double e = EaseMath.RemapD(k0.Ease, tau);
            double m0 = k0.OutTangent * dt;
            double m1 = k1.InTangent * dt;
            if (k0.IsOutWeighted || k1.IsInWeighted)
            {
                float w0 = k0.IsOutWeighted ? k0.OutWeight : Key.DefaultWeight;
                float w1 = k1.IsInWeighted ? k1.InWeight : Key.DefaultWeight;
                return CurveEvaluator.WeightedBezier((float)e, k0.Value, (float)m0, w0, k1.Value, (float)m1, w1);
            }
            double e2 = e * e, e3 = e2 * e;
            return (2 * e3 - 3 * e2 + 1) * k0.Value + (e3 - 2 * e2 + e) * m0 + (e3 - e2) * m1 + (-2 * e3 + 3 * e2) * k1.Value;
        }

        /// <summary>d 値 / d tau（正規化時刻あたり）。数値微分（端は片側）。</summary>
        public static double Slope(in Key k0, in Key k1, double tau)
        {
            bool weighted = k0.IsOutWeighted || k1.IsInWeighted;
            double h = weighted ? 1e-3 : 1e-6;
            double a = Math.Max(0.0, tau - h), b = Math.Min(1.0, tau + h);
            if (!(b > a)) return 0.0;
            return (Value(k0, k1, b) - Value(k0, k1, a)) / (b - a);
        }
    }
}
