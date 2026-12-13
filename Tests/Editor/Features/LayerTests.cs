using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Serialization;
using Dennokoworks.DenAni.Tests.Model;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Features.FeatureTestUtil;

namespace Dennokoworks.DenAni.Tests.Features
{
    public class LayerTests
    {
        private static readonly ChannelId Arm = MuscleOf(HumanPart.LeftArm);
        private static readonly ChannelId Head = MuscleOf(HumanPart.Head);

        private ClipDocument m_Doc;
        private DocumentCompiler m_Compiler;
        private CommandBus m_Bus;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(Fps, 60) { Name = "Base" };
            m_Doc.AddTrack(Arm, Constant(0.2f));
            m_Doc.AddTrack(Head, Constant(0f));
            m_Compiler = DocumentCompiler.CreateDefault(m_Doc, new IBakeStage[] { new LayerFlattenStage() });
            m_Bus = Bus(m_Doc, m_Compiler);
        }

        private int AddLayer(LayerProperties props, params (ChannelId ch, Curve curve)[] tracks)
        {
            var list = new List<LayerTrack>();
            foreach (var t in tracks) list.Add(new LayerTrack(t.ch, t.curve));
            var r = LayerOperations.AddLayer(m_Doc, props, list);
            Assert.IsTrue(r.Success && r.HasCommand, r.ToString());
            Assert.IsTrue(m_Bus.Execute(r.Command));
            var layers = LayerOperations.GetLayers(m_Doc);
            return layers[layers.Count - 1].Id;
        }

        private void Run(FeatureOperationResult r)
        {
            Assert.IsTrue(r.Success, r.ToString());
            Assert.IsTrue(r.HasCommand, "no command: " + r);
            Assert.IsTrue(m_Bus.Execute(r.Command));
        }

        private static IReadOnlyCurve LayerCurve(AnimationLayer layer, ChannelId ch)
        {
            Assert.IsTrue(layer.TryGetCurve(ch, out var c), "layer curve not found: " + ch);
            return c;
        }

        private CompiledClip Preview() => m_Compiler.Compile(CompileMode.Preview);

        private void AssertConsistent()
        {
            var report = m_Compiler.VerifyIncrementalMatchesFull(CompileMode.Preview);
            Assert.IsTrue(report.IsConsistent, report.ToString());
        }

        [Test]
        public void Override_FullWeight_ReplacesBase()
        {
            AddLayer(new LayerProperties("L", LayerBlendMode.Override), (Arm, Constant(0.8f)));
            var c = Preview();
            for (int f = 0; f <= 60; f += 10) AreClose(0.8f, Eval(c, Arm, T(f)), 1e-5f, "frame " + f);
            AreClose(0f, Eval(c, Head, T(30)), 1e-6f);
        }

        [Test]
        public void Override_HalfWeight_Lerps()
        {
            AddLayer(new LayerProperties("L", LayerBlendMode.Override, 0.5f), (Arm, Constant(0.8f)));
            AreClose(0.5f, Eval(Preview(), Arm, T(30)), 1e-5f);
        }

        [Test]
        public void Additive_AddsDifferenceFromReferenceTime()
        {
            var layerCurve = AutoCurve(0f, 0.1f, 1f, 0.4f);
            AddLayer(new LayerProperties("Add", LayerBlendMode.Additive), (Arm, layerCurve));
            var c = Preview();
            for (int f = 0; f <= 60; f++)
                AreClose(0.2f + layerCurve.Evaluate(T(f)) - 0.1f, Eval(c, Arm, T(f)), 1e-5f, "frame " + f);
            AreClose(0.5f, Eval(c, Arm, T(60)), 1e-5f);
        }

        [Test]
        public void Additive_WeightAndReferenceTime()
        {
            var layerCurve = AutoCurve(0f, 0.1f, 1f, 0.4f);
            AddLayer(new LayerProperties("Add", LayerBlendMode.Additive, 0.5f, additiveReferenceTime: 1f), (Arm, layerCurve));
            var c = Preview();
            // 参照時刻 1 秒の値（0.4）が差分 0
            AreClose(0.2f, Eval(c, Arm, T(60)), 1e-5f);
            AreClose(0.2f + 0.5f * (0.1f - 0.4f), Eval(c, Arm, T(0)), 1e-5f);
        }

