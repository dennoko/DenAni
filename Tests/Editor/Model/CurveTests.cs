using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using NUnit.Framework;
using UnityEngine;
using TangentMode = Dennokoworks.DenAni.Model.Document.TangentMode;

namespace Dennokoworks.DenAni.Tests.Model
{
    public class KeyTests
    {
        [Test]
        public void TimeValueConstructor_DefaultsToClampedAuto()
        {
            var k = new Key(1f, 2f);
            Assert.AreEqual(TangentMode.ClampedAuto, k.LeftTangentMode);
            Assert.AreEqual(TangentMode.ClampedAuto, k.RightTangentMode);
            Assert.IsFalse(k.Broken);
            Assert.AreEqual(Key.DefaultWeight, k.InWeight);
            Assert.AreEqual(Key.DefaultWeight, k.OutWeight);
            Assert.AreEqual(WeightedMode.None, k.WeightedMode);
            Assert.IsTrue(k.Ease.IsNone);
        }

        [Test]
        public void TangentConstructor_IsFree_BrokenWhenDifferent()
        {
            var same = new Key(0f, 0f, 1f, 1f);
            Assert.AreEqual(TangentMode.Free, same.LeftTangentMode);
            Assert.IsFalse(same.Broken);
            var diff = new Key(0f, 0f, 1f, 2f);
            Assert.IsTrue(diff.Broken);
        }

        [TestCase(TangentMode.Free, TangentMode.Free, false)]
        [TestCase(TangentMode.ClampedAuto, TangentMode.ClampedAuto, false)]
        [TestCase(TangentMode.Linear, TangentMode.Constant, true)]
        [TestCase(TangentMode.Auto, TangentMode.Linear, true)]
        [TestCase(TangentMode.Constant, TangentMode.ClampedAuto, false)]
        public void UnityTangentModeBits_RoundTrip(TangentMode left, TangentMode right, bool broken)
        {
            var k = new Key(0f, 0f, 0f, 0f, left, right, broken);
            int bits = k.ToUnityTangentModeBits();
            Key.DecodeUnityTangentModeBits(bits, out var l, out var r, out var b);
            Assert.AreEqual(left, l);
            Assert.AreEqual(right, r);
            Assert.AreEqual(broken, b);
        }

        [Test]
        public void UnityTangentModeBits_MatchUnityLayout()
        {
            // Unity: bit0 = broken, bits1-4 = left, bits5-8 = right
            var k = new Key(0f, 0f, 0f, 0f, TangentMode.Linear, TangentMode.ClampedAuto, true);
            Assert.AreEqual(1 | (2 << 1) | (4 << 5), k.ToUnityTangentModeBits());
        }

        [Test]
        public void Keyframe_RoundTrip()
        {
            var k = new Key(0.5f, 2f, 1.5f, -0.5f, TangentMode.Free, TangentMode.Linear, true)
            {
                InWeight = 0.2f,
                OutWeight = 0.7f,
                WeightedMode = WeightedMode.Both,
            };
            var kf = k.ToKeyframe();
            Assert.AreEqual(0.5f, kf.time);
            Assert.AreEqual(2f, kf.value);
            Assert.AreEqual(1.5f, kf.inTangent);
            Assert.AreEqual(-0.5f, kf.outTangent);
            Assert.AreEqual(0.2f, kf.inWeight);
            Assert.AreEqual(0.7f, kf.outWeight);
            Assert.AreEqual(WeightedMode.Both, kf.weightedMode);
            var back = Key.FromKeyframe(kf, TangentMode.Free, TangentMode.Linear, true);
            Assert.AreEqual(k, back);
        }

        [Test]
        public void Equality_TreatsNaNAsEqualAndDetectsEase()
        {
            var a = new Key(0f, float.NaN);
            var b = new Key(0f, float.NaN);
            Assert.AreEqual(a, b);
            b.Ease = KeyEase.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f);
            Assert.AreNotEqual(a, b);
        }

