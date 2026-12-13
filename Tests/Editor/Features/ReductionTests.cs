using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Features.FeatureTestUtil;

namespace Dennokoworks.DenAni.Tests.Features
{
    public class ReductionTests
    {
        private static readonly ChannelId Arm = MuscleOf(HumanPart.LeftArm);
        private const int Frames = 120;

        private static float Wave(float t) => 0.3f * Mathf.Sin(t * 3f) + 0.1f * Mathf.Sin(t * 7f);

        private static ClipDocument Doc()
        {
            var doc = new ClipDocument(Fps, Frames) { Name = "Reduce" };
            doc.AddTrack(Arm, Sampled(Frames, Wave));
            return doc;
        }

        /// <summary>削減後のキーと元のカーブの差の最大（全フレームと元のキーの時刻）。</summary>
        private static float MaxDiff(IReadOnlyCurve original, IReadOnlyList<Key> reduced, float from = float.NegativeInfinity, float to = float.PositiveInfinity)
        {
            float max = 0f;
            var times = new List<float>();
            for (int f = 0; f <= Frames; f++) times.Add(T(f));
            foreach (var k in original.Keys) times.Add(k.Time);
            foreach (var t in times)
            {
                if (t < from - 1e-6f || t > to + 1e-6f) continue;
                float d = Math.Abs(CurveEvaluator.Evaluate(reduced, t, original.PreWrapMode, original.PostWrapMode) - original.Evaluate(t));
                max = Math.Max(max, d);
            }
            return max;
        }

        [Test]
        public void Reduce_StaysWithinErrorLimit_AndRemovesKeys()
        {
            var doc = Doc();
            var settings = new ReductionSettings { RotationToleranceDegrees = 0.5f };
            var result = ReduceOperation.Preview(doc, settings);
            var tr = result.Find(Arm);
            Assert.IsNotNull(tr);
            Assert.AreEqual(Frames + 1, tr.KeysBefore);
            Assert.Less(tr.KeysAfter, tr.KeysBefore / 2, "a smooth curve should lose most of its keys");
            float degPerUnit = ReductionContext.MuscleDegreesPerUnit(Arm.Index);
            doc.TryGetTrackByChannel(Arm, out var track);
            float maxDeg = MaxDiff(track.Curve, tr.Keys) * degPerUnit;
            Assert.LessOrEqual(maxDeg, 0.5f + 1e-3f, "independently measured error");
            Assert.LessOrEqual(result.Units[0].MaxError, 0.5f + 1e-3f, "reported error");
            AreClose(maxDeg, result.Units[0].MaxError, 1e-3f);
            Assert.Greater(result.RemovedRatio, 0.5f);
            // 端のキーは残る
            AreClose(0f, tr.Keys[0].Time, 1e-6f);
            AreClose(T(Frames), tr.Keys[tr.Keys.Length - 1].Time, 1e-6f);
        }

        [Test]
        public void Reduce_TighterLimit_KeepsMoreKeys()
        {
            var loose = ReduceOperation.Preview(Doc(), new ReductionSettings { RotationToleranceDegrees = 2f }).Find(Arm);
            var tight = ReduceOperation.Preview(Doc(), new ReductionSettings { RotationToleranceDegrees = 0.05f }).Find(Arm);
            Assert.Greater(tight.KeysAfter, loose.KeysAfter);
        }

        [Test]
        public void Reduce_ProtectedRange_Skip_KeepsKeysAndCurveInside()
        {
            var doc = Doc();
            doc.TryGetTrackByChannel(Arm, out var track);
            doc.SetMarkers(new[] { new RangeMarker("p", T(30), T(60), RangeMarkerTags.Protected) });
            var tr = ReduceOperation.Preview(doc, new ReductionSettings { ProtectedMode = ProtectedRangeMode.Skip }).Find(Arm);
            Assert.Less(tr.KeysAfter, tr.KeysBefore);
            for (int f = 30; f <= 60; f++)
                Assert.IsTrue(Array.Exists(tr.Keys, k => Math.Abs(k.Time - T(f)) < 1e-5f), "protected key removed at frame " + f);
            Assert.LessOrEqual(MaxDiff(track.Curve, tr.Keys, T(30), T(60)), 1e-5f, "curve inside the protected range must not change");
        }

