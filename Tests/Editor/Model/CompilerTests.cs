using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEngine;
using TangentMode = Dennokoworks.DenAni.Model.Document.TangentMode;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>テスト用の段: 指定チャンネルの値を他チャンネルの値の和にする（依存関係の伝播を確かめる）。</summary>
    internal sealed class SumStage : IBakeStage
    {
        private readonly ChannelId m_Target;
        private readonly ChannelId[] m_Sources;
        private readonly CompileMode[] m_Modes;

        public SumStage(ChannelId target, ChannelId[] sources, BakePhase phase = BakePhase.Derived, int order = 0, params CompileMode[] modes)
        {
            m_Target = target;
            m_Sources = sources;
            Phase = phase;
            OrderInPhase = order;
            m_Modes = modes;
        }

        public int ExecuteCount { get; private set; }
        public List<int> DirtyCounts { get; } = new List<int>();

        public BakePhase Phase { get; }
        public int OrderInPhase { get; }
        public bool RunsIn(CompileMode mode) => m_Modes == null || m_Modes.Length == 0 || Array.IndexOf(m_Modes, mode) >= 0;

        public void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut)
        {
            foreach (var s in m_Sources)
                if (dirtyIn.Contains(s)) { dirtyOut.Add(m_Target); break; }
        }

        public void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty)
        {
            ExecuteCount++;
            DirtyCounts.Add(dirty.Count);
            if (!dirty.Contains(m_Target)) return;
            float sum = 0f;
            bool any = false;
            foreach (var s in m_Sources)
            {
                if (state.TryGet(s, out var c) && c.Count > 0) { sum += c.Keys[0].Value; any = true; }
            }
            if (!any) { state.Remove(m_Target); return; }
            state.Set(new CompiledCurve(m_Target, new[] { new Key(0f, sum) }, WrapMode.ClampForever, WrapMode.ClampForever));
        }
    }

    internal sealed class FixedStage : IBakeStage
    {
        public FixedStage(BakePhase phase, int order) { Phase = phase; OrderInPhase = order; }
        public BakePhase Phase { get; }
        public int OrderInPhase { get; }
        public bool RunsIn(CompileMode mode) => true;
        public void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut) { }
        public void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty) { }
    }

    public class DocumentCompilerTests
    {
        private static CommandBus BusWithCompiler(ClipDocument doc, DocumentCompiler compiler)
        {
            var bus = new CommandBus(doc, new History());
            bus.DocumentChanged += e => compiler.NotifyChanged(e.Changes);
            return bus;
        }

        [Test]
        public void OrderStages_SortsByPhaseThenOrder()
        {
            var a = new FixedStage(BakePhase.Finalize, 0);
            var b = new FixedStage(BakePhase.Source, 5);
            var c = new FixedStage(BakePhase.Source, -1);
            var d = new FixedStage(BakePhase.Derived, 0);
            var ordered = DocumentCompiler.OrderStages(new IBakeStage[] { a, b, c, d });
            CollectionAssert.AreEqual(new IBakeStage[] { c, b, d, a }, ordered);
        }

        [Test]
        public void OrderStages_RejectsDuplicatesNullsAndUndefinedPhases()
        {
            Assert.Throws<ArgumentException>(() => DocumentCompiler.OrderStages(new IBakeStage[] { new FixedStage(BakePhase.Derived, 1), new FixedStage(BakePhase.Derived, 1) }));
            Assert.Throws<ArgumentException>(() => DocumentCompiler.OrderStages(new IBakeStage[] { null }));
            Assert.Throws<ArgumentException>(() => DocumentCompiler.OrderStages(new IBakeStage[] { new FixedStage((BakePhase)150, 0) }));
            Assert.Throws<ArgumentException>(() => DocumentCompiler.CreateDefault(new ClipDocument(), new IBakeStage[] { new FixedStage(BakePhase.Source, 0) }),
                "collides with SourceStage");
        }

        [Test]
        public void FullCompile_CopiesTracks()
        {
            var doc = ModelTestUtil.SampleDocument();
            var compiler = DocumentCompiler.CreateDefault(doc);
            var clip = compiler.Compile(CompileMode.Preview);
            Assert.IsTrue(clip.IsFullRebuild);
            Assert.AreEqual(doc.Tracks.Count, clip.Count);
            Assert.AreEqual(doc.FrameRate, clip.FrameRate);
            Assert.AreEqual(doc.LengthFrames, clip.LengthFrames);
            foreach (var t in doc.Tracks)
            {
                Assert.IsTrue(clip.TryGetCurve(t.Channel, out var c));
                CollectionAssert.AreEqual(t.Curve.ToArray(), c.Keys);
            }
            CollectionAssert.AreEquivalent(doc.Tracks.Select(t => t.Channel), clip.ChangedChannels);
            var sorted = clip.Channels.ToList();
            CollectionAssert.IsOrdered(sorted);
        }

        [Test]
        public void NoChanges_ReturnsSameCurvesAndNoChangedChannels()
        {
            var doc = ModelTestUtil.SampleDocument();
            var compiler = DocumentCompiler.CreateDefault(doc);
            var first = compiler.Compile(CompileMode.Preview);
            var second = compiler.Compile(CompileMode.Preview);
            Assert.IsFalse(second.IsFullRebuild);
            Assert.AreEqual(0, second.ChangedChannels.Count);
            foreach (var ch in first.Channels) Assert.AreSame(first.Curves[ch], second.Curves[ch]);
        }

        [Test]
        public void Incremental_OnlyRecompilesChangedChannels()
        {
            var doc = ModelTestUtil.SampleDocument();
            var compiler = DocumentCompiler.CreateDefault(doc);
            var bus = BusWithCompiler(doc, compiler);
            var first = compiler.Compile(CompileMode.Preview);
            var target = doc.Tracks[0];
            bus.Execute(SetKeysCommand.Create(doc, target.Id, new[] { new Key(0f, 5f) }));
            var second = compiler.Compile(CompileMode.Preview);
            Assert.IsFalse(second.IsFullRebuild);
            CollectionAssert.AreEquivalent(new[] { target.Channel }, second.ChangedChannels);
            Assert.AreEqual(5f, second.Curves[target.Channel].Keys[0].Value);
            foreach (var ch in first.Channels.Where(c => c != target.Channel))
                Assert.AreSame(first.Curves[ch], second.Curves[ch], "untouched curves are reused");
        }

        [Test]
        public void Incremental_AddAndRemoveTracks()
        {
            var doc = ModelTestUtil.SampleDocument();
            var compiler = DocumentCompiler.CreateDefault(doc);
            var bus = BusWithCompiler(doc, compiler);
            compiler.Compile(CompileMode.Preview);
            var removed = doc.Tracks[0];
            bus.Execute(new RemoveTrackCommand(removed.Id));
            bus.Execute(new AddTrackCommand(ChannelId.Root(0), ModelTestUtil.AutoCurve(0f, 1f)));
            var clip = compiler.Compile(CompileMode.Preview);
            Assert.IsFalse(clip.Contains(removed.Channel));
            Assert.IsTrue(clip.Contains(ChannelId.Root(0)));
            Assert.IsTrue(compiler.VerifyIncrementalMatchesFull(CompileMode.Preview).IsConsistent);
            bus.Undo();
            bus.Undo();
            var reverted = compiler.Compile(CompileMode.Preview);
            Assert.IsTrue(reverted.Contains(removed.Channel));
            Assert.IsFalse(reverted.Contains(ChannelId.Root(0)));
        }

        [Test]
        public void DerivedStage_PropagatesDirtyAndModesAreIndependent()
        {
            var doc = new ClipDocument();
            var a = doc.AddTrack(ChannelId.Muscle(0), ModelTestUtil.AutoCurve(0f, 1f));
            var b = doc.AddTrack(ChannelId.Muscle(1), ModelTestUtil.AutoCurve(0f, 2f));
            doc.AddTrack(ChannelId.Muscle(2), ModelTestUtil.AutoCurve(0f, 10f));
            var target = ChannelId.Muscle(50);
            var sum = new SumStage(target, new[] { a.Channel, b.Channel }, BakePhase.Derived, 0, CompileMode.Save);
            var compiler = DocumentCompiler.CreateDefault(doc, new IBakeStage[] { sum });
            var bus = BusWithCompiler(doc, compiler);

            var preview = compiler.Compile(CompileMode.Preview);
            Assert.IsFalse(preview.Contains(target), "SumStage runs only in Save");
            var save = compiler.Compile(CompileMode.Save);
            Assert.AreEqual(3f, save.Curves[target].Keys[0].Value);

            bus.Execute(SetKeysCommand.Create(doc, a.Id, new[] { new Key(0f, 4f) }));
            var save2 = compiler.Compile(CompileMode.Save);
            Assert.AreEqual(6f, save2.Curves[target].Keys[0].Value);
            CollectionAssert.AreEquivalent(new[] { a.Channel, target }, save2.ChangedChannels);

            bus.Execute(SetKeysCommand.Create(doc, doc.Tracks[2].Id, new[] { new Key(0f, 11f) }));
            var save3 = compiler.Compile(CompileMode.Save);
            Assert.AreSame(save2.Curves[target], save3.Curves[target], "unrelated change does not recompute the derived curve");

            var preview2 = compiler.Compile(CompileMode.Preview);
            Assert.AreEqual(11f, preview2.Curves[doc.Tracks[2].Channel].Keys[0].Value, "pending changes reach every mode");
            Assert.AreEqual(4f, preview2.Curves[a.Channel].Keys[0].Value);

            bus.Execute(new RemoveTrackCommand(a.Id));
            bus.Execute(new RemoveTrackCommand(b.Id));
            var save4 = compiler.Compile(CompileMode.Save);
            Assert.IsFalse(save4.Contains(target));
            Assert.IsTrue(compiler.VerifyIncrementalMatchesFull(CompileMode.Save).IsConsistent);
        }

        [Test]
        public void FrameRateChange_ForcesFullCompile()
        {
            var doc = ModelTestUtil.SampleDocument();
            var compiler = DocumentCompiler.CreateDefault(doc);
            compiler.Compile(CompileMode.Preview);
            var cs = new ChangeSet();
            cs.RecordFrameRateChanged();
            doc.SetFrameRate(30f);
            compiler.NotifyChanged(cs);
            var clip = compiler.Compile(CompileMode.Preview);
            Assert.IsTrue(clip.IsFullRebuild);
            Assert.AreEqual(30f, clip.FrameRate);
            compiler.InvalidateAll();
            Assert.IsFalse(compiler.HasCache(CompileMode.Preview));
            Assert.IsTrue(compiler.Compile(CompileMode.Preview).IsFullRebuild);
        }

        [Test]
        public void Incremental_MatchesFull_RandomEdits([Values(1, 7, 42)] int seed)
        {
            var rng = new System.Random(seed);
            var doc = ModelTestUtil.SampleDocument();
            doc.AddTrack(ModelTestUtil.Rot("Armature/Hips/Prop", 'x'), ModelTestUtil.AutoCurve(0f, 0f, 1f, 0.1f));
            doc.AddTrack(ModelTestUtil.Rot("Armature/Hips/Prop", 'y'), ModelTestUtil.AutoCurve(0f, 0f, 1f, 0.2f));
            doc.AddTrack(ModelTestUtil.Rot("Armature/Hips/Prop", 'z'), ModelTestUtil.AutoCurve(0f, 0f, 1f, 0.3f));
            doc.AddTrack(ModelTestUtil.Rot("Armature/Hips/Prop", 'w'), ModelTestUtil.AutoCurve(0f, 1f, 1f, -0.9f));
            doc.AddTrack(ModelTestUtil.Euler("Armature/Hips/Other", 'y'), ModelTestUtil.AutoCurve(0f, 170f, 1f, -170f));
            doc.AddTrack(ModelTestUtil.Active("Armature/Hips/Prop"), ModelTestUtil.AutoCurve(0f, 1f, 0.5f, 0f));
            var sum = new SumStage(ChannelId.Muscle(94), new[] { ChannelId.Muscle(39), ChannelId.Muscle(48) });
            var compiler = DocumentCompiler.CreateDefault(doc, new IBakeStage[] { sum });
            var bus = BusWithCompiler(doc, compiler);
            var modes = new[] { CompileMode.Preview, CompileMode.Save, CompileMode.Export };
            foreach (var m in modes) compiler.Compile(m);

            for (int step = 0; step < 80; step++)
            {
                int op = rng.Next(7);
                if (op <= 2 && doc.Tracks.Count > 0)
                {
                    var t = doc.Tracks[rng.Next(doc.Tracks.Count)];
                    var keys = new List<Key>();
                    int n = rng.Next(0, 4);
                    for (int i = 0; i < n; i++)
                    {
                        float v = (float)(rng.NextDouble() * 400 - 200);
                        keys.Add(new Key(i * 0.5f, v));
                    }
                    TangentRules.UpdateAllTangents(keys);
                    bus.Execute(SetKeysCommand.Create(doc, t.Id, keys));
                }
                else if (op == 3 && doc.Tracks.Count > 0)
                {
                    bus.Execute(new RemoveTrackCommand(doc.Tracks[rng.Next(doc.Tracks.Count)].Id));
                }
                else if (op == 4)
                {
                    var candidates = new[]
                    {
                        ChannelId.Muscle(39), ChannelId.Muscle(48), ChannelId.Root(3),
                        ModelTestUtil.Rot("Armature/Hips/Prop", 'w'), ModelTestUtil.Rot("Armature/Hips/Prop", 'x'),
                        ModelTestUtil.Euler("Armature/Hips/Other", 'y'), ModelTestUtil.Active("X"),
                    };
                    var ch = candidates[rng.Next(candidates.Length)];
                    if (!doc.ContainsChannel(ch)) bus.Execute(new AddTrackCommand(ch, ModelTestUtil.AutoCurve(0f, (float)rng.NextDouble(), 0.5f, (float)rng.NextDouble())));
                }
                else if (op == 5 && bus.CanUndo) bus.Undo();
                else if (op == 6 && bus.CanRedo) bus.Redo();

                var mode = modes[rng.Next(modes.Length)];
                var report = compiler.VerifyIncrementalMatchesFull(mode);
                Assert.IsTrue(report.IsConsistent, $"step {step}: {report}");
            }
        }
    }

    public class FinalizeStageTests
    {
        private static CompiledClip CompileDoc(ClipDocument doc) => DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Save);

        [Test]
        public void ActiveToggle_IsForcedConstant()
        {
            var doc = new ClipDocument();
            var ch = ModelTestUtil.Active("Prop");
            doc.AddTrack(ch, ModelTestUtil.AutoCurve(0f, 0f, 0.5f, 1f, 1f, 0f));
            var c = CompileDoc(doc).Curves[ch];
            foreach (var k in c.Keys)
            {
                Assert.AreEqual(TangentMode.Constant, k.LeftTangentMode);
                Assert.AreEqual(TangentMode.Constant, k.RightTangentMode);
                Assert.IsTrue(float.IsPositiveInfinity(k.InTangent));
                Assert.IsTrue(float.IsPositiveInfinity(k.OutTangent));
                Assert.IsTrue(k.Broken);
            }
            Assert.AreEqual(0f, c.Evaluate(0.49f));
            Assert.AreEqual(1f, c.Evaluate(0.5f));
        }

        [Test]
        public void ActiveToggle_OnOtherTypeIsNotForced()
        {
            var doc = new ClipDocument();
            var ch = ChannelId.ForBinding("Prop", typeof(Transform), "m_IsActive");
            doc.AddTrack(ch, ModelTestUtil.AutoCurve(0f, 0f, 1f, 1f));
            Assert.AreEqual(0f, CompileDoc(doc).Curves[ch].Keys[0].OutTangent);
        }

        [Test]
        public void Euler_IsUnwrapped()
        {
            var doc = new ClipDocument();
            var ch = ModelTestUtil.Euler("Bone", 'y');
            doc.AddTrack(ch, ModelTestUtil.AutoCurve(0f, 170f, 1f, -170f, 2f, 160f, 3f, 900f));
            var c = CompileDoc(doc).Curves[ch];
            Assert.AreEqual(170f, c.Keys[0].Value, 1e-4f);
            Assert.AreEqual(190f, c.Keys[1].Value, 1e-4f);
            Assert.AreEqual(160f, c.Keys[2].Value, 1e-4f, "diff of -30 stays");
            Assert.AreEqual(180f, c.Keys[3].Value, 1e-4f, "900 - 720");
            Assert.AreEqual(170f, doc.Tracks[0].Curve[0].Value, "document is untouched");
            Assert.AreEqual(-170f, doc.Tracks[0].Curve[1].Value);
        }

        [Test]
        public void Euler_UnwrapEdgeCases()
        {
            var ch = ModelTestUtil.Euler("Bone", 'x');
            var exactly180 = new CompiledCurve(ch, new[] { new Key(0f, 0f), new Key(1f, 180f) }, WrapMode.ClampForever, WrapMode.ClampForever);
            Assert.AreSame(exactly180, FinalizeStage.UnwrapEuler(exactly180), "a difference of exactly 180 is kept");
            var single = new CompiledCurve(ch, new[] { new Key(0f, 720f) }, WrapMode.ClampForever, WrapMode.ClampForever);
            Assert.AreSame(single, FinalizeStage.UnwrapEuler(single));
            var negative = new CompiledCurve(ch, new[] { new Key(0f, -170f), new Key(1f, 170f) }, WrapMode.ClampForever, WrapMode.ClampForever);
            Assert.AreEqual(-190f, FinalizeStage.UnwrapEuler(negative).Keys[1].Value, 1e-4f);
        }

        [Test]
        public void Euler_FreeTangentsAreKept()
        {
            var ch = ModelTestUtil.Euler("Bone", 'x');
            var curve = new CompiledCurve(ch, new[] { new Key(0f, 170f, 3f, 3f), new Key(1f, -170f, 4f, 4f) }, WrapMode.ClampForever, WrapMode.ClampForever);
            var result = FinalizeStage.UnwrapEuler(curve);
            Assert.AreEqual(190f, result.Keys[1].Value, 1e-4f);
            Assert.AreEqual(4f, result.Keys[1].InTangent);
        }

        [Test]
        public void Quaternion_SignFlipIsCorrected()
        {
            var doc = new ClipDocument();
            // q1 = (0,0,0,1), q2 = (0,0,-0.1,-0.995) は q2' = (0,0,0.1,0.995) と同じ回転
            float[][] values =
            {
                new[] { 0f, 0f, 0f },
                new[] { 0f, 0f, 0f },
                new[] { 0f, -0.0998f, 0.0998f },
                new[] { 1f, -0.995f, 0.995f },
            };
            var channels = new[] { ModelTestUtil.Rot("B", 'x'), ModelTestUtil.Rot("B", 'y'), ModelTestUtil.Rot("B", 'z'), ModelTestUtil.Rot("B", 'w') };
            for (int c = 0; c < 4; c++)
                doc.AddTrack(channels[c], ModelTestUtil.AutoCurve(0f, values[c][0], 1f, values[c][1], 2f, values[c][2]));
            var clip = CompileDoc(doc);
            var w = clip.Curves[channels[3]];
            var z = clip.Curves[channels[2]];
            Assert.AreEqual(1f, w.Keys[0].Value);
            Assert.AreEqual(0.995f, w.Keys[1].Value, 1e-6f, "flipped");
            Assert.AreEqual(0.0998f, z.Keys[1].Value, 1e-6f, "flipped");
            Assert.AreEqual(0.995f, w.Keys[2].Value, 1e-6f, "already continuous after the cumulative flip");
            Assert.AreEqual(0.0998f, z.Keys[2].Value, 1e-6f);
            Assert.IsFalse(w.Diagnostics.Any(d => d.Code == FinalizeStage.QuaternionMisalignedCode));
            Assert.AreEqual(-0.995f, doc.Tracks[3].Curve[1].Value, "document is untouched");
        }

        [Test]
        public void Quaternion_MisalignedOrIncomplete_Warns()
        {
            var doc = new ClipDocument();
            doc.AddTrack(ModelTestUtil.Rot("B", 'x'), ModelTestUtil.AutoCurve(0f, 0f, 1f, 0f));
            doc.AddTrack(ModelTestUtil.Rot("B", 'y'), ModelTestUtil.AutoCurve(0f, 0f, 1f, 0f));
            doc.AddTrack(ModelTestUtil.Rot("B", 'z'), ModelTestUtil.AutoCurve(0f, 0f, 1f, 0f));
            var incomplete = CompileDoc(doc);
            Assert.IsTrue(incomplete.Diagnostics.Any(d => d.Code == FinalizeStage.QuaternionMisalignedCode));

            doc.AddTrack(ModelTestUtil.Rot("B", 'w'), ModelTestUtil.AutoCurve(0f, 1f, 0.5f, -1f));
            var misaligned = CompileDoc(doc);
            Assert.AreEqual(4, misaligned.Diagnostics.Count(d => d.Code == FinalizeStage.QuaternionMisalignedCode));
            Assert.AreEqual(-1f, misaligned.Curves[ModelTestUtil.Rot("B", 'w')].Keys[1].Value, "not flipped");
        }

        [Test]
        public void Quaternion_EditingOneComponent_RecompilesWholeGroup()
        {
            var doc = new ClipDocument();
            var channels = new[] { ModelTestUtil.Rot("B", 'x'), ModelTestUtil.Rot("B", 'y'), ModelTestUtil.Rot("B", 'z'), ModelTestUtil.Rot("B", 'w') };
            for (int c = 0; c < 4; c++) doc.AddTrack(channels[c], ModelTestUtil.AutoCurve(0f, c == 3 ? 1f : 0f, 1f, c == 3 ? 1f : 0f));
            var compiler = DocumentCompiler.CreateDefault(doc);
            var bus = new CommandBus(doc, new History());
            bus.DocumentChanged += e => compiler.NotifyChanged(e.Changes);
            compiler.Compile(CompileMode.Preview);
            bus.Execute(SetKeysCommand.Create(doc, doc.Tracks[3].Id, new[] { new Key(0f, 1f), new Key(1f, -1f) }));
            var clip = compiler.Compile(CompileMode.Preview);
            CollectionAssert.AreEquivalent(channels, clip.ChangedChannels);
            Assert.AreEqual(1f, clip.Curves[channels[3]].Keys[1].Value, "w flipped back to the same hemisphere");
            Assert.IsTrue(compiler.VerifyIncrementalMatchesFull(CompileMode.Preview).IsConsistent);
        }

        [Test]
        public void Ease_WithoutBakeStage_ProducesWarning()
        {
            var doc = new ClipDocument();
            var k0 = new Key(0f, 0f) { Ease = KeyEase.CubicBezier(0.25f, 0.1f, 0.25f, 1f) };
            var curve = new Curve(new[] { k0, new Key(1f, 1f) });
            doc.AddTrack(ChannelId.Muscle(0), curve);
            var clip = new DocumentCompiler(doc, new IBakeStage[] { new SourceStage(), new FinalizeStage() }).Compile(CompileMode.Save);
            Assert.IsTrue(clip.Curves[ChannelId.Muscle(0)].Diagnostics.Any(d => d.Code == FinalizeStage.EaseUnsupportedCode));
            Assert.IsTrue(clip.Diagnostics.Any(d => d.Code == FinalizeStage.EaseUnsupportedCode));
        }

        [Test]
        public void Passthrough_IsLeftAlone()
        {
            var doc = new ClipDocument();
            var ch = ModelTestUtil.Euler("Bone", 'y');
            var t = doc.AddTrack(ch, ModelTestUtil.AutoCurve(0f, 170f, 1f, -170f));
            t.Passthrough = true;
            var c = CompileDoc(doc).Curves[ch];
            Assert.IsTrue(c.IsPassthrough);
            Assert.AreEqual(-170f, c.Keys[1].Value);
        }
    }
}
