using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Model
{
    public class ClipDocumentTests
    {
        [Test]
        public void Defaults()
        {
            var doc = new ClipDocument();
            Assert.AreEqual(60f, doc.FrameRate);
            Assert.AreEqual(60, doc.LengthFrames);
            Assert.AreEqual(1f, doc.LengthSeconds, 1e-6f);
            Assert.AreEqual(0, doc.Tracks.Count);
            Assert.AreEqual(0, doc.Groups.Count);
            Assert.AreEqual(string.Empty, doc.TargetGuid);
        }

        [Test]
        public void FrameRateAndLength_Validation()
        {
            var doc = new ClipDocument(30f, 90);
            Assert.AreEqual(3f, doc.LengthSeconds, 1e-6f);
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.SetFrameRate(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.SetFrameRate(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.SetFrameRate(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.SetFrameRate(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.SetLength(-1));
            doc.SetLength(0);
            Assert.AreEqual(0f, doc.LengthSeconds);
        }

        [Test]
        public void AddTrack_AssignsIncreasingIds_AndIndexes()
        {
            var doc = new ClipDocument();
            var a = doc.AddTrack(ChannelId.Muscle(0), null);
            var b = doc.AddTrack(ChannelId.Root(0), new Curve());
            Assert.AreEqual(1, a.Id.Value);
            Assert.AreEqual(2, b.Id.Value);
            Assert.AreEqual(0, doc.IndexOfTrack(a.Id));
            Assert.AreEqual(1, doc.IndexOfTrack(b.Id));
            Assert.AreEqual(-1, doc.IndexOfTrack(new TrackId(99)));
            Assert.IsTrue(doc.TryGetTrackByChannel(ChannelId.Root(0), out var found));
            Assert.AreEqual(b.Id, found.Id);
            Assert.IsTrue(doc.ContainsChannel(ChannelId.Muscle(0)));
            Assert.IsFalse(doc.ContainsChannel(ChannelId.Muscle(1)));
        }

        [Test]
        public void AddTrack_DuplicateChannel_Throws()
        {
            var doc = new ClipDocument();
            doc.AddTrack(ChannelId.Muscle(0), null);
            Assert.Throws<InvalidOperationException>(() => doc.AddTrack(ChannelId.Muscle(0), null));
            Assert.Throws<ArgumentException>(() => doc.AddTrack(default, null));
        }

        [Test]
        public void RemoveTrack_IdsAreNotReused()
        {
            var doc = new ClipDocument();
            var a = doc.AddTrack(ChannelId.Muscle(0), null);
            var removed = doc.RemoveTrack(a.Id, out int index);
            Assert.AreSame(a, removed);
            Assert.AreEqual(0, index);
            Assert.IsFalse(doc.ContainsChannel(ChannelId.Muscle(0)));
            var b = doc.AddTrack(ChannelId.Muscle(0), null);
            Assert.AreNotEqual(a.Id, b.Id);
            Assert.Throws<KeyNotFoundException>(() => doc.RemoveTrack(a.Id, out _));
        }

        [Test]
        public void InsertTrack_ValidatesAndBumpsNextId()
        {
            var doc = new ClipDocument();
            doc.AddTrack(ChannelId.Muscle(0), null);
            doc.InsertTrack(0, new Track(new TrackId(10), ChannelId.Muscle(1)));
            Assert.AreEqual(0, doc.IndexOfTrack(new TrackId(10)));
            Assert.AreEqual(11, doc.AddTrack(ChannelId.Muscle(2), null).Id.Value);
            Assert.Throws<InvalidOperationException>(() => doc.InsertTrack(0, new Track(new TrackId(10), ChannelId.Muscle(3))));
            Assert.Throws<InvalidOperationException>(() => doc.InsertTrack(0, new Track(new TrackId(50), ChannelId.Muscle(1))));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.InsertTrack(99, new Track(new TrackId(51), ChannelId.Muscle(4))));
            Assert.Throws<ArgumentNullException>(() => doc.InsertTrack(0, null));
        }

        [Test]
        public void Track_RequiresValidIdAndChannel()
        {
            Assert.Throws<ArgumentException>(() => new Track(TrackId.None, ChannelId.Muscle(0)));
            Assert.Throws<ArgumentException>(() => new Track(new TrackId(1), default));
        }

        [Test]
        public void SetKeys_SortsAndRequiresTrack()
        {
            var doc = new ClipDocument();
            var t = doc.AddTrack(ChannelId.Muscle(0), null);
            doc.SetKeys(t.Id, new[] { new Key(1f, 1f), new Key(0f, 0f) });
            Assert.AreEqual(0f, t.Curve[0].Time);
            Assert.Throws<KeyNotFoundException>(() => doc.SetKeys(new TrackId(42), new Key[0]));
        }

        [Test]
        public void Groups_AreDerivedFromChannels_InComponentOrder()
        {
            var doc = new ClipDocument();
            var z = doc.AddTrack(ModelTestUtil.Pos("A", 'z'), null);
            var x = doc.AddTrack(ModelTestUtil.Pos("A", 'x'), null);
            var y = doc.AddTrack(ModelTestUtil.Pos("A", 'y'), null);
            var qw = doc.AddTrack(ChannelId.Root(PoseComponent.QW), null);
            var qx = doc.AddTrack(ChannelId.Root(PoseComponent.QX), null);
            var tx = doc.AddTrack(ChannelId.Root(PoseComponent.TX), null);
            doc.AddTrack(ModelTestUtil.BlendShape("Body", "A"), null);
            doc.AddTrack(ChannelId.Muscle(3), null);

            Assert.AreEqual(3, doc.Groups.Count);
            var pos = doc.GetGroupOf(x.Id);
            Assert.AreEqual(TrackGroupKind.Position, pos.Kind);
            CollectionAssert.AreEqual(new[] { x.Id, y.Id, z.Id }, pos.Members);
            var rootQ = doc.GetGroupOf(qw.Id);
            Assert.AreEqual(TrackGroupKind.RootQ, rootQ.Kind);
            CollectionAssert.AreEqual(new[] { qx.Id, qw.Id }, rootQ.Members);
            Assert.IsTrue(rootQ.IsRotation);
            Assert.AreEqual(TrackGroupKind.RootT, doc.GetGroupOf(tx.Id).Kind);
            Assert.IsNull(doc.GetGroupOf(doc.Tracks[6].Id), "BlendShape has no group");

            // 全メンバーを消すとグループも消える
            doc.RemoveTrack(tx.Id, out _);
            Assert.AreEqual(2, doc.Groups.Count);
            Assert.IsFalse(doc.TryGetGroup(new TrackGroupId("rootT"), out _));
        }

        [Test]
        public void Groups_AreSortedById_IndependentOfInsertionOrder()
        {
            var doc1 = new ClipDocument();
            doc1.AddTrack(ModelTestUtil.Pos("B", 'x'), null);
            doc1.AddTrack(ModelTestUtil.Pos("A", 'x'), null);
            var doc2 = new ClipDocument();
            doc2.AddTrack(ModelTestUtil.Pos("A", 'x'), null);
            doc2.AddTrack(ModelTestUtil.Pos("B", 'x'), null);
            CollectionAssert.AreEqual(doc1.Groups.Select(g => g.Id), doc2.Groups.Select(g => g.Id));
        }

        [Test]
        public void Groups_CustomGroupOverridesAutomatic()
        {
            var doc = new ClipDocument();
            var a = doc.AddTrack(ModelTestUtil.BlendShape("Body", "A"), null, new TrackGroupId("face"));
            var b = doc.AddTrack(ModelTestUtil.Pos("X", 'x'), null, new TrackGroupId("face"));
            Assert.IsTrue(doc.TryGetGroup(new TrackGroupId("face"), out var g));
            Assert.AreEqual(TrackGroupKind.Custom, g.Kind);
            CollectionAssert.AreEqual(new[] { a.Id, b.Id }, g.Members);
        }

        [Test]
        public void Extensions_AreKeptSortedByTypeId()
        {
            var doc = new ClipDocument();
            Assert.IsNull(doc.SetExtension(new RestorableExtension { payload = "r" }));
            Assert.IsNull(doc.SetExtension(new SampleExtension { number = 1 }));
            Assert.AreEqual("test.restorable", doc.Extensions[0].TypeId);
            Assert.AreEqual("test.sample", doc.Extensions[1].TypeId);
            var old = doc.SetExtension(new SampleExtension { number = 2 });
            Assert.AreEqual(1, ((SampleExtension)old).number);
            Assert.AreEqual(2, doc.GetExtension<SampleExtension>().number);
            Assert.AreSame(doc.GetExtension("test.sample"), doc.GetExtension<SampleExtension>());
            Assert.IsNull(doc.GetExtension("missing"));
            Assert.IsNotNull(doc.RemoveExtension("test.sample"));
            Assert.IsNull(doc.RemoveExtension("test.sample"));
            Assert.AreEqual(1, doc.Extensions.Count);
            Assert.Throws<ArgumentNullException>(() => doc.SetExtension(null));
        }

        [Test]
        public void SetMarkers_RejectsDuplicateIdsAndNulls()
        {
            var doc = new ClipDocument();
            var m = new RangeMarker("m1", 0f, 1f, RangeMarkerTags.Protected);
            Assert.Throws<ArgumentException>(() => doc.SetMarkers(new[] { m, new RangeMarker("m1", 2f, 3f, "x") }));
            Assert.Throws<ArgumentException>(() => doc.SetMarkers(new RangeMarker[] { null }));
            doc.SetMarkers(new[] { m });
            Assert.AreEqual(1, doc.Markers.Count);
        }

        [Test]
        public void SetEvents_SortsByTime()
        {
            var doc = new ClipDocument();
            doc.SetEvents(new[] { new AnimationEventData { time = 2f, functionName = "b" }, new AnimationEventData { time = 1f, functionName = "a" } });
            Assert.AreEqual("a", doc.Events[0].functionName);
        }

        [Test]
        public void Revision_IncreasesOnEveryMutation()
        {
            var doc = new ClipDocument();
            long r = doc.Revision;
            var t = doc.AddTrack(ChannelId.Muscle(0), null);
            Assert.Greater(doc.Revision, r); r = doc.Revision;
            doc.SetKeys(t.Id, new[] { new Key(0f, 1f) });
            Assert.Greater(doc.Revision, r); r = doc.Revision;
            doc.SetLength(10);
            Assert.Greater(doc.Revision, r); r = doc.Revision;
            doc.SetMarkers(null);
            Assert.Greater(doc.Revision, r); r = doc.Revision;
            doc.SetTrackLocked(t.Id, true);
            Assert.Greater(doc.Revision, r);
        }

        [Test]
        public void Clone_IsDeepAndContentEqual()
        {
            var doc = ModelTestUtil.SampleDocument();
            doc.SetExtension(new SampleExtension { number = 5, values = { 1f, 2f } });
            doc.SetMarkers(new[] { new RangeMarker("m", 0f, 0.5f, "tag", new[] { doc.Tracks[0].Id }) });
            doc.SetEvents(new[] { new AnimationEventData { time = 0.5f, functionName = "Foo", intParameter = 3 } });
            var clone = doc.Clone();
            Assert.IsTrue(doc.ContentEquals(clone, out var diff), diff);

            clone.SetKeys(clone.Tracks[0].Id, new[] { new Key(0f, 99f) });
            Assert.IsFalse(doc.ContentEquals(clone));
            Assert.AreNotEqual(99f, doc.Tracks[0].Curve[0].Value);

            var clone2 = doc.Clone();
            clone2.GetExtension<SampleExtension>().number = 6;
            Assert.AreEqual(5, doc.GetExtension<SampleExtension>().number, "extension is deep-cloned");
            Assert.IsFalse(doc.ContentEquals(clone2));
        }

        [Test]
        public void ContentEquals_DetectsEachKindOfDifference()
        {
            var a = ModelTestUtil.SampleDocument();
            void Expect(Action<ClipDocument> change)
            {
                var b = a.Clone();
                change(b);
                Assert.IsFalse(a.ContentEquals(b));
            }
            Expect(b => b.Name = "Other");
            Expect(b => b.SetFrameRate(30f));
            Expect(b => b.SetLength(1));
            Expect(b => b.SetSettings(new ClipSettingsData { loopTime = true }));
            Expect(b => b.SetEvents(new[] { new AnimationEventData() }));
            Expect(b => b.SetTrackLocked(b.Tracks[0].Id, true));
            Expect(b => b.SetMarkers(new[] { new RangeMarker(null, 0f, 1f, "x") }));
            Expect(b => b.SetExtension(new SampleExtension()));
            Expect(b => b.SetWrapModes(b.Tracks[0].Id, WrapMode.Loop, WrapMode.Loop));
            Assert.IsFalse(a.ContentEquals(null));
        }

        [Test]
        public void RangeMarker_NormalizesAndQueries()
        {
            var m = new RangeMarker(null, 2f, 1f, null);
            Assert.AreEqual(1f, m.StartTime);
            Assert.AreEqual(2f, m.EndTime);
            Assert.IsFalse(string.IsNullOrEmpty(m.Id));
            Assert.AreEqual(string.Empty, m.Tag);
            Assert.IsTrue(m.AppliesToAllTracks);
            Assert.IsTrue(m.AppliesTo(new TrackId(5)));
            Assert.IsTrue(m.Contains(1f) && m.Contains(2f) && m.Contains(1.5f));
            Assert.IsFalse(m.Contains(2.0001f));
            var limited = new RangeMarker("id", 0f, 1f, "t", new[] { new TrackId(1) });
            Assert.IsTrue(limited.AppliesTo(new TrackId(1)));
            Assert.IsFalse(limited.AppliesTo(new TrackId(2)));
            var moved = limited.WithRange(3f, 4f);
            Assert.AreEqual("id", moved.Id);
            Assert.AreEqual(3f, moved.StartTime);
            Assert.Throws<ArgumentException>(() => new RangeMarker(null, float.NaN, 1f, "t"));
        }

        [Test]
        public void FrameMath()
        {
            Assert.AreEqual(0.5f, Dennokoworks.DenAni.Model.Document.FrameMath.FrameToTime(30, 60f), 1e-7f);
            Assert.AreEqual(30, Dennokoworks.DenAni.Model.Document.FrameMath.TimeToNearestFrame(0.5f, 60f));
            Assert.AreEqual(1, Dennokoworks.DenAni.Model.Document.FrameMath.TimeToNearestFrame(1f / 120f, 60f), "half frame rounds away from zero");
            Assert.IsTrue(Dennokoworks.DenAni.Model.Document.FrameMath.IsOnFrame(1f / 3f, 30f));
            Assert.IsFalse(Dennokoworks.DenAni.Model.Document.FrameMath.IsOnFrame(0.01f, 60f));
            Assert.AreEqual(1f / 60f, Dennokoworks.DenAni.Model.Document.FrameMath.SnapToFrame(0.02f, 60f), 1e-7f);
            Assert.Throws<ArgumentOutOfRangeException>(() => Dennokoworks.DenAni.Model.Document.FrameMath.FrameToTime(1, 0f));
        }

        [Test]
        public void TrackGroupRules_Siblings()
        {
            var list = new List<ChannelId>();
            Assert.IsTrue(TrackGroupRules.TryGetSiblings(ModelTestUtil.Rot("A", 'y'), list));
            CollectionAssert.AreEqual(new[] { ModelTestUtil.Rot("A", 'x'), ModelTestUtil.Rot("A", 'y'), ModelTestUtil.Rot("A", 'z'), ModelTestUtil.Rot("A", 'w') }, list);
            list.Clear();
            Assert.IsTrue(TrackGroupRules.TryGetSiblings(ChannelId.IkGoal(AvatarIKGoal.RightHand, PoseComponent.QW), list));
            Assert.AreEqual(4, list.Count);
            Assert.AreEqual(ChannelId.IkGoal(AvatarIKGoal.RightHand, PoseComponent.QX), list[0]);
            list.Clear();
            Assert.IsTrue(TrackGroupRules.TryGetSiblings(ModelTestUtil.Euler("A", 'z'), list));
            Assert.AreEqual(3, list.Count);
            list.Clear();
            Assert.IsFalse(TrackGroupRules.TryGetSiblings(ChannelId.Muscle(0), list));
            Assert.IsFalse(TrackGroupRules.TryGetSiblings(ModelTestUtil.BlendShape("A", "x"), list));
            Assert.IsFalse(TrackGroupRules.TryGetSiblings(ChannelId.ForBinding("A", typeof(Transform), "m_LocalScale.w"), list));
            Assert.IsFalse(TrackGroupRules.TryClassify(ChannelId.ForBinding("A", typeof(Transform), "m_LocalPosition"), out _, out _, out _));
        }

        [Test]
        public void TrackGroupRules_EulerVariantsAreSeparateGroups()
        {
            Assert.IsTrue(TrackGroupRules.TryClassify(ChannelId.ForBinding("A", typeof(Transform), "localEulerAnglesRaw.x"), out var raw, out var k1, out _));
            Assert.IsTrue(TrackGroupRules.TryClassify(ChannelId.ForBinding("A", typeof(Transform), "localEulerAnglesBaked.x"), out var baked, out var k2, out _));
            Assert.AreEqual(TrackGroupKind.Euler, k1);
            Assert.AreEqual(TrackGroupKind.Euler, k2);
            Assert.AreNotEqual(raw, baked);
        }
    }
}
