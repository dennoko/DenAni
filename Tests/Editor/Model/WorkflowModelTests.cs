using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Model.ModelTestUtil;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>R1: KeyNavigation（前後のキー、中間、◆ の一覧、対象トラック）。</summary>
    public class KeyNavigationTests
    {
        private static float F(int frame) => FrameMath.FrameToTime(frame, 60f);

        private static ClipDocument Doc(out Track a, out Track b, out Track passthrough)
        {
            var doc = new ClipDocument(60f, 120);
            a = doc.AddTrack(Pos("A", 'x'), AutoCurve(F(0), 0f, F(10), 1f, F(20), 2f));
            b = doc.AddTrack(Pos("B", 'x'), AutoCurve(F(10), 0f, F(30), 1f, 15.4f / 60f, 0.5f));
            passthrough = doc.AddTrack(Pos("C", 'x'), AutoCurve(F(5), 0f, F(50), 1f));
            passthrough.Passthrough = true;
            return doc;
        }

        [Test]
        public void CollectKeyFrames_RoundsDedupesSortsAndSkipsPassthrough()
        {
            var doc = Doc(out var a, out var b, out _);
            CollectionAssert.AreEqual(new[] { 0, 10, 15, 20, 30 }, KeyNavigation.CollectKeyFrames(doc));
            CollectionAssert.AreEqual(new[] { 10, 15, 20 }, KeyNavigation.CollectKeyFrames(doc, null, 10, 20), "the visible range");
            CollectionAssert.AreEqual(new[] { 0, 10, 20 }, KeyNavigation.CollectKeyFrames(doc, new[] { a.Id }));
            CollectionAssert.AreEqual(new[] { 0, 10, 15, 20, 30 }, KeyNavigation.CollectKeyFrames(doc, new TrackId[0]), "empty means all tracks");
            CollectionAssert.AreEqual(new int[0], KeyNavigation.CollectKeyFrames(doc, new[] { new TrackId(999) }), "unknown ids are ignored");
        }

        [Test]
        public void PreviousAndNext_AreStrict()
        {
            var frames = new List<int> { 0, 10, 20 };
            Assert.AreEqual(10, KeyNavigation.FindPrevious(frames, 20));
            Assert.AreEqual(10, KeyNavigation.FindPrevious(frames, 15));
            Assert.IsNull(KeyNavigation.FindPrevious(frames, 0));
            Assert.AreEqual(20, KeyNavigation.FindNext(frames, 10));
            Assert.AreEqual(0, KeyNavigation.FindNext(frames, -3));
            Assert.IsNull(KeyNavigation.FindNext(frames, 20));
            Assert.IsNull(KeyNavigation.FindNext(new List<int>(), 0));
            Assert.IsTrue(KeyNavigation.ContainsFrame(frames, 10));
            Assert.IsFalse(KeyNavigation.ContainsFrame(frames, 11));
        }

        [Test]
        public void Middle_RoundsDown_AndIsNullForAdjacentKeys()
        {
            Assert.AreEqual(5, KeyNavigation.Middle(0, 10));
            Assert.AreEqual(5, KeyNavigation.Middle(0, 11), "rounded toward the previous key");
            Assert.AreEqual(4, KeyNavigation.Middle(3, 5));
            Assert.IsNull(KeyNavigation.Middle(3, 4), "adjacent keys");
            Assert.IsNull(KeyNavigation.Middle(3, 3));
            Assert.AreEqual(5, KeyNavigation.Middle(10, 0), "order does not matter");
        }

        [Test]
        public void FindMiddle_OnAndBetweenKeys()
        {
            var frames = new List<int> { 0, 10, 20 };
            Assert.AreEqual(5, KeyNavigation.FindMiddle(frames, 3), "between keys");
            Assert.AreEqual(15, KeyNavigation.FindMiddle(frames, 10), "on a key: towards the next key");
            Assert.AreEqual(15, KeyNavigation.FindMiddle(frames, 20), "on the last key: between it and the previous key");
            Assert.IsNull(KeyNavigation.FindMiddle(frames, 25), "no next key");
            Assert.IsNull(KeyNavigation.FindMiddle(new List<int> { 4, 5 }, 4), "adjacent keys");
            Assert.IsTrue(KeyNavigation.TryGetSurroundingKeys(frames, 10, out int p, out int n));
            Assert.AreEqual((0, 20), (p, n), "a key at the frame itself is not a neighbour");
            Assert.IsFalse(KeyNavigation.TryGetSurroundingKeys(frames, 0, out _, out _));
        }

        [Test]
        public void DocumentHelpers_UseTheTargetTracks()
        {
            var doc = Doc(out var a, out _, out _);
            Assert.AreEqual(15, KeyNavigation.FindNextKeyFrame(doc, 10));
            Assert.AreEqual(20, KeyNavigation.FindNextKeyFrame(doc, 10, new[] { a.Id }));
            Assert.AreEqual(10, KeyNavigation.FindPreviousKeyFrame(doc, 15));
            Assert.AreEqual(12, KeyNavigation.FindMiddleFrame(doc, 10));
            Assert.AreEqual(15, KeyNavigation.FindMiddleFrame(doc, 10, new[] { a.Id }));
            Assert.IsTrue(KeyNavigation.TryGetSurroundingKeys(doc, 25, null, out int p, out int n));
            Assert.AreEqual((20, 30), (p, n));
        }

        [Test]
        public void ResolveTargetTracks_ByWorkMode()
        {
            var selected = new List<TrackId> { new TrackId(3) };
            Assert.IsNull(KeyNavigation.ResolveTargetTracks(WorkMode.Blocking, selected), "blocking: all tracks");
            Assert.AreSame(selected, KeyNavigation.ResolveTargetTracks(WorkMode.Refine, selected));
            Assert.IsNull(KeyNavigation.ResolveTargetTracks(WorkMode.Refine, new List<TrackId>()), "refine without a selection: all tracks");

            var viewport = new ViewportState();
            viewport.SetWorkMode(WorkMode.Refine);
            viewport.Selection.SetTracks(selected);
            CollectionAssert.AreEqual(selected, KeyNavigation.ResolveTargetTracks(viewport));
            viewport.SetWorkMode(WorkMode.Blocking);
            Assert.IsNull(KeyNavigation.ResolveTargetTracks(viewport));
        }
    }

    /// <summary>R1: ステップ評価（ブロッキング）と作業モード。</summary>
    public class StepEvaluationTests
    {
        private static Curve ThreeKeys() => AutoCurve(0f, 0f, 1f, 10f, 2f, 4f);

        [Test]
        public void EvaluateStep_HoldsThePreviousKey()
        {
            var c = ThreeKeys();
            Assert.AreEqual(0f, CurveEvaluator.EvaluateStep(c, 0f));
            Assert.AreEqual(0f, CurveEvaluator.EvaluateStep(c, 0.5f));
            Assert.AreEqual(0f, CurveEvaluator.EvaluateStep(c, 0.999f));
            Assert.AreEqual(10f, CurveEvaluator.EvaluateStep(c, 1f));
            Assert.AreEqual(10f, CurveEvaluator.EvaluateStep(c, 1.5f));
            Assert.AreEqual(4f, CurveEvaluator.EvaluateStep(c, 2f));
            Assert.AreEqual(4f, CurveEvaluator.EvaluateStep(c, 5f), "after the last key");
            Assert.AreEqual(0f, CurveEvaluator.EvaluateStep(c, -1f), "before the first key");
            Assert.AreEqual(0f, CurveEvaluator.EvaluateStep(new Curve(), 1f), "no keys");
            Assert.AreEqual(3f, CurveEvaluator.EvaluateStep(AutoCurve(1f, 3f), 0f), "one key");
        }

        [Test]
        public void EvaluateStep_ToleratesFrameRoundingAtKeys()
        {
            // フレームの時刻（frame / fps）がキーの時刻よりわずかに小さくても、そのキーの値になる
            var c = AutoCurve(0f, 0f, 1f / 3f, 7f);
            float almost = 1f / 3f - CurveEvaluator.StepTimeTolerance * 0.5f;
            Assert.AreEqual(7f, CurveEvaluator.EvaluateStep(c, almost));
            Assert.AreEqual(7f, CurveEvaluator.EvaluateStep(c, FrameMath.FrameToTime(20, 60f)));
        }

        [Test]
        public void EvaluateWithFlag_SelectsTheEvaluator()
        {
            var c = ThreeKeys();
            Assert.AreEqual(c.Evaluate(0.5f), CurveEvaluator.Evaluate(c, 0.5f, false), 1e-6f);
            Assert.AreEqual(0f, CurveEvaluator.Evaluate(c, 0.5f, true));
        }

        [Test]
        public void SteppedCompiledClip_MatchesStepEvaluation()
        {
            var doc = new ClipDocument(60f, 120);
            doc.AddTrack(Pos("A", 'x'), ThreeKeys());
            doc.AddTrack(BlendShape("Body", "Smile"), AutoCurve(0f, 0f, 0.5f, 100f, 1f, 20f));
            var compiled = DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Preview);
            var stepped = compiled.WithStepInterpolation();
            Assert.IsTrue(stepped.IsStepped);
            Assert.IsFalse(compiled.IsStepped, "the source is not modified");
            foreach (var t in doc.Tracks)
            {
                Assert.IsTrue(stepped.TryGetCurve(t.Channel, out var curve));
                Assert.IsTrue(compiled.TryGetCurve(t.Channel, out var original));
                for (int f = 0; f <= 120; f++)
                {
                    float time = FrameMath.FrameToTime(f, 60f) + CurveEvaluator.StepTimeTolerance;
                    Assert.AreEqual(CurveEvaluator.EvaluateStep(t.Curve, time), curve.Evaluate(time), 1e-5f, t.Channel + " frame " + f);
                    Assert.AreEqual(original.EvaluateStep(time), curve.Evaluate(time), 1e-5f);
                }
            }
        }

        [Test]
        public void WorkMode_ChangesRaiseEvent_AndSerialize()
        {
            var v = new ViewportState();
            Assert.AreEqual(WorkMode.Refine, v.WorkMode, "the model default keeps interpolated evaluation");
            Assert.IsFalse(v.IsStepEvaluation);
            int raised = 0;
            v.WorkModeChanged += () => raised++;
            Assert.IsTrue(v.SetWorkMode(WorkMode.Blocking));
            Assert.IsFalse(v.SetWorkMode(WorkMode.Blocking));
            Assert.AreEqual(1, raised);
            Assert.IsFalse(v.StepInBlocking, "blocking interpolates by default");
            Assert.IsFalse(v.IsStepEvaluation);
            int stepRaised = 0;
            v.StepInBlockingChanged += () => stepRaised++;
            Assert.IsTrue(v.SetStepInBlocking(true));
            Assert.IsFalse(v.SetStepInBlocking(true));
            Assert.AreEqual(1, stepRaised);
            Assert.AreEqual(1, raised, "the stepped option is not a work mode change");
            Assert.IsTrue(v.IsStepEvaluation);
            Assert.AreEqual(WorkMode.Refine, v.ToggleWorkMode());
            Assert.AreEqual(2, raised);
            Assert.Throws<ArgumentOutOfRangeException>(() => v.SetWorkMode((WorkMode)42));

            Assert.IsFalse(v.IsStepEvaluation, "refine always interpolates, even with the stepped option on");
            v.SetWorkMode(WorkMode.Blocking);
            Assert.IsTrue(v.IsStepEvaluation);
            var back = JsonUtility.FromJson<ViewportState>(JsonUtility.ToJson(v));
            Assert.AreEqual(WorkMode.Blocking, back.WorkMode, "kept across a domain reload (serialized with the session)");
            Assert.IsTrue(back.StepInBlocking, "the stepped option is serialized too");
            Assert.IsTrue(back.IsStepEvaluation);
        }
    }

    /// <summary>R1: 未登録の変更の破棄（ビューだけのコマンド）。</summary>
    public class DiscardPendingCommandTests
    {
        private static readonly ChannelId A = Pos("A", 'x');
        private static readonly ChannelId B = BlendShape("Body", "Smile");

        [Test]
        public void Discard_IsUndoable_AndDoesNotDirtyTheDocument()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(A, AutoCurve(0f, 1f));
            var history = new History();
            var viewport = new ViewportState();
            var bus = new CommandBus(doc, history) { Viewport = viewport };
            int docChanged = 0;
            bus.DocumentChanged += _ => docChanged++;
            long revision = doc.Revision;

            viewport.Time.SetFrame(12);
            viewport.Overrides.SetPending(A, 5f);
            viewport.Overrides.SetPending(B, 40f);
            var cmd = DiscardPendingCommand.Capture(viewport);
            Assert.AreEqual(12, cmd.Frame);

            viewport.Time.SetFrame(30);
            Assert.IsTrue(bus.Execute(cmd));
            Assert.IsFalse(viewport.Overrides.HasPending);
            Assert.AreEqual(1, history.Count);
            Assert.IsFalse(history.IsDirty, "discarding does not make the document dirty");
            Assert.AreEqual(0, docChanged);
            Assert.AreEqual(revision, doc.Revision);

            Assert.IsTrue(bus.Undo());
            Assert.AreEqual(12, viewport.Time.CurrentFrame, "undo returns to the frame of the pose");
            Assert.AreEqual(5f, viewport.Overrides.Pending[A]);
            Assert.AreEqual(40f, viewport.Overrides.Pending[B]);
            Assert.AreEqual(0, docChanged);

            Assert.IsTrue(bus.Redo());
            Assert.IsFalse(viewport.Overrides.HasPending, "redo discards again");
            Assert.IsFalse(history.IsDirty);
        }

        [Test]
        public void Dirty_IsTrackedAcrossViewOnlyCommands()
        {
            var doc = new ClipDocument(60f, 60);
            var track = doc.AddTrack(A, AutoCurve(0f, 1f));
            var history = new History();
            var viewport = new ViewportState();
            var bus = new CommandBus(doc, history) { Viewport = viewport };

            bus.Execute(SetKeysCommand.Create(doc, track.Id, new[] { new Key(0f, 2f) }));
            Assert.IsTrue(history.IsDirty);
            history.MarkSaved();
            viewport.Overrides.SetPending(A, 3f);
            bus.Execute(DiscardPendingCommand.Capture(viewport));
            Assert.IsFalse(history.IsDirty);
            bus.Undo();
            Assert.IsFalse(history.IsDirty, "undoing only the discard keeps the saved state");
            bus.Undo();
            Assert.IsTrue(history.IsDirty, "undoing the key change is a real change");
        }

        [Test]
        public void EmptyDiscard_DoesNothing()
        {
            var doc = new ClipDocument(60f, 60);
            var history = new History();
            var viewport = new ViewportState();
            var bus = new CommandBus(doc, history) { Viewport = viewport };
            Assert.IsFalse(bus.Execute(DiscardPendingCommand.Capture(viewport)));
            Assert.AreEqual(0, history.Count);
        }
    }
}
