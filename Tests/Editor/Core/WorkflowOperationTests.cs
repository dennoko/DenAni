using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>R1: キー登録の一本化（K / Shift+K）。</summary>
    public class KeyPoseOperationTests
    {
        private ClipDocument m_Doc;
        private Track m_Arm;
        private Track m_Prop;
        private Track m_Smile;
        private ChannelOverrideBuffer m_Overrides;
        private static readonly ChannelId PropX = Pos("Prop", 'x');
        private static readonly ChannelId Smile = BlendShape("Body", "Smile");

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 60);
            m_Arm = m_Doc.AddTrack(ArmMuscle, AutoCurve(0f, 0.1f, 1f, 0.5f));
            m_Prop = m_Doc.AddTrack(PropX, AutoCurve(0f, 1f, 1f, 2f));
            m_Smile = m_Doc.AddTrack(Smile, AutoCurve(0f, 0f, 1f, 100f));
            m_Overrides = new ChannelOverrideBuffer();
        }

        private static HumanPoseData Rest()
        {
            var rest = HumanPoseData.Create();
            rest.BodyPosition = new Vector3(0f, 1f, 0f);
            return rest;
        }

        private KeyPoseRequest Request(KeyScope scope, WorkMode mode, bool humanoid = true, params ChannelId[] selection) => new KeyPoseRequest
        {
            Scope = scope,
            Mode = mode,
            IsHumanoid = humanoid,
            RestPose = Rest(),
            SelectionChannels = selection.Length > 0 ? new HashSet<ChannelId>(selection) : null,
        };

        [Test]
        public void ResolveScope_FollowsTheWorkMode()
        {
            Assert.AreEqual(KeyScope.FullBody, KeyPoseOperation.ResolveScope(KeyScope.Default, WorkMode.Blocking, true, true, true));
            Assert.AreEqual(KeyScope.Changed, KeyPoseOperation.ResolveScope(KeyScope.Default, WorkMode.Blocking, false, true, true), "generic avatar");
            Assert.AreEqual(KeyScope.Changed, KeyPoseOperation.ResolveScope(KeyScope.Default, WorkMode.Refine, true, true, true));
            Assert.AreEqual(KeyScope.Selection, KeyPoseOperation.ResolveScope(KeyScope.Default, WorkMode.Refine, true, false, true));
            Assert.AreEqual(KeyScope.FullBody, KeyPoseOperation.ResolveScope(KeyScope.Default, WorkMode.Refine, true, false, false));
            Assert.AreEqual(KeyScope.FullBody, KeyPoseOperation.ResolveScope(KeyScope.FullBody, WorkMode.Refine, true, true, true), "Shift+K");
        }

        [Test]
        public void Blocking_KeysTheWholeBodyAndOnlyChangedGenericChannels()
        {
            m_Overrides.SetPending(Smile, 40f);
            m_Overrides.SetPending(FingerMuscle, 0.7f);
            var sampler = new DocumentChannelSampler(m_Doc, step: true);
            var values = KeyPoseOperation.ComputeValues(m_Doc, sampler, m_Overrides, 30, Request(KeyScope.Default, WorkMode.Blocking), out var resolved);
            Assert.AreEqual(KeyScope.FullBody, resolved);
            Assert.AreEqual(MuscleMap.MuscleCount + 7 + 1, values.Count, "all muscles, RootT/RootQ and the changed blend shape");
            Assert.AreEqual(0.1f, values[ArmMuscle], 1e-6f, "the held (step) value of the previous key");
            Assert.AreEqual(0.7f, values[FingerMuscle], 1e-6f, "the pending value");
            Assert.AreEqual(40f, values[Smile], 1e-6f);
            Assert.AreEqual(1f, values[ChannelId.Root(1)], 1e-6f, "RootT.y from the rest pose");
            Assert.AreEqual(1f, values[ChannelId.Root(6)], 1e-6f, "RootQ.w from the rest pose");
            Assert.IsFalse(values.Contains(PropX), "unchanged generic channels are not keyed");
        }

        [Test]
        public void Blocking_IsOneUndoStep()
        {
            m_Overrides.SetPending(Smile, 40f);
            var before = m_Doc.Clone();
            var bus = new CommandBus(m_Doc, new History());
            var result = KeyPoseOperation.Build(m_Doc, new DocumentChannelSampler(m_Doc, true), m_Overrides, 30, Request(KeyScope.Default, WorkMode.Blocking));
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsTrue(bus.Execute(result.Command));
            Assert.AreEqual(1, bus.History.Count);
            Assert.GreaterOrEqual(m_Arm.Curve.FindKeyIndex(T(30)), 0);
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(FingerMuscle, out _), "muscles without a track are added");
            Assert.IsTrue(bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Refine_KeysOnlyTheChangedChannels()
        {
            m_Overrides.SetPending(FingerMuscle, 0.7f);
            var values = KeyPoseOperation.ComputeValues(m_Doc, new DocumentChannelSampler(m_Doc), m_Overrides, 30,
                Request(KeyScope.Default, WorkMode.Refine, true, ArmMuscle), out var resolved);
            Assert.AreEqual(KeyScope.Changed, resolved);
            Assert.AreEqual(1, values.Count);
            Assert.AreEqual(0.7f, values[FingerMuscle]);
        }

        [Test]
        public void NoPendingChanges_KeysTheSelection_OrTheWholeBody()
        {
            var sampler = new DocumentChannelSampler(m_Doc);
            var values = KeyPoseOperation.ComputeValues(m_Doc, sampler, m_Overrides, 30, Request(KeyScope.Default, WorkMode.Refine, true, ArmMuscle, PropX), out var resolved);
            Assert.AreEqual(KeyScope.Selection, resolved);
            Assert.AreEqual(2, values.Count);
            Assert.AreEqual(m_Arm.Curve.Evaluate(T(30)), values[ArmMuscle], 1e-6f, "refine uses the interpolated value");
            Assert.AreEqual(m_Prop.Curve.Evaluate(T(30)), values[PropX], 1e-6f);

            values = KeyPoseOperation.ComputeValues(m_Doc, sampler, m_Overrides, 30, Request(KeyScope.Default, WorkMode.Refine), out resolved);
            Assert.AreEqual(KeyScope.FullBody, resolved, "nothing selected");
            Assert.AreEqual(MuscleMap.MuscleCount + 7, values.Count);
        }

        [Test]
        public void ShiftK_KeysTheWholeBodyInRefine()
        {
            m_Overrides.SetPending(Smile, 30f);
            var values = KeyPoseOperation.ComputeValues(m_Doc, new DocumentChannelSampler(m_Doc), m_Overrides, 30,
                Request(KeyScope.FullBody, WorkMode.Refine), out var resolved);
            Assert.AreEqual(KeyScope.FullBody, resolved);
            Assert.AreEqual(MuscleMap.MuscleCount + 7 + 1, values.Count);
        }

        [Test]
        public void GenericFullBody_IsTheKeyedTransformTracksAndTheChanges()
        {
            m_Overrides.SetPending(Pos("Other", 'y'), 3f);
            var values = KeyPoseOperation.ComputeValues(m_Doc, new DocumentChannelSampler(m_Doc), m_Overrides, 30,
                Request(KeyScope.FullBody, WorkMode.Blocking, humanoid: false), out _);
            CollectionAssert.AreEquivalent(new[] { PropX, Pos("Other", 'y') }, values.Channels.ToArray(),
                "transform tracks with keys and the pending values (not the muscle or blend shape tracks)");
        }

        [Test]
        public void NothingToKey_Fails()
        {
            var doc = new ClipDocument(60f, 60);
            var result = KeyPoseOperation.Build(doc, new DocumentChannelSampler(doc), new ChannelOverrideBuffer(), 0,
                Request(KeyScope.Default, WorkMode.Refine, humanoid: false));
            Assert.AreEqual(KeyPoseOperation.NothingToKeyKey, result.ErrorKey);
        }

        [Test]
        public void Run_InSession_RemovesKeyedPending_AndKeepsLockedOnes()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.SetWorkMode(WorkMode.Refine);
            m_Doc.SetTrackLocked(m_Smile.Id, true);
            session.Viewport.Time.SetFrame(30);
            session.Overrides.SetPending(PropX, 5f);
            session.Overrides.SetPending(Smile, 60f);

            var result = KeyPoseOperation.Run(session);
            Assert.IsTrue(result.Executed);
            Assert.AreEqual(1, session.History.Count, "one undo step");
            Assert.AreEqual(5f, m_Prop.Curve[m_Prop.Curve.FindKeyIndex(T(30))].Value, 1e-6f);
            Assert.IsTrue(result.Warnings.Any(w => w.Code == CommitOverridesOperation.LockedCode));
            Assert.IsFalse(session.Overrides.Pending.Contains(PropX));
            Assert.IsTrue(session.Overrides.Pending.Contains(Smile), "the locked track could not be keyed and stays pending");
            Assert.IsTrue(session.Commands.Undo());
            Assert.Less(m_Prop.Curve.FindKeyIndex(T(30)), 0);
        }

        [Test]
        public void Run_Blocking_UsesTheStepValue()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.SetWorkMode(WorkMode.Blocking);
            session.Viewport.SetStepInBlocking(true);
            session.Viewport.Time.SetFrame(30);
            var result = KeyPoseOperation.Run(session);
            Assert.IsTrue(result.Executed, result.ErrorKey);
            Assert.AreEqual(1, session.History.Count);
            Assert.AreEqual(0.1f, m_Arm.Curve[m_Arm.Curve.FindKeyIndex(T(30))].Value, 1e-6f, "keyed with what the step preview shows");
            Assert.Less(m_Prop.Curve.FindKeyIndex(T(30)), 0, "unchanged generic tracks are not keyed in blocking");
        }

        [Test]
        public void Run_Blocking_Interpolated_UsesTheInterpolatedValue()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.IsFalse(session.Viewport.IsStepEvaluation, "blocking interpolates by default");
            session.Viewport.Time.SetFrame(30);
            float expected = m_Arm.Curve.Evaluate(T(30));
            var result = KeyPoseOperation.Run(session);
            Assert.IsTrue(result.Executed, result.ErrorKey);
            Assert.AreEqual(expected, m_Arm.Curve[m_Arm.Curve.FindKeyIndex(T(30))].Value, 1e-5f, "keyed with what the interpolated preview shows");
        }
    }

    /// <summary>R1: 中割り。</summary>
    public class InbetweenOperationTests
    {
        private ClipDocument m_Doc;
        private Track m_Arm;
        private ChannelOverrideBuffer m_Overrides;
        private Quaternion m_Q0;
        private Quaternion m_Q1;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 60);
            m_Arm = m_Doc.AddTrack(ArmMuscle, AutoCurve(T(0), 0.2f, T(20), 0.8f));
            m_Doc.AddTrack(ChannelId.Root(0), AutoCurve(T(0), 0f, T(20), 1f));
            m_Q0 = Quaternion.identity;
            m_Q1 = PoseMath.Normalize(new Quaternion(0f, 0.7071068f, 0f, 0.7071068f));
            for (int c = 0; c < 4; c++) m_Doc.AddTrack(ChannelId.Root(3 + c), AutoCurve(T(0), m_Q0[c], T(20), m_Q1[c]));
            m_Overrides = new ChannelOverrideBuffer();
        }

        private InbetweenOperation Begin(int frame, IEnumerable<TrackId> tracks = null)
        {
            var result = InbetweenOperation.TryBegin(m_Doc, m_Overrides, frame, tracks, HumanPoseData.Create(), out var op);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsNotNull(op);
            return op;
        }

        [Test]
        public void Compute_MatchesTheKeysAtZeroAndOne_AndInterpolates()
        {
            var op = Begin(10);
            Assert.AreEqual((0, 20), (op.PreviousFrame, op.NextFrame));
            Assert.AreEqual(0.5f, op.LinearT, 1e-6f);
            var v0 = op.Compute(0f);
            var v1 = op.Compute(1f);
            var vh = op.Compute(0.5f);
            Assert.AreEqual(0.2f, v0[ArmMuscle], 1e-6f);
            Assert.AreEqual(0.8f, v1[ArmMuscle], 1e-6f);
            Assert.AreEqual(0.5f, vh[ArmMuscle], 1e-6f);
            Assert.AreEqual(0f, vh[FingerMuscle], 1e-6f, "muscles without curves use the rest value");
            Assert.AreEqual(0.5f, vh[ChannelId.Root(0)], 1e-6f);
            for (int c = 0; c < 4; c++)
            {
                Assert.AreEqual(m_Q0[c], v0[ChannelId.Root(3 + c)], 1e-5f);
                Assert.AreEqual(m_Q1[c], v1[ChannelId.Root(3 + c)], 1e-5f);
            }
            var expected = PoseMath.Slerp(m_Q0, m_Q1, 0.5f);
            for (int c = 0; c < 4; c++) Assert.AreEqual(expected[c], vh[ChannelId.Root(3 + c)], 1e-5f, "RootQ is slerped");
        }

        [Test]
        public void OnAKey_UsesTheNeighbouringKeys()
        {
            m_Arm.Curve.SetKey(new Key(T(40), 0f));
            var op = Begin(20);
            Assert.AreEqual((0, 40), (op.PreviousFrame, op.NextFrame));
        }

        [Test]
        public void MissingNeighbour_Fails()
        {
            var r = InbetweenOperation.TryBegin(m_Doc, m_Overrides, 0, null, HumanPoseData.Create(), out var op);
            Assert.AreEqual(InbetweenOperation.NoPreviousKey, r.ErrorKey);
            Assert.IsNull(op);
            r = InbetweenOperation.TryBegin(m_Doc, m_Overrides, 25, null, HumanPoseData.Create(), out op);
            Assert.AreEqual(InbetweenOperation.NoNextKey, r.ErrorKey);
            Assert.IsNull(op);
        }

        [Test]
        public void Cancel_ClearsTheInteraction()
        {
            var op = Begin(10);
            op.Update(0.3f);
            Assert.IsTrue(m_Overrides.HasInteraction);
            op.Cancel();
            Assert.IsFalse(m_Overrides.HasInteraction);
            Assert.IsFalse(m_Overrides.HasPending);
            Assert.IsTrue(op.IsFinished);
        }

        [Test]
        public void Complete_WithAutoKey_IsOneUndoStep()
        {
            var before = m_Doc.Clone();
            var bus = new CommandBus(m_Doc, new History());
            var op = Begin(10);
            op.Update(0.25f);
            var result = op.Complete(true, cmd => bus.Execute(cmd));
            Assert.IsTrue(result.Executed);
            Assert.AreEqual(1, bus.History.Count);
            Assert.AreEqual(InbetweenOperation.LabelKey, bus.History.PeekUndo().LabelKey);
            Assert.AreEqual(0.35f, m_Arm.Curve[m_Arm.Curve.FindKeyIndex(T(10))].Value, 1e-5f);
            Assert.IsFalse(m_Overrides.HasInteraction);
            Assert.IsFalse(m_Overrides.HasPending);
            Assert.IsTrue(bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Complete_WithoutAutoKey_LeavesAPendingPose()
        {
            var bus = new CommandBus(m_Doc, new History());
            var op = Begin(10);
            op.Update(0.5f);
            op.Complete(false, cmd => bus.Execute(cmd));
            Assert.AreEqual(0, bus.History.Count);
            Assert.AreEqual(0.5f, m_Overrides.Pending[ArmMuscle], 1e-6f);
        }

        [Test]
        public void TargetTracks_LimitTheChannels()
        {
            var op = Begin(10, new[] { m_Arm.Id });
            CollectionAssert.AreEqual(new[] { ArmMuscle }, op.Channels);
        }
    }

    /// <summary>R1: フレームの挿入と削除、ポーズの列の移動。</summary>
    public class TimingOperationTests
    {
        private ClipDocument m_Doc;
        private Track m_A;
        private Track m_Locked;
        private CommandBus m_Bus;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 60);
            m_A = m_Doc.AddTrack(Pos("A", 'x'), AutoCurve(T(0), 0f, T(10), 1f, T(20), 2f, T(30), 3f));
            m_Locked = m_Doc.AddTrack(Pos("L", 'x'), AutoCurve(T(10), 5f, T(25), 6f));
            m_Doc.SetTrackLocked(m_Locked.Id, true);
            m_Doc.SetEvents(new[]
            {
                new AnimationEventData { time = T(5), functionName = "Early" },
                new AnimationEventData { time = T(15), functionName = "Late" },
            });
            m_Doc.SetMarkers(new[] { new RangeMarker("m1", T(12), T(28), "tag") });
            m_Bus = new CommandBus(m_Doc, new History());
        }

        private static int[] Frames(IReadOnlyTrack t) => t.Curve.Keys.Select(k => FrameMath.TimeToNearestFrame(k.Time, 60f)).ToArray();

        [Test]
        public void Insert_ShiftsKeysEventsMarkersAndLength_InOneStep()
        {
            var before = m_Doc.Clone();
            var result = InsertFramesOperation.Build(m_Doc, 15, 5);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsTrue(m_Bus.Execute(result.Command));
            Assert.AreEqual(1, m_Bus.History.Count);
            CollectionAssert.AreEqual(new[] { 0, 10, 25, 35 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 10, 30 }, Frames(m_Locked), "locked tracks shift too (no new keys)");
            Assert.AreEqual(T(5), m_Doc.Events.Single(e => e.functionName == "Early").time, 1e-6f);
            Assert.AreEqual(T(20), m_Doc.Events.Single(e => e.functionName == "Late").time, 1e-6f);
            Assert.AreEqual(T(12), m_Doc.Markers[0].StartTime, 1e-6f);
            Assert.AreEqual(T(33), m_Doc.Markers[0].EndTime, 1e-6f, "a marker across the insertion point grows");
            Assert.AreEqual(65, m_Doc.LengthFrames);
            Assert.AreEqual(1f, m_A.Curve[1].Value);

            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Delete_RemovesTheRangeAndCloses_InOneStep()
        {
            var before = m_Doc.Clone();
            var result = DeleteFramesOperation.Build(m_Doc, 10, 5);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsTrue(m_Bus.Execute(result.Command));
            Assert.AreEqual(1, m_Bus.History.Count);
            CollectionAssert.AreEqual(new[] { 0, 15, 25 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 20 }, Frames(m_Locked), "keys in the range are removed and the rest closes up");
            Assert.AreEqual(T(5), m_Doc.Events.Single(e => e.functionName == "Early").time, 1e-6f);
            Assert.AreEqual(T(10), m_Doc.Events.Single(e => e.functionName == "Late").time, 1e-6f);
            Assert.AreEqual(T(10), m_Doc.Markers[0].StartTime, 1e-6f, "the start inside the range moves to the start of the range");
            Assert.AreEqual(T(23), m_Doc.Markers[0].EndTime, 1e-6f);
            Assert.AreEqual(55, m_Doc.LengthFrames);

            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Delete_RemovesEventsAndMarkersInsideTheRange()
        {
            m_Doc.SetMarkers(new[] { new RangeMarker("inside", T(11), T(13), "tag") });
            var result = DeleteFramesOperation.Build(m_Doc, 10, 10);
            m_Bus.Execute(result.Command);
            Assert.AreEqual(0, m_Doc.Markers.Count);
            Assert.IsFalse(m_Doc.Events.Any(e => e.functionName == "Late"));
            CollectionAssert.AreEqual(new[] { 0, 10, 20 }, Frames(m_A));
        }

        [Test]
        public void PassthroughTracks_AreNotShifted()
        {
            var p = m_Doc.AddTrack(Pos("P", 'x'), AutoCurve(T(40), 1f));
            p.Passthrough = true;
            var result = InsertFramesOperation.Build(m_Doc, 0, 2);
            Assert.IsTrue(result.Warnings.Any(w => w.Code == InsertFramesOperation.PassthroughNotShiftedCode));
            m_Bus.Execute(result.Command);
            CollectionAssert.AreEqual(new[] { 40 }, Frames(p));
        }

        [Test]
        public void InvalidArguments_Fail()
        {
            Assert.AreEqual("op.invalidRange", InsertFramesOperation.Build(m_Doc, 10, 0).ErrorKey);
            Assert.AreEqual("op.invalidRange", DeleteFramesOperation.Build(m_Doc, -1, 3).ErrorKey);
        }

        [Test]
        public void MovePoseColumn_OverwritesTheDestination_AndSkipsLockedTracks()
        {
            var b = m_Doc.AddTrack(Pos("B", 'x'), AutoCurve(T(10), 1f, T(15), 2f));
            var before = m_Doc.Clone();
            var result = MovePoseColumnOperation.Build(m_Doc, 10, 15);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsTrue(result.Warnings.Any(w => w.Code == CommitOverridesOperation.LockedCode));
            Assert.IsTrue(m_Bus.Execute(result.Command));
            Assert.AreEqual(1, m_Bus.History.Count);
            CollectionAssert.AreEqual(new[] { 0, 15, 20, 30 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 15 }, Frames(b));
            Assert.AreEqual(1f, b.Curve[0].Value, "the moved key wins");
            CollectionAssert.AreEqual(new[] { 10, 25 }, Frames(m_Locked));
            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void MovePoseColumn_Errors()
        {
            Assert.AreEqual(MovePoseColumnOperation.NoKeysCode, MovePoseColumnOperation.Build(m_Doc, 7, 8).ErrorKey);
            Assert.AreEqual(KeyOperations.NegativeTimeCode, MovePoseColumnOperation.Build(m_Doc, 10, -1).ErrorKey);
            Assert.IsFalse(MovePoseColumnOperation.Build(m_Doc, 10, 10).HasCommand);
        }
    }

    /// <summary>R1: ボーンの状態の問い合わせ。</summary>
    public class BoneStateQueryTests
    {
        [Test]
        public void States_FollowTheDocumentFrameAndOverrides()
        {
            var doc = new ClipDocument(60f, 60);
            var arm = doc.AddTrack(ArmMuscle, AutoCurve(T(0), 0f, T(30), 1f));
            var prop = doc.AddTrack(Pos("Prop", 'x'), AutoCurve(T(0), 0f));
            var session = new EditSession(null, doc, null, null, EditTargetMode.Direct);
            var query = BoneStateQuery.For(session);
            Assert.AreSame(query, BoneStateQuery.For(session), "one per session");
            var armBone = MuscleMap.GetBone(ArmMuscle.Index);
            var fingerBone = MuscleMap.GetBone(FingerMuscle.Index);

            Assert.IsTrue(query.HasKeyAtCurrentFrame(armBone));
            Assert.IsTrue(query.HasKeyAtCurrentFrame("Prop"));
            Assert.AreEqual(0, query.PendingChannelCount);

            session.Viewport.Time.SetFrame(10);
            Assert.IsFalse(query.HasKeyAtCurrentFrame(armBone), "recomputed on frame change");
            Assert.IsFalse(query.HasKeyAtCurrentFrame("Prop"));
            Assert.AreNotEqual(BoneStatus.None, query.GetHumanBoneState(armBone) & BoneStatus.HasTracks);

            session.Overrides.SetPending(Pos("Prop", 'y'), 1f);
            session.Overrides.SetPending(FingerMuscle, 0.5f);
            session.Overrides.SetInteraction(ChannelId.Root(0), 0.1f);
            Assert.IsTrue(query.HasPendingChange("Prop"));
            Assert.IsTrue(query.HasPendingChange(fingerBone));
            Assert.IsTrue(query.HasPendingChange(HumanBodyBones.Hips), "Root belongs to the hips");
            Assert.IsFalse(query.HasPendingChange(armBone));
            Assert.AreEqual(3, query.PendingChannelCount);
            Assert.AreEqual(3, query.PendingBoneCount);

            session.Execute(SetKeysCommand.Create(doc, arm.Id, new[] { new Key(T(0), 0f), new Key(T(10), 0.5f), new Key(T(30), 1f) }));
            Assert.IsTrue(query.HasKeyAtCurrentFrame(armBone), "recomputed on document change");

            doc.SetTrackLocked(prop.Id, true);
            query.Invalidate();
            Assert.AreNotEqual(BoneStatus.None, query.GetPathState("Prop") & BoneStatus.Locked);
            Assert.AreEqual(BoneStatus.None, query.GetPathState("Missing"));
        }
    }

    /// <summary>R1: 仮ポーズの破棄（Esc とフレーム移動）と Undo、作業モードとプレビュー。</summary>
    public class WorkflowSessionTests : CoreTestBase
    {
        private string m_Tag;
        private ManualTimeSource m_Time;
        private readonly List<SessionRuntime> m_Runtimes = new List<SessionRuntime>();

        [SetUp]
        public void SetUp()
        {
            m_Tag = "DenAni.Test." + Guid.NewGuid().ToString("N");
            m_Time = new ManualTimeSource(1000);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var rt in m_Runtimes)
            {
                try { if (!rt.Lifecycle.IsClosed) rt.ReleaseAll(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            m_Runtimes.Clear();
            ManagedPlayableGraph.DisposeAll(m_Tag);
        }

        private SessionRuntime Begin(GenericAvatar avatar, ClipDocument doc, bool preview = false, PendingDiscardBehavior discard = PendingDiscardBehavior.Discard,
            FixedSessionPrompt prompt = null)
        {
            var options = new SessionRuntimeOptions
            {
                Backup = new BackupService(Path.Combine(TempDir, "Backups"), m_Time),
                Journal = new RecoveryJournal(Path.Combine(TempDir, "Recovery")),
                Time = m_Time,
                Prompt = prompt ?? new FixedSessionPrompt(UnsavedChangesChoice.Discard),
                HookEditorUpdate = false,
                EnablePreview = preview,
                AutoSaveOverride = false,
                OwnerTag = m_Tag,
                PendingDiscardOverride = discard,
            };
            var session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            var runtime = new SessionRuntime(session, options);
            m_Runtimes.Add(runtime);
            runtime.Lifecycle.Start();
            return runtime;
        }

        private static ClipDocument PropDocument()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f, 1f, 4f));
            doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 80f, 1f, 30f));
            return doc;
        }

        [Test]
        public void DiscardPending_IsUndoable_AndNotifies()
        {
            var runtime = Begin(CreateGenericAvatar(), PropDocument());
            var session = runtime.Session;
            var notices = new List<ValidationIssue>();
            runtime.Notified += notices.Add;
            var ch = Pos(GenericAvatar.PropPath, 'y');
            session.Overrides.SetPending(ch, 3f);

            var result = runtime.DiscardPending();
            Assert.IsTrue(result.Executed);
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.IsTrue(notices.Any(n => n.Code == DiscardPendingOperation.NoticeKey && n.Severity == ValidationSeverity.Info));
            Assert.IsFalse(session.IsDirty, "discarding is not a document change");

            Assert.IsTrue(session.Commands.Undo());
            Assert.AreEqual(3f, session.Overrides.Pending[ch]);
            Assert.IsTrue(session.Commands.Redo());
            Assert.IsFalse(session.Overrides.HasPending);

            Assert.IsFalse(runtime.DiscardPending().Executed, "nothing to discard");
            Assert.AreEqual(1, session.History.Count);
        }

        [Test]
        public void FrameChange_DiscardsPending_UndoReturnsToTheFrame()
        {
            var runtime = Begin(CreateGenericAvatar(), PropDocument());
            var session = runtime.Session;
            var ch = Pos(GenericAvatar.PropPath, 'y');
            session.Viewport.Time.SetFrame(10);
            session.Overrides.SetPending(ch, 3f);

            session.Viewport.Time.SetFrame(20);
            Assert.IsFalse(session.Overrides.HasPending, "P1-POSE-03: discarded on frame change");
            Assert.AreEqual(1, session.History.Count);
            Assert.IsInstanceOf<DiscardPendingCommand>(session.History.PeekUndo());

            Assert.IsTrue(session.Commands.Undo());
            Assert.AreEqual(10, session.Viewport.Time.CurrentFrame, "undo goes back to the frame of the pose");
            Assert.AreEqual(3f, session.Overrides.Pending[ch], "and restores it (not discarded again)");

            session.Viewport.Time.SetFrame(11);
            Assert.IsFalse(session.Overrides.HasPending, "moving again discards again");
            Assert.AreEqual(1, session.History.Count, "the redo entry was replaced");
        }

        [Test]
        public void FrameChange_Confirm_CancelAndKey()
        {
            var prompt = new FixedSessionPrompt(UnsavedChangesChoice.Discard) { PendingFrameChange = PendingFrameChangeChoice.Cancel };
            var runtime = Begin(CreateGenericAvatar(), PropDocument(), discard: PendingDiscardBehavior.Confirm, prompt: prompt);
            var session = runtime.Session;
            var ch = Pos(GenericAvatar.PropPath, 'x');
            session.Viewport.Time.SetFrame(10);
            session.Overrides.SetPending(ch, 9f);

            session.Viewport.Time.SetFrame(20);
            Assert.AreEqual(1, prompt.AskCount);
            Assert.AreEqual(10, session.Viewport.Time.CurrentFrame, "cancel keeps the frame");
            Assert.IsTrue(session.Overrides.HasPending);
            Assert.AreEqual(0, session.History.Count);

            prompt.PendingFrameChange = PendingFrameChangeChoice.Key;
            session.Viewport.Time.SetFrame(20);
            Assert.AreEqual(20, session.Viewport.Time.CurrentFrame);
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.IsTrue(session.Document.TryGetTrackByChannel(ch, out var track));
            int k = track.Curve.FindKeyIndex(T(10));
            Assert.GreaterOrEqual(k, 0, "keyed at the frame where the pose was made");
            Assert.AreEqual(9f, track.Curve[k].Value, 1e-6f);
            Assert.AreEqual(1, session.History.Count);
        }

        [Test]
        public void WorkModeChange_RequestsASample()
        {
            var runtime = Begin(CreateGenericAvatar(), PropDocument());
            runtime.Tick();
            runtime.Session.Viewport.SetWorkMode(WorkMode.Blocking);
            runtime.Session.Viewport.SetStepInBlocking(true);
            Assert.IsTrue(runtime.Session.Viewport.IsStepEvaluation);
            Assert.IsInstanceOf<DocumentChannelSampler>(runtime.Session.CreateSampler());
            Assert.IsTrue(((DocumentChannelSampler)runtime.Session.CreateSampler()).Step);
        }

        [Test]
        public void StepPreview_MatchesTheEditingBasePose()
        {
            if (AnimationModeCompat.IsAnyActive) Assert.Ignore("Another tool is in AnimationMode.");
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, PropDocument(), preview: true);
            var session = runtime.Session;
            var ch = Pos(GenericAvatar.PropPath, 'x');
            session.Viewport.SetWorkMode(WorkMode.Blocking);
            session.Viewport.SetStepInBlocking(true);
            foreach (int frame in new[] { 0, 1, 30, 59, 60 })
            {
                session.Viewport.Time.SetFrame(frame);
                runtime.Tick();
                Assert.IsTrue(session.CreateSampler().TryEvaluate(ch, T(frame), out float expected));
                Assert.AreEqual(expected, avatar.Prop.localPosition.x, 1e-4f, "frame " + frame);
            }
            session.Viewport.Time.SetFrame(30);
            runtime.Tick();
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f, "blocking holds the previous key");

            session.Viewport.SetStepInBlocking(false);
            runtime.Tick();
            Assert.AreEqual(session.Document.Tracks[0].Curve.Evaluate(T(30)), avatar.Prop.localPosition.x, 1e-3f, "turning stepped off interpolates in blocking");
            session.Viewport.SetStepInBlocking(true);
            runtime.Tick();
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f);

            session.Viewport.SetWorkMode(WorkMode.Refine);
            runtime.Tick();
            Assert.AreEqual(session.Document.Tracks[0].Curve.Evaluate(T(30)), avatar.Prop.localPosition.x, 1e-3f, "refine interpolates again");
        }

        [Test]
        public void PreviewClipBuilder_StepCurvesMatchTheStepSampler()
        {
            var doc = PropDocument();
            var compiler = DocumentCompiler.CreateDefault(doc);
            var sampler = new DocumentChannelSampler(doc, step: true);
            using (var builder = new PreviewClipBuilder())
            {
                builder.StepInterpolation = true;
                Assert.IsTrue(builder.Apply(compiler.Compile(CompileMode.Preview)));
                foreach (var t in doc.Tracks)
                {
                    var curve = AnimationUtility.GetEditorCurve(builder.Clip, FloatBinding(t.Channel));
                    Assert.IsNotNull(curve, t.Channel.ToString());
                    for (int f = 0; f <= 60; f += 5)
                    {
                        Assert.IsTrue(sampler.TryEvaluate(t.Channel, T(f), out float expected));
                        float time = Mathf.Min(T(f) + CurveEvaluator.StepTimeTolerance, doc.LengthSeconds);
                        Assert.AreEqual(expected, curve.Evaluate(time), 1e-4f, t.Channel + " frame " + f);
                    }
                }

                builder.StepInterpolation = false;
                Assert.IsTrue(builder.Apply(compiler.Compile(CompileMode.Preview)), "switching the mode rewrites the curves");
                var smooth = AnimationUtility.GetEditorCurve(builder.Clip, FloatBinding(doc.Tracks[0].Channel));
                Assert.AreEqual(doc.Tracks[0].Curve.Evaluate(T(30)), smooth.Evaluate(T(30)), 1e-4f);
            }
        }
    }

    /// <summary>R1: 作業モードの既定値（ユーザー設定）。</summary>
    public class WorkModePrefsTests
    {
        [TearDown]
        public void TearDown() => DenAniUserPrefs.Store = null;

        [Test]
        public void DefaultWorkMode_IsBlocking_AndStored()
        {
            DenAniUserPrefs.Store = new MemoryPrefsStore();
            Assert.AreEqual(WorkMode.Blocking, DenAniUserPrefs.DefaultWorkMode);
            string changed = null;
            Action<string> handler = k => changed = k;
            DenAniUserPrefs.Changed += handler;
            try
            {
                DenAniUserPrefs.DefaultWorkMode = WorkMode.Refine;
                Assert.AreEqual(WorkMode.Refine, DenAniUserPrefs.DefaultWorkMode);
                Assert.IsNotNull(changed);
            }
            finally
            {
                DenAniUserPrefs.Changed -= handler;
            }
        }
    }
}
