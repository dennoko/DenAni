using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    public class FkRotateOperationTests
    {
        private TestRig m_Rig;
        private HumanoidPoseContext m_Context;

        [SetUp]
        public void SetUp()
        {
            m_Rig = TestRig.Create();
            m_Context = new HumanoidPoseContext(m_Rig.Converter, m_Rig.Rig, m_Rig.ZeroPose);
        }

        private static HashSet<ChannelId> MusclesOf(HumanBodyBones bone) =>
            new HashSet<ChannelId>(MuscleMap.GetMusclesOfBone(bone).Select(ChannelId.Muscle));

        [Test]
        public void HumanoidRotation_WritesOnlyTheBonesMuscles()
        {
            var basePose = m_Rig.ZeroPose;
            // ほかのボーンの Muscle を 0 以外にしておく
            basePose.Muscles[MuscleByClipName("Spine Front-Back").Index] = 0.25f;
            basePose.Muscles[MuscleByClipName("Left Forearm Stretch").Index] = -0.4f;
            basePose.Muscles[MuscleByClipName("Right Arm Down-Up").Index] = 0.3f;

            var values = FkRotateOperation.ComputeHumanoidRotationDelta(m_Context, basePose, HumanBodyBones.LeftUpperArm, Quaternion.Euler(10f, 20f, 30f));
            var allowed = MusclesOf(HumanBodyBones.LeftUpperArm);
            Assert.Greater(values.Count, 0);
            foreach (var kv in values) Assert.IsTrue(allowed.Contains(kv.Key), $"{kv.Key} is not a muscle of LeftUpperArm");
            Assert.IsTrue(values.Any(kv => Mathf.Abs(kv.Value - basePose.Muscles[kv.Key.Index]) > 1e-3f), "the rotation changes the bone's muscles");
        }

        [Test]
        public void HumanoidRotation_RecoversTheMusclesOfATargetRotation()
        {
            var target = m_Rig.ZeroPose;
            var muscles = MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftUpperArm);
            float[] expected = { 0.3f, -0.2f, 0.1f };
            Assert.AreEqual(3, muscles.Count);
            for (int i = 0; i < muscles.Count; i++) target.Muscles[muscles[i]] = expected[i];
            var ws = m_Context.CreateWorkspace(target);
            var rotation = ws.GetWorldRotation(m_Rig.Bone(HumanBodyBones.LeftUpperArm));

            var values = FkRotateOperation.ComputeHumanoidRotation(m_Context, m_Rig.ZeroPose, HumanBodyBones.LeftUpperArm, rotation);
            for (int i = 0; i < muscles.Count; i++)
            {
                Assert.IsTrue(values.TryGetValue(ChannelId.Muscle(muscles[i]), out float v));
                Assert.AreEqual(expected[i], v, 1e-3f, MuscleMap.GetClipName(muscles[i]));
            }
        }

        [Test]
        public void HipsRotation_WritesRootChannelsOnly()
        {
            var values = FkRotateOperation.ComputeHumanoidRotationDelta(m_Context, m_Rig.ZeroPose, HumanBodyBones.Hips, Quaternion.Euler(0f, 30f, 0f));
            Assert.Greater(values.Count, 0);
            foreach (var kv in values) Assert.AreEqual(ChannelKind.Root, kv.Key.Kind);
        }

        [Test]
        public void HipsTranslation_WritesRootT()
        {
            var values = FkRotateOperation.ComputeHipsTranslation(m_Context, m_Rig.ZeroPose, new Vector3(0f, 0.1f, 0f));
            Assert.AreEqual(3, values.Count);
            foreach (var kv in values) Assert.AreEqual(ChannelKind.Root, kv.Key.Kind);
            Assert.Greater(values.TryGetValue(ChannelId.Root(1), out float y) ? y : 0f, m_Rig.ZeroPose.BodyPosition.y);
        }

        [Test]
        public void GenericRotation_KeepsEulerRepresentationAndContinuity()
        {
            var doc = new ClipDocument(60f, 60);
            var ex = TransformProperty.Channel("A", TransformProperty.EulerRawPrefix, 0);
            var ey = TransformProperty.Channel("A", TransformProperty.EulerRawPrefix, 1);
            var ez = TransformProperty.Channel("A", TransformProperty.EulerRawPrefix, 2);
            doc.AddTrack(ex, AutoCurve(0f, 350f));
            doc.AddTrack(ey, AutoCurve(0f, 0f));
            doc.AddTrack(ez, AutoCurve(0f, 0f));
            doc.AddTrack(Pos("B", 'x'), AutoCurve(0f, 1f));

            var values = FkRotateOperation.ComputeGenericRotation(doc, 0f, null, "A", Quaternion.Euler(-5f, 0f, 0f));
            Assert.AreEqual(3, values.Count);
            Assert.IsTrue(values.TryGetValue(ex, out float x));
            Assert.AreEqual(355f, x, 0.01f, "closest to the current 350 degrees");
            Assert.AreEqual(0f, values.TryGetValue(ey, out float y) ? y : float.NaN, 0.01f);
            Assert.AreEqual(0f, values.TryGetValue(ez, out float z) ? z : float.NaN, 0.01f);
        }

        [Test]
        public void GenericRotation_UsesQuaternionTracksWhenPresent()
        {
            var doc = new ClipDocument(60f, 60);
            for (int c = 0; c < 4; c++)
                doc.AddTrack(TransformProperty.Channel("A", TransformProperty.QuaternionPrefix, c), AutoCurve(0f, c == 3 ? 1f : 0f));
            var q = Quaternion.Euler(0f, 40f, 0f);
            var values = FkRotateOperation.ComputeGenericRotation(doc, 0f, null, "A", q);
            Assert.AreEqual(4, values.Count);
            for (int c = 0; c < 4; c++)
            {
                Assert.IsTrue(values.TryGetValue(TransformProperty.Channel("A", TransformProperty.QuaternionPrefix, c), out float v));
                Assert.AreEqual(q[c], v, 1e-5f);
            }
        }
    }

    public class IkDragOperationTests
    {
        private TestRig m_Rig;
        private HumanoidPoseContext m_Context;
        private ClipDocument m_Doc;
        private CommandBus m_Bus;
        private ChannelOverrideBuffer m_Overrides;

        [SetUp]
        public void SetUp()
        {
            m_Rig = TestRig.Create();
            m_Context = new HumanoidPoseContext(m_Rig.Converter, m_Rig.Rig, m_Rig.ZeroPose);
            m_Doc = new ClipDocument(60f, 60);
            m_Bus = new CommandBus(m_Doc, new History());
            m_Overrides = new ChannelOverrideBuffer();
        }

        [Test]
        public void Drag_WritesOnlyTheInteractionLayer_AndCommitsAsOneCommand()
        {
            var before = m_Doc.Clone();
            long revision = m_Doc.Revision;
            var drag = IkDragOperation.Begin(m_Context, m_Doc, m_Overrides, 30, IkHandle.LeftHand);
            drag.Update(drag.StartPosition + new Vector3(0f, 0.1f, 0.1f));
            drag.Update(drag.StartPosition + new Vector3(0f, 0.15f, 0.1f));

            Assert.IsTrue(m_Overrides.HasInteraction);
            Assert.IsFalse(m_Overrides.HasPending, "drag does not touch the pending layer");
            Assert.AreEqual(revision, m_Doc.Revision, "drag does not change the document");
            Assert.AreEqual(0, m_Bus.History.Count);
            foreach (var kv in m_Overrides.Interaction) Assert.IsTrue(kv.Key.IsHumanoid);

            var interaction = new ChannelValues(m_Overrides.Interaction);
            var result = drag.Complete(true, m_Bus);
            Assert.IsTrue(result.Executed);
            Assert.IsTrue(drag.IsFinished);
            Assert.AreEqual(1, m_Bus.History.Count, "one undo step");
            Assert.IsTrue(m_Overrides.IsEmpty);
            foreach (var kv in interaction)
            {
                Assert.IsTrue(m_Doc.TryGetTrackByChannel(kv.Key, out var track), kv.Key.ToString());
                Assert.AreEqual(kv.Value, track.Curve.Evaluate(T(30)), 1e-4f);
            }

            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Drag_WithoutAutoKey_MovesValuesToPending()
        {
            var drag = IkDragOperation.Begin(m_Context, m_Doc, m_Overrides, 0, IkHandle.RightFoot);
            drag.Update(drag.StartPosition + new Vector3(0f, 0.1f, 0.05f));
            int count = m_Overrides.Interaction.Count;
            Assert.Greater(count, 0);
            var result = drag.Complete(false, m_Bus);
            Assert.IsFalse(result.HasCommand);
            Assert.AreEqual(0, m_Bus.History.Count);
            Assert.IsFalse(m_Overrides.HasInteraction);
            Assert.AreEqual(count, m_Overrides.Pending.Count);
        }

        [Test]
        public void Cancel_DiscardsTheInteraction()
        {
            var drag = IkDragOperation.Begin(m_Context, m_Doc, m_Overrides, 0, IkHandle.LeftHand);
            drag.Update(drag.StartPosition + new Vector3(0.05f, 0.05f, 0.05f));
            drag.Cancel();
            Assert.IsTrue(m_Overrides.IsEmpty);
            Assert.IsFalse(drag.Complete(true, m_Bus).HasCommand);
            Assert.AreEqual(0, m_Bus.History.Count);
        }

        [Test]
        public void LookAtAndPole_ProduceInteractionValues()
        {
            var look = IkDragOperation.Begin(m_Context, m_Doc, m_Overrides, 0, IkHandle.LookAt);
            look.Update(look.StartPosition + new Vector3(0.5f, 0.2f, 0f));
            Assert.IsTrue(m_Overrides.HasInteraction);
            look.Cancel();

            var pole = IkDragOperation.Begin(m_Context, m_Doc, m_Overrides, 0, IkHandle.LeftElbow);
            pole.Update(pole.StartPosition + new Vector3(0f, 0.2f, 0f));
            Assert.IsTrue(m_Overrides.HasInteraction);
            pole.Cancel();
        }

        [Test]
        public void HandlePoses_AreAvailableForAllHandles()
        {
            var ws = m_Context.CreateWorkspace(m_Rig.ZeroPose);
            foreach (IkHandle h in System.Enum.GetValues(typeof(IkHandle)))
                Assert.IsTrue(IkDragOperation.GetHandlePose(m_Rig.Rig, ws, h, new IkDragSettings(), out _, out _), h.ToString());
        }
    }

    public class RangePinBakeOperationTests
    {
        private TestRig m_Rig;
        private HumanoidPoseContext m_Context;
        private ClipDocument m_Doc;
        private CommandBus m_Bus;

        [SetUp]
        public void SetUp()
        {
            m_Rig = TestRig.Create();
            m_Context = new HumanoidPoseContext(m_Rig.Converter, m_Rig.Rig, m_Rig.ZeroPose);
            m_Doc = new ClipDocument(60f, 10);
            m_Doc.AddTrack(MuscleByClipName("Left Upper Leg Front-Back"), AutoCurve(0f, 0f, T(10), 0.5f));
            m_Doc.AddTrack(MuscleByClipName("Spine Front-Back"), AutoCurve(0f, 0f, T(10), 0.3f));
            m_Bus = new CommandBus(m_Doc, new History());
        }

        private RangePinBakeRequest Request()
        {
            var r = new RangePinBakeRequest { StartFrame = 0, EndFrame = 10, ReferenceFrame = 0, Step = 1 };
            r.Effectors.Add(IkEffector.LeftFoot);
            return r;
        }

        [Test]
        public void Bake_AddsKeysAndProtectedMarker_InOneUndoStep()
        {
            var before = m_Doc.Clone();
            var result = RangePinBakeOperation.Build(m_Doc, m_Context, Request());
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsTrue(result.HasCommand);
            Assert.AreEqual(RangePinBakeOperation.LabelKey, result.Command.LabelKey);
            Assert.IsTrue(m_Bus.Execute(result.Command));
            Assert.AreEqual(1, m_Bus.History.Count);

            Assert.AreEqual(1, m_Doc.Markers.Count);
            var marker = m_Doc.Markers[0];
            Assert.AreEqual(RangeMarkerTags.Protected, marker.Tag);
            Assert.AreEqual(0f, marker.StartTime, 1e-6f);
            Assert.AreEqual(T(10), marker.EndTime, 1e-6f);

            // マーカーの対象 = ベイクで書き込んだトラック（新しく追加したものを含む）
            var expected = new List<TrackId>();
            foreach (var ch in result.CommittedChannels)
            {
                Assert.IsTrue(m_Doc.TryGetTrackByChannel(ch, out var t), ch.ToString());
                expected.Add(t.Id);
                Assert.GreaterOrEqual(t.Curve.Count, 11, "a key on every frame of the range");
            }
            Assert.Greater(expected.Count, 0);
            CollectionAssert.AreEquivalent(expected, marker.TrackIds);

            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Bake_Cancelled_ReturnsNoCommand()
        {
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                var result = RangePinBakeOperation.Build(m_Doc, m_Context, Request(), null, null, cts.Token);
                Assert.AreEqual(RangePinBakeOperation.CancelledKey, result.ErrorKey);
                Assert.IsFalse(result.HasCommand);
            }
        }

        [Test]
        public void Bake_InvalidRequests_Fail()
        {
            var noEffector = Request();
            noEffector.Effectors.Clear();
            Assert.AreEqual("op.ikNoEffector", RangePinBakeOperation.Build(m_Doc, m_Context, noEffector).ErrorKey);
            var badRange = Request();
            badRange.StartFrame = 5;
            badRange.EndFrame = 2;
            Assert.AreEqual("op.invalidRange", RangePinBakeOperation.Build(m_Doc, m_Context, badRange).ErrorKey);
            Assert.AreEqual("op.notHumanoid", RangePinBakeOperation.Build(m_Doc, null, Request()).ErrorKey);
        }
    }

    public class MirrorOperationTests
    {
        private static ChannelId LeftArm => MuscleByClipName("Left Arm Down-Up");
        private static ChannelId RightArm => MuscleByClipName("Right Arm Down-Up");

        [Test]
        public void MirroredPose_SwapsSidesWithSigns()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(LeftArm, AutoCurve(0f, 0.4f));
            float sign = MuscleMap.GetMirrorSign(LeftArm.Index);
            var values = MirrorOperation.ComputeMirroredPose(doc, 0);
            Assert.IsTrue(values.TryGetValue(RightArm, out float r));
            Assert.AreEqual(0.4f * sign, r, 1e-6f);
            Assert.IsTrue(values.TryGetValue(LeftArm, out float l));
            Assert.AreEqual(0f, l, 1e-6f, "the right side had no curve (0)");
        }

        [Test]
        public void MirroredPose_IncludesPendingOverrides()
        {
            var doc = new ClipDocument(60f, 60);
            var overrides = new ChannelOverrideBuffer();
            overrides.SetPending(RightArm, -0.25f);
            var values = MirrorOperation.ComputeMirroredPose(doc, 0, overrides);
            Assert.IsTrue(values.TryGetValue(LeftArm, out float l));
            Assert.AreEqual(-0.25f * MuscleMap.GetMirrorSign(RightArm.Index), l, 1e-6f);
        }

        [Test]
        public void MirrorPaste_WritesOnlyTheOppositePart()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(LeftArm, AutoCurve(0f, 0.4f));
            doc.AddTrack(MuscleByClipName("Spine Front-Back"), AutoCurve(0f, 0.2f));
            var values = MirrorOperation.ComputeMirrorPaste(doc, 0, HumanPart.LeftArm);
            Assert.Greater(values.Count, 0);
            foreach (var kv in values)
            {
                Assert.AreEqual(ChannelKind.Muscle, kv.Key.Kind);
                Assert.AreEqual(HumanPart.RightArm, MuscleMap.GetPart(kv.Key.Index), kv.Key.ToString());
            }
            Assert.IsTrue(values.TryGetValue(RightArm, out float r));
            Assert.AreEqual(0.4f * MuscleMap.GetMirrorSign(LeftArm.Index), r, 1e-6f);
        }

        [Test]
        public void MirrorRange_SwapsKeysInRange_KeepsOthers_AndIsAnInvolution()
        {
            var doc = new ClipDocument(60f, 60);
            var left = doc.AddTrack(LeftArm, AutoCurve(T(0), 0.1f, T(10), 0.5f, T(30), 0.7f));
            var right = doc.AddTrack(RightArm, AutoCurve(T(0), -0.2f, T(5), 0.3f));
            var original = doc.Clone();
            var bus = new CommandBus(doc, new History());
            float sign = MuscleMap.GetMirrorSign(LeftArm.Index);

            var result = MirrorOperation.BuildRange(doc, 0, 20);
            Assert.IsTrue(result.HasCommand);
            Assert.IsTrue(bus.Execute(result.Command));
            AssertKeys(left.Curve, (T(0), -0.2f * sign), (T(5), 0.3f * sign), (T(30), 0.7f));
            AssertKeys(right.Curve, (T(0), 0.1f * sign), (T(10), 0.5f * sign));

            Assert.IsTrue(bus.Execute(MirrorOperation.BuildRange(doc, 0, 20).Command));
            Assert.IsTrue(original.TryGetTrackByChannel(LeftArm, out var l0));
            Assert.IsTrue(original.TryGetTrackByChannel(RightArm, out var r0));
            AssertSameKeys(l0.Curve, left.Curve);
            AssertSameKeys(r0.Curve, right.Curve);

            Assert.IsTrue(bus.Undo());
            Assert.IsTrue(bus.Undo());
            Assert.IsTrue(doc.ContentEquals(original, out var diff), diff);
        }

        [Test]
        public void MirrorRange_AddsMissingPartnerTrack()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(LeftArm, AutoCurve(T(0), 0.4f));
            var result = MirrorOperation.BuildRange(doc, 0, 10);
            var bus = new CommandBus(doc, new History());
            Assert.IsTrue(bus.Execute(result.Command));
            Assert.IsTrue(doc.TryGetTrackByChannel(RightArm, out var r));
            Assert.AreEqual(1, r.Curve.Count);
            Assert.AreEqual(0.4f * MuscleMap.GetMirrorSign(LeftArm.Index), r.Curve[0].Value, 1e-6f);
            Assert.IsTrue(doc.TryGetTrackByChannel(LeftArm, out var l));
            Assert.AreEqual(0, l.Curve.Count, "the right side had no keys in range");
        }

        private static void AssertKeys(IReadOnlyCurve curve, params (float time, float value)[] expected)
        {
            Assert.AreEqual(expected.Length, curve.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i].time, curve[i].Time, 1e-6f);
                Assert.AreEqual(expected[i].value, curve[i].Value, 1e-6f);
            }
        }

        private static void AssertSameKeys(IReadOnlyCurve expected, IReadOnlyCurve actual)
        {
            Assert.AreEqual(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.AreEqual(expected[i].Time, actual[i].Time, 1e-6f);
                Assert.AreEqual(expected[i].Value, actual[i].Value, 1e-6f);
            }
        }
    }
}
