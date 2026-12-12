using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Model
{
    public class ChannelOverrideBufferTests
    {
        private static readonly ChannelId A = ChannelId.Muscle(1);
        private static readonly ChannelId B = ChannelId.Muscle(2);
        private static readonly ChannelId C = ChannelId.Root(0);

        [Test]
        public void Interaction_TakesPrecedenceOverPending()
        {
            var buf = new ChannelOverrideBuffer();
            Assert.IsTrue(buf.IsEmpty);
            buf.SetPending(A, 1f);
            buf.SetInteraction(A, 2f);
            Assert.IsTrue(buf.TryGetOverride(A, out var v, out var layer));
            Assert.AreEqual(2f, v);
            Assert.AreEqual(OverrideLayers.Interaction, layer);
            buf.ClearInteraction();
            Assert.IsTrue(buf.TryGetOverride(A, out v, out layer));
            Assert.AreEqual(1f, v);
            Assert.AreEqual(OverrideLayers.Pending, layer);
            Assert.IsFalse(buf.TryGetOverride(B, out _, out layer));
            Assert.AreEqual(OverrideLayers.None, layer);
            Assert.AreEqual(5f, buf.Resolve(B, 5f));
            Assert.AreEqual(1f, buf.Resolve(A, 5f));
        }

        [Test]
        public void CommitInteractionToPending_MovesValues()
        {
            var buf = new ChannelOverrideBuffer();
            buf.SetPending(A, 1f);
            buf.SetInteraction(A, 2f);
            buf.SetInteraction(B, 3f);
            OverrideChangedEventArgs last = null;
            buf.Changed += e => last = e;
            buf.CommitInteractionToPending();
            Assert.IsFalse(buf.HasInteraction);
            Assert.AreEqual(2f, buf.Pending[A]);
            Assert.AreEqual(3f, buf.Pending[B]);
            Assert.AreEqual(OverrideLayers.All, last.Layers);
            CollectionAssert.AreEquivalent(new[] { A, B }, last.Channels);
        }

        [Test]
        public void ApplyTo_And_EffectiveOverrides()
        {
            var buf = new ChannelOverrideBuffer();
            buf.SetPending(A, 1f);
            buf.SetPending(B, 1f);
            buf.SetInteraction(B, 2f);
            buf.SetInteraction(C, 3f);
            var target = new ChannelValues();
            target.Set(A, 0f);
            target.Set(ChannelId.Muscle(9), 9f);
            buf.ApplyTo(target);
            Assert.AreEqual(1f, target[A]);
            Assert.AreEqual(2f, target[B]);
            Assert.AreEqual(3f, target[C]);
            Assert.AreEqual(9f, target[ChannelId.Muscle(9)]);
            var eff = buf.GetEffectiveOverrides();
            Assert.AreEqual(3, eff.Count);
            var set = new HashSet<ChannelId>();
            buf.CollectChannels(set);
            CollectionAssert.AreEquivalent(new[] { A, B, C }, set);
        }

        [Test]
        public void Events_SingleAndBatched()
        {
            var buf = new ChannelOverrideBuffer();
            var events = new List<OverrideChangedEventArgs>();
            buf.Changed += events.Add;
            buf.SetPending(A, 1f);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(OverrideLayers.Pending, events[0].Layers);

            events.Clear();
            using (buf.BeginBatch())
            {
                buf.SetPending(B, 1f);
                using (buf.BeginBatch()) buf.SetInteraction(C, 1f);
                Assert.AreEqual(0, events.Count, "nested batch does not fire");
                buf.RemovePending(A);
            }
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(OverrideLayers.All, events[0].Layers);
            CollectionAssert.AreEquivalent(new[] { A, B, C }, events[0].Channels);

            events.Clear();
            using (buf.BeginBatch()) { }
            Assert.AreEqual(0, events.Count, "empty batch does not fire");

            events.Clear();
            buf.SetPending(new[] { new KeyValuePair<ChannelId, float>(A, 1f), new KeyValuePair<ChannelId, float>(ChannelId.Muscle(5), 2f) });
            Assert.AreEqual(1, events.Count, "bulk set fires once");
        }

        [Test]
        public void BatchScope_DisposeTwice_IsSafe()
        {
            var buf = new ChannelOverrideBuffer();
            int count = 0;
            buf.Changed += _ => count++;
            var scope = buf.BeginBatch();
            buf.SetPending(A, 1f);
            scope.Dispose();
            scope.Dispose();
            Assert.AreEqual(1, count);
            buf.SetPending(B, 1f);
            Assert.AreEqual(2, count, "not stuck in batch mode");
        }

        [Test]
        public void Remove_And_Clear()
        {
            var buf = new ChannelOverrideBuffer();
            int count = 0;
            buf.Changed += _ => count++;
            Assert.IsFalse(buf.RemovePending(A));
            Assert.IsFalse(buf.RemoveInteraction(A));
            buf.ClearPending();
            buf.ClearInteraction();
            buf.ClearAll();
            Assert.AreEqual(0, count, "no-ops do not fire");
            buf.SetPending(A, 1f);
            buf.SetPending(B, 1f);
            buf.SetInteraction(C, 1f);
            Assert.AreEqual(2, buf.RemovePending(new[] { A, B, ChannelId.Muscle(77) }));
            Assert.IsTrue(buf.RemoveInteraction(C));
            Assert.IsTrue(buf.IsEmpty);
            buf.SetPending(A, 1f);
            buf.SetInteraction(B, 1f);
            count = 0;
            buf.ClearAll();
            Assert.AreEqual(1, count);
            Assert.IsTrue(buf.IsEmpty);
        }

        [Test]
        public void InvalidChannel_Throws()
        {
            var buf = new ChannelOverrideBuffer();
            Assert.Throws<ArgumentException>(() => buf.SetPending(default, 1f));
            Assert.Throws<ArgumentException>(() => buf.SetInteraction(default, 1f));
        }

        [Test]
        public void PendingSurvivesSerialization_InteractionDoesNot()
        {
            var buf = new ChannelOverrideBuffer();
            buf.SetPending(A, 1.5f);
            buf.SetInteraction(B, 2f);
            var json = JsonUtility.ToJson(buf);
            var back = JsonUtility.FromJson<ChannelOverrideBuffer>(json);
            Assert.AreEqual(1.5f, back.Pending[A]);
            Assert.IsFalse(back.HasInteraction);
        }
    }

    public class ViewportStateTests
    {
        [Test]
        public void Selection_SetAddToggleRemove()
        {
            var s = new SelectionState();
            int changed = 0;
            s.Changed += () => changed++;
            Assert.IsTrue(s.IsEmpty);
            s.SetTracks(new[] { new TrackId(1), new TrackId(1), new TrackId(2) });
            Assert.AreEqual(2, s.Tracks.Count, "duplicates removed");
            s.AddTrack(new TrackId(2));
            s.ToggleTrack(new TrackId(1));
            Assert.IsFalse(s.IsTrackSelected(new TrackId(1)));
            s.ToggleTrack(new TrackId(3));
            Assert.IsTrue(s.IsTrackSelected(new TrackId(3)));
            s.RemoveTrack(new TrackId(99));
            s.AddKey(new KeyRef(new TrackId(2), 0.5f));
            s.AddKey(new KeyRef(new TrackId(2), 0.5f));
            Assert.AreEqual(1, s.Keys.Count);
            s.SetBones(new[] { "A", "A", null, "B" }, 5);
            Assert.AreEqual(2, s.BonePaths.Count);
            Assert.AreEqual(5, s.ActiveHumanBone);
            Assert.Greater(changed, 0);
            s.Clear();
            Assert.IsTrue(s.IsEmpty);
            Assert.AreEqual(SelectionState.NoHumanBone, s.ActiveHumanBone);
            int before = changed;
            s.Clear();
            Assert.AreEqual(before, changed, "clearing an empty selection does not fire");
        }

        [Test]
        public void Selection_PruneMissing()
        {
            var doc = ModelTestUtil.SampleDocument();
            var t0 = doc.Tracks[0];
            var s = new SelectionState();
            s.SetTracks(new[] { t0.Id, new TrackId(999) });
            s.SetKeys(new[] { new KeyRef(t0.Id, t0.Curve[1].Time), new KeyRef(t0.Id, 0.123f), new KeyRef(new TrackId(999), 0f) });
            s.PruneMissing(doc);
            CollectionAssert.AreEqual(new[] { t0.Id }, s.Tracks);
            Assert.AreEqual(1, s.Keys.Count);
            Assert.AreEqual(t0.Curve[1].Time, s.Keys[0].Time);
        }

        [Test]
        public void Time_SetFrameClampsAndReportsChange()
        {
            var t = new TimeState();
            Assert.IsTrue(t.Loop);
            Assert.IsTrue(t.SetFrame(10));
            Assert.IsFalse(t.SetFrame(10));
            Assert.IsTrue(t.SetFrame(-5));
            Assert.AreEqual(0, t.CurrentFrame);
            Assert.IsTrue(t.SetFrame(500, 120));
            Assert.AreEqual(120, t.CurrentFrame);
            Assert.AreEqual(2f, t.GetCurrentTime(60f), 1e-6f);
        }

        [Test]
        public void Time_PlayRangeAndSpeed()
        {
            var t = new TimeState();
            t.GetEffectiveRange(60, out int s, out int e);
            Assert.AreEqual((0, 60), (s, e));
            t.SetPlayRange(40, 10);
            Assert.AreEqual(10, t.PlayRangeStart);
            Assert.AreEqual(40, t.PlayRangeEnd);
            t.GetEffectiveRange(30, out s, out e);
            Assert.AreEqual((10, 30), (s, e), "clamped to the clip length");
            t.ClearPlayRange();
            Assert.IsFalse(t.HasPlayRange);
            Assert.Throws<ArgumentOutOfRangeException>(() => t.SetPlaybackSpeed(0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => t.SetPlaybackSpeed(float.NaN));
            t.SetPlaybackSpeed(0.5f);
            Assert.AreEqual(0.5f, t.PlaybackSpeed);
        }

        [Test]
        public void Filter_Matches()
        {
            var doc = ModelTestUtil.SampleDocument();
            var muscle = doc.Tracks[0];
            var blend = doc.Tracks.First(t => t.Channel.Binding.IsBlendShape);
            var f = new ViewFilter();
            Assert.IsTrue(f.Matches(muscle));
            f.ShowHumanoid = false;
            Assert.IsFalse(f.Matches(muscle));
            Assert.IsTrue(f.Matches(blend));
            f.ShowHumanoid = true;
            f.SearchText = "smile";
            Assert.IsTrue(f.Matches(blend), "case-insensitive");
            Assert.IsFalse(f.Matches(muscle));
            f.SearchText = null;
            Assert.AreEqual(string.Empty, f.SearchText);
            var sel = new SelectionState();
            sel.AddTrack(muscle.Id);
            f.OnlySelected = true;
            Assert.IsTrue(f.Matches(muscle, sel));
            Assert.IsFalse(f.Matches(blend, sel));
            Assert.IsFalse(f.Matches(null));
        }

        [Test]
        public void ViewportState_LazilyCreatesParts()
        {
            var v = new ViewportState();
            Assert.IsNotNull(v.Selection);
            Assert.IsNotNull(v.Time);
            Assert.IsNotNull(v.Overrides);
            Assert.IsNotNull(v.Filter);
            Assert.AreSame(v.Overrides, v.Overrides);
        }
    }
}
