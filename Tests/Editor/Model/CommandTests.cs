using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Dennokoworks.DenAni.Tests.Model
{
    public class CommandTests
    {
        [Test]
        public void SetKeys_ApplyRevertApply()
        {
            var doc = ModelTestUtil.SampleDocument();
            var id = doc.Tracks[0].Id;
            var cmd = SetKeysCommand.Create(doc, id, new[] { new Key(0f, 1f), new Key(1f, -1f) });
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
            Assert.AreEqual(2, doc.Tracks[0].Curve.Count);
        }

        [Test]
        public void SetKeys_MultipleTracks_AndSameTrackTwiceKeepsFirstBefore()
        {
            var doc = ModelTestUtil.SampleDocument();
            var a = doc.Tracks[0].Id;
            var b = doc.Tracks[1].Id;
            var originalA = doc.Tracks[0].Curve.ToArray();
            var cmd = new SetKeysCommand()
                .Add(doc, a, new[] { new Key(0f, 5f) })
                .Add(doc, b, new[] { new Key(0f, 6f) })
                .Add(a, new[] { new Key(9f, 9f) }, new[] { new Key(0f, 7f) });
            Assert.AreEqual(2, cmd.Changes.Count);
            CollectionAssert.AreEqual(originalA, cmd.Changes[0].Before);
            Assert.AreEqual(7f, cmd.Changes[0].After[0].Value);
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
        }

        [Test]
        public void SetKeys_SortsAfterKeys()
        {
            var doc = ModelTestUtil.SampleDocument();
            var cmd = SetKeysCommand.Create(doc, doc.Tracks[0].Id, new[] { new Key(1f, 1f), new Key(0f, 0f) });
            Assert.AreEqual(0f, cmd.Changes[0].After[0].Time);
        }

        [Test]
        public void SetKeys_MissingTrack_Throws()
        {
            var doc = ModelTestUtil.SampleDocument();
            Assert.Throws<KeyNotFoundException>(() => SetKeysCommand.Create(doc, new TrackId(999), new Key[0]));
            Assert.Throws<ArgumentException>(() => new SetKeysCommand().Add(TrackId.None, null, null));
        }

        [Test]
        public void SetKeys_DoesNotShareKeyArraysWithDocument()
        {
            var doc = ModelTestUtil.SampleDocument();
            var id = doc.Tracks[0].Id;
            var cmd = SetKeysCommand.Create(doc, id, new[] { new Key(0f, 1f) });
            new DocumentMutationContext(doc).Let(c => cmd.Apply(c));
            doc.SetKeys(id, new[] { new Key(0f, 123f) }); // ドキュメントを直接いじっても
            Assert.AreEqual(1f, cmd.Changes[0].After[0].Value); // コマンドの状態は変わらない
        }

        [Test]
        public void SetKeys_Merge_RequiresSameInteractionId()
        {
            var doc = ModelTestUtil.SampleDocument();
            var id = doc.Tracks[0].Id;
            var before = doc.Tracks[0].Curve.ToArray();
            var c1 = SetKeysCommand.Create(doc, id, new[] { new Key(0f, 1f) }, "drag-1");
            var c2 = new SetKeysCommand(interactionId: "drag-1").Add(id, new[] { new Key(0f, 1f) }, new[] { new Key(0f, 2f) });
            var c3 = new SetKeysCommand(interactionId: "drag-2").Add(id, new[] { new Key(0f, 2f) }, new[] { new Key(0f, 3f) });
            var c4 = new SetKeysCommand().Add(id, new[] { new Key(0f, 2f) }, new[] { new Key(0f, 3f) });
            Assert.IsTrue(c1.TryMerge(c2));
            Assert.IsFalse(c1.TryMerge(c3));
            Assert.IsFalse(c1.TryMerge(c4));
            Assert.IsFalse(c4.TryMerge(c4), "empty interaction ids never merge");
            Assert.IsFalse(c1.TryMerge(new SetLengthCommand(1, 2, "drag-1")));
            CollectionAssert.AreEqual(before, c1.Changes[0].Before);
            Assert.AreEqual(2f, c1.Changes[0].After[0].Value);
        }

        [Test]
        public void SetKeys_Merge_UnionsTracks()
        {
            var doc = ModelTestUtil.SampleDocument();
            var a = doc.Tracks[0].Id;
            var b = doc.Tracks[1].Id;
            var c1 = SetKeysCommand.Create(doc, a, new[] { new Key(0f, 1f) }, "x");
            var c2 = SetKeysCommand.Create(doc, b, new[] { new Key(0f, 2f) }, "x");
            Assert.IsTrue(c1.TryMerge(c2));
            Assert.AreEqual(2, c1.Changes.Count);
            ModelTestUtil.AssertApplyRevertApply(doc, c1);
        }

        [Test]
        public void AddTrack_RedoReusesIdAndPosition()
        {
            var doc = ModelTestUtil.SampleDocument();
            var cmd = new AddTrackCommand(ChannelId.Root(0), ModelTestUtil.AutoCurve(0f, 0f, 1f, 1f), locked: true);
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
            var id = cmd.AssignedTrackId;
            Assert.IsTrue(id.IsValid);
            Assert.IsTrue(doc.TryGetTrack(id, out var t));
            Assert.IsTrue(t.Locked);
            Assert.AreEqual(doc.Tracks.Count - 1, doc.IndexOfTrack(id));
        }

        [Test]
        public void AddTrack_CopiesInitialCurve()
        {
            var doc = new ClipDocument();
            var curve = ModelTestUtil.AutoCurve(0f, 0f, 1f, 1f);
            var cmd = new AddTrackCommand(ChannelId.Muscle(0), curve);
            curve.SetKey(new Key(0.5f, 100f));
            cmd.Apply(new DocumentMutationContext(doc));
            Assert.AreEqual(2, doc.Tracks[0].Curve.Count);
            doc.SetKeys(doc.Tracks[0].Id, new Key[0]);
            Assert.AreEqual(2, cmd.InitialCurve.Count, "document changes do not leak into the command");
        }

        [Test]
        public void AddTrack_DuplicateChannel_ThrowsAndRevertBeforeApplyThrows()
        {
            var doc = ModelTestUtil.SampleDocument();
            var cmd = new AddTrackCommand(doc.Tracks[0].Channel);
            Assert.Throws<InvalidOperationException>(() => cmd.Apply(new DocumentMutationContext(doc)));
            Assert.Throws<InvalidOperationException>(() => new AddTrackCommand(ChannelId.Muscle(1)).Revert(new DocumentMutationContext(doc)));
            Assert.Throws<ArgumentException>(() => new AddTrackCommand(default));
        }

        [Test]
        public void AddTrack_WithCustomGroup()
        {
            var doc = new ClipDocument();
            var cmd = new AddTrackCommand(ModelTestUtil.BlendShape("Body", "A"), null, new TrackGroupId("face"));
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
            Assert.IsTrue(doc.TryGetGroup(new TrackGroupId("face"), out _));
        }

        [Test]
        public void RemoveTrack_RestoresSamePositionFlagsAndGroup()
        {
            var doc = ModelTestUtil.SampleDocument();
            var target = doc.Tracks[3]; // Position.y
            doc.SetTrackLocked(target.Id, true);
            var cmd = new RemoveTrackCommand(target.Id);
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
            Assert.AreEqual(-1, doc.IndexOfTrack(target.Id));
            cmd.Revert(new DocumentMutationContext(doc));
            Assert.AreEqual(3, doc.IndexOfTrack(target.Id));
            Assert.IsTrue(doc.Tracks[3].Locked);
            Assert.AreEqual(3, doc.GetGroupOf(target.Id).Members.Count);
        }

        [Test]
        public void RemoveTrack_Missing_Throws()
        {
            var doc = ModelTestUtil.SampleDocument();
            Assert.Throws<KeyNotFoundException>(() => new RemoveTrackCommand(new TrackId(999)).Apply(new DocumentMutationContext(doc)));
            Assert.Throws<InvalidOperationException>(() => new RemoveTrackCommand(new TrackId(1)).Revert(new DocumentMutationContext(doc)));
        }

        [Test]
        public void SetLength_ApplyRevertApply_AndMerge()
        {
            var doc = ModelTestUtil.SampleDocument();
            var cmd = SetLengthCommand.Create(doc, 240, "len");
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
            Assert.AreEqual(240, doc.LengthFrames);
            Assert.IsTrue(cmd.TryMerge(new SetLengthCommand(240, 300, "len")));
            Assert.AreEqual(120, cmd.Before);
            Assert.AreEqual(300, cmd.After);
            Assert.Throws<ArgumentOutOfRangeException>(() => new SetLengthCommand(-1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SetLengthCommand(1, -1));
        }

        [Test]
        public void SetMarkers_AddAndRemove()
        {
            var doc = ModelTestUtil.SampleDocument();
            var marker = new RangeMarker("p1", 0.25f, 0.75f, RangeMarkerTags.Protected, new[] { doc.Tracks[0].Id });
            var add = SetMarkersCommand.AddMarker(doc, marker);
            ModelTestUtil.AssertApplyRevertApply(doc, add);
            Assert.AreEqual(1, doc.Markers.Count);
            var remove = SetMarkersCommand.RemoveMarker(doc, "p1");
            ModelTestUtil.AssertApplyRevertApply(doc, remove);
            Assert.AreEqual(0, doc.Markers.Count);
        }

        [Test]
        public void SetEvents_And_SetClipSettings()
        {
            var doc = ModelTestUtil.SampleDocument();
            ModelTestUtil.AssertApplyRevertApply(doc, SetEventsCommand.Create(doc, new[] { new AnimationEventData { time = 0.1f, functionName = "Step" } }));
            Assert.AreEqual("Step", doc.Events[0].functionName);
            var settings = doc.Settings;
            settings.loopTime = true;
            settings.cycleOffset = 0.5f;
            ModelTestUtil.AssertApplyRevertApply(doc, SetClipSettingsCommand.Create(doc, settings));
            Assert.IsTrue(doc.Settings.loopTime);
        }

        [Test]
        public void SetTrackLock_ApplyRevertApply()
        {
            var doc = ModelTestUtil.SampleDocument();
            doc.SetTrackLocked(doc.Tracks[1].Id, true);
            var cmd = new SetTrackLockCommand(doc, new[] { doc.Tracks[0].Id, doc.Tracks[1].Id }, true);
            ModelTestUtil.AssertApplyRevertApply(doc, cmd);
            Assert.IsTrue(doc.Tracks[0].Locked && doc.Tracks[1].Locked);
            cmd.Revert(new DocumentMutationContext(doc));
            Assert.IsFalse(doc.Tracks[0].Locked);
            Assert.IsTrue(doc.Tracks[1].Locked, "restores each track's own previous state");
        }

        [Test]
        public void SetExtension_AddReplaceRemove()
        {
            var doc = ModelTestUtil.SampleDocument();
            var add = SetExtensionCommand.Create(doc, "test.sample", new SampleExtension { number = 1 });
            ModelTestUtil.AssertApplyRevertApply(doc, add);
            Assert.AreEqual(1, doc.GetExtension<SampleExtension>().number);

            var replace = SetExtensionCommand.Create(doc, "test.sample", new SampleExtension { number = 2 });
            ModelTestUtil.AssertApplyRevertApply(doc, replace);
            Assert.AreEqual(2, doc.GetExtension<SampleExtension>().number);

            var remove = SetExtensionCommand.Create(doc, "test.sample", null);
            ModelTestUtil.AssertApplyRevertApply(doc, remove);
            Assert.IsNull(doc.GetExtension<SampleExtension>());
        }

        [Test]
        public void SetExtension_MismatchedTypeId_Throws()
        {
            var doc = new ClipDocument();
            var cmd = new SetExtensionCommand("other", null, new SampleExtension());
            Assert.Throws<ArgumentException>(() => cmd.Apply(new DocumentMutationContext(doc)));
            Assert.Throws<ArgumentException>(() => new SetExtensionCommand("", null, null));
        }

        [Test]
        public void SetExtension_LaterDirectMutationDoesNotCorruptRedo()
        {
            var doc = new ClipDocument();
            var cmd = SetExtensionCommand.Create(doc, "test.sample", new SampleExtension { number = 1 });
            cmd.Apply(new DocumentMutationContext(doc));
            doc.GetExtension<SampleExtension>().number = 50; // 拡張のコマンドで変更されたとする
            cmd.Revert(new DocumentMutationContext(doc));
            cmd.Apply(new DocumentMutationContext(doc));
            Assert.AreEqual(1, doc.GetExtension<SampleExtension>().number);
        }

        [Test]
        public void Composite_AppliesInOrder_RevertsInReverse()
        {
            var doc = ModelTestUtil.SampleDocument();
            var add = new AddTrackCommand(ChannelId.Root(1), ModelTestUtil.AutoCurve(0f, 1f));
            var composite = new CompositeCommand("cmd.test")
                .Add(add)
                .Add(SetLengthCommand.Create(doc, 10))
                .Add(SetMarkersCommand.AddMarker(doc, new RangeMarker("m", 0f, 1f, "t")))
                .Add(new RemoveTrackCommand(doc.Tracks[0].Id));
            ModelTestUtil.AssertApplyRevertApply(doc, composite);
            Assert.AreEqual(10, doc.LengthFrames);
            Assert.IsTrue(doc.ContainsChannel(ChannelId.Root(1)));
            Assert.AreEqual(4, composite.Children.Count);
            Assert.Greater(composite.EstimatedBytes, 0);
            Assert.Throws<ArgumentNullException>(() => composite.Add(null));
            Assert.Throws<ArgumentException>(() => composite.Add(composite));
        }

        [Test]
        public void Composite_MergesChildrenWithSameInteraction()
        {
            var doc = ModelTestUtil.SampleDocument();
            var a = doc.Tracks[0].Id;
            var b = doc.Tracks[1].Id;
            var first = new CompositeCommand(interactionId: "ik")
                .Add(SetKeysCommand.Create(doc, a, new[] { new Key(0f, 1f) }))
                .Add(SetKeysCommand.Create(doc, b, new[] { new Key(0f, 1f) }));
            var bus = new CommandBus(doc, new History());
            bus.Execute(first);
            var second = new CompositeCommand(interactionId: "ik")
                .Add(SetKeysCommand.Create(doc, a, new[] { new Key(0f, 2f) }))
                .Add(SetKeysCommand.Create(doc, b, new[] { new Key(0f, 3f) }))
                .Add(SetLengthCommand.Create(doc, 30));
            bus.Execute(second);
            Assert.AreEqual(1, bus.History.Count);
            Assert.AreEqual(3, first.Children.Count, "SetKeys merged into existing children, SetLength appended");
            Assert.AreEqual(2f, doc.Tracks[0].Curve[0].Value);
            bus.Undo();
            Assert.AreEqual(0f, doc.Tracks[0].Curve[0].Value);
            Assert.AreEqual(120, doc.LengthFrames);
            bus.Redo();
            Assert.AreEqual(3f, doc.Tracks[1].Curve[0].Value);
            Assert.AreEqual(30, doc.LengthFrames);
        }

        [Test]
        public void Composite_ChildSetKeysWithNewTrack_IsAppendedNotMerged()
        {
            var doc = ModelTestUtil.SampleDocument();
            var a = doc.Tracks[0].Id;
            var b = doc.Tracks[1].Id;
            var first = new CompositeCommand(interactionId: "x").Add(SetKeysCommand.Create(doc, a, new[] { new Key(0f, 1f) }));
            var second = new CompositeCommand(interactionId: "x").Add(SetKeysCommand.Create(doc, b, new[] { new Key(0f, 1f) }));
            Assert.IsTrue(first.TryMerge(second));
            Assert.AreEqual(2, first.Children.Count);
        }

        [Test]
        public void MutationContext_RecordsChangeSet()
        {
            var doc = ModelTestUtil.SampleDocument();
            var ctx = new DocumentMutationContext(doc);
            var t0 = doc.Tracks[0];
            ctx.SetKeys(t0.Id, new[] { new Key(0f, 1f) });
            var added = ctx.AddTrack(ChannelId.Root(0), null);
            var removed = ctx.RemoveTrack(doc.Tracks[1].Id);
            ctx.SetTrackLocked(t0.Id, true);
            ctx.SetLength(3);
            ctx.SetMarkers(new RangeMarker[0]);
            ctx.SetEvents(new AnimationEventData[0]);
            ctx.SetSettings(default);
            ctx.SetExtension("test.sample", new SampleExtension());
            var cs = ctx.Changes;
            CollectionAssert.Contains(cs.KeysChangedTracks, t0.Id);
            CollectionAssert.Contains(cs.AddedTracks, added);
            CollectionAssert.Contains(cs.RemovedTracks, removed.Track.Id);
            CollectionAssert.Contains(cs.FlagsChangedTracks, t0.Id);
            CollectionAssert.Contains(cs.Channels, t0.Channel);
            CollectionAssert.Contains(cs.Channels, ChannelId.Root(0));
            CollectionAssert.Contains(cs.Channels, removed.Track.Channel);
            Assert.IsTrue(cs.LengthChanged && cs.MarkersChanged && cs.EventsChanged && cs.SettingsChanged);
            CollectionAssert.Contains(cs.Extensions, "test.sample");
            Assert.IsFalse(cs.IsEmpty);
            Assert.IsTrue(cs.AffectsTrack(t0.Id));
            Assert.IsTrue(cs.AffectsChannel(ChannelId.Root(0)));
            Assert.IsFalse(cs.AffectsChannel(ChannelId.Root(1)));
        }

        [Test]
        public void MutationContext_GetExtensionMarksChanged()
        {
            var doc = new ClipDocument();
            doc.SetExtension(new SampleExtension());
            var ctx = new DocumentMutationContext(doc);
            Assert.IsNotNull(ctx.GetExtension<SampleExtension>());
            CollectionAssert.Contains(ctx.Changes.Extensions, "test.sample");
            var ctx2 = new DocumentMutationContext(doc);
            Assert.IsNull(ctx2.GetExtension("missing"));
            Assert.IsTrue(ctx2.Changes.IsEmpty);
        }

        [Test]
        public void MutationContext_Rollback_RestoresEverything()
        {
            var doc = ModelTestUtil.SampleDocument();
            doc.SetExtension(new SampleExtension { number = 1 });
            var before = doc.Clone();
            var ctx = new DocumentMutationContext(doc);
            ctx.SetKeys(doc.Tracks[0].Id, new[] { new Key(0f, 9f) });
            ctx.AddTrack(ChannelId.Root(0), null);
            ctx.RemoveTrack(doc.Tracks[2].Id);
            ctx.InsertTrack(0, new Track(new TrackId(500), ChannelId.Root(3)));
            ctx.SetTrackLocked(doc.Tracks[1].Id, true);
            ctx.SetWrapModes(doc.Tracks[1].Id, WrapMode.Loop, WrapMode.Loop);
            ctx.SetLength(1);
            ctx.SetMarkers(new[] { new RangeMarker("m", 0f, 1f, "x") });
            ctx.SetEvents(new[] { new AnimationEventData { functionName = "f" } });
            ctx.SetSettings(new ClipSettingsData { loopTime = true });
            ctx.GetExtension<SampleExtension>().number = 99;
            ctx.SetExtension("test.restorable", new RestorableExtension());
            ctx.Rollback();
            Assert.IsTrue(doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void ChangeSet_UnionAndFullReset()
        {
            var a = new ChangeSet();
            a.RecordKeysChanged(new TrackId(1), ChannelId.Muscle(1));
            var b = new ChangeSet();
            b.RecordLengthChanged();
            b.RecordExtensionChanged("e");
            a.UnionWith(b);
            Assert.IsTrue(a.LengthChanged);
            CollectionAssert.Contains(a.Extensions, "e");
            Assert.IsTrue(new ChangeSet().IsEmpty);
            var full = ChangeSet.FullReset();
            Assert.IsFalse(full.IsEmpty);
            Assert.IsTrue(full.AffectsChannel(ChannelId.Muscle(50)));
            var clone = a.Clone();
            Assert.IsTrue(clone.LengthChanged);
            CollectionAssert.Contains(clone.Channels, ChannelId.Muscle(1));
        }

        [Test]
        public void ViewHint_Factories()
        {
            var h = ViewHint.MoveTo(1.5f);
            Assert.IsTrue(h.HasTime);
            Assert.AreEqual(1.5f, h.Time);
            var s = ViewHint.Select(new[] { new TrackId(1) }, new[] { new KeyRef(new TrackId(1), 0.5f) }).WithTime(2f);
            Assert.AreEqual(1, s.SelectTracks.Count);
            Assert.AreEqual(1, s.SelectKeys.Count);
            Assert.AreEqual(2f, s.Time);
        }

        [Test]
        public void Hints_FlowThroughBusEvents()
        {
            var doc = ModelTestUtil.SampleDocument();
            var bus = new CommandBus(doc, new History());
            var cmd = SetKeysCommand.Create(doc, doc.Tracks[0].Id, new[] { new Key(0f, 1f) });
            cmd.WithHints(ViewHint.MoveTo(1f), ViewHint.MoveTo(2f));
            var hints = new List<float>();
            bus.DocumentChanged += e => hints.Add(e.Hint?.Time ?? -1f);
            bus.Execute(cmd);
            bus.Undo();
            bus.Redo();
            CollectionAssert.AreEqual(new[] { 1f, 2f, 1f }, hints);
        }
    }

    internal static class TestExtensions
    {
        public static void Let<T>(this T value, Action<T> action) => action(value);
    }
}