        [Test]
        public void Mask_LimitsLayerToSelectedParts()
        {
            AddLayer(new LayerProperties("Arm only", LayerBlendMode.Override, mask: LayerMaskData.Parts(HumanPart.LeftArm)),
                (Arm, Constant(1f)), (Head, Constant(1f)));
            var c = Preview();
            AreClose(1f, Eval(c, Arm, T(30)), 1e-5f);
            AreClose(0f, Eval(c, Head, T(30)), 1e-6f);
        }

        [Test]
        public void Mask_ExcludedPathsAndNonHumanoid()
        {
            var prop = Pos("Armature/Prop", 'x');
            var hair = Pos("Armature/Hair/Tip", 'x');
            m_Doc.AddTrack(prop, Constant(0f));
            m_Doc.AddTrack(hair, Constant(0f));
            m_Compiler.InvalidateAll();
            var mask = new LayerMaskData(LayerMaskData.AllHumanParts, true, new[] { "Armature/Hair" });
            AddLayer(new LayerProperties("L", LayerBlendMode.Override, mask: mask), (prop, Constant(1f)), (hair, Constant(1f)));
            var c = Preview();
            AreClose(1f, Eval(c, prop, T(30)), 1e-5f);
            AreClose(0f, Eval(c, hair, T(30)), 1e-6f);
            Assert.IsFalse(LayerMaskData.Parts(HumanPart.Head).Includes(prop));
        }

        [Test]
        public void MuteAndSolo()
        {
            int a = AddLayer(new LayerProperties("A", LayerBlendMode.Override), (Arm, Constant(1f)));
            int h = AddLayer(new LayerProperties("H", LayerBlendMode.Override), (Head, Constant(1f)));
            AreClose(1f, Eval(Preview(), Arm, T(30)), 1e-5f);

            Run(LayerOperations.SetMuted(m_Doc, a, true));
            AreClose(0.2f, Eval(Preview(), Arm, T(30)), 1e-5f);
            AssertConsistent();
            Run(LayerOperations.SetMuted(m_Doc, a, false));

            Run(LayerOperations.SetSolo(m_Doc, h, true));
            var c = Preview();
            AreClose(0.2f, Eval(c, Arm, T(30)), 1e-5f, "non-solo layer must be ignored");
            AreClose(1f, Eval(c, Head, T(30)), 1e-5f);
            AssertConsistent();
        }

        [Test]
        public void ZeroWeight_HasNoEffect()
        {
            int id = AddLayer(new LayerProperties("L", LayerBlendMode.Override, 0f), (Arm, Constant(1f)));
            AreClose(0.2f, Eval(Preview(), Arm, T(30)), 1e-6f);
            Run(LayerOperations.SetWeight(m_Doc, id, 0.25f));
            AreClose(0.2f + 0.25f * 0.8f, Eval(Preview(), Arm, T(30)), 1e-5f);
            AssertConsistent();
        }

        [Test]
        public void Quaternion_OverrideSlerpsAndAdditiveScalesRotation()
        {
            for (int i = 3; i < 7; i++) m_Doc.AddTrack(ChannelId.Root(i), Constant(i == 6 ? 1f : 0f));
            m_Compiler.InvalidateAll();
            var q90 = Quaternion.AngleAxis(90f, Vector3.up);
            AddLayer(new LayerProperties("Rot", LayerBlendMode.Override, 0.5f),
                (ChannelId.Root(3), Constant(q90.x)), (ChannelId.Root(4), Constant(q90.y)), (ChannelId.Root(5), Constant(q90.z)), (ChannelId.Root(6), Constant(q90.w)));
            var c = Preview();
            var q = new Quaternion(Eval(c, ChannelId.Root(3), T(30)), Eval(c, ChannelId.Root(4), T(30)), Eval(c, ChannelId.Root(5), T(30)), Eval(c, ChannelId.Root(6), T(30)));
            AreClose(45f, Quaternion.Angle(Quaternion.identity, q), 0.05f);
            AreClose(0f, Quaternion.Angle(Quaternion.AngleAxis(45f, Vector3.up), q), 0.05f);
            AssertConsistent();
        }