        [Test]
        public void Reduce_ProtectedRange_HighPrecision_UsesSmallerLimit()
        {
            var doc = Doc();
            doc.TryGetTrackByChannel(Arm, out var track);
            doc.SetMarkers(new[] { new RangeMarker("p", T(30), T(90), RangeMarkerTags.Protected) });
            var settings = new ReductionSettings { ProtectedMode = ProtectedRangeMode.HighPrecision, HighPrecisionFactor = 0.1f, RotationToleranceDegrees = 1f };
            var tr = ReduceOperation.Preview(doc, settings).Find(Arm);
            float degPerUnit = ReductionContext.MuscleDegreesPerUnit(Arm.Index);
            Assert.LessOrEqual(MaxDiff(track.Curve, tr.Keys, T(30), T(90)) * degPerUnit, 0.1f + 1e-3f);
            Assert.LessOrEqual(MaxDiff(track.Curve, tr.Keys) * degPerUnit, 1f + 1e-3f);
        }

        [Test]
        public void Reduce_ProtectedRange_ForOtherTrack_DoesNotApply()
        {
            var doc = Doc();
            var other = doc.AddTrack(MuscleOf(HumanPart.Head), Sampled(Frames, Wave));
            doc.SetMarkers(new[] { new RangeMarker("p", T(0), T(Frames), RangeMarkerTags.Protected, new[] { other.Id }) });
            var r = ReduceOperation.Preview(doc);
            Assert.Less(r.Find(Arm).KeysAfter, Frames + 1);
            Assert.AreEqual(Frames + 1, r.Find(MuscleOf(HumanPart.Head)).KeysAfter);
        }

        [Test]
        public void Reduce_ExcludedTracks_AreSkipped()
        {
            var doc = Doc();
            var eye = MuscleOfBone(HumanBodyBones.LeftEye);
            var jaw = MuscleOfBone(HumanBodyBones.Jaw);
            var smile = BlendShape("Body", "Smile");
            var prop = Pos("Prop", 'x');
            doc.AddTrack(eye, Sampled(Frames, Wave));
            doc.AddTrack(jaw, Sampled(Frames, Wave));
            doc.AddTrack(smile, Sampled(Frames, t => 50f + 40f * Wave(t)));
            doc.AddTrack(prop, Sampled(Frames, Wave));
            var settings = new ReductionSettings { ExcludedChannels = { prop } };
            var r = ReduceOperation.Preview(doc, settings);
            Assert.IsNull(r.Find(eye));
            Assert.IsNull(r.Find(jaw));
            Assert.IsNull(r.Find(smile));
            Assert.IsNull(r.Find(prop));
            CollectionAssert.IsSupersetOf(r.ExcludedChannels, new[] { eye, jaw, smile, prop });
            Assert.IsNotNull(r.Find(Arm));

            // 除外を外せば削減する
            var all = new ReductionSettings { ExcludeEyes = false, ExcludeJaw = false, ExcludeBlendShapes = false };
            var r2 = ReduceOperation.Preview(doc, all);
            Assert.Less(r2.Find(eye).KeysAfter, Frames + 1);
            Assert.Less(r2.Find(smile).KeysAfter, Frames + 1);
        }

        [Test]
        public void Reduce_TrackFilterAndTimeRange()
        {
            var doc = Doc();
            var head = MuscleOf(HumanPart.Head);
            doc.AddTrack(head, Sampled(Frames, Wave));
            var settings = new ReductionSettings { TrackFilter = t => t.Channel == Arm, UseTimeRange = true, RangeStart = T(0), RangeEnd = T(60) };
            var r = ReduceOperation.Preview(doc, settings);
            Assert.IsNull(r.Find(head));
            var tr = r.Find(Arm);
            for (int f = 61; f <= Frames; f++)
                Assert.IsTrue(Array.Exists(tr.Keys, k => Math.Abs(k.Time - T(f)) < 1e-5f), "key outside the range removed at frame " + f);
            Assert.Less(tr.KeysAfter, tr.KeysBefore);
        }

