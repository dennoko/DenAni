using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Window;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>IM1 / IM2: 接線、反転、ループ複製、値つき移動の操作と、カーブビューの純粋な計算。</summary>
    public class CurveKeyOperationsTests
    {
        private ClipDocument m_Doc;
        private CommandBus m_Bus;
        private Track m_A;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(60f, 120);
            m_A = m_Doc.AddTrack(Pos("Prop", 'x'), AutoCurve(T(0), 0f, T(10), 1f, T(20), 3f));
            m_Bus = new CommandBus(m_Doc, new History());
        }

        private KeyRef A(int frame) => new KeyRef(m_A.Id, T(frame));

        private void Execute(OperationResult r)
        {
            Assert.IsTrue(r.Success, r.ErrorKey);
            Assert.IsTrue(r.HasCommand, "expected a command");
            Assert.IsTrue(m_Bus.Execute(r.Command));
        }

        private static float[] Frames(IReadOnlyTrack t) => t.Curve.Keys.Select(k => (float)System.Math.Round(k.Time * 60f, 3)).ToArray();

        [Test]
        public void SetTangents_MakesTheSideFree_AndTheDragIsOneUndo()
        {
            var before = m_Doc.Clone();
            for (int i = 1; i <= 5; i++) Execute(KeyOperations.SetTangents(m_Doc, new[] { A(10) }, null, i * 0.5f, "drag-1"));
            var k = m_A.Curve[1];
            Assert.AreEqual(TangentMode.Free, k.RightTangentMode);
            Assert.AreEqual(2.5f, k.OutTangent, 1e-5f);
            Assert.AreEqual(2.5f, k.InTangent, 1e-5f, "not broken: both sides follow");
            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void SetTangents_Broken_ChangesOnlyTheTouchedSide()
        {
            Execute(KeyOperations.SetBroken(m_Doc, new[] { A(10) }, true));
            float inBefore = m_A.Curve[1].InTangent;
            Execute(KeyOperations.SetTangents(m_Doc, new[] { A(10) }, null, 4f));
            var k = m_A.Curve[1];
            Assert.AreEqual(4f, k.OutTangent, 1e-5f);
            Assert.AreEqual(inBefore, k.InTangent, 1e-5f);
            Assert.AreEqual(TangentMode.Free, k.RightTangentMode);
        }

        [Test]
        public void SetTangents_WithWeight_SetsWeightedMode()
        {
            Execute(KeyOperations.SetTangents(m_Doc, new[] { A(10) }, 1f, null, null, 0.5f, null));
            var k = m_A.Curve[1];
            Assert.IsTrue(k.IsInWeighted);
            Assert.AreEqual(0.5f, k.InWeight, 1e-5f);
            Assert.IsFalse(k.IsOutWeighted);
        }

        [Test]
        public void SetTangents_RejectsNaN()
        {
            Assert.AreEqual("op.invalidValue", KeyOperations.SetTangents(m_Doc, new[] { A(10) }, float.NaN, null).ErrorKey);
        }

        [Test]
        public void Reverse_FlipsValuesInTime_AndKeepsTheEnds()
        {
            var before = m_Doc.Clone();
            Execute(KeyOperations.Reverse(m_Doc, new[] { A(0), A(10), A(20) }));
            CollectionAssert.AreEqual(new[] { 0f, 10f, 20f }, Frames(m_A));
            Assert.AreEqual(3f, m_A.Curve[0].Value);
            Assert.AreEqual(1f, m_A.Curve[1].Value);
            Assert.AreEqual(0f, m_A.Curve[2].Value);
            m_Bus.Undo();
            Assert.IsTrue(m_Doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void Reverse_NeedsTwoKeys()
        {
            var r = KeyOperations.Reverse(m_Doc, new[] { A(10) });
            Assert.IsTrue(r.Success);
            Assert.IsFalse(r.HasCommand);
        }

        [Test]
        public void Repeat_PastesCopiesAfterTheRange()
        {
            Execute(KeyOperations.Repeat(m_Doc, new[] { A(0), A(10), A(20) }, 2));
            CollectionAssert.AreEqual(new[] { 0f, 10f, 20f, 30f, 40f, 50f, 60f }, Frames(m_A));
            Assert.AreEqual(1f, m_A.Curve[3].Value);
            Assert.AreEqual(3f, m_A.Curve[6].Value);
        }

        [Test]
        public void Repeat_ZeroRangeOrCount_Fails()
        {
            Assert.AreEqual("op.repeatZeroRange", KeyOperations.Repeat(m_Doc, new[] { A(10) }, 2).ErrorKey);
            Assert.AreEqual("op.repeatCount", KeyOperations.Repeat(m_Doc, new[] { A(0), A(10) }, 0).ErrorKey);
        }

        [Test]
        public void MoveWithValue_MovesTimeAndValueTogether()
        {
            Execute(KeyOperations.MoveWithValue(m_Doc, new[] { A(10) }, 5, 0.5f));
            CollectionAssert.AreEqual(new[] { 0f, 15f, 20f }, Frames(m_A));
            Assert.AreEqual(1.5f, m_A.Curve[1].Value, 1e-5f);
        }

        [Test]
        public void MoveWithValue_NothingToDo_IsNoCommand()
        {
            Assert.IsFalse(KeyOperations.MoveWithValue(m_Doc, new[] { A(10) }, 0, 0f).HasCommand);
        }
    }

    public class CurveViewStateTests
    {
        [Test]
        public void Visible_FollowsSelectionHiddenAndSolo()
        {
            var doc = new ClipDocument(60f, 120);
            var a = doc.AddTrack(Pos("P", 'x'), AutoCurve(T(0), 0f, T(10), 1f));
            var b = doc.AddTrack(Pos("P", 'y'), AutoCurve(T(0), 0f, T(10), 1f));
            var c = doc.AddTrack(Pos("P", 'z'), AutoCurve(T(0), 0f, T(10), 1f));
            var sel = new SelectionState();
            sel.SetTracks(new[] { a.Id, b.Id });
            sel.SetKeys(new[] { new KeyRef(c.Id, T(0)) });
            var state = new CurveViewState();
            var list = new List<TrackId>();

            state.ResolveVisible(doc, sel, list);
            CollectionAssert.AreEqual(new[] { a.Id, b.Id, c.Id }, list, "selected tracks and the tracks of selected keys");

            state.SetHidden(b.Id, true);
            state.ResolveVisible(doc, sel, list);
            CollectionAssert.AreEqual(new[] { a.Id, c.Id }, list);
            state.ResolveCandidates(doc, sel, list);
            Assert.AreEqual(3, list.Count, "hidden tracks stay in the legend");

            state.ToggleSolo(c.Id);
            state.ResolveVisible(doc, sel, list);
            CollectionAssert.AreEqual(new[] { c.Id }, list);
            state.ToggleSolo(c.Id);
            Assert.IsFalse(state.Solo.IsValid);

            state.SetPinned(new[] { b.Id });
            sel.SetTracks(new[] { a.Id });
            state.ResolveCandidates(doc, sel, list);
            CollectionAssert.AreEqual(new[] { b.Id }, list, "a pinned set ignores the selection");
        }
    }

    public class CurveViewMathTests
    {
        [Test]
        public void Axis_RoundTrips()
        {
            var axis = new CurveAxis(-2f, 6f, 200f);
            Assert.AreEqual(100f, axis.ValueToY(2f), 1e-4f);
            Assert.AreEqual(2f, axis.YToValue(100f), 1e-4f);
        }

        [Test]
        public void HandleOffset_AndSlopeFromHandle_AreInverse()
        {
            var axis = new CurveAxis(-1f, 1f, 200f);
            var map = TrackValueMap.Identity;
            float pps = 240f;
            foreach (float slope in new[] { -3f, -0.2f, 0f, 0.7f, 5f })
            {
                foreach (bool isOut in new[] { true, false })
                {
                    var off = CurveViewMath.HandleOffset(slope, isOut, map, axis, pps, CurveViewMath.HandleLength);
                    Assert.IsTrue(off.HasValue);
                    Assert.AreEqual(isOut, off.Value.x > 0f);
                    Assert.AreEqual(slope, CurveViewMath.SlopeFromHandle(off.Value, isOut, map, axis, pps), 1e-3f);
                    Assert.AreEqual(CurveViewMath.HandleLength, off.Value.magnitude, 1e-3f);
                }
            }
            Assert.IsFalse(CurveViewMath.HandleOffset(float.PositiveInfinity, true, map, axis, pps, 40f).HasValue, "constant tangents have no handle");
        }

        [Test]
        public void SlopeFromHandle_DraggedToTheWrongSide_IsClamped()
        {
            var axis = new CurveAxis(-1f, 1f, 200f);
            float s = CurveViewMath.SlopeFromHandle(new Vector2(-30f, -30f), true, TrackValueMap.Identity, axis, 240f);
            Assert.IsFalse(float.IsInfinity(s) || float.IsNaN(s));
        }

        [Test]
        public void Normalize_MapsTheKeyRangeToMinusOneToOne_ButNotMuscles()
        {
            var curve = AutoCurve(T(0), 10f, T(10), 30f);
            var map = CurveViewMath.ComputeMap(Pos("P", 'x'), curve, true);
            Assert.AreEqual(-1f, map.ToDisplay(10f), 1e-5f);
            Assert.AreEqual(1f, map.ToDisplay(30f), 1e-5f);
            Assert.AreEqual(25f, map.FromDisplay(map.ToDisplay(25f)), 1e-4f);
            var muscle = CurveViewMath.ComputeMap(ChannelId.Muscle(0), curve, true);
            Assert.AreEqual(10f, muscle.ToDisplay(10f), 1e-6f);
            Assert.AreEqual(10f, CurveViewMath.ComputeMap(Pos("P", 'x'), curve, false).ToDisplay(10f), 1e-6f);
        }

        [Test]
        public void Overshoot_OnlyForMuscleOutsideTheRange()
        {
            Assert.IsTrue(CurveViewMath.IsOvershoot(ChannelId.Muscle(0), 1.2f));
            Assert.IsTrue(CurveViewMath.IsOvershoot(ChannelId.Muscle(0), -1.01f));
            Assert.IsFalse(CurveViewMath.IsOvershoot(ChannelId.Muscle(0), 1f));
            Assert.IsFalse(CurveViewMath.IsOvershoot(Pos("P", 'x'), 5f));
        }

        [Test]
        public void NearestPoint_PicksTheClosestWithinRange()
        {
            var pts = new List<Vector2> { new Vector2(0, 0), new Vector2(10, 0), new Vector2(11, 1) };
            Assert.AreEqual(1, CurveViewMath.NearestPoint(pts, new Vector2(9, 0), 8f));
            Assert.AreEqual(-1, CurveViewMath.NearestPoint(pts, new Vector2(100, 100), 8f));
        }
    }

    public class DopeSheetMathTests
    {
        [Test]
        public void KeysInRect_SelectsByRowAndFrame()
        {
            var doc = new ClipDocument(60f, 120);
            var a = doc.AddTrack(Pos("P", 'x'), AutoCurve(T(0), 0f, T(10), 1f, T(20), 2f));
            var b = doc.AddTrack(Pos("P", 'y'), AutoCurve(T(10), 0f, T(30), 2f));
            var rowA = new TrackRow { Kind = TrackRowKind.Track, Track = a.Id };
            rowA.Members.Add(a.Id);
            var rowB = new TrackRow { Kind = TrackRowKind.Track, Track = b.Id };
            rowB.Members.Add(b.Id);
            var rows = new List<TrackRow> { rowA, rowB };
            var result = new List<KeyRef>();

            DopeSheetMath.KeysInRect(doc, rows, 0, 0, 5f, 25f, result);
            CollectionAssert.AreEquivalent(new[] { new KeyRef(a.Id, T(10)), new KeyRef(a.Id, T(20)) }, result);
            DopeSheetMath.KeysInRect(doc, rows, 0, 1, 10f, 10f, result);
            Assert.AreEqual(2, result.Count, "both tracks have a key at frame 10");
            DopeSheetMath.KeysInRect(doc, rows, 1, 5, 0f, 100f, result);
            Assert.AreEqual(2, result.Count, "row range is clamped to the existing rows");
        }

        [Test]
        public void Combine_ReplacesAddsAndToggles()
        {
            var t = new TrackId(1);
            var k1 = new KeyRef(t, 0f);
            var k2 = new KeyRef(t, 1f);
            var k3 = new KeyRef(t, 2f);
            var baseSel = new List<KeyRef> { k1, k2 };
            var inside = new List<KeyRef> { k2, k3 };
            CollectionAssert.AreEquivalent(new[] { k2, k3 }, DopeSheetMath.Combine(baseSel, inside, 0));
            CollectionAssert.AreEquivalent(new[] { k1, k2, k3 }, DopeSheetMath.Combine(baseSel, inside, 1));
            CollectionAssert.AreEquivalent(new[] { k1, k3 }, DopeSheetMath.Combine(baseSel, inside, 2));
        }
    }
}
