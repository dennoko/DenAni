using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Editor.Features;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Editor.Features.VrcChecks;
using Dennokoworks.DenAni.Editor.Features.VrcLink;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Features.FeatureTestUtil;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>IM9（ループ・エモートの検査、手の形、パラメータの表示）と IM11（編集対象のレイヤー、ポーズブレンド、平坦化の確認）のロジック。</summary>
    public class VrcLinkTests
    {
        private static readonly ChannelId Arm = MuscleOf(HumanPart.LeftArm);

        [SetUp]
        public void SetUp() => FeaturesL10n.RegisterAll();

        private static CompiledClip Compile(ClipDocument doc) =>
            DocumentCompiler.CreateDefault(doc, new IBakeStage[] { new LayerFlattenStage() }).Compile(CompileMode.Preview);

        [Test]
        public void LoopChecks_FindsFirstLastMismatch_AndIgnoresRootPlane()
        {
            var doc = new ClipDocument(Fps, 60);
            doc.AddTrack(Arm, AutoCurve(0f, 0f, 1f, 0.5f));
            doc.AddTrack(ChannelId.Root(PoseComponent.TX), AutoCurve(0f, 0f, 1f, 3f));
            doc.SetSettings(new ClipSettingsData { loopTime = true });
            var report = LoopChecks.Analyze(Compile(doc));
            Assert.IsTrue(report.LoopTime);
            Assert.AreEqual(1, report.Mismatches.Count, "RootT X drift is not a mismatch");
            Assert.AreEqual(Arm, report.Worst.Channel);

            var ctx = new ValidationContextHelper(Compile(doc));
            var issues = new LoopEndValidator().Validate(ctx.Context).ToList();
            Assert.IsTrue(issues.Any(i => i.Code == LoopChecks.MismatchCode && i.Channel == Arm));
            Assert.IsTrue(issues.All(i => L10n.Contains(i.MessageKey)));
        }

        [Test]
        public void LoopChecks_LooksLikeLoop_WhenFirstEqualsLast_AndLoopTimeOff()
        {
            var doc = new ClipDocument(Fps, 60);
            doc.AddTrack(Arm, AutoCurve(0f, 0f, 0.5f, 0.6f, 1f, 0f));
            var report = LoopChecks.Analyze(Compile(doc));
            Assert.IsTrue(report.LooksLikeLoop);
            Assert.AreEqual(0, report.Mismatches.Count);
        }

        [Test]
        public void EmoteChecks_Hips_AndReferencePose()
        {
            var doc = new ClipDocument(Fps, 60);
            doc.AddTrack(ChannelId.Root(PoseComponent.TX), AutoCurve(0f, 0f, 1f, 1f));
            doc.AddTrack(Arm, AutoCurve(0f, 0.5f, 1f, 0.5f));
            var compiled = Compile(doc);
            var report = EmoteChecks.Analyze(compiled);
            Assert.Greater(report.HipsHorizontal, 0.9f);
            Assert.IsFalse(report.FootChecked, "no IK goal curves");
            var issues = EmoteCheckIssues.Build(report, "t");
            Assert.IsTrue(issues.Any(i => i.Code == EmoteChecks.HipsCode));

            var reference = new ChannelValues();
            reference.Set(Arm, 0f);
            var withRef = EmoteChecks.Analyze(compiled, new EmoteCheckOptions { ReferencePose = reference });
            Assert.IsTrue(withRef.UsedReference);
            Assert.AreEqual(1, withRef.StartMismatches.Count);
            Assert.AreEqual(1, withRef.EndMismatches.Count);
        }

        [Test]
        public void EmoteChecks_FootSlide_WhenGroundedFootTravels()
        {
            var doc = new ClipDocument(Fps, 60);
            // 左足: 高さは常に 0（接地）で、X が 0 → 0.5 へ動く
            doc.AddTrack(ChannelId.IkGoal(0, PoseComponent.TX), AutoCurve(0f, 0f, 1f, 0.5f));
            doc.AddTrack(ChannelId.IkGoal(0, PoseComponent.TY), Constant(0f));
            doc.AddTrack(ChannelId.IkGoal(0, PoseComponent.TZ), Constant(0f));
            var report = EmoteChecks.Analyze(Compile(doc));
            Assert.IsTrue(report.FootChecked);
            Assert.AreEqual(1, report.FootSlides.Count);
            Assert.AreEqual(0, report.FootSlides[0].Goal);
            Assert.AreEqual(0.5f, report.FootSlides[0].Distance, 0.01f);
        }

        [Test]
        public void GesturePresets_HaveFingerValues_ForAllEightGestures()
        {
            foreach (var g in GesturePresets.All)
            {
                var left = GesturePresets.GetValues(g, true);
                var right = GesturePresets.GetValues(g, false);
                Assert.AreEqual(20, left.Count, g.ToString());
                Assert.AreEqual(20, right.Count, g.ToString());
                Assert.IsTrue(L10n.Contains("features.vrcExpression.gesture." + g), g.ToString());
            }
            Assert.AreEqual(8, GesturePresets.All.Length);
            Assert.AreEqual(20, GesturePresets.GetValues(VrcGesture.Fist, null).Count, "a null hand is skipped");
            // Fist と HandOpen では人差し指の 1 Stretched が違う
            Assert.AreNotEqual(GesturePresets.Value(VrcGesture.Fist, 1, 0), GesturePresets.Value(VrcGesture.HandOpen, 1, 0));
        }

        [Test]
        public void ParameterUsage_FindsConditionsAndStateParameters()
        {
            var clip = new AnimationClip { name = "Wave" };
            var controller = new AnimatorController();
            controller.AddParameter("Wave", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddLayer("Action");
            var machine = controller.layers[0].stateMachine;
            var idle = machine.AddState("Idle");
            var wave = machine.AddState("Wave");
            wave.motion = clip;
            wave.speedParameterActive = true;
            wave.speedParameter = "Speed";
            var tr = idle.AddTransition(wave);
            tr.AddCondition(AnimatorConditionMode.If, 0f, "Wave");
            tr.AddCondition(AnimatorConditionMode.Greater, 0.5f, "GestureLeftWeight");

            var declared = new[] { new ExpressionParameterInfo("Wave", "Bool", true, true, 0f) };
            var usages = ParameterUsageFinder.Find(controller, clip, declared);
            CollectionAssert.AreEquivalent(new[] { "GestureLeftWeight", "Speed", "Wave" }, usages.Select(u => u.Name).ToArray());
            Assert.IsTrue(usages.First(u => u.Name == "GestureLeftWeight").IsBuiltIn);
            Assert.IsTrue(usages.First(u => u.Name == "Wave").InExpressionParameters.Value);
            Assert.IsFalse(usages.First(u => u.Name == "Speed").InExpressionParameters.Value);
            Assert.IsNotEmpty(ParameterUsageFinder.FormatMemo(usages, L10n.Get));
            Object.DestroyImmediate(controller);
            Object.DestroyImmediate(clip);
        }

        [Test]
        public void ControllerAssignment_RequiresAnAssetClip_AndReportsErrors()
        {
            var clip = new AnimationClip { name = "NotAnAsset" };
            var controller = new AnimatorController();
            controller.AddLayer("FX");
            Assert.AreEqual(ControllerAssignment.NoControllerKey, ControllerAssignment.AddState(null, 0, clip).ErrorKey);
            Assert.AreEqual(ControllerAssignment.NoClipKey, ControllerAssignment.AddState(controller, 0, null).ErrorKey);
            Assert.AreEqual(ControllerAssignment.ClipNotAssetKey, ControllerAssignment.AddState(controller, 0, clip).ErrorKey);
            Assert.AreEqual(1, ControllerAssignment.ListLayers(controller).Count);
            Assert.AreEqual(0, ControllerAssignment.ListStates(controller, 0).Count);
            Object.DestroyImmediate(controller);
            Object.DestroyImmediate(clip);
        }

        [Test]
        public void LayerStatus_ExplainsWhyALayerDoesNotContribute()
        {
            var doc = new ClipDocument(Fps, 60);
            doc.AddTrack(Arm, Constant(0f));
            var bus = Bus(doc);
            Assert.IsTrue(bus.Execute(LayerOperations.AddLayer(doc, "A").Command));
            Assert.IsTrue(bus.Execute(LayerOperations.AddLayer(doc, "B").Command));
            var ext = doc.GetExtension<LayerSetExtension>();
            Assert.AreEqual(LayerStatusKind.Active, LayerStatus.KindOf(ext, ext.Layers[0]));
            Assert.IsTrue(bus.Execute(LayerOperations.SetSolo(doc, ext.Layers[1].Id, true).Command));
            ext = doc.GetExtension<LayerSetExtension>();
            Assert.AreEqual(LayerStatusKind.SoloElsewhere, LayerStatus.KindOf(ext, ext.Layers[0]));
            Assert.AreEqual(LayerStatusKind.Active, LayerStatus.KindOf(ext, ext.Layers[1]));
            Assert.AreEqual(1, LayerStatus.CountActive(ext));
            Assert.IsTrue(bus.Execute(LayerOperations.SetMuted(doc, ext.Layers[1].Id, true).Command));
            ext = doc.GetExtension<LayerSetExtension>();
            Assert.AreEqual(LayerStatusKind.Muted, LayerStatus.KindOf(ext, ext.Layers[1]));
        }

        [Test]
        public void FlattenPreview_CountsKeysAndSuggestsReduction()
        {
            var doc = new ClipDocument(Fps, 60);
            doc.AddTrack(Arm, Constant(0f));
            var bus = Bus(doc);
            // 直線上に密にキーのあるレイヤー（キー削減で大きく減る）
            var curve = Sampled(30, f => f);
            var tracks = new List<LayerTrack> { new LayerTrack(Arm, curve) };
            Assert.IsTrue(bus.Execute(LayerOperations.AddLayer(doc, new LayerProperties("A", LayerBlendMode.Override), tracks).Command));
            var compiled = Compile(doc);
            var r = LayerFlattenPreview.Compute(doc, compiled);
            Assert.AreEqual(1, r.Channels.Count);
            Assert.AreEqual(2, r.KeysBefore);
            Assert.Greater(r.KeysAfter, r.KeysBefore);
            Assert.Greater(r.Increase, 0);
            Assert.LessOrEqual(r.KeysAfterReduction, r.KeysAfter);
            Assert.AreEqual(0, LayerFlattenPreview.Compute(new ClipDocument(Fps, 60), compiled).Channels.Count, "no layers");
        }

        [Test]
        public void PoseBlendPreview_DoesNotAccumulate_AndCancelRestores()
        {
            var avatar = Dennokoworks.DenAni.Tests.Shared.TestAvatarFactory.CreateTPose();
            try
            {
                var doc = new ClipDocument(Fps, 60);
                doc.AddTrack(Arm, Constant(0f));
                var session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
                var other = new ChannelValues();
                other.Set(Arm, 1f);
                var preview = new PoseBlendPreview();
                preview.Begin(session, other, LayerMaskData.All);
                Assert.IsTrue(preview.Update(session, 0.5f));
                Assert.IsTrue(session.Overrides.TryGetOverride(Arm, out float v1));
                Assert.AreEqual(0.5f, v1, 1e-4f);
                Assert.IsTrue(preview.Update(session, 0.5f));
                Assert.IsTrue(session.Overrides.TryGetOverride(Arm, out float v2));
                Assert.AreEqual(0.5f, v2, 1e-4f, "re-applying the same weight does not accumulate");
                Assert.IsTrue(preview.Update(session, 1f));
                Assert.IsTrue(session.Overrides.TryGetOverride(Arm, out float v3));
                Assert.AreEqual(1f, v3, 1e-4f);
                preview.Cancel(session);
                Assert.IsFalse(preview.IsActive);
                Assert.IsFalse(session.Overrides.TryGetOverride(Arm, out _), "cancel removes the pending value");
            }
            finally { Object.DestroyImmediate(avatar.Root); }
        }

        [Test]
        public void EditLayerTarget_ReadsAndWritesLayerTracks_AndFallsBackToBase()
        {
            var avatar = Dennokoworks.DenAni.Tests.Shared.TestAvatarFactory.CreateTPose();
            try
            {
                var doc = new ClipDocument(Fps, 60);
                doc.AddTrack(Arm, Constant(0.2f));
                var session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
                Assert.IsTrue(FeatureOperations.Run(session, LayerOperations.AddLayer(session.Document, new LayerProperties("L", LayerBlendMode.Override),
                    new[] { new LayerTrack(Arm, Constant(0.8f)) })));
                var target = EditLayerTargets.Get(session);
                Assert.IsNotNull(target);
                Assert.AreSame(target, EditLayerTargets.Get(session));
                int changes = 0;
                target.Changed += () => changes++;
                Assert.IsTrue(target.IsBase);
                Assert.IsTrue(target.TryGetCurve(Arm, out var baseCurve));
                Assert.AreEqual(0.2f, baseCurve.Evaluate(0.5f), 1e-4f);

                int id = target.Layers[0].Id;
                target.SetActiveLayer(id);
                Assert.AreEqual(id, target.ActiveLayerId);
                Assert.IsTrue(target.TryGetCurve(Arm, out var layerCurve));
                Assert.AreEqual(0.8f, layerCurve.Evaluate(0.5f), 1e-4f);
                CollectionAssert.AreEquivalent(new[] { Arm, EditLayerTargets.WeightChannel }, target.GetChannels().ToArray(), "the layer's tracks and its weight");

                var values = new ChannelValues();
                values.Set(Arm, 0.4f);
                var r = target.SetKeys(values, 0.5f);
                Assert.IsTrue(Dennokoworks.DenAni.Editor.Core.Operations.OperationRunner.Run(session, r));
                Assert.IsTrue(target.TryGetCurve(Arm, out layerCurve));
                Assert.AreEqual(0.4f, layerCurve.Evaluate(0.5f), 1e-4f);
                Assert.IsTrue(session.Document.TryGetTrackByChannel(Arm, out var baseTrack));
                Assert.AreEqual(0.2f, baseTrack.Curve.Evaluate(0.5f), 1e-4f, "the base track is untouched");

                Assert.IsTrue(FeatureOperations.Run(session, LayerOperations.RemoveLayer(session.Document, id)));
                Assert.IsTrue(target.IsBase, "removing the active layer falls back to the base layer");
                Assert.Greater(changes, 0);
            }
            finally { Object.DestroyImmediate(avatar.Root); }
        }

        [Test]
        public void Strings_HaveJaAndEn_WithMatchingPlaceholders()
        {
            foreach (var key in L10n.Keys.Where(k => k.StartsWith("vrcLink.") || k.StartsWith("features.vrcLink.") || k.StartsWith("features.vrcExpression.") ||
                                                    k.StartsWith("clipcheck.") || k.StartsWith("vrc.assign.") || k.StartsWith("vrc.param.") || k.StartsWith("features.poseBlend") ||
                                                    k.StartsWith("layers.status.")))
            {
                Assert.IsTrue(L10n.TryGetEntry(key, out var ja, out var en), key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(ja) || string.IsNullOrWhiteSpace(en), key);
                Assert.AreEqual(Placeholders(ja), Placeholders(en), key);
            }
        }

        private static int Placeholders(string s)
        {
            int n = 0;
            for (int i = 0; i < 10; i++) if (s.Contains("{" + i)) n++;
            return n;
        }

        private sealed class ValidationContextHelper
        {
            public ValidationContextHelper(CompiledClip compiled)
            {
                Context = new Dennokoworks.DenAni.Editor.Core.Extensibility.ValidationContext(Dennokoworks.DenAni.Editor.Core.Extensibility.ValidationStage.Save) { Compiled = compiled };
            }

            public Dennokoworks.DenAni.Editor.Core.Extensibility.ValidationContext Context { get; }
        }
    }
}
