using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    public class CommitOverridesOperationTests
    {
        private ClipDocument m_Doc;
        private CommandBus m_Bus;
        private Track m_Prop;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 120);
            m_Prop = m_Doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 0f, 1f, 1f));
            m_Bus = new CommandBus(m_Doc, new History());
        }

        private static ChannelValues Values(params (ChannelId ch, float v)[] items)
        {
            var values = new ChannelValues();
            foreach (var (ch, v) in items) values.Set(ch, v);
            return values;
        }

        [Test]
        public void Build_AddsKeysAndTracks_UndoneInOneStep()
        {
            var before = m_Doc.Clone();
            var result = CommitOverridesOperation.Build(m_Doc, Values((Pos("Prop", 'x'), 5f), (ArmMuscle, 0.3f)), 30);
            Assert.IsTrue(result.Success);
            Assert.IsTrue(result.HasCommand);
            Assert.AreEqual(CommitOverridesOperation.LabelKey, result.Command.LabelKey);
            CollectionAssert.AreEquivalent(new[] { Pos("Prop", 'x'), ArmMuscle }, result.CommittedChannels);

            Assert.IsTrue(m_Bus.Execute(result.Command));
            Assert.AreEqual(3, m_Prop.Curve.Count);
            int k = m_Prop.Curve.FindKeyIndex(T(30));
            Assert.GreaterOrEqual(k, 0);
            Assert.AreEqual(5f, m_Prop.Curve[k].Value);
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(ArmMuscle, out var arm));
            Assert.AreEqual(1, arm.Curve.Count);
            Assert.AreEqual(T(30), arm.Curve[0].Time, 1e-6f);
            Assert.AreEqual(0.3f, arm.Curve[0].Value);

            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Build_ExistingKey_KeepsTangentModes()
        {
            var keys = m_Prop.Curve.ToArray();
            keys[1] = keys[1].WithTangentModes(TangentMode.Linear, TangentMode.Linear);
            m_Doc.SetKeys(m_Prop.Id, keys);
            var result = CommitOverridesOperation.Build(m_Doc, Values((Pos("Prop", 'x'), 9f)), 60);
            m_Bus.Execute(result.Command);
            Assert.AreEqual(2, m_Prop.Curve.Count);
            Assert.AreEqual(9f, m_Prop.Curve[1].Value);
            Assert.AreEqual(TangentMode.Linear, m_Prop.Curve[1].LeftTangentMode);
            Assert.AreEqual(TangentMode.Linear, m_Prop.Curve[1].RightTangentMode);
        }

        [Test]
        public void Build_LockedTrack_OnlyReplacesExistingKeys()
        {
            m_Prop.Locked = true;
            var add = CommitOverridesOperation.Build(m_Doc, Values((Pos("Prop", 'x'), 5f)), 30);
            Assert.IsFalse(add.HasCommand);
            Assert.AreEqual(CommitOverridesOperation.LockedCode, add.Warnings.Single().Code);

            var replace = CommitOverridesOperation.Build(m_Doc, Values((Pos("Prop", 'x'), 5f)), 60);
            Assert.IsTrue(replace.HasCommand);
            Assert.IsEmpty(replace.Warnings);
        }

        [Test]
        public void Build_PassthroughTrack_IsSkipped()
        {
            m_Prop.Passthrough = true;
            var result = CommitOverridesOperation.Build(m_Doc, Values((Pos("Prop", 'x'), 5f), (ArmMuscle, 0.1f)), 30);
            Assert.AreEqual(CommitOverridesOperation.PassthroughCode, result.Warnings.Single().Code);
            CollectionAssert.AreEqual(new[] { ArmMuscle }, result.CommittedChannels);
        }

        [Test]
        public void Build_ChannelFilter_And_InvalidInput()
        {
            var values = Values((Pos("Prop", 'x'), 5f), (ArmMuscle, 0.3f), (FingerMuscle, float.NaN));
            var filtered = CommitOverridesOperation.Build(m_Doc, values, 0, new[] { ArmMuscle, FingerMuscle });
            CollectionAssert.AreEqual(new[] { ArmMuscle }, filtered.CommittedChannels, "NaN is ignored, Prop is filtered out");
            Assert.AreEqual("op.negativeTime", CommitOverridesOperation.Build(m_Doc, values, -1).ErrorKey);
            Assert.IsFalse(CommitOverridesOperation.Build(m_Doc, new ChannelValues(), 0).HasCommand);
        }

        [Test]
        public void Run_CommitsSessionOverridesAndClearsPending()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.Time.SetFrame(12);
            session.Overrides.SetPending(ArmMuscle, 0.4f);
            session.Overrides.SetPending(FingerMuscle, 0.2f);

            var result = CommitOverridesOperation.Run(session, new[] { ArmMuscle });
            Assert.IsTrue(result.Executed);
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(ArmMuscle, out var arm));
            Assert.AreEqual(T(12), arm.Curve[0].Time, 1e-6f);
            Assert.IsFalse(session.Overrides.Pending.Any(kv => kv.Key == ArmMuscle), "committed channels leave the pending layer");
            Assert.IsTrue(session.Overrides.Pending.Any(kv => kv.Key == FingerMuscle), "other pending channels stay");
            Assert.IsTrue(session.IsDirty);
            Assert.IsTrue(session.Commands.Undo());
            Assert.IsFalse(m_Doc.ContainsChannel(ArmMuscle));
        }
    }

    public class PastePoseOperationTests
    {
        private ClipDocument m_Doc;

        [SetUp]
        public void SetUp()
        {
            PoseClipboard.Clear();
            m_Doc = new ClipDocument(60f, 120);
            m_Doc.AddTrack(ArmMuscle, AutoCurve(0f, 0f, 2f, 1f));
            m_Doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 3f, 2f, 3f));
            var passthrough = m_Doc.AddTrack(ChannelId.ForBinding("Body", typeof(UnityEngine.SkinnedMeshRenderer), "material._Color.r"), AutoCurve(0f, 1f));
            passthrough.Passthrough = true;
        }

        [TearDown]
        public void TearDown() => PoseClipboard.Clear();

        [Test]
        public void SamplePose_EvaluatesTracks_SkipsPassthrough_AppliesOverrides()
        {
            var overrides = new ChannelOverrideBuffer();
            overrides.SetPending(Pos("Prop", 'x'), 7f);
            overrides.SetPending(FingerMuscle, 0.5f);
            var pose = PastePoseOperation.SamplePose(m_Doc, 0, null, overrides);
            Assert.AreEqual(3, pose.Count);
            Assert.AreEqual(0f, pose[ArmMuscle], 1e-6f);
            Assert.AreEqual(7f, pose[Pos("Prop", 'x')], 1e-6f);
            Assert.AreEqual(0.5f, pose[FingerMuscle], 1e-6f);

            var onlyArm = PastePoseOperation.SamplePose(m_Doc, 120, new[] { ArmMuscle });
            Assert.AreEqual(1, onlyArm.Count);
            Assert.AreEqual(1f, onlyArm[ArmMuscle], 1e-5f);
        }

        [Test]
        public void CopyThenPaste_AsPending()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.Time.SetFrame(120);
            Assert.AreEqual(2, PastePoseOperation.Copy(session));
            Assert.IsTrue(PoseClipboard.HasPose);

            session.Viewport.Time.SetFrame(0);
            var result = PastePoseOperation.Paste(session, asKeys: false);
            Assert.IsTrue(result.Executed);
            Assert.IsFalse(result.HasCommand);
            Assert.IsTrue(session.Overrides.HasPending);
            Assert.IsTrue(session.Overrides.TryGetOverride(ArmMuscle, out var v));
            Assert.AreEqual(1f, v, 1e-5f);
            Assert.IsFalse(session.IsDirty, "pasting as pending does not change the document");
        }

        [Test]
        public void UnkeyedEdits_AreUndoneOneByOne()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.Time.SetFrame(60);
            foreach (float value in new[] { 0.1f, 0.2f })
            {
                session.Overrides.SetInteraction(ArmMuscle, value);
                InteractionCommit.Complete(session, autoKey: false);
            }
            Assert.AreEqual(2, session.History.Count, "one step for each edit");
            Assert.IsFalse(session.IsDirty, "unkeyed edits do not change the document");

            Assert.IsTrue(session.Commands.Undo());
            Assert.AreEqual(0.1f, session.Overrides.Pending[ArmMuscle], 1e-6f);
            Assert.IsTrue(session.Commands.Undo());
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.IsTrue(session.Commands.Redo());
            Assert.AreEqual(0.1f, session.Overrides.Pending[ArmMuscle], 1e-6f);
        }

        [Test]
        public void UndoingAKey_BringsBackTheUnkeyedEdit()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            session.Viewport.Time.SetFrame(60);
            session.Overrides.SetInteraction(ArmMuscle, 0.4f);
            InteractionCommit.Complete(session, autoKey: false);
            Assert.IsTrue(CommitOverridesOperation.Run(session).Executed);
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.AreEqual(2, session.History.Count, "the key is one step, without an extra step for clearing");

            Assert.IsTrue(session.Commands.Undo());
            Assert.AreEqual(0.4f, session.Overrides.Pending[ArmMuscle], 1e-6f, "back to the state before keying");
            Assert.IsTrue(session.Commands.Redo());
            Assert.IsFalse(session.Overrides.HasPending);
        }

        [Test]
        public void Paste_AsKeys_CreatesOneUndoableCommand()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            var pose = new ChannelValues();
            pose.Set(ArmMuscle, 0.8f);
            pose.Set(FingerMuscle, -0.2f);
            PoseClipboard.Set(pose);
            session.Viewport.Time.SetFrame(60);
            session.Overrides.SetPending(ArmMuscle, 0.1f);

            var result = PastePoseOperation.Paste(session, asKeys: true);
            Assert.IsTrue(result.Executed);
            Assert.AreEqual(PastePoseOperation.LabelKey, result.Command.LabelKey);
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(FingerMuscle, out var finger));
            Assert.AreEqual(-0.2f, finger.Curve[0].Value, 1e-6f);
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(ArmMuscle, out var arm));
            Assert.AreEqual(0.8f, arm.Curve[arm.Curve.FindKeyIndex(T(60))].Value, 1e-6f);
            Assert.IsFalse(session.Overrides.HasPending, "the pasted channels leave the pending layer");

            Assert.IsTrue(session.Commands.Undo());
            Assert.IsFalse(m_Doc.ContainsChannel(FingerMuscle));
            Assert.IsFalse(session.Commands.CanUndo);
        }

        [Test]
        public void Paste_EmptyClipboard_Fails()
        {
            var session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
            Assert.AreEqual("op.clipboardEmpty", PastePoseOperation.Paste(session, true).ErrorKey);
        }
    }

    public class SetClipLengthOperationTests
    {
        private ClipDocument m_Doc;
        private CommandBus m_Bus;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 120);
            m_Doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 0f, 1f, 1f, 2f, 2f));
            m_Bus = new CommandBus(m_Doc, new History());
        }

        [Test]
        public void SameLength_IsNoOp()
        {
            var r = SetClipLengthOperation.Build(m_Doc, 120);
            Assert.IsTrue(r.Success);
            Assert.IsFalse(r.HasCommand);
        }

        [Test]
        public void InvalidLength_Fails()
        {
            Assert.AreEqual("op.invalidLength", SetClipLengthOperation.Build(m_Doc, 0).ErrorKey);
        }

        [Test]
        public void Longer_ExecutesWithoutConfirmation()
        {
            var r = SetClipLengthOperation.Build(m_Doc, 240);
            Assert.IsFalse(r.NeedsConfirmation);
            Assert.IsTrue(m_Bus.Execute(r.Command));
            Assert.AreEqual(240, m_Doc.LengthFrames);
        }

        [Test]
        public void Shorter_WithKeysBeyond_NeedsConfirmation()
        {
            var r = SetClipLengthOperation.Build(m_Doc, 30);
            Assert.IsTrue(r.NeedsConfirmation);
            Assert.IsFalse(r.HasCommand);
            Assert.AreEqual(SetClipLengthOperation.KeysBeyondKey, r.ConfirmationKey);
            Assert.AreEqual(2, r.ConfirmationArgs[0]);
            Assert.AreEqual(2, SetClipLengthOperation.CountKeysBeyond(m_Doc, 30));
        }

        [Test]
        public void Shorter_ConfirmedWithTrim_RemovesKeys_UndoRestores()
        {
            var before = m_Doc.Clone();
            var r = SetClipLengthOperation.Build(m_Doc, 60, confirmed: true, trimKeys: true);
            Assert.IsTrue(m_Bus.Execute(r.Command));
            Assert.AreEqual(60, m_Doc.LengthFrames);
            Assert.AreEqual(2, m_Doc.Tracks[0].Curve.Count, "the key at frame 60 stays, the one at 120 is removed");
            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Shorter_ConfirmedWithoutTrim_KeepsKeys()
        {
            var r = SetClipLengthOperation.Build(m_Doc, 60, confirmed: true);
            m_Bus.Execute(r.Command);
            Assert.AreEqual(60, m_Doc.LengthFrames);
            Assert.AreEqual(3, m_Doc.Tracks[0].Curve.Count);
        }
    }

    public class KeyOperationsTests
    {
        private ClipDocument m_Doc;
        private CommandBus m_Bus;
        private Track m_A;
        private Track m_B;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 120);
            m_A = m_Doc.AddTrack(Pos("Prop", 'x'), AutoCurve(T(0), 0f, T(10), 1f, T(20), 2f));
            m_B = m_Doc.AddTrack(BlendShape("Body", "Smile"), AutoCurve(T(0), 0f, T(30), 100f));
            m_Bus = new CommandBus(m_Doc, new History());
        }

        private KeyRef A(int frame) => new KeyRef(m_A.Id, T(frame));
        private KeyRef B(int frame) => new KeyRef(m_B.Id, T(frame));

        private static float[] Frames(IReadOnlyTrack t) => t.Curve.Keys.Select(k => (float)System.Math.Round(k.Time * 60f, 3)).ToArray();

        private void Execute(OperationResult r)
        {
            Assert.IsTrue(r.Success, r.ErrorKey);
            Assert.IsTrue(r.HasCommand, "expected a command");
            Assert.IsTrue(m_Bus.Execute(r.Command));
        }

        [Test]
        public void Move_ShiftsKeys_UndoRestores()
        {
            var before = m_Doc.Clone();
            Execute(KeyOperations.Move(m_Doc, new[] { A(10) }, 5));
            CollectionAssert.AreEqual(new[] { 0f, 15f, 20f }, Frames(m_A));
            Assert.AreEqual(1f, m_A.Curve[1].Value);
            m_Bus.Undo();
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Move_OntoAnotherKey_ReplacesIt()
        {
            Execute(KeyOperations.Move(m_Doc, new[] { A(10) }, 10));
            CollectionAssert.AreEqual(new[] { 0f, 20f }, Frames(m_A));
            Assert.AreEqual(1f, m_A.Curve[1].Value, "the moved key wins");
        }

        [Test]
        public void Move_BeforeZero_Fails()
        {
            Assert.AreEqual(KeyOperations.NegativeTimeCode, KeyOperations.Move(m_Doc, new[] { A(0) }, -1).ErrorKey);
        }

        [Test]
        public void Move_Zero_IsNoOp()
        {
            var r = KeyOperations.Move(m_Doc, new[] { A(10) }, 0);
            Assert.IsTrue(r.Success);
            Assert.IsFalse(r.HasCommand);
        }

        [Test]
        public void Move_LockedTrack_ToNewTime_IsRefused()
        {
            m_A.Locked = true;
            var r = KeyOperations.Move(m_Doc, new[] { A(10), B(30) }, 5);
            Assert.AreEqual(KeyOperations.LockedCode, r.Warnings.Single().Code);
            Execute(r);
            CollectionAssert.AreEqual(new[] { 0f, 10f, 20f }, Frames(m_A), "locked track unchanged");
            CollectionAssert.AreEqual(new[] { 0f, 35f }, Frames(m_B));
        }

        [Test]
        public void Move_PassthroughTrack_IsSkipped()
        {
            m_B.Passthrough = true;
            var r = KeyOperations.Move(m_Doc, new[] { B(30) }, 5);
            Assert.AreEqual(KeyOperations.PassthroughCode, r.Warnings.Single().Code);
            Assert.IsFalse(r.HasCommand);
        }

        [Test]
        public void Scale_AroundPivot_SnapsToFrames()
        {
            Execute(KeyOperations.Scale(m_Doc, new[] { A(10), A(20) }, 0, 2f));
            CollectionAssert.AreEqual(new[] { 0f, 20f, 40f }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 0f, 1f, 2f }, m_A.Curve.Keys.Select(k => k.Value).ToArray());
        }

        [Test]
        public void Scale_InvalidFactor_Fails()
        {
            Assert.AreEqual("op.invalidScale", KeyOperations.Scale(m_Doc, new[] { A(10) }, 0, 0f).ErrorKey);
            Assert.AreEqual("op.invalidScale", KeyOperations.Scale(m_Doc, new[] { A(10) }, 0, float.NaN).ErrorKey);
        }

        [Test]
        public void Delete_RemovesKeys_AcrossTracks()
        {
            Execute(KeyOperations.Delete(m_Doc, new[] { A(10), B(30) }));
            CollectionAssert.AreEqual(new[] { 0f, 20f }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 0f }, Frames(m_B));
            Assert.AreEqual(KeyOperations.DeleteLabel, m_Bus.History.PeekUndo().LabelKey);
        }

        [Test]
        public void Duplicate_KeepsOriginals()
        {
            Execute(KeyOperations.Duplicate(m_Doc, new[] { A(0), A(10) }, 30));
            CollectionAssert.AreEqual(new[] { 0f, 10f, 20f, 30f, 40f }, Frames(m_A));
            Assert.AreEqual(0f, m_A.Curve[3].Value);
            Assert.AreEqual(1f, m_A.Curve[4].Value);
            Assert.AreEqual("op.duplicateZero", KeyOperations.Duplicate(m_Doc, new[] { A(0) }, 0).ErrorKey);
        }

        [Test]
        public void CopyPaste_AlignsToFirstKey_AndAddsMissingTracks()
        {
            var holder = new KeyClipboard();
            Assert.AreEqual(3, holder.Copy(m_Doc, new[] { A(10), A(20), B(30) }));
            var clipboard = holder.Data;
            Assert.AreEqual(3, clipboard.Count);
            Assert.AreEqual(0f, clipboard.Keys[Pos("Prop", 'x')][0].Time, 1e-6f, "the earliest key becomes time 0");

            var other = new ClipDocument(60f, 240);
            var otherA = other.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 5f));
            var otherBus = new CommandBus(other, new History());
            var r = KeyOperations.Paste(other, 60, clipboard);
            Assert.IsTrue(otherBus.Execute(r.Command));
            CollectionAssert.AreEqual(new[] { 0f, 60f, 70f }, Frames(otherA));
            Assert.IsTrue(other.TryGetTrackByChannel(BlendShape("Body", "Smile"), out var smile));
            CollectionAssert.AreEqual(new[] { 80f }, Frames(smile));
            Assert.AreEqual(100f, smile.Curve[0].Value);

            Assert.IsTrue(otherBus.Undo());
            Assert.IsFalse(other.ContainsChannel(BlendShape("Body", "Smile")));
            Assert.AreEqual(1, otherA.Curve.Count);
        }

        [Test]
        public void Paste_EmptyClipboard_Fails()
        {
            Assert.AreEqual("op.clipboardEmpty", KeyOperations.Paste(m_Doc, 0, null).ErrorKey);
        }

        [Test]
        public void SetTangentMode_Both_And_OneSide()
        {
            Execute(KeyOperations.SetTangentMode(m_Doc, new[] { A(10) }, TangentMode.Linear));
            Assert.AreEqual(TangentMode.Linear, m_A.Curve[1].LeftTangentMode);
            Assert.AreEqual(TangentMode.Linear, m_A.Curve[1].RightTangentMode);
            Assert.IsFalse(m_A.Curve[1].Broken);
            Assert.AreEqual(6f, m_A.Curve[1].InTangent, 1e-3f, "linear in-tangent = slope to the previous key (1 per 10 frames = 6/s)");

            Execute(KeyOperations.SetTangentMode(m_Doc, new[] { A(10) }, TangentMode.Constant, TangentSide.Right));
            Assert.AreEqual(TangentMode.Linear, m_A.Curve[1].LeftTangentMode);
            Assert.AreEqual(TangentMode.Constant, m_A.Curve[1].RightTangentMode);
            Assert.IsTrue(m_A.Curve[1].Broken);
            Assert.IsTrue(float.IsPositiveInfinity(m_A.Curve[1].OutTangent));
        }

        [Test]
        public void SetBroken_Off_UnifiesModes()
        {
            Execute(KeyOperations.SetTangentMode(m_Doc, new[] { A(10) }, TangentMode.Constant, TangentSide.Right));
            Execute(KeyOperations.SetBroken(m_Doc, new[] { A(10) }, false));
            var k = m_A.Curve[1];
            Assert.IsFalse(k.Broken);
            Assert.AreEqual(k.LeftTangentMode, k.RightTangentMode);
            Assert.AreEqual(TangentMode.Free, k.LeftTangentMode);
            Assert.AreEqual(k.InTangent, k.OutTangent, 1e-6f);
            Assert.IsFalse(float.IsInfinity(k.OutTangent));
        }

        [Test]
        public void SnapToFrame_FixesOffFrameKeys()
        {
            var keys = m_A.Curve.ToArray().ToList();
            keys.Add(new Key(0.5f + 0.004f, 9f));
            m_Doc.SetKeys(m_A.Id, keys);
            Assert.AreEqual(1, KeyOperations.AllOffFrameKeys(m_Doc).Count);
            Execute(KeyOperations.SnapToFrame(m_Doc));
            CollectionAssert.AreEqual(new[] { 0f, 10f, 20f, 30f }, Frames(m_A));
            Assert.IsEmpty(KeyOperations.AllOffFrameKeys(m_Doc));
        }

        [Test]
        public void SetKeyValue_ChangesValueAndOptionallyFrame()
        {
            Execute(KeyOperations.SetKeyValue(m_Doc, A(10), 4f));
            Assert.AreEqual(4f, m_A.Curve[1].Value);
            Execute(KeyOperations.SetKeyValue(m_Doc, A(10), 5f, 12));
            CollectionAssert.AreEqual(new[] { 0f, 12f, 20f }, Frames(m_A));
            Assert.AreEqual(5f, m_A.Curve[1].Value);

            Assert.AreEqual("op.invalidValue", KeyOperations.SetKeyValue(m_Doc, A(12), float.NaN).ErrorKey);
            Assert.AreEqual("op.keyNotFound", KeyOperations.SetKeyValue(m_Doc, A(11), 1f).ErrorKey);
            Assert.AreEqual("op.trackNotFound", KeyOperations.SetKeyValue(m_Doc, new KeyRef(new TrackId(999), 0f), 1f).ErrorKey);
        }

        [Test]
        public void Operations_DoNotModifyTheDocumentUntilExecuted()
        {
            var before = m_Doc.Clone();
            KeyOperations.Move(m_Doc, new[] { A(10) }, 5);
            KeyOperations.Scale(m_Doc, new[] { A(10) }, 0, 3f);
            KeyOperations.Delete(m_Doc, new[] { A(10) });
            KeyOperations.SetTangentMode(m_Doc, new[] { A(10) }, TangentMode.Constant);
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }
    }
}
