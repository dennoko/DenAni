using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>テスト用のコマンド: 長さを変え、指定の大きさを申告し、必要なら途中で例外を出す。</summary>
    [Serializable]
    internal sealed class TestLengthCommand : DocumentCommandBase
    {
        public int before;
        public int after;
        public long bytes = 100;
        public bool throwAfterMutation;
        public bool noChange;

        public TestLengthCommand(int before, int after, string interactionId = null) : base("cmd.test", interactionId)
        {
            this.before = before;
            this.after = after;
        }

        public override long EstimatedBytes => bytes;

        public override void Apply(IDocumentMutationContext ctx)
        {
            if (noChange) return;
            ctx.SetLength(after);
            if (throwAfterMutation) throw new InvalidOperationException("boom");
        }

        public override void Revert(IDocumentMutationContext ctx)
        {
            if (noChange) return;
            ctx.SetLength(before);
        }

        protected override bool TryMergeCore(DocumentCommandBase next)
        {
            if (!(next is TestLengthCommand n)) return false;
            after = n.after;
            return true;
        }
    }

    public class HistoryTests
    {
        private ClipDocument m_Doc;

        [SetUp]
        public void SetUp() => m_Doc = new ClipDocument(60f, 0);

        private CommandBus Bus(History h = null) => new CommandBus(m_Doc, h ?? new History());

        private static TestLengthCommand Cmd(int before, int after, string interaction = null, long bytes = 100) =>
            new TestLengthCommand(before, after, interaction) { bytes = bytes };

        [Test]
        public void NewHistory_IsCleanAndEmpty()
        {
            var h = new History();
            Assert.AreEqual(0, h.Count);
            Assert.AreEqual(0, h.Cursor);
            Assert.IsFalse(h.CanUndo);
            Assert.IsFalse(h.CanRedo);
            Assert.IsFalse(h.IsDirty);
            Assert.IsNull(h.PeekUndo());
            Assert.IsNull(h.PeekRedo());
        }

        [Test]
        public void ExecuteUndoRedo_UpdatesCursorAndDirty()
        {
            var bus = Bus();
            Assert.IsTrue(bus.Execute(Cmd(0, 1)));
            Assert.IsTrue(bus.Execute(Cmd(1, 2)));
            Assert.AreEqual(2, bus.History.Cursor);
            Assert.IsTrue(bus.IsDirty);
            Assert.IsTrue(bus.Undo());
            Assert.AreEqual(1, m_Doc.LengthFrames);
            Assert.IsTrue(bus.CanRedo);
            Assert.IsTrue(bus.Undo());
            Assert.AreEqual(0, m_Doc.LengthFrames);
            Assert.IsFalse(bus.IsDirty, "back at the saved state");
            Assert.IsFalse(bus.Undo());
            Assert.IsTrue(bus.Redo());
            Assert.IsTrue(bus.Redo());
            Assert.IsFalse(bus.Redo());
            Assert.AreEqual(2, m_Doc.LengthFrames);
        }

        [Test]
        public void Execute_DiscardsRedo()
        {
            var bus = Bus();
            bus.Execute(Cmd(0, 1));
            bus.Execute(Cmd(1, 2));
            bus.Undo();
            bus.Execute(Cmd(1, 5));
            Assert.AreEqual(2, bus.History.Count);
            Assert.IsFalse(bus.CanRedo);
        }

        [Test]
        public void SavePoint_InDiscardedRedo_BecomesUnreachable()
        {
            var bus = Bus();
            bus.Execute(Cmd(0, 1));
            bus.Execute(Cmd(1, 2));
            bus.MarkSaved();
            bus.Undo();
            Assert.IsTrue(bus.IsDirty);
            bus.Execute(Cmd(1, 3));
            Assert.AreEqual(History.Unreachable, bus.History.SavedIndex);
            Assert.IsTrue(bus.IsDirty);
            bus.Undo();
            bus.Undo();
            Assert.IsTrue(bus.IsDirty, "the saved state can no longer be reached");
        }

        [Test]
        public void SavePoint_UndoRedoBackToItIsClean()
        {
            var bus = Bus();
            bus.Execute(Cmd(0, 1));
            bus.MarkSaved();
            Assert.IsFalse(bus.IsDirty);
            bus.Execute(Cmd(1, 2));
            Assert.IsTrue(bus.IsDirty);
            bus.Undo();
            Assert.IsFalse(bus.IsDirty);
            bus.Undo();
            Assert.IsTrue(bus.IsDirty);
            bus.Redo();
            Assert.IsFalse(bus.IsDirty);
        }

        [Test]
        public void Merge_SameInteraction_KeepsOneEntry()
        {
            var bus = Bus();
            var events = new List<DocumentChangeOrigin>();
            bus.DocumentChanged += e => events.Add(e.Origin);
            bus.Execute(Cmd(0, 1, "drag"));
            bus.Execute(Cmd(1, 2, "drag"));
            bus.Execute(Cmd(2, 3, "drag"));
            Assert.AreEqual(1, bus.History.Count);
            CollectionAssert.AreEqual(new[] { DocumentChangeOrigin.Execute, DocumentChangeOrigin.ExecuteMerged, DocumentChangeOrigin.ExecuteMerged }, events);
            bus.Undo();
            Assert.AreEqual(0, m_Doc.LengthFrames);
            bus.Redo();
            Assert.AreEqual(3, m_Doc.LengthFrames);
        }

        [Test]
        public void Merge_Disabled_OrDifferentInteraction_OrAcrossSavePoint_OrAfterUndo()
        {
            var bus = Bus();
            bus.Execute(Cmd(0, 1, "a"));
            bus.Execute(Cmd(1, 2, "a"), allowMerge: false);
            Assert.AreEqual(2, bus.History.Count);
            bus.Execute(Cmd(2, 3, "b"));
            Assert.AreEqual(3, bus.History.Count);
            bus.MarkSaved();
            bus.Execute(Cmd(3, 4, "b"));
            Assert.AreEqual(4, bus.History.Count, "never merge into the saved entry");
            bus.Undo();
            bus.Execute(Cmd(3, 5, "b"));
            Assert.AreEqual(4, bus.History.Count, "after Undo the previous entry is the saved one; redo was discarded");
        }

        [Test]
        public void Trim_ByCount_DropsOldest_AndShiftsSavePoint()
        {
            var bus = Bus(new History(3, long.MaxValue));
            bus.Execute(Cmd(0, 1));
            bus.Execute(Cmd(1, 2));
            bus.MarkSaved(); // savedIndex 2
            bus.Execute(Cmd(2, 3));
            bus.Execute(Cmd(3, 4));
            Assert.AreEqual(3, bus.History.Count);
            Assert.AreEqual(3, bus.History.Cursor);
            Assert.AreEqual(1, bus.History.SavedIndex);
            bus.Execute(Cmd(4, 5));
            bus.Execute(Cmd(5, 6));
            Assert.AreEqual(History.Unreachable, bus.History.SavedIndex);
            Assert.AreEqual(3, bus.MoveTo(0));
            Assert.AreEqual(3, m_Doc.LengthFrames, "oldest undo is the 3->4 step");
        }

        [Test]
        public void Trim_SavePointAtZeroBecomesUnreachable()
        {
            var bus = Bus(new History(1, long.MaxValue));
            bus.Execute(Cmd(0, 1));
            Assert.AreEqual(0, bus.History.SavedIndex);
            bus.Execute(Cmd(1, 2));
            Assert.AreEqual(1, bus.History.Count);
            Assert.AreEqual(History.Unreachable, bus.History.SavedIndex);
            Assert.IsTrue(bus.IsDirty);
        }

        [Test]
        public void Trim_ByBytes_KeepsAtLeastOne()
        {
            var bus = Bus(new History(100, 250));
            bus.Execute(Cmd(0, 1, bytes: 100));
            bus.Execute(Cmd(1, 2, bytes: 100));
            Assert.AreEqual(2, bus.History.Count);
            bus.Execute(Cmd(2, 3, bytes: 100));
            Assert.AreEqual(2, bus.History.Count);
            Assert.AreEqual(200, bus.History.TotalEstimatedBytes);
            bus.Execute(Cmd(3, 4, bytes: 1000));
            Assert.AreEqual(1, bus.History.Count, "a single oversized entry is still kept");
            Assert.IsTrue(bus.CanUndo);
        }

        [Test]
        public void ReducingMaxCount_TrimsImmediately()
        {
            var h = new History();
            var bus = Bus(h);
            for (int i = 0; i < 5; i++) bus.Execute(Cmd(i, i + 1));
            int changed = 0;
            h.Changed += () => changed++;
            h.MaxCount = 2;
            Assert.AreEqual(2, h.Count);
            Assert.AreEqual(1, changed);
            h.MaxCount = 0;
            Assert.AreEqual(1, h.MaxCount, "clamped to 1");
        }

        [Test]
        public void Trim_WhenCursorAtZero_DropsAllRedo()
        {
            var h = new History();
            var bus = Bus(h);
            for (int i = 0; i < 4; i++) bus.Execute(Cmd(i, i + 1));
            bus.MoveTo(0);
            h.MaxCount = 2;
            Assert.AreEqual(0, h.Count);
            Assert.IsFalse(h.CanRedo);
            Assert.AreEqual(0, h.SavedIndex, "the current state is still the saved one");
        }

        [Test]
        public void Clear_SetsSavedState()
        {
            var h = new History();
            var bus = Bus(h);
            bus.Execute(Cmd(0, 1));
            h.Clear();
            Assert.AreEqual(0, h.Count);
            Assert.IsFalse(h.IsDirty);
            bus.Execute(Cmd(1, 2));
            h.Clear(currentStateIsSaved: false);
            Assert.IsTrue(h.IsDirty);
            h.MarkSavedStateUnreachable();
            Assert.AreEqual(History.Unreachable, h.SavedIndex);
        }

        [Test]
        public void MoveTo_JumpsBothWays()
        {
            var bus = Bus();
            for (int i = 0; i < 5; i++) bus.Execute(Cmd(i, i + 1));
            Assert.AreEqual(3, bus.MoveTo(2));
            Assert.AreEqual(2, m_Doc.LengthFrames);
            Assert.AreEqual(2, bus.MoveTo(4));
            Assert.AreEqual(4, m_Doc.LengthFrames);
            Assert.AreEqual(0, bus.MoveTo(4));
            Assert.Throws<ArgumentOutOfRangeException>(() => bus.MoveTo(6));
            Assert.Throws<ArgumentOutOfRangeException>(() => bus.MoveTo(-1));
        }
    }

    public class CommandBusTests
    {
        [Test]
        public void Execute_EmptyChange_IsNotRecorded()
        {
            var doc = new ClipDocument();
            var bus = new CommandBus(doc, new History());
            int events = 0;
            bus.DocumentChanged += _ => events++;
            Assert.IsFalse(bus.Execute(new TestLengthCommand(0, 0) { noChange = true }));
            Assert.AreEqual(0, bus.History.Count);
            Assert.AreEqual(0, events);
        }

        [Test]
        public void Execute_Throwing_RollsBackAndRethrows()
        {
            var doc = ModelTestUtil.SampleDocument();
            var before = doc.Clone();
            var bus = new CommandBus(doc, new History());
            var cmd = new TestLengthCommand(doc.LengthFrames, 5) { throwAfterMutation = true };
            Assert.Throws<InvalidOperationException>(() => bus.Execute(cmd));
            Assert.IsTrue(doc.ContentEquals(before, out var diff), diff);
            Assert.AreEqual(0, bus.History.Count);
            Assert.IsFalse(bus.IsBusy);
            Assert.IsTrue(bus.Execute(new TestLengthCommand(doc.LengthFrames, 5)), "bus is usable afterwards");
        }

        [Test]
        public void Execute_ThrowingComposite_RollsBackEarlierChildren()
        {
            var doc = ModelTestUtil.SampleDocument();
            var before = doc.Clone();
            var bus = new CommandBus(doc, new History());
            var composite = new CompositeCommand()
                .Add(SetKeysCommand.Create(doc, doc.Tracks[0].Id, new[] { new Key(0f, 42f) }))
                .Add(new RemoveTrackCommand(doc.Tracks[1].Id))
                .Add(new AddTrackCommand(ChannelId.Root(0)))
                .Add(new TestLengthCommand(doc.LengthFrames, 1) { throwAfterMutation = true });
            Assert.Throws<InvalidOperationException>(() => bus.Execute(composite));
            Assert.IsTrue(doc.ContentEquals(before, out var diff), diff);
        }

        [Test]
        public void DocumentChanged_CarriesChangesOriginAndRevision()
        {
            var doc = ModelTestUtil.SampleDocument();
            var bus = new CommandBus(doc, new History());
            var received = new List<DocumentChangedEventArgs>();
            bus.DocumentChanged += received.Add;
            var id = doc.Tracks[0].Id;
            bus.Execute(SetKeysCommand.Create(doc, id, new[] { new Key(0f, 1f) }));
            bus.Undo();
            bus.Redo();
            Assert.AreEqual(3, received.Count);
            Assert.AreEqual(DocumentChangeOrigin.Execute, received[0].Origin);
            Assert.AreEqual(DocumentChangeOrigin.Undo, received[1].Origin);
            Assert.AreEqual(DocumentChangeOrigin.Redo, received[2].Origin);
            foreach (var e in received)
            {
                CollectionAssert.Contains(e.Changes.KeysChangedTracks, id);
                Assert.IsNotNull(e.Command);
            }
            Assert.Less(received[0].Revision, received[1].Revision);
            Assert.AreEqual(doc.Revision, received[2].Revision);
        }

        [Test]
        public void ReentrantExecute_FromHandler_IsRejected()
        {
            var doc = new ClipDocument(60f, 0);
            var bus = new CommandBus(doc, new History());
            Exception caught = null;
            bus.DocumentChanged += _ =>
            {
                try { bus.Execute(new TestLengthCommand(1, 2)); }
                catch (Exception e) { caught = e; }
            };
            bus.Execute(new TestLengthCommand(0, 1));
            Assert.IsInstanceOf<InvalidOperationException>(caught);
            Assert.AreEqual(1, doc.LengthFrames);
            Assert.AreEqual(1, bus.History.Count);
        }

        [Test]
        public void ReentrantExecute_FromCommand_IsRejectedAndRolledBack()
        {
            var doc = new ClipDocument(60f, 0);
            var bus = new CommandBus(doc, new History());
            var inner = new ReentrantCommand(bus);
            Assert.Throws<InvalidOperationException>(() => bus.Execute(inner));
            Assert.AreEqual(0, doc.LengthFrames);
            Assert.IsFalse(bus.IsBusy);
        }

        [Test]
        public void HandlerException_IsLogged_OtherHandlersStillRun()
        {
            var doc = new ClipDocument(60f, 0);
            var bus = new CommandBus(doc, new History());
            bool secondCalled = false;
            bus.DocumentChanged += _ => throw new InvalidOperationException("handler failure");
            bus.DocumentChanged += _ => secondCalled = true;
            LogAssert.Expect(LogType.Exception, new Regex("handler failure"));
            Assert.IsTrue(bus.Execute(new TestLengthCommand(0, 1)));
            Assert.IsTrue(secondCalled);
            Assert.AreEqual(1, bus.History.Count);
        }

        [Test]
        public void Constructor_RequiresArguments()
        {
            Assert.Throws<ArgumentNullException>(() => new CommandBus(null, new History()));
            Assert.Throws<ArgumentNullException>(() => new CommandBus(new ClipDocument(), null));
            Assert.Throws<ArgumentNullException>(() => new CommandBus(new ClipDocument(), new History()).Execute(null));
        }

        [Test]
        public void RandomSequence_UndoAllRestoresInitial_RedoAllRestoresFinal()
        {
            var rng = new System.Random(1234);
            var doc = ModelTestUtil.SampleDocument();
            var initial = doc.Clone();
            var bus = new CommandBus(doc, new History());
            for (int step = 0; step < 60; step++)
            {
                switch (rng.Next(5))
                {
                    case 0:
                    {
                        var t = doc.Tracks[rng.Next(doc.Tracks.Count)];
                        var keys = new List<Key>();
                        int n = rng.Next(0, 5);
                        for (int i = 0; i < n; i++) keys.Add(new Key(i * 0.25f, (float)rng.NextDouble()));
                        bus.Execute(SetKeysCommand.Create(doc, t.Id, keys, rng.Next(3) == 0 ? "drag" : null));
                        break;
                    }
                    case 1:
                    {
                        var ch = ChannelId.Muscle(rng.Next(HumanoidChannelNaming.MuscleCount));
                        if (!doc.ContainsChannel(ch)) bus.Execute(new AddTrackCommand(ch, ModelTestUtil.AutoCurve(0f, (float)rng.NextDouble())));
                        break;
                    }
                    case 2:
                        if (doc.Tracks.Count > 1) bus.Execute(new RemoveTrackCommand(doc.Tracks[rng.Next(doc.Tracks.Count)].Id));
                        break;
                    case 3:
                        bus.Execute(SetLengthCommand.Create(doc, rng.Next(1, 300)));
                        break;
                    case 4:
                        if (bus.CanUndo && rng.Next(2) == 0) bus.Undo();
                        else if (bus.CanRedo) bus.Redo();
                        break;
                }
            }
            while (bus.CanRedo) bus.Redo();
            var final = doc.Clone();
            bus.MoveTo(0);
            Assert.IsTrue(doc.ContentEquals(initial, out var d1), d1);
            bus.MoveTo(bus.History.Count);
            Assert.IsTrue(doc.ContentEquals(final, out var d2), d2);
        }

        [Serializable]
        private sealed class ReentrantCommand : DocumentCommandBase
        {
            [NonSerialized] private readonly CommandBus m_Bus;
            public ReentrantCommand(CommandBus bus) : base("cmd.test", null) { m_Bus = bus; }
            public override long EstimatedBytes => 10;
            public override void Apply(IDocumentMutationContext ctx)
            {
                ctx.SetLength(7);
                m_Bus.Execute(new TestLengthCommand(7, 8));
            }
            public override void Revert(IDocumentMutationContext ctx) => ctx.SetLength(0);
        }
    }
}