        [Test]
        public void Quaternion_Additive_AppliesRotationFromReference()
        {
            for (int i = 3; i < 7; i++) m_Doc.AddTrack(ChannelId.Root(i), Constant(i == 6 ? 1f : 0f));
            m_Compiler.InvalidateAll();
            // レイヤー: 0 秒で単位回転、1 秒で Y 軸 60 度
            var q60 = Quaternion.AngleAxis(60f, Vector3.up);
            var tracks = new (ChannelId, Curve)[4];
            for (int i = 0; i < 4; i++)
            {
                float end = i == 0 ? q60.x : i == 1 ? q60.y : i == 2 ? q60.z : q60.w;
                tracks[i] = (ChannelId.Root(3 + i), AutoCurve(0f, i == 3 ? 1f : 0f, 1f, end));
            }
            AddLayer(new LayerProperties("Add", LayerBlendMode.Additive, 0.5f), tracks);
            var c = Preview();
            var q = new Quaternion(Eval(c, ChannelId.Root(3), T(60)), Eval(c, ChannelId.Root(4), T(60)), Eval(c, ChannelId.Root(5), T(60)), Eval(c, ChannelId.Root(6), T(60)));
            AreClose(30f, Quaternion.Angle(Quaternion.identity, q), 0.05f);
        }

        [Test]
        public void ChannelOnlyInLayer_UsesLayerKeysWhenSingleFullOverride()
        {
            var prop = Pos("Armature/Prop", 'x');
            var curve = AutoCurve(0f, 1f, 1f, 2f);
            AddLayer(new LayerProperties("L", LayerBlendMode.Override), (prop, curve));
            Assert.IsTrue(Preview().TryGetCurve(prop, out var cc));
            Assert.AreEqual(2, cc.Count);
            Assert.AreEqual(curve.Keys[1], cc.Keys[1]);
        }

        [Test]
        public void PreviewMatchesSaveAndExport()
        {
            AddLayer(new LayerProperties("A", LayerBlendMode.Additive, 0.7f), (Arm, AutoCurve(0f, 0f, 0.5f, 0.3f, 1f, 0.1f)));
            AddLayer(new LayerProperties("O", LayerBlendMode.Override, 0.4f, mask: LayerMaskData.Parts(HumanPart.Head)), (Head, AutoCurve(0f, 0.5f, 1f, -0.5f)));
            var preview = Preview();
            var save = m_Compiler.Compile(CompileMode.Save);
            var export = m_Compiler.Compile(CompileMode.Export);
            AssertSameCurves(preview, save, preview.Channels);
            AssertSameCurves(preview, export, preview.Channels);
            Assert.AreEqual(preview.Count, save.Count);
        }

        [Test]
        public void IncrementalCompile_MatchesFull_ThroughEditsUndoRedo()
        {
            Preview();
            int a = AddLayer(new LayerProperties("A", LayerBlendMode.Override, 0.5f), (Arm, Constant(1f)));
            AssertConsistent();
            int b = AddLayer(new LayerProperties("B", LayerBlendMode.Additive), (Head, AutoCurve(0f, 0f, 1f, 0.5f)));
            AssertConsistent();
            Run(LayerOperations.SetWeight(m_Doc, a, 0.9f, "drag"));
            Run(LayerOperations.SetWeight(m_Doc, a, 0.3f, "drag"));
            Assert.AreEqual(3, m_Bus.History.Count, "weight drags should merge into one entry");
            AssertConsistent();
            var values = new ChannelValues();
            values.Set(Arm, 0.6f);
            values.Set(Head, 0.25f);
            Run(LayerOperations.SetLayerKeys(m_Doc, b, values, T(30)));
            AssertConsistent();
            Run(LayerOperations.MoveLayer(m_Doc, b, 0));
            AssertConsistent();
            Run(LayerOperations.SetMode(m_Doc, a, LayerBlendMode.Additive));
            AssertConsistent();
            Run(LayerOperations.RemoveLayer(m_Doc, a));
            AssertConsistent();
            while (m_Bus.CanUndo) { m_Bus.Undo(); AssertConsistent(); }
            Assert.IsNull(m_Doc.GetExtension<LayerSetExtension>(), "undoing the first add removes the extension");
            while (m_Bus.CanRedo) { m_Bus.Redo(); AssertConsistent(); }
            Assert.AreEqual(1, LayerOperations.GetLayers(m_Doc).Count);
        }