        [Test]
        public void Reduce_SteppedAndActiveTracks_OnlyRemoveRedundantKeys()
        {
            var doc = new ClipDocument(Fps, Frames);
            var active = Active("Accessory");
            var values = new[] { 1f, 1f, 1f, 0f, 0f, 1f, 1f };
            var keys = new List<Key>();
            for (int i = 0; i < values.Length; i++)
                keys.Add(new Key(T(i * 10), values[i], float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true));
            var original = new Curve(keys);
            doc.AddTrack(active, original.Clone());
            var tr = ReduceOperation.Preview(doc).Find(active);
            Assert.IsNotNull(tr);
            Assert.AreEqual(4, tr.KeysAfter, "only keys that repeat the previous value can go");
            Assert.AreEqual(0f, MaxDiff(original, tr.Keys));
        }

        [Test]
        public void Reduce_QuaternionGroup_UsesAngleError()
        {
            var doc = new ClipDocument(Fps, Frames);
            Func<float, Quaternion> rot = t => Quaternion.Euler(30f * Mathf.Sin(t * 2f), 50f * t, 10f * Mathf.Cos(t * 5f));
            for (int i = 0; i < 4; i++)
            {
                int c = i;
                doc.AddTrack(ChannelId.Root(3 + i), Sampled(Frames, t => { var q = rot(t); return c == 0 ? q.x : c == 1 ? q.y : c == 2 ? q.z : q.w; }));
            }
            var r = ReduceOperation.Preview(doc, new ReductionSettings { RotationToleranceDegrees = 0.5f });
            Assert.AreEqual(1, r.Units.Count, "RootQ is reduced as one group");
            Assert.AreEqual(ReductionMetric.QuaternionAngle, r.Units[0].Metric);
            Assert.LessOrEqual(r.Units[0].MaxError, 0.5f + 1e-3f);
            var counts = new HashSet<int>();
            foreach (var t in r.Units[0].Tracks) counts.Add(t.KeysAfter);
            Assert.AreEqual(1, counts.Count, "all members keep the same key times");
            Assert.Less(r.TotalKeysAfter, r.TotalKeysBefore);

            for (int f = 0; f <= Frames; f++)
            {
                var q = new Quaternion(
                    CurveEvaluator.Evaluate(r.Units[0].Tracks[0].Keys, T(f), WrapMode.ClampForever, WrapMode.ClampForever),
                    CurveEvaluator.Evaluate(r.Units[0].Tracks[1].Keys, T(f), WrapMode.ClampForever, WrapMode.ClampForever),
                    CurveEvaluator.Evaluate(r.Units[0].Tracks[2].Keys, T(f), WrapMode.ClampForever, WrapMode.ClampForever),
                    CurveEvaluator.Evaluate(r.Units[0].Tracks[3].Keys, T(f), WrapMode.ClampForever, WrapMode.ClampForever));
                q.Normalize();
                Assert.LessOrEqual(Quaternion.Angle(q, rot(T(f))), 0.5f + 0.05f, "frame " + f);
            }
        }

        [Test]
        public void BuildCommand_AppliesAndUndoes()
        {
            var doc = Doc();
            var before = doc.Clone();
            var bus = Bus(doc);
            var preview = ReduceOperation.Preview(doc);
            var r = ReduceOperation.BuildCommand(doc, preview);
            Assert.IsTrue(r.HasCommand);
            Assert.IsTrue(bus.Execute(r.Command));
            doc.TryGetTrackByChannel(Arm, out var t);
            Assert.AreEqual(preview.Find(Arm).KeysAfter, t.Curve.Count);
            bus.Undo();
            Assert.IsTrue(doc.ContentEquals(before, out var diff), diff);

            // 変化が無ければコマンドを作らない
            var flat = new ClipDocument(Fps, 10);
            flat.AddTrack(Arm, AutoCurve(0f, 0f, 1f, 1f));
            Assert.IsFalse(ReduceOperation.BuildCommand(flat, ReduceOperation.Preview(flat)).HasCommand);
        }
    }
}
