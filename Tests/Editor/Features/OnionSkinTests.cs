using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Features.OnionSkin;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Features
{
    public class OnionSkinTests
    {
        private sealed class FakeSampler : IOnionSkinSampler
        {
            public readonly List<int> Captured = new List<int>();
            public int EndCount;
            public double Clock;
            public double CostPerCapture = 3.0;

            public OnionSkinSnapshot Capture(int frame)
            {
                Captured.Add(frame);
                Clock += CostPerCapture;
                return new OnionSkinSnapshot(frame);
            }

            public void EndCapture() => EndCount++;
        }

        [Test]
        public void Plan_FramesMode_PastBlueFutureOrangeWithFalloff()
        {
            var s = new OnionSkinSettings { PastCount = 2, FutureCount = 3, Step = 5, BaseAlpha = 0.4f, Falloff = 0.5f };
            var plan = OnionSkinPlanner.Plan(20, 100, s);
            CollectionAssert.AreEqual(new[] { 15, 10, 25, 30, 35 }, plan.Select(g => g.Frame).ToArray());
            CollectionAssert.AreEqual(new[] { -1, -2, 1, 2, 3 }, plan.Select(g => g.Offset).ToArray());
            Assert.AreEqual(s.PastColor.b, plan[0].Color.b);
            Assert.AreEqual(s.FutureColor.r, plan[2].Color.r);
            Assert.That(plan[0].Color.a, Is.EqualTo(0.4f).Within(1e-6f));
            Assert.That(plan[1].Color.a, Is.EqualTo(0.2f).Within(1e-6f));
            Assert.That(plan[4].Color.a, Is.EqualTo(0.1f).Within(1e-6f));
        }

        [Test]
        public void Plan_ClipsToClipRange()
        {
            var s = new OnionSkinSettings { PastCount = 3, FutureCount = 3, Step = 4 };
            var plan = OnionSkinPlanner.Plan(2, 10, s);
            CollectionAssert.AreEqual(new[] { 6, 10 }, plan.Select(g => g.Frame).ToArray());
        }

        [Test]
        public void Plan_KeysMode_UsesNeighbouringKeys()
        {
            var s = new OnionSkinSettings { PastCount = 2, FutureCount = 1, StepMode = OnionSkinStepMode.Keys };
            var keys = new[] { 0, 7, 12, 20, 33 };
            var plan = OnionSkinPlanner.Plan(12, 40, s, keys);
            CollectionAssert.AreEqual(new[] { 7, 0, 20 }, plan.Select(g => g.Frame).ToArray());
            Assert.IsEmpty(OnionSkinPlanner.Plan(12, 40, new OnionSkinSettings { PastCount = 0, FutureCount = 0 }));
        }

        [Test]
        public void Updater_RespectsTimeBudget_NearestFirst_AndCompletesOverCalls()
        {
            var sampler = new FakeSampler();
            var cache = new OnionSkinCache();
            var updater = new OnionSkinUpdater(cache, sampler, () => sampler.Clock);
            var plan = OnionSkinPlanner.Plan(50, 100, new OnionSkinSettings { PastCount = 3, FutureCount = 3, Step = 1 });

            int made = updater.Update(plan, 1, 5.0f);
            Assert.AreEqual(2, made, "3 ms each with a 5 ms budget: the second capture crosses the budget");
            Assert.IsFalse(updater.IsComplete);
            CollectionAssert.AreEquivalent(new[] { 49, 51 }, sampler.Captured, "nearest ghosts first");
            Assert.AreEqual(1, sampler.EndCount);

            while (!updater.IsComplete) updater.Update(plan, 1, 5.0f);
            Assert.AreEqual(6, cache.Count);
            Assert.AreEqual(6, sampler.Captured.Count, "no frame is captured twice");

            // 予算が 0 でも最低 1 つは作る
            updater.Update(plan, 2, 0.0f);
            Assert.AreEqual(1, cache.Count, "revision change clears the cache");
            Assert.AreEqual(7, sampler.Captured.Count);
        }

        [Test]
        public void Updater_DropsFramesNoLongerPlanned()
        {
            var sampler = new FakeSampler { CostPerCapture = 0.0 };
            var cache = new OnionSkinCache();
            var updater = new OnionSkinUpdater(cache, sampler, () => sampler.Clock);
            var s = new OnionSkinSettings { PastCount = 1, FutureCount = 1, Step = 1 };
            updater.Update(OnionSkinPlanner.Plan(10, 100, s), 1, 100.0f);
            Assert.IsTrue(cache.Contains(9) && cache.Contains(11));
            updater.Update(OnionSkinPlanner.Plan(11, 100, s), 1, 100.0f);
            Assert.IsTrue(cache.Contains(10) && cache.Contains(12));
            Assert.IsFalse(cache.Contains(9));
            Assert.IsFalse(cache.Contains(11), "the current frame is not a ghost");
            Assert.AreEqual(4, sampler.Captured.Count, "10 and 12 are new captures");
        }
    }
}