        [Test]
        public void WithHelpers_DoNotMutateOriginal()
        {
            var k = new Key(1f, 2f);
            var t = k.WithTime(3f).WithValue(4f).WithTangents(5f, 6f).WithTangentModes(TangentMode.Linear, TangentMode.Free);
            Assert.AreEqual(1f, k.Time);
            Assert.AreEqual(3f, t.Time);
            Assert.AreEqual(4f, t.Value);
            Assert.AreEqual(5f, t.InTangent);
            Assert.AreEqual(6f, t.OutTangent);
            Assert.AreEqual(TangentMode.Linear, t.LeftTangentMode);
        }
    }

    public class CurveTests
    {
        [Test]
        public void AddKey_KeepsOrder_AndRejectsDuplicates()
        {
            var c = new Curve();
            Assert.AreEqual(0, c.AddKey(new Key(1f, 1f)));
            Assert.AreEqual(0, c.AddKey(new Key(0f, 0f)));
            Assert.AreEqual(2, c.AddKey(new Key(2f, 2f)));
            Assert.AreEqual(-1, c.AddKey(new Key(1f, 5f)));
            Assert.AreEqual(-1, c.AddKey(new Key(1f + 5e-6f, 5f)), "Within tolerance counts as duplicate");
            Assert.AreEqual(3, c.Count);
            Assert.AreEqual(1f, c[1].Value);
        }

        [Test]
        public void SetKey_ReplacesExisting()
        {
            var c = ModelTestUtil.AutoCurve(0f, 0f, 1f, 1f);
            int i = c.SetKey(new Key(1f, 5f));
            Assert.AreEqual(1, i);
            Assert.AreEqual(2, c.Count);
            Assert.AreEqual(5f, c[1].Value);
            Assert.AreEqual(1, c.SetKey(new Key(0.5f, 9f)));
            Assert.AreEqual(3, c.Count);
        }

        [Test]
        public void FindKeyIndex_UsesToleranceAndPicksNearest()
        {
            var c = new Curve(new[] { new Key(0f, 0f), new Key(1f, 1f), new Key(1.00002f, 2f) });
            Assert.AreEqual(1, c.FindKeyIndex(1f));
            Assert.AreEqual(2, c.FindKeyIndex(1.000021f));
            Assert.AreEqual(-1, c.FindKeyIndex(0.5f));
            Assert.AreEqual(2, c.FindKeyIndex(1.00002f, 0f));
            Assert.AreEqual(1, c.FindKeyIndex(1.000005f, 1e-4f), "nearest within a wide tolerance");
            Assert.AreEqual(-1, new Curve().FindKeyIndex(0f));
        }

        [Test]
        public void MoveKey_Reorders_AndKeepsTimeOnCollision()
        {
            var c = new Curve(new[] { new Key(0f, 0f), new Key(1f, 1f), new Key(2f, 2f) });
            int i = c.MoveKey(0, new Key(3f, 10f));
            Assert.AreEqual(2, i);
            Assert.AreEqual(3f, c[2].Time);
            Assert.AreEqual(1f, c[0].Time);
            int j = c.MoveKey(0, new Key(2f, 20f)); // 2 にはキーがある → 時刻は元の 1
            Assert.AreEqual(0, j);
            Assert.AreEqual(1f, c[0].Time);
            Assert.AreEqual(20f, c[0].Value);
            Assert.Throws<ArgumentOutOfRangeException>(() => c.MoveKey(5, new Key(0f, 0f)));
        }

        [Test]
        public void SetKeys_SortsStably_KeepsDuplicates()
        {
            var c = new Curve();
            c.SetKeys(new[] { new Key(2f, 2f), new Key(1f, 10f), new Key(0f, 0f), new Key(1f, 11f) });
            Assert.AreEqual(4, c.Count);
            Assert.AreEqual(new[] { 0f, 1f, 1f, 2f }, new[] { c[0].Time, c[1].Time, c[2].Time, c[3].Time });
            Assert.AreEqual(10f, c[1].Value, "stable");
            Assert.AreEqual(11f, c[2].Value, "stable");
            c.SetKeys(null);
            Assert.AreEqual(0, c.Count);
        }

        [Test]
        public void NonFiniteTime_Throws()
        {
            var c = new Curve();
            Assert.Throws<ArgumentException>(() => c.AddKey(new Key(float.NaN, 0f)));
            Assert.Throws<ArgumentException>(() => c.SetKey(new Key(float.PositiveInfinity, 0f)));
            Assert.Throws<ArgumentException>(() => c.SetKeys(new[] { new Key(float.NegativeInfinity, 0f) }));
        }

        [Test]
        public void RemoveKey_And_RemoveKeys()
        {
            var c = ModelTestUtil.AutoCurve(0f, 0f, 1f, 1f, 2f, 0f, 3f, 1f);
            c.RemoveKey(0);
            Assert.AreEqual(3, c.Count);
            Assert.AreEqual(2, c.RemoveKeys(k => k.Value > 0.5f));
            Assert.AreEqual(1, c.Count);
            Assert.Throws<ArgumentOutOfRangeException>(() => c.RemoveKey(1));
        }

        [Test]
        public void Clone_IsIndependent_ContentEquals()
        {
            var c = ModelTestUtil.AutoCurve(0f, 0f, 1f, 1f);
            c.PostWrapMode = WrapMode.Loop;
            var d = c.Clone();
            Assert.IsTrue(c.ContentEquals(d));
            d.SetKey(new Key(0.5f, 3f));
            Assert.IsFalse(c.ContentEquals(d));
            Assert.AreEqual(2, c.Count);
            var e = c.Clone();
            e.PreWrapMode = WrapMode.PingPong;
            Assert.IsFalse(c.ContentEquals(e));
            Assert.IsFalse(c.ContentEquals(null));
        }

        [Test]
        public void DefaultWrapModes_AreClampForever()
        {
            var c = new Curve();
            Assert.AreEqual(WrapMode.ClampForever, c.PreWrapMode);
            Assert.AreEqual(WrapMode.ClampForever, c.PostWrapMode);
            var ac = new AnimationCurve();
            Assert.AreEqual(ac.preWrapMode, c.PreWrapMode, "Matches Unity's AnimationCurve default");
            Assert.AreEqual(ac.postWrapMode, c.PostWrapMode);
        }

        [Test]
        public void SetTangentModes_UpdatesSurroundingTangents()
        {
            var c = ModelTestUtil.AutoCurve(0f, 0f, 1f, 2f, 2f, 3f);
            c.SetTangentModes(1, TangentMode.Linear, TangentMode.Linear);
            Assert.AreEqual(2f, c[1].InTangent, 1e-6f);
            Assert.AreEqual(1f, c[1].OutTangent, 1e-6f);
        }
    }

    public class TangentRulesTests
    {
        private static List<Key> Keys(TangentMode mode, params float[] tv)
        {
            var list = new List<Key>();
            for (int i = 0; i < tv.Length; i += 2) list.Add(new Key(tv[i], tv[i + 1], 0f, 0f, mode, mode, false));
            return list;
        }

        [Test]
        public void ClampedAuto_EndKeysAreFlat()
        {
            var k = Keys(TangentMode.ClampedAuto, 0f, 0f, 1f, 1f);
            TangentRules.UpdateAllTangents(k);
            Assert.AreEqual(0f, k[0].InTangent);
            Assert.AreEqual(0f, k[0].OutTangent);
            Assert.AreEqual(0f, k[1].InTangent);
            Assert.AreEqual(0f, k[1].OutTangent);
        }

        [Test]
        public void AutoModes_SingleKey_KeepTheirTangents()
        {
            // キーが 1 つだけなら Unity は接線を変えない
            foreach (var mode in new[] { TangentMode.ClampedAuto, TangentMode.Auto })
            {
                var k = Keys(mode, 0f, 5f);
                k[0] = k[0].WithTangents(0.5f, -0.5f);
                TangentRules.UpdateAllTangents(k);
                Assert.AreEqual(0.5f, k[0].InTangent, mode.ToString());
                Assert.AreEqual(-0.5f, k[0].OutTangent, mode.ToString());
            }
        }

        [TestCase(0f, 0f, 1f, 1f, 2f, 2f, 1f)]          // 等間隔の直線
        [TestCase(0f, 0f, 1f, 1f, 2f, 0f, 0f)]          // 極値
        [TestCase(0f, 0f, 1f, 1f, 2f, 1f, 0f)]          // 右が平坦
        [TestCase(0f, 1f, 1f, 1f, 2f, 3f, 0f)]          // 左が平坦
        [TestCase(0f, 0f, 1f, 1f, 3f, 2f, 0.6666667f)]  // 不等間隔（中心差分）
        [TestCase(0f, 0f, 1f, 1f, 2f, 1.01f, 0.02f)]    // 頭打ち: 4·min(|dv|) / 前後の時間差 = 4·0.01/2
        [TestCase(0f, 1f, 0.1f, 1f + 1f, 3f, 3f, 0.6666667f)] // 頭打ちしない: (2)/3（4·min = 4 を超えない）
        [TestCase(0.1f, 1f, 3f, 2f, 3.2f, 10f, 1.2903226f)] // 不等間隔の頭打ち（Unity の値）: 4·1/3.1
        [TestCase(0f, 0f, 1f, -1f, 2f, -2f, -1f)]       // 減少
        public void ClampedAuto_MiddleKey(float t0, float v0, float t1, float v1, float t2, float v2, float expected)
        {
            var k = Keys(TangentMode.ClampedAuto, t0, v0, t1, v1, t2, v2);
            TangentRules.UpdateAllTangents(k);
            Assert.AreEqual(expected, k[1].InTangent, 1e-5f);
            Assert.AreEqual(expected, k[1].OutTangent, 1e-5f);
        }

        [Test]
        public void ClampedAuto_DoesNotOvershoot()
        {
            var c = new Curve(Keys(TangentMode.ClampedAuto, 0f, 0f, 1f, 1f, 2f, 1.01f, 3f, 0.5f, 4f, 0.6f));
            c.UpdateAllTangents();
            for (int seg = 0; seg < c.Count - 1; seg++)
            {
                float lo = Math.Min(c[seg].Value, c[seg + 1].Value) - 1e-5f;
                float hi = Math.Max(c[seg].Value, c[seg + 1].Value) + 1e-5f;
                for (int s = 0; s <= 50; s++)
                {
                    float t = Mathf.Lerp(c[seg].Time, c[seg + 1].Time, s / 50f);
                    float v = c.Evaluate(t);
                    Assert.That(v, Is.InRange(lo, hi), $"segment {seg} t={t}");
                }
            }
        }

        [Test]
        public void Auto_MiddleIsAverageOfSlopes_EndsPointAtNeighbour()
        {
            var k = Keys(TangentMode.Auto, 0f, 0f, 1f, 1f, 3f, 2f);
            TangentRules.UpdateAllTangents(k);
            Assert.AreEqual(0.75f, k[1].InTangent, 1e-6f);
            Assert.AreEqual(0.75f, k[1].OutTangent, 1e-6f);
            // 端は隣のキーへの傾き（Unity の AnimationUtility と同じ）
            Assert.AreEqual(1f, k[0].InTangent, 1e-6f);
            Assert.AreEqual(1f, k[0].OutTangent, 1e-6f);
            Assert.AreEqual(0.5f, k[2].InTangent, 1e-6f);
            Assert.AreEqual(0.5f, k[2].OutTangent, 1e-6f);
        }

        [Test]
        public void AutoModes_OnOneSide_UpdateBothTangents()
        {
            var k = Keys(TangentMode.Free, 0f, 0f, 1f, 1f, 2f, 0f);
            var mid = k[1];
            mid.InTangent = 0.5f;
            mid.OutTangent = -0.5f;
            mid.LeftTangentMode = TangentMode.Free;
            mid.RightTangentMode = TangentMode.ClampedAuto;
            mid.Broken = true;
            k[1] = mid;
            TangentRules.UpdateTangents(k, 1);
            Assert.AreEqual(0f, k[1].InTangent, 1e-6f, "the extremum is flat on both sides");
            Assert.AreEqual(0f, k[1].OutTangent, 1e-6f);
        }

        [Test]
        public void Auto_DoesNotClampAtExtremum()
        {
            var k = Keys(TangentMode.Auto, 0f, 0f, 1f, 1f, 2f, 0.5f);
            TangentRules.UpdateAllTangents(k);
            Assert.AreEqual(0.25f, k[1].OutTangent, 1e-6f);
        }

        [Test]
        public void Linear_UsesNeighbourSlopes_EndSidesUntouched()
        {
            var k = Keys(TangentMode.Linear, 0f, 0f, 1f, 2f, 3f, 3f);
            k[0] = k[0].WithTangents(7f, 7f);
            k[2] = k[2].WithTangents(9f, 9f);
            TangentRules.UpdateAllTangents(k);
            Assert.AreEqual(7f, k[0].InTangent, "left side of first key has no neighbour");
            Assert.AreEqual(2f, k[0].OutTangent, 1e-6f);
            Assert.AreEqual(2f, k[1].InTangent, 1e-6f);
            Assert.AreEqual(0.5f, k[1].OutTangent, 1e-6f);
            Assert.AreEqual(0.5f, k[2].InTangent, 1e-6f);
            Assert.AreEqual(9f, k[2].OutTangent, "right side of last key has no neighbour");
        }

        [Test]
        public void Constant_SetsInfinity()
        {
            var k = Keys(TangentMode.Constant, 0f, 0f, 1f, 1f);
            TangentRules.UpdateAllTangents(k);
            Assert.IsTrue(float.IsPositiveInfinity(k[0].InTangent));
            Assert.IsTrue(float.IsPositiveInfinity(k[0].OutTangent));
            Assert.IsTrue(float.IsPositiveInfinity(k[1].InTangent));
        }

        [Test]
        public void Free_Unbroken_CopiesInToOut_BrokenKeepsBoth()
        {
            var k = new List<Key>
            {
                new Key(0f, 0f, 1f, 2f, TangentMode.Free, TangentMode.Free, false),
                new Key(1f, 0f, 3f, 4f, TangentMode.Free, TangentMode.Free, true),
            };
            TangentRules.UpdateAllTangents(k);
            Assert.AreEqual(1f, k[0].OutTangent);
            Assert.AreEqual(4f, k[1].OutTangent);

            var k2 = new List<Key> { new Key(0f, 0f, 1f, 2f, TangentMode.Free, TangentMode.Free, false) };
            TangentRules.UpdateAllTangents(k2, includeFree: false);
            Assert.AreEqual(2f, k2[0].OutTangent, "includeFree=false keeps Free tangents");
        }

        [Test]
        public void MixedModes_AutoSideOverridesBothSides()
        {
            var k = new List<Key>
            {
                new Key(0f, 0f),
                new Key(1f, 2f, 5f, 5f, TangentMode.Linear, TangentMode.ClampedAuto, true),
                new Key(2f, 3f),
            };
            TangentRules.UpdateTangents(k, 1);
            // Unity と同じく、片側が ClampedAuto なら左右とも ClampedAuto の値になる（Linear は先に適用されて上書きされる）
            Assert.AreEqual(1.5f, k[1].InTangent, 1e-6f, "left Linear is overridden");
            Assert.AreEqual(1.5f, k[1].OutTangent, 1e-6f, "right ClampedAuto: central difference (3-0)/2");

            k[1] = k[1].WithTangentModes(TangentMode.Constant, TangentMode.Free);
            k[1] = k[1].WithTangents(0f, 7f);
            TangentRules.UpdateTangents(k, 1);
            Assert.IsTrue(float.IsPositiveInfinity(k[1].InTangent));
            Assert.AreEqual(7f, k[1].OutTangent, "Free side untouched");
        }

        [Test]
        public void ZeroLengthSegments_ProduceFiniteTangents()
        {
            var k = Keys(TangentMode.ClampedAuto, 0f, 0f, 1f, 1f, 1f, 2f, 2f, 3f);
            TangentRules.UpdateAllTangents(k);
            foreach (var key in k)
            {
                Assert.IsFalse(float.IsNaN(key.InTangent) || float.IsInfinity(key.InTangent));
                Assert.IsFalse(float.IsNaN(key.OutTangent) || float.IsInfinity(key.OutTangent));
            }
            var lin = Keys(TangentMode.Linear, 0f, 0f, 0f, 1f);
            TangentRules.UpdateAllTangents(lin);
            Assert.AreEqual(0f, lin[0].OutTangent);
            var auto = Keys(TangentMode.Auto, 0f, 0f, 0f, 1f, 1f, 2f);
            TangentRules.UpdateAllTangents(auto);
            Assert.IsFalse(float.IsNaN(auto[1].OutTangent));
        }

        [Test]
        public void UpdateTangentsAround_TouchesOnlyNeighbours()
        {
            var k = Keys(TangentMode.ClampedAuto, 0f, 0f, 1f, 1f, 2f, 2f, 3f, 3f, 4f, 4f);
            for (int i = 0; i < k.Count; i++) k[i] = k[i].WithTangents(42f, 42f);
            TangentRules.UpdateTangentsAround(k, 2);
            Assert.AreEqual(42f, k[0].OutTangent);
            Assert.AreEqual(1f, k[1].OutTangent, 1e-6f);
            Assert.AreEqual(1f, k[2].OutTangent, 1e-6f);
            Assert.AreEqual(1f, k[3].OutTangent, 1e-6f);
            Assert.AreEqual(42f, k[4].OutTangent);
            TangentRules.UpdateTangentsAround(k, 0); // 範囲外は無視される
            TangentRules.UpdateTangents(k, -1);
            TangentRules.UpdateTangents(k, 99);
        }
    }

    public class CurveEvaluatorTests
    {
        private const float Eps = 1e-6f;

        [Test]
        public void EmptyAndSingleKey()
        {
            Assert.AreEqual(0f, new Curve().Evaluate(3f));
            var c = new Curve(new[] { new Key(1f, 7f) });
            Assert.AreEqual(7f, c.Evaluate(-100f));
            Assert.AreEqual(7f, c.Evaluate(1f));
            Assert.AreEqual(7f, c.Evaluate(100f));
        }

        [Test]
        public void Hermite_KnownValues()
        {
            // 傾き 1 の直線 → 線形
            var linear = new Curve(new[] { new Key(0f, 0f, 1f, 1f), new Key(1f, 1f, 1f, 1f) });
            Assert.AreEqual(0.25f, linear.Evaluate(0.25f), Eps);
            Assert.AreEqual(0.5f, linear.Evaluate(0.5f), Eps);
            // 接線 0 → smoothstep: 3t² − 2t³
            var flat = new Curve(new[] { new Key(0f, 0f, 0f, 0f), new Key(1f, 1f, 0f, 0f) });
            Assert.AreEqual(0.15625f, flat.Evaluate(0.25f), Eps);
            Assert.AreEqual(0.5f, flat.Evaluate(0.5f), Eps);
            Assert.AreEqual(0.84375f, flat.Evaluate(0.75f), Eps);
        }

        [Test]
        public void Hermite_TangentsScaleWithSegmentLength()
        {
            // 区間長 2、out 接線 1 → m0 = 2、t=0.5 で b = 0.125 → 0.25
            var c = new Curve(new[] { new Key(0f, 0f, 1f, 1f), new Key(2f, 0f, 0f, 0f) });
            Assert.AreEqual(0.25f, c.Evaluate(1f), Eps);
            var c2 = new Curve(new[] { new Key(0f, 0f, 0f, 0f), new Key(2f, 4f, 0f, 0f) });
            Assert.AreEqual(0.625f, c2.Evaluate(0.5f), Eps);
        }

        [Test]
        public void ExactKeyTimes_ReturnKeyValues()
        {
            var c = ModelTestUtil.AutoCurve(0f, 1f, 0.5f, -2f, 1.25f, 3f, 2f, 0.5f);
            foreach (var k in c.Keys) Assert.AreEqual(k.Value, c.Evaluate(k.Time), Eps);
        }

        [Test]
        public void Constant_HoldsLeftValueUntilNextKey()
        {
            var c = new Curve(new[]
            {
                new Key(0f, 1f, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true),
                new Key(1f, 2f, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true),
                new Key(2f, 3f, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true),
            });
            Assert.AreEqual(1f, c.Evaluate(0f));
            Assert.AreEqual(1f, c.Evaluate(0.999f));
            Assert.AreEqual(2f, c.Evaluate(1f));
            Assert.AreEqual(2f, c.Evaluate(1.5f));
            Assert.AreEqual(3f, c.Evaluate(2f));
        }

        [Test]
        public void Constant_OnlyOneSideInfinite_IsStepped()
        {
            var c = new Curve(new[] { new Key(0f, 1f, 0f, 0f), new Key(1f, 2f, float.PositiveInfinity, 0f) });
            Assert.AreEqual(1f, c.Evaluate(0.5f));
            var d = new Curve(new[] { new Key(0f, 1f, 0f, float.NegativeInfinity), new Key(1f, 2f, 0f, 0f) });
            Assert.AreEqual(1f, d.Evaluate(0.5f));
        }

        [Test]
        public void ClampOutsideRange()
        {
            var c = ModelTestUtil.AutoCurve(1f, 5f, 2f, 7f);
            Assert.AreEqual(5f, c.Evaluate(0f));
            Assert.AreEqual(7f, c.Evaluate(10f));
            c.PreWrapMode = WrapMode.Once;
            c.PostWrapMode = WrapMode.Default;
            Assert.AreEqual(5f, c.Evaluate(0f));
            Assert.AreEqual(7f, c.Evaluate(10f));
        }

        [Test]
        public void LoopAndPingPong()
        {
            var c = new Curve(new[] { new Key(0f, 0f, 1f, 1f), new Key(1f, 1f, 1f, 1f) })
            {
                PreWrapMode = WrapMode.Loop,
                PostWrapMode = WrapMode.Loop,
            };
            Assert.AreEqual(0.25f, c.Evaluate(1.25f), Eps);
            Assert.AreEqual(0.75f, c.Evaluate(-0.25f), Eps);
            Assert.AreEqual(0.5f, c.Evaluate(3.5f), Eps);

            c.PreWrapMode = WrapMode.PingPong;
            c.PostWrapMode = WrapMode.PingPong;
            Assert.AreEqual(0.75f, c.Evaluate(1.25f), Eps);
            Assert.AreEqual(0.25f, c.Evaluate(-0.25f), Eps);
            Assert.AreEqual(0.5f, c.Evaluate(2.5f), Eps);
        }

        [Test]
        public void Loop_WithOffsetRange()
        {
            var c = new Curve(new[] { new Key(1f, 0f, 1f, 1f), new Key(3f, 2f, 1f, 1f) }) { PostWrapMode = WrapMode.Loop };
            Assert.AreEqual(c.Evaluate(1.5f), c.Evaluate(3.5f), Eps);
        }

        [Test]
        public void Weighted_DefaultWeightsMatchHermite()
        {
            var a = new Key(0f, 0f, 2f, 2f);
            var b = new Key(1f, 1f, -1f, -1f);
            var hermite = new Curve(new[] { a, b });
            a.WeightedMode = WeightedMode.Out;
            b.WeightedMode = WeightedMode.In;
            var weighted = new Curve(new[] { a, b });
            for (int i = 0; i <= 20; i++)
            {
                float t = i / 20f;
                Assert.AreEqual(hermite.Evaluate(t), weighted.Evaluate(t), 1e-5f, "t=" + t);
            }
        }

        [Test]
        public void Weighted_ZeroWeightsGiveStraightLine()
        {
            var a = new Key(0f, 0f, 5f, 5f) { WeightedMode = WeightedMode.Out, OutWeight = 0f };
            var b = new Key(1f, 2f, -3f, -3f) { WeightedMode = WeightedMode.In, InWeight = 0f };
            var c = new Curve(new[] { a, b });
            Assert.AreEqual(0.6f, c.Evaluate(0.3f), 1e-5f);
            Assert.AreEqual(1.6f, c.Evaluate(0.8f), 1e-5f);
        }

        [Test]
        public void Weighted_OnlyOneSideWeighted_UsesDefaultForOther()
        {
            var a = new Key(0f, 0f, 0f, 0f) { WeightedMode = WeightedMode.Out, OutWeight = Key.DefaultWeight };
            var b = new Key(1f, 1f, 0f, 0f);
            var c = new Curve(new[] { a, b });
            Assert.AreEqual(0.5f, c.Evaluate(0.5f), 1e-5f);
        }

        [Test]
        public void Weighted_IsMonotonicInTime_ForExtremeWeights()
        {
            var a = new Key(0f, 0f, 0f, 0f) { WeightedMode = WeightedMode.Out, OutWeight = 1f };
            var b = new Key(1f, 1f, 0f, 0f) { WeightedMode = WeightedMode.In, InWeight = 1f };
            var c = new Curve(new[] { a, b });
            float prev = -1f;
            for (int i = 0; i <= 100; i++)
            {
                float v = c.Evaluate(i / 100f);
                Assert.GreaterOrEqual(v, prev - 1e-5f);
                prev = v;
            }
            Assert.AreEqual(0.5f, c.Evaluate(0.5f), 1e-4f, "symmetric weights");
        }

        [Test]
        public void SolveBezierParameter_InvertsX()
        {
            foreach (var (x1, x2) in new[] { (0.1, 0.9), (0.5, 0.5), (0.0, 1.0), (0.9, 0.1), (1.0, 0.0) })
            {
                for (int i = 0; i <= 10; i++)
                {
                    double x = i / 10.0;
                    double u = CurveEvaluator.SolveBezierParameter(x, x1, x2);
                    double iu = 1 - u;
                    double back = 3 * x1 * u * iu * iu + 3 * x2 * u * u * iu + u * u * u;
                    Assert.AreEqual(x, back, 1e-6, $"x1={x1} x2={x2} x={x}");
                }
            }
        }

        [Test]
        public void DuplicateKeyTimes_DoNotProduceNaN()
        {
            var c = new Curve(new[] { new Key(0f, 0f, 0f, 0f), new Key(1f, 1f, 0f, 0f), new Key(1f, 5f, 0f, 0f), new Key(2f, 6f, 0f, 0f) });
            Assert.AreEqual(5f, c.Evaluate(1f), Eps, "the later of the duplicated keys wins at its time");
            Assert.IsFalse(float.IsNaN(c.Evaluate(0.999f)));
            Assert.AreEqual(5.5f, c.Evaluate(1.5f), Eps);
        }

        [Test]
        public void NaNTime_ReturnsFirstValue()
        {
            var c = ModelTestUtil.AutoCurve(0f, 3f, 1f, 4f);
            Assert.AreEqual(3f, c.Evaluate(float.NaN));
        }

        [Test]
        public void FindSegment_BinarySearch()
        {
            var keys = new[] { new Key(0f, 0f), new Key(1f, 0f), new Key(2f, 0f), new Key(3f, 0f) };
            Assert.AreEqual(0, CurveEvaluator.FindSegment(keys, -1f));
            Assert.AreEqual(0, CurveEvaluator.FindSegment(keys, 0.5f));
            Assert.AreEqual(1, CurveEvaluator.FindSegment(keys, 1f));
            Assert.AreEqual(2, CurveEvaluator.FindSegment(keys, 2.99f));
            Assert.AreEqual(3, CurveEvaluator.FindSegment(keys, 3f));
            Assert.AreEqual(3, CurveEvaluator.FindSegment(keys, 30f));
        }
    }
}
