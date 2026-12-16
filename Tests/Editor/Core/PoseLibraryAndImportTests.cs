using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Features.PoseLibrary;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>IM5: .denpose の作成、JSON、部位、名前、絞り込み。</summary>
    public class PoseLibraryOperationsTests
    {
        private static readonly ChannelId Arm = ChannelId.Muscle(MuscleMap.GetMusclesOfPart(HumanPart.LeftArm)[0]);
        private static readonly ChannelId Finger = ChannelId.Muscle(MuscleMap.GetMusclesOfPart(HumanPart.LeftFingers)[0]);
        private static readonly ChannelId Smile = BlendShape("Body", "Smile");

        private static ChannelValues Values()
        {
            var v = new ChannelValues();
            v.Set(Arm, 0.5f);
            v.Set(Finger, -0.25f);
            v.Set(ChannelId.Root(1), 0.9f);
            v.Set(Smile, 80f);
            v.Set(ChannelId.IkGoal(0, PoseComponent.TX), 1f);
            return v;
        }

        [Test]
        public void Create_FiltersByParts_AndSkipsIkGoals()
        {
            var all = PoseLibraryOperations.Create(Values(), "A", PoseParts.All);
            Assert.AreEqual(4, all.entries.Count, "IK goals are not saved");
            var fingers = PoseLibraryOperations.Create(Values(), "F", PoseParts.Fingers);
            Assert.AreEqual(1, fingers.entries.Count);
            Assert.IsNull(PoseLibraryOperations.Create(Values(), "none", PoseParts.Legs));
            var face = PoseLibraryOperations.ToValues(PoseLibraryOperations.Create(Values(), "E", PoseParts.Expression));
            Assert.AreEqual(80f, face[Smile]);
        }

        [Test]
        public void Json_RoundTrips()
        {
            var file = PoseLibraryOperations.Create(Values(), "Wave", PoseParts.All, new[] { "arm", "Arm", "greet" }, true);
            file.favorite = true;
            Assert.AreEqual(2, file.tags.Count, "tags are unique ignoring case");
            Assert.IsTrue(PoseFileIO.TryFromJson(PoseFileIO.ToJson(file), out var back, out _));
            Assert.AreEqual("Wave", back.name);
            Assert.IsTrue(back.favorite);
            Assert.IsTrue(back.humanoid);
            var values = PoseLibraryOperations.ToValues(back);
            Assert.AreEqual(0.5f, values[Arm], 1e-6f);
            Assert.AreEqual(80f, values[Smile], 1e-6f);
            Assert.IsFalse(PoseFileIO.TryFromJson("not json", out _, out _));
            Assert.IsFalse(PoseFileIO.TryFromJson("{\"version\":99,\"entries\":[]}", out _, out _), "newer versions are refused");
        }

        [Test]
        public void BatchImport_SkipsNullAndDuplicates_AndReportsEmptyClips()
        {
            var clip = new AnimationClip { name = "Empty" };
            try
            {
                var result = PoseBatchImport.Run(new[] { clip, null, clip }, 0f, PoseParts.All);
                CollectionAssert.AreEqual(new[] { "Empty" }, result.Empty);
                Assert.AreEqual(0, result.Saved.Count);
                Assert.AreEqual(0, result.Failed.Count);

                var canceled = PoseBatchImport.Run(new[] { clip }, 0f, PoseParts.All, progress: (i, n, name) => false);
                Assert.IsTrue(canceled.Canceled);
                Assert.AreEqual(0, canceled.Empty.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [TestCase(@"_Hid$", @"_Mig$", "Sode_Hid", "Sode_Mig")]
        [TestCase(@"^\(a\)", @"^\(b\)", "(a)Wing", "(b)Wing")]
        public void MirrorPatterns_FromSettings_AreUsed(string left, string right, string name, string expected)
        {
            var r = MirrorNameSettings.CreateResolver(new[] { new MirrorNamePattern(left, right) });
            Assert.AreEqual(expected, r.GetMirrorName(name));
            Assert.AreEqual(name, r.GetMirrorName(expected));
        }

        [TestCase(@"_L\d+$", @"_R\d+$")]
        [TestCase(@"L.*", @"R.*")]
        [TestCase(@"^L_", @"_R$")]
        public void MirrorPatterns_WithUnsupportedRegex_AreRejected(string left, string right)
        {
            Assert.IsFalse(MirrorNameSettings.TryCreateRule(new MirrorNamePattern(left, right), out _));
        }

        [Test]
        public void MirrorValues_SwapsSidesAndKeepsBlendShapes()
        {
            var mirrored = PoseLibraryOperations.MirrorValues(Values(), null);
            Assert.IsTrue(HumanoidMirror(Arm, out var other, out float sign));
            Assert.AreEqual(0.5f * sign, mirrored[other], 1e-6f);
            Assert.IsFalse(mirrored.Contains(Arm));
            Assert.AreEqual(80f, mirrored[Smile]);
        }

        private static bool HumanoidMirror(ChannelId ch, out ChannelId other, out float sign) =>
            Dennokoworks.DenAni.Humanoid.Mirror.HumanoidMirror.TryGetMirror(ch, out other, out sign);

        [Test]
        public void BuildNewPath_UsesPatternAndAvoidsExisting()
        {
            var now = new DateTime(2026, 1, 2, 3, 4, 5);
            Assert.AreEqual("Assets/P/Wave.denpose", PosePathUtil.BuildNewPath("Assets/P", "{name}", "Wave", now, null));
            Assert.AreEqual("Assets/P/20260102_030405_a_b.denpose", PosePathUtil.BuildNewPath("Assets/P/", "{date}_{name}", "a/b", now, null));
            var taken = new HashSet<string> { "Assets/P/Wave.denpose", "Assets/P/Wave_2.denpose" };
            Assert.AreEqual("Assets/P/Wave_3.denpose", PosePathUtil.BuildNewPath("Assets/P", "{name}", "Wave", now, taken.Contains));
            Assert.AreEqual("Assets/P/Pose.denpose", PosePathUtil.BuildNewPath("Assets/P", "{name}", "  ", now, null));
        }

        [Test]
        public void Query_FiltersByTextTagAndFavorite()
        {
            PoseLibraryEntry E(string name, bool fav, params string[] tags)
            {
                var f = new DenPoseFile { name = name, favorite = fav };
                f.tags.AddRange(tags);
                return new PoseLibraryEntry("Assets/" + name + ".denpose", f);
            }
            var list = new List<PoseLibraryEntry> { E("Wave", true, "arm", "greet"), E("Sit", false, "leg"), E("Wave Big", false, "arm") };
            Assert.AreEqual(2, PoseLibraryQuery.Filter(list, "wave", null, false).Count);
            Assert.AreEqual(1, PoseLibraryQuery.Filter(list, "wave arm", null, true).Count);
            Assert.AreEqual(1, PoseLibraryQuery.Filter(list, null, "LEG", false).Count);
            CollectionAssert.AreEqual(new[] { "arm", "greet", "leg" }, PoseLibraryQuery.CollectTags(list));
            Assert.AreEqual("Wave", PoseLibraryQuery.FavoritesFirst(list).First().File.name);
        }

        [Test]
        public void PosePartsUtil_Classifies()
        {
            Assert.AreEqual(PoseParts.Arms, PosePartsUtil.Classify(Arm));
            Assert.AreEqual(PoseParts.Fingers, PosePartsUtil.Classify(Finger));
            Assert.AreEqual(PoseParts.Root, PosePartsUtil.Classify(ChannelId.Root(0)));
            Assert.AreEqual(PoseParts.Expression, PosePartsUtil.Classify(Smile));
            Assert.AreEqual(PoseParts.Other, PosePartsUtil.Classify(Pos("Prop", 'x')));
            Assert.AreEqual(PoseParts.Legs, PosePartsUtil.Classify(ChannelId.IkGoal(0, PoseComponent.TX)));
        }
    }

    /// <summary>IM6: Generic と BlendShape の中割り、部位ごとの中割り、クリップの区間の取り込み。</summary>
    public class InbetweenSetsAndImportTests
    {
        private static readonly ChannelId PropX = Pos("Prop", 'x');
        private static readonly ChannelId Smile = BlendShape("Body", "Smile");
        private static readonly ChannelId Arm = ChannelId.Muscle(MuscleMap.GetMusclesOfPart(HumanPart.LeftArm)[0]);

        private ClipDocument GenericDoc()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(PropX, AutoCurve(T(0), 0f, T(20), 2f));
            doc.AddTrack(Smile, AutoCurve(T(0), 0f, T(20), 100f));
            var q1 = Quaternion.Euler(0f, 90f, 0f);
            for (int c = 0; c < 4; c++) doc.AddTrack(Rot("Prop", "xyzw"[c]), AutoCurve(T(0), Quaternion.identity[c], T(20), q1[c]));
            return doc;
        }

        [Test]
        public void Generic_Interpolates_PositionBlendShapeAndRotation()
        {
            var doc = GenericDoc();
            var r = InbetweenOperation.TryBegin(doc, new ChannelOverrideBuffer(), 10, null, HumanPoseData.Create(), PoseParts.All, false, out var op);
            Assert.IsTrue(r.Success, r.ErrorKey);
            var v = op.Compute(0.5f);
            Assert.AreEqual(1f, v[PropX], 1e-5f);
            Assert.AreEqual(50f, v[Smile], 1e-4f);
            var expected = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(0f, 90f, 0f), 0.5f);
            for (int c = 0; c < 4; c++) Assert.AreEqual(expected[c], v[Rot("Prop", "xyzw"[c])], 1e-4f);
            Assert.IsFalse(v.Channels.Any(ch => ch.IsHumanoid), "no humanoid channels for a generic rig");
        }

        [Test]
        public void Parts_LimitTheTargets()
        {
            var doc = GenericDoc();
            InbetweenOperation.TryBegin(doc, new ChannelOverrideBuffer(), 10, null, HumanPoseData.Create(), PoseParts.Expression, false, out var op);
            CollectionAssert.AreEquivalent(new[] { Smile }, op.Channels);
            var r = InbetweenOperation.TryBegin(doc, new ChannelOverrideBuffer(), 10, null, HumanPoseData.Create(), PoseParts.Legs, false, out var none);
            Assert.AreEqual(InbetweenOperation.NoChannelsKey, r.ErrorKey);
            Assert.IsNull(none);
        }

        [Test]
        public void Humanoid_PartsLimitToArms()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Arm, AutoCurve(T(0), 0f, T(20), 1f));
            InbetweenOperation.TryBegin(doc, new ChannelOverrideBuffer(), 10, null, HumanPoseData.Create(), PoseParts.Arms, out var op);
            Assert.IsNotNull(op);
            Assert.IsTrue(op.Channels.All(c => PosePartsUtil.Classify(c) == PoseParts.Arms));
            Assert.AreEqual(0.5f, op.Compute(0.5f)[Arm], 1e-5f);
        }

        [Test]
        public void ClipImport_ReplacesTheRange_WithBoundaryKeys_AndSkipsMissingTracks()
        {
            var target = new ClipDocument(60f, 120);
            var tt = target.AddTrack(PropX, AutoCurve(T(0), 10f, T(100), 10f));
            var source = new ClipDocument(60f, 60);
            source.AddTrack(PropX, AutoCurve(T(0), 0f, T(20), 2f, T(40), 4f));
            source.AddTrack(Smile, AutoCurve(T(0), 0f, T(40), 1f));
            var options = new ClipImportOptions { SourceStartFrame = 0, SourceEndFrame = 40, DestinationFrame = 30 };
            var result = ClipImportOperation.Build(target, source, options);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsNotNull(result.Command);
            Assert.AreEqual(1, result.Warnings.Count, "the missing track is reported");
            var bus = new Dennokoworks.DenAni.Model.Commands.CommandBus(target, new Dennokoworks.DenAni.Model.Commands.History());
            Assert.IsTrue(bus.Execute(result.Command));
            target.TryGetTrack(tt.Id, out var track);
            Assert.AreEqual(0f, track.Curve.Evaluate(T(30)), 1e-4f);
            Assert.AreEqual(2f, track.Curve.Evaluate(T(50)), 1e-4f);
            Assert.AreEqual(4f, track.Curve.Evaluate(T(70)), 1e-4f);
            Assert.AreEqual(10f, track.Curve.Evaluate(T(100)), 1e-4f, "outside keys are kept");
            Assert.IsTrue(bus.Undo());
            target.TryGetTrack(tt.Id, out track);
            Assert.AreEqual(2, track.Curve.Count);
        }

        [Test]
        public void ClipImport_BlendsTheSeams()
        {
            var target = new ClipDocument(60f, 120);
            var tt = target.AddTrack(PropX, AutoCurve(T(0), 10f, T(100), 10f));
            var source = new ClipDocument(60f, 60);
            source.AddTrack(PropX, AutoCurve(T(0), 0f, T(40), 0f));
            var options = new ClipImportOptions { SourceStartFrame = 0, SourceEndFrame = 40, DestinationFrame = 30, BlendFrames = 3 };
            var result = ClipImportOperation.Build(target, source, options);
            new Dennokoworks.DenAni.Model.Commands.CommandBus(target, new Dennokoworks.DenAni.Model.Commands.History()).Execute(result.Command);
            target.TryGetTrack(tt.Id, out var track);
            Assert.AreEqual(7.5f, track.Curve.Evaluate(T(30)), 1e-3f, "w = 1/4 toward the imported value");
            Assert.AreEqual(5f, track.Curve.Evaluate(T(31)), 1e-3f);
            Assert.AreEqual(0f, track.Curve.Evaluate(T(50)), 1e-3f);
            Assert.AreEqual(7.5f, track.Curve.Evaluate(T(70)), 1e-3f);
        }

        [Test]
        public void ClipImport_InvalidRange_Fails()
        {
            var target = new ClipDocument(60f, 120);
            var source = new ClipDocument(60f, 60);
            var r = ClipImportOperation.Build(target, source, new ClipImportOptions { SourceStartFrame = 10, SourceEndFrame = 10 });
            Assert.AreEqual(ClipImportOperation.BadRangeKey, r.ErrorKey);
            r = ClipImportOperation.Build(target, null, new ClipImportOptions { SourceStartFrame = 0, SourceEndFrame = 10 });
            Assert.AreEqual(ClipImportOperation.NoClipKey, r.ErrorKey);
        }
    }
}