        [Test]
        public void Commands_ApplyRevertApply()
        {
            var layer = new AnimationLayer(1, new LayerProperties("L", LayerBlendMode.Override), new[] { new LayerTrack(Arm, Constant(1f)) });
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerStructureCommand.Add(m_Doc, layer));
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerPropertiesCommand.Create(m_Doc, 1, m_Doc.GetExtension<LayerSetExtension>().Find(1).Properties.WithWeight(0.3f).WithSolo(true)));
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerTrackKeysCommand.Create(m_Doc, 1, Head, AutoCurve(0f, 1f, 1f, 0f)));
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerTrackKeysCommand.Create(m_Doc, 1, Arm, null));
            var layer2 = new AnimationLayer(2, new LayerProperties("L2", LayerBlendMode.Additive));
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerStructureCommand.Add(m_Doc, layer2, 0));
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerStructureCommand.Move(m_Doc, 2, 1));
            ModelTestUtil.AssertApplyRevertApply(m_Doc, LayerStructureCommand.Remove(m_Doc, 1));
        }

        [Test]
        public void AddLayer_FirstLayerReportsSessionOnlyNotice()
        {
            var first = LayerOperations.AddLayer(m_Doc, "A");
            CollectionAssert.Contains(first.Notices, LayerOperations.SessionOnlyNoticeKey);
            m_Bus.Execute(first.Command);
            var second = LayerOperations.AddLayer(m_Doc, "B");
            CollectionAssert.DoesNotContain(second.Notices, LayerOperations.SessionOnlyNoticeKey);
            Assert.IsTrue(LayerOperations.HasLayers(m_Doc));
            Assert.IsFalse(LayerOperations.RemoveLayer(m_Doc, 99).Success);
        }

        [Test]
        public void AddLayerFromDocument_CopiesTracks()
        {
            var src = new ClipDocument(Fps, 60) { Name = "Wave" };
            src.AddTrack(Arm, AutoCurve(0f, 0f, 1f, 1f));
            var r = LayerOperations.AddLayerFromDocument(m_Doc, src, null, LayerBlendMode.Additive);
            m_Bus.Execute(r.Command);
            var layer = LayerOperations.GetLayers(m_Doc)[0];
            Assert.AreEqual("Wave", layer.Properties.Name);
            Assert.AreEqual(LayerBlendMode.Additive, layer.Properties.Mode);
            Assert.IsTrue(layer.HasChannel(Arm));
        }

        [Test]
        public void MergeLayers_BakesResultIntoBaseAndRemovesLayers()
        {
            var prop = Pos("Armature/Prop", 'x');
            AddLayer(new LayerProperties("A", LayerBlendMode.Additive, 0.5f), (Arm, AutoCurve(0f, 0f, 1f, 0.4f)));
            AddLayer(new LayerProperties("B", LayerBlendMode.Override, 0.5f), (Head, Constant(1f)), (prop, AutoCurve(0f, 1f, 1f, 3f)));
            var before = Preview();
            var docBefore = m_Doc.Clone();

            var r = MergeLayersOperation.Build(m_Doc);
            Run(r);
            Assert.IsFalse(LayerOperations.HasLayers(m_Doc));
            var after = Preview();
            foreach (var ch in new[] { Arm, Head, prop })
                for (int f = 0; f <= 60; f += 5)
                    AreClose(Eval(before, ch, T(f)), Eval(after, ch, T(f)), 1e-5f, $"{ch} frame {f}");
            Assert.IsTrue(m_Doc.ContainsChannel(prop), "a channel only in a layer becomes a base track");
            AssertConsistent();

            m_Bus.Undo();
            Assert.IsTrue(m_Doc.ContentEquals(docBefore, out var diff), diff);
            AssertConsistent();
        }

        [Test]
        public void MergeLayers_UpToLayer_KeepsUpperLayers()
        {
            int a = AddLayer(new LayerProperties("A", LayerBlendMode.Override, 0.5f), (Arm, Constant(1f)));
            int b = AddLayer(new LayerProperties("B", LayerBlendMode.Override, 0.5f), (Arm, Constant(0f)));
            var before = Preview();
            Run(MergeLayersOperation.Build(m_Doc, a));
            var layers = LayerOperations.GetLayers(m_Doc);
            Assert.AreEqual(1, layers.Count);
            Assert.AreEqual(b, layers[0].Id);
            AreClose(Eval(before, Arm, T(30)), Eval(Preview(), Arm, T(30)), 1e-5f);
            AreClose(0.6f, m_Doc.TryGetTrackByChannel(Arm, out var t) ? t.Curve.Evaluate(T(30)) : float.NaN, 1e-5f);
        }

        [Test]
        public void MergeLayers_SkipsLockedTracks()
        {
            AddLayer(new LayerProperties("A", LayerBlendMode.Override), (Arm, Constant(1f)));
            m_Doc.TryGetTrackByChannel(Arm, out var t);
            m_Doc.SetTrackLocked(t.Id, true);
            var r = MergeLayersOperation.Build(m_Doc);
            CollectionAssert.Contains(r.Warnings, LayerOperations.LockedTrackKey);
        }

        [Test]
        public void Extension_JournalRoundTrip()
        {
            var stepped = new Curve(new[]
            {
                new Key(0f, 1f, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true),
                new Key(0.5f, 2f, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true),
            }) { PostWrapMode = WrapMode.Loop };
            AddLayer(new LayerProperties("Stepped \"quoted\"", LayerBlendMode.Additive, 0.25f, muted: true, solo: false,
                mask: new LayerMaskData(LayerMaskData.Bit(HumanPart.LeftArm) | LayerMaskData.Bit(HumanPart.Body), false, new[] { "A/B" }), additiveReferenceTime: 0.5f),
                (Pos("Armature/Prop", 'y'), stepped), (Arm, AutoCurve(0f, 0f, 0.3f, 0.7f, 1f, -0.2f)));
            AddLayer(new LayerProperties("Second", LayerBlendMode.Override, 1f, solo: true), (Head, Constant(0.5f)));

            var ext = m_Doc.GetExtension<LayerSetExtension>();
            var copy = new LayerSetExtension();
            copy.RestoreFromJson(ext.ToJson(), ext.SchemaVersion);
            Assert.IsTrue(ext.ContentEquals(copy), "direct ToJson/RestoreFromJson");

            var serializer = JournalSerializer.Default;
            var json = serializer.ToJson(JournalConverter.CreateJournal(m_Doc, new ChannelValues(), null, "s"));
            var read = serializer.TryRead(json);
            Assert.IsTrue(read.Success, read.Error);
            var restored = JournalConverter.Restore(read.Journal);
            Assert.IsTrue(restored.Success, restored.Error);
            foreach (var w in restored.Warnings) StringAssert.DoesNotContain(LayerSetExtension.TypeIdValue, w);
            var back = restored.Document.GetExtension<LayerSetExtension>();
            Assert.IsNotNull(back);
            Assert.IsTrue(ext.ContentEquals(back), "journal round trip");
            Assert.IsTrue(float.IsPositiveInfinity(LayerCurve(back.Layers[0], Pos("Armature/Prop", 'y')).Keys[0].OutTangent));
            Assert.AreEqual(WrapMode.Loop, LayerCurve(back.Layers[0], Pos("Armature/Prop", 'y')).PostWrapMode);
            // 拡張の JSON はビット単位で一致する（ドキュメントの比較は拡張を ToJson で比べる）
            Assert.AreEqual(ext.ToJson(), back.ToJson());
        }

        [Test]
        public void Extension_RestoreSkipsBrokenEntries()
        {
            var ext = new LayerSetExtension();
            ext.RestoreFromJson("{\"layers\":[{\"id\":0},{\"id\":3,\"name\":\"ok\",\"weightBits\":1073741824,\"tracks\":[{\"channel\":\"???\"}]},{\"id\":3}]}", 1);
            Assert.AreEqual(1, ext.Count);
            Assert.AreEqual(3, ext.Layers[0].Id);
            Assert.AreEqual(1f, ext.Layers[0].Properties.Weight);
            Assert.AreEqual(0, ext.Layers[0].Tracks.Count);
            Assert.AreEqual(4, ext.NextLayerId);
        }

        [Test]
        public void PoseBlend_BlendsScalarsAndQuaternionsWithMask()
        {
            var current = new ChannelValues();
            current.Set(Arm, 0f);
            current.Set(Head, 0f);
            for (int i = 3; i < 7; i++) current.Set(ChannelId.Root(i), i == 6 ? 1f : 0f);
            var other = new ChannelValues();
            other.Set(Arm, 1f);
            other.Set(Head, 1f);
            var q = Quaternion.AngleAxis(90f, Vector3.right);
            other.Set(ChannelId.Root(3), q.x);
            other.Set(ChannelId.Root(4), q.y);
            other.Set(ChannelId.Root(5), q.z);
            other.Set(ChannelId.Root(6), q.w);

            var mask = LayerMaskData.Parts(HumanPart.LeftArm, HumanPart.Root);
            var r = PoseBlend.Blend(current, other, 0.5f, mask);
            AreClose(0.5f, r[Arm], 1e-6f);
            AreClose(0f, r[Head], 1e-6f);
            var rq = new Quaternion(r[ChannelId.Root(3)], r[ChannelId.Root(4)], r[ChannelId.Root(5)], r[ChannelId.Root(6)]);
            AreClose(45f, Quaternion.Angle(Quaternion.identity, rq), 0.05f);
        }
    }
}
