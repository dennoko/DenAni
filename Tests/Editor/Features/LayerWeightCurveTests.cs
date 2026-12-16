using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using NUnit.Framework;
using static Dennokoworks.DenAni.Tests.Features.FeatureTestUtil;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>IM11 の仕上げ: 時間で変わるウェイト、イーズ付きキーのレイヤー合成、仮想のウェイトチャンネル。</summary>
    public class LayerWeightCurveTests
    {
        private static readonly ChannelId Arm = MuscleOf(HumanPart.LeftArm);

        private ClipDocument m_Doc;
        private DocumentCompiler m_Compiler;
        private CommandBus m_Bus;

        [SetUp]
        public void SetUp()
        {
            m_Doc = new ClipDocument(Fps, 60) { Name = "Base" };
            m_Doc.AddTrack(Arm, Constant(0.2f));
            m_Compiler = DocumentCompiler.CreateDefault(m_Doc, new IBakeStage[] { new LayerFlattenStage() });
            m_Bus = Bus(m_Doc, m_Compiler);
        }

        private int AddLayer(LayerProperties props, ChannelId ch, Curve curve)
        {
            var r = LayerOperations.AddLayer(m_Doc, props, new[] { new LayerTrack(ch, curve) });
            Assert.IsTrue(r.Success && r.HasCommand, r.ToString());
            Assert.IsTrue(m_Bus.Execute(r.Command));
            var layers = LayerOperations.GetLayers(m_Doc);
            return layers[layers.Count - 1].Id;
        }

        [Test]
        public void WeightCurve_BlendsOverTime()
        {
            var weight = AutoCurve(0f, 0f, 1f, 1f);
            AddLayer(new LayerProperties("L", LayerBlendMode.Override, 1f, false, false, null, 0f, weight), Arm, Constant(0.8f));
            var c = m_Compiler.Compile(CompileMode.Preview);
            AreClose(0.2f, Eval(c, Arm, T(0)), 1e-4f, "weight 0 at the start");
            AreClose(0.5f, Eval(c, Arm, T(30)), 1e-3f, "weight 0.5 at the middle");
            AreClose(0.8f, Eval(c, Arm, T(60)), 1e-4f, "weight 1 at the end");
        }

        [Test]
        public void WeightCurve_AllZero_IsNotEffective()
        {
            var weight = AutoCurve(0f, 0f, 1f, 0f);
            AddLayer(new LayerProperties("L", LayerBlendMode.Override, 1f, false, false, null, 0f, weight), Arm, Constant(0.8f));
            var ext = m_Doc.GetExtension<LayerSetExtension>();
            Assert.IsFalse(ext.IsEffective(ext.Layers[0]));
            Assert.AreEqual(LayerStatusKind.ZeroWeight, LayerStatus.KindOf(ext, ext.Layers[0]));
        }

        [Test]
        public void WeightCurve_SurvivesJsonAndCommands()
        {
            var weight = AutoCurve(0f, 0.25f, 1f, 0.75f);
            int id = AddLayer(new LayerProperties("L", LayerBlendMode.Override, 1f, false, false, null, 0f, weight), Arm, Constant(0.8f));
            var ext = m_Doc.GetExtension<LayerSetExtension>();
            var copy = new LayerSetExtension();
            copy.RestoreFromJson(ext.ToJson(), ext.SchemaVersion);
            Assert.IsTrue(ext.ContentEquals(copy));
            Assert.IsTrue(copy.Layers[0].Properties.HasWeightCurve);

            // 設定の変更（ウェイトのカーブの解除）は 1 件のコマンドで、取り消せる
            var clear = LayerOperations.SetProperties(m_Doc, id, p => p.WithWeightCurve(null));
            Assert.IsTrue(clear.Success && clear.HasCommand);
            Assert.IsTrue(m_Bus.Execute(clear.Command));
            Assert.IsFalse(m_Doc.GetExtension<LayerSetExtension>().Find(id).Properties.HasWeightCurve);
            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Doc.GetExtension<LayerSetExtension>().Find(id).Properties.HasWeightCurve);
        }

        [Test]
        public void OldJson_WithoutWeightCurve_Restores()
        {
            int id = AddLayer(new LayerProperties("L", LayerBlendMode.Override, 0.5f), Arm, Constant(0.8f));
            var ext = m_Doc.GetExtension<LayerSetExtension>();
            var copy = new LayerSetExtension();
            copy.RestoreFromJson(ext.ToJson(), ext.SchemaVersion);
            Assert.IsFalse(copy.Find(id).Properties.HasWeightCurve);
            Assert.AreEqual(0.5f, copy.Find(id).Properties.Weight);
        }

        [Test]
        public void Ease_OnLayerKeys_IsHonoredByFlatten()
        {
            // 区間の途中でベース（0.2）と層の値（ease 付き）が一致する: 層は Override でウェイト 1 なので、合成結果 = 層の評価値（ease 込み）
            var k0 = new Key(0f, 0f, 1f, 1f) { Ease = new KeyEase(EaseKind.CubicBezier, 0.9f, 0f, 1f, 0.5f) };
            var k1 = new Key(1f, 1f, 1f, 1f);
            var curve = new Curve(new[] { k0, k1 });
            AddLayer(new LayerProperties("L", LayerBlendMode.Override), Arm, curve);
            var c = m_Compiler.Compile(CompileMode.Preview);
            for (int f = 0; f <= 60; f += 10)
                AreClose(CurveEvaluator.Evaluate(curve, T(f)), Eval(c, Arm, T(f)), 1e-3f, "frame " + f);
            // 保存モードでも同じ見た目（ease は焼かれて .anim の接線表現になる）
            var save = m_Compiler.Compile(CompileMode.Save);
            for (int f = 0; f <= 60; f += 10)
                AreClose(CurveEvaluator.Evaluate(curve, T(f)), Eval(save, Arm, T(f)), 0.02f, "save frame " + f);
        }

        [Test]
        public void WeightChannel_IsStableAndPartOfTheEditContract()
        {
            Assert.IsTrue(EditLayerTargets.IsWeightChannel(EditLayerTargets.WeightChannel));
            Assert.IsFalse(EditLayerTargets.IsWeightChannel(Arm));
            Assert.IsTrue(ChannelId.TryParse(EditLayerTargets.WeightChannel.ToStableString(), out var parsed));
            Assert.AreEqual(EditLayerTargets.WeightChannel, parsed);
        }
    }
}
