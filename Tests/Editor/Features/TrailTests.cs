using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Trail;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>IM4: 軌跡の純粋な計算（範囲、作り直しの順序と予算、速度の色、当たり判定）。</summary>
    public class TrailTests
    {
        private sealed class FakeSampler : ITrailFrameSampler
        {
            public readonly List<int> Frames = new List<int>();
            public int Ends;
            public double Clock;
            public double CostPerFrame = 1.0;

            public void SampleFrame(int frame, IReadOnlyList<TrailLine> lines, TrailCache cache)
            {
                Frames.Add(frame);
                Clock += CostPerFrame;
                foreach (var l in lines) l.Set(frame, new Vector3(frame, 0, 0), cache.Generation);
            }

            public void EndBatch() => Ends++;
        }

        [Test]
        public void GetRange_AroundClampsAndAllCoversClip()
        {
            var s = new TrailSettings { Range = TrailRangeMode.Around, PastFrames = 5, FutureFrames = 10 };
            TrailPlanning.GetRange(s, 2, 30, out int a, out int b);
            Assert.AreEqual((0, 12), (a, b));
            TrailPlanning.GetRange(s, 28, 30, out a, out b);
            Assert.AreEqual((23, 30), (a, b));
            s.Range = TrailRangeMode.All;
            TrailPlanning.GetRange(s, 10, 30, out a, out b);
            Assert.AreEqual((0, 30), (a, b));
        }

        [Test]
        public void OrderFrames_NearestFirst()
        {
            CollectionAssert.AreEqual(new[] { 5, 4, 6, 3, 7 }, TrailPlanning.OrderFrames(3, 7, 5));
            CollectionAssert.AreEqual(new[] { 3, 4, 5 }, TrailPlanning.OrderFrames(3, 5, 0));
        }

        [Test]
        public void Updater_RespectsBudgetAndFinishesOverTicks()
        {
            var cache = new TrailCache();
            var line = cache.GetOrCreate(TrailTarget.ForHumanoid(TrailBone.LeftHand), 21);
            var lines = new List<TrailLine> { line };
            var sampler = new FakeSampler();
            var updater = new TrailUpdater(sampler, () => sampler.Clock);
            int made = updater.Update(cache, lines, 0, 20, 10, 3f);
            Assert.AreEqual(3, made);
            Assert.IsFalse(updater.IsComplete);
            Assert.AreEqual(10, sampler.Frames[0]);
            while (!updater.IsComplete) updater.Update(cache, lines, 0, 20, 10, 3f);
            Assert.AreEqual(21, sampler.Frames.Count);
            Assert.AreEqual(0, updater.Update(cache, lines, 0, 20, 10, 3f));
        }

        [Test]
        public void Invalidate_KeepsValuesButRebuilds()
        {
            var cache = new TrailCache();
            var line = cache.GetOrCreate(TrailTarget.ForHumanoid(TrailBone.Hips), 6);
            var sampler = new FakeSampler { CostPerFrame = 0 };
            var updater = new TrailUpdater(sampler, () => sampler.Clock);
            cache.Validate(1);
            updater.Update(cache, new[] { line }, 0, 5, 0, 100f);
            Assert.AreEqual(6, sampler.Frames.Count);
            Assert.IsFalse(cache.Validate(1));
            Assert.AreEqual(0, updater.Update(cache, new[] { line }, 0, 5, 0, 100f));
            Assert.IsTrue(cache.Validate(2));
            Assert.IsTrue(line.HasValue(3), "values stay for drawing while rebuilding");
            Assert.IsTrue(cache.NeedsFrame(line, 3));
            updater.Update(cache, new[] { line }, 0, 5, 0, 100f);
            Assert.AreEqual(12, sampler.Frames.Count);
        }

        [Test]
        public void Speeds_AndColor()
        {
            var pts = new List<Vector3> { Vector3.zero, new Vector3(0.1f, 0, 0), new Vector3(0.4f, 0, 0), new Vector3(0.4f, 0, 0) };
            var speeds = TrailPlanning.Speeds(pts, 0, 3, 30f);
            Assert.AreEqual(0.1f * 30f, speeds[0], 1e-4f);
            Assert.Greater(speeds[2], speeds[0]);
            float max = TrailPlanning.MaxSpeed(speeds, 0, 3);
            var slow = Color.blue;
            var fast = Color.red;
            Assert.AreEqual(slow, TrailPlanning.SpeedColor(0f, max, slow, fast));
            Assert.AreEqual(fast, TrailPlanning.SpeedColor(max, max, slow, fast));
        }

        [Test]
        public void PickNearest_SkipsNonPickable()
        {
            var screen = new List<Vector2> { new Vector2(10, 10), new Vector2(12, 10) };
            var pick = new List<bool> { false, true };
            Assert.AreEqual(1, TrailPlanning.PickNearest(screen, pick, new Vector2(10, 10), 9f));
            Assert.AreEqual(-1, TrailPlanning.PickNearest(screen, pick, new Vector2(100, 100), 9f));
        }

        [Test]
        public void AffectsPath_BoneAndAncestors()
        {
            Assert.IsTrue(TrailPlanning.AffectsPath("A/B", "A/B"));
            Assert.IsTrue(TrailPlanning.AffectsPath("A", "A/B"));
            Assert.IsTrue(TrailPlanning.AffectsPath("", "A/B"));
            Assert.IsFalse(TrailPlanning.AffectsPath("A/C", "A/B"));
            Assert.IsFalse(TrailPlanning.AffectsPath("A/B", "A/BC"));
        }
    }
}
