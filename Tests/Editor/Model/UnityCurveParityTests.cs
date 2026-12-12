using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using TangentMode = Dennokoworks.DenAni.Model.Document.TangentMode;
using UnityTangentMode = UnityEditor.AnimationUtility.TangentMode;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>
    /// Unity の AnimationCurve / AnimationUtility との一致を確かめる（Unity 上で実行するテスト）。
    /// 失敗したときは、メッセージのキー列と期待値・実際の値をハンドオフ（WP1.md）の「Unity 上で確認してほしい点」と照合すること。
    /// </summary>
    public class UnityCurveParityTests
    {
        private const float EvalTolerance = 1e-4f;
        private const float TangentTolerance = 1e-4f;

        // ---- 評価 ----

        [Test]
        public void Evaluate_MatchesAnimationCurve_RandomHermite([Values(1, 2, 3, 4, 5)] int seed)
        {
            var rng = new System.Random(seed);
            var keys = RandomKeys(rng, 6, weighted: false, allowConstant: false);
            CompareEvaluation(keys, WrapMode.ClampForever, WrapMode.ClampForever, rng);
        }

        [Test]
        public void Evaluate_MatchesAnimationCurve_Weighted([Values(11, 12, 13, 14, 15)] int seed)
        {
            var rng = new System.Random(seed);
            var keys = RandomKeys(rng, 6, weighted: true, allowConstant: false);
            CompareEvaluation(keys, WrapMode.ClampForever, WrapMode.ClampForever, rng);
        }

        [Test]
        public void Evaluate_MatchesAnimationCurve_WithConstantSegments([Values(21, 22, 23)] int seed)
        {
            var rng = new System.Random(seed);
            var keys = RandomKeys(rng, 7, weighted: rng.Next(2) == 0, allowConstant: true);
            CompareEvaluation(keys, WrapMode.ClampForever, WrapMode.ClampForever, rng);
        }

        [Test]
        public void Evaluate_MatchesAnimationCurve_WrapModes(
            [Values(WrapMode.ClampForever, WrapMode.Loop, WrapMode.PingPong, WrapMode.Once)] WrapMode pre,
            [Values(WrapMode.ClampForever, WrapMode.Loop, WrapMode.PingPong, WrapMode.Once)] WrapMode post)
        {
            var rng = new System.Random(31);
            var keys = RandomKeys(rng, 4, weighted: false, allowConstant: false);
            CompareEvaluation(keys, pre, post, rng, sampleOutside: true);
        }

        [Test]
        public void Evaluate_MatchesAnimationCurve_SingleAndTwoKeys()
        {
            var rng = new System.Random(41);
            CompareEvaluation(new List<Key> { new Key(0.5f, 3f, 1f, 1f) }, WrapMode.ClampForever, WrapMode.ClampForever, rng, sampleOutside: true);
            CompareEvaluation(new List<Key> { new Key(0f, 1f, 4f, 4f), new Key(0.25f, -2f, -3f, -3f) }, WrapMode.Loop, WrapMode.PingPong, rng, sampleOutside: true);
        }

        private static List<Key> RandomKeys(System.Random rng, int count, bool weighted, bool allowConstant)
        {
            var keys = new List<Key>();
            float t = (float)(rng.NextDouble() * 0.5);
            for (int i = 0; i < count; i++)
            {
                float v = (float)(rng.NextDouble() * 4 - 2);
                float inT = (float)(rng.NextDouble() * 6 - 3);
                float outT = (float)(rng.NextDouble() * 6 - 3);
                if (allowConstant && rng.Next(4) == 0) outT = float.PositiveInfinity;
                if (allowConstant && rng.Next(5) == 0) inT = float.PositiveInfinity;
                var k = new Key(t, v, inT, outT, TangentMode.Free, TangentMode.Free, true);
                if (weighted)
                {
                    k.WeightedMode = (WeightedMode)rng.Next(4);
                    k.InWeight = (float)(rng.NextDouble() * 0.9 + 0.05);
                    k.OutWeight = (float)(rng.NextDouble() * 0.9 + 0.05);
                }
                keys.Add(k);
                t += (float)(rng.NextDouble() * 0.8 + 0.05);
            }
            return keys;
        }

        private static void CompareEvaluation(List<Key> keys, WrapMode pre, WrapMode post, System.Random rng, bool sampleOutside = false)
        {
            var curve = new Curve(keys) { PreWrapMode = pre, PostWrapMode = post };
            var unity = new AnimationCurve();
            foreach (var k in curve.Keys) unity.AddKey(k.ToKeyframe());
            unity.preWrapMode = pre;
            unity.postWrapMode = post;
            Assert.AreEqual(curve.Count, unity.length, "AnimationCurve rejected a key");

            float start = curve[0].Time;
            float end = curve[curve.Count - 1].Time;
            float margin = sampleOutside ? Math.Max(0.5f, end - start) * 1.5f : 0f;
            var samples = new List<float>();
            for (int i = 0; i <= 200; i++) samples.Add(Mathf.Lerp(start - margin, end + margin, i / 200f));
            foreach (var k in curve.Keys) samples.Add(k.Time);
            for (int i = 0; i < 50; i++) samples.Add((float)(start - margin + rng.NextDouble() * (end - start + 2 * margin)));

            float range = end - start;
            foreach (float time in samples)
            {
                // Loop の折り返し点そのものは不連続なので、境界のごく近くは比べない
                bool outside = time < start || time > end;
                var wrap = time < start ? pre : post;
                if (outside && wrap == WrapMode.Loop && range > 0f)
                {
                    double phase = (time - start) / (double)range;
                    if (Math.Abs(phase - Math.Round(phase)) < 1e-3) continue;
                }
                float expected = unity.Evaluate(time);
                float actual = curve.Evaluate(time);
                if (Math.Abs(expected - actual) > EvalTolerance * Math.Max(1f, Math.Abs(expected)))
                    Assert.Fail($"Evaluate({time:R}) expected {expected:R} (Unity) but was {actual:R}. pre={pre} post={post}\n{Describe(curve.Keys)}");
            }
        }

        // ---- 自動接線 ----

        [Test]
        public void Tangents_MatchAnimationUtility_PerMode(
            [Values(TangentMode.ClampedAuto, TangentMode.Auto, TangentMode.Linear, TangentMode.Constant, TangentMode.Free)] TangentMode mode,
            [Values(51, 52, 53, 54)] int seed)
        {
            var rng = new System.Random(seed);
            var values = new List<(float t, float v)>();
            float t = 0f;
            for (int i = 0; i < 6; i++)
            {
                values.Add((t, (float)(rng.NextDouble() * 4 - 2)));
                t += (float)(rng.NextDouble() * 0.9 + 0.1);
            }
            CompareTangents(values, i => (mode, mode));
        }

        [Test]
        public void Tangents_MatchAnimationUtility_SpecialShapes(
            [Values(TangentMode.ClampedAuto, TangentMode.Auto)] TangentMode mode)
        {
            // 極値、平坦、等間隔の直線、不等間隔、オーバーシュートしやすい形
            CompareTangents(new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 0f) }, i => (mode, mode));
            CompareTangents(new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 1f), (3f, 2f) }, i => (mode, mode));
            CompareTangents(new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 2f), (3f, 3f) }, i => (mode, mode));
            CompareTangents(new List<(float, float)> { (0f, 0f), (0.1f, 1f), (3f, 2f), (3.2f, 10f) }, i => (mode, mode));
            CompareTangents(new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 1.01f), (3f, 5f) }, i => (mode, mode));
            CompareTangents(new List<(float, float)> { (0f, 5f) }, i => (mode, mode));
            CompareTangents(new List<(float, float)> { (0f, 0f), (1f, 3f) }, i => (mode, mode));
        }

        [Test]
        public void Tangents_MatchAnimationUtility_MixedModes([Values(61, 62, 63)] int seed)
        {
            var rng = new System.Random(seed);
            TangentMode[] modes = { TangentMode.ClampedAuto, TangentMode.Auto, TangentMode.Linear, TangentMode.Constant, TangentMode.Free };
            var values = new List<(float t, float v)>();
            var perKey = new List<(TangentMode, TangentMode)>();
            float t = 0f;
            for (int i = 0; i < 6; i++)
            {
                values.Add((t, (float)(rng.NextDouble() * 4 - 2)));
                perKey.Add((modes[rng.Next(modes.Length)], modes[rng.Next(modes.Length)]));
                t += (float)(rng.NextDouble() * 0.9 + 0.1);
            }
            CompareTangents(values, i => perKey[i]);
        }

        private static void CompareTangents(List<(float t, float v)> values, Func<int, (TangentMode left, TangentMode right)> modes)
        {
            var unity = new AnimationCurve();
            foreach (var (t, v) in values) unity.AddKey(new Keyframe(t, v, 0.5f, -0.5f));
            for (int i = 0; i < unity.length; i++)
            {
                var (l, r) = modes(i);
                AnimationUtility.SetKeyLeftTangentMode(unity, i, (UnityTangentMode)(int)l);
                AnimationUtility.SetKeyRightTangentMode(unity, i, (UnityTangentMode)(int)r);
            }

            // Unity が決めた Broken を含めて同じ入力にする（接線の初期値も同じ）
            var keys = new List<Key>();
            for (int i = 0; i < unity.length; i++)
            {
                var kf = unity[i];
                var input = new Keyframe(kf.time, kf.value, 0.5f, -0.5f);
                keys.Add(Key.FromKeyframe(input,
                    (TangentMode)(int)AnimationUtility.GetKeyLeftTangentMode(unity, i),
                    (TangentMode)(int)AnimationUtility.GetKeyRightTangentMode(unity, i),
                    AnimationUtility.GetKeyBroken(unity, i)));
            }
            TangentRules.UpdateAllTangents(keys);

            for (int i = 0; i < unity.length; i++)
            {
                var kf = unity[i];
                bool ok = Close(kf.inTangent, keys[i].InTangent) && Close(kf.outTangent, keys[i].OutTangent);
                if (!ok)
                {
                    Assert.Fail($"Tangent mismatch at key {i}: Unity in={kf.inTangent:R} out={kf.outTangent:R}, " +
                                $"DenAni in={keys[i].InTangent:R} out={keys[i].OutTangent:R}\n{Describe(keys)}");
                }
            }
        }

        private static bool Close(float a, float b)
        {
            if (float.IsInfinity(a) || float.IsInfinity(b)) return a.Equals(b);
            return Math.Abs(a - b) <= TangentTolerance * Math.Max(1f, Math.Abs(a));
        }

        private static string Describe(IReadOnlyList<Key> keys)
        {
            var sb = new StringBuilder();
            foreach (var k in keys)
                sb.AppendLine($"  t={k.Time:R} v={k.Value:R} in={k.InTangent:R} out={k.OutTangent:R} " +
                              $"modes={k.LeftTangentMode}/{k.RightTangentMode} broken={k.Broken} wm={k.WeightedMode} w={k.InWeight:R}/{k.OutWeight:R}");
            return sb.ToString();
        }
    }
}
