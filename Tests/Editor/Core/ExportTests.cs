using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Export;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    public class ExportProfileTests
    {
        /// <summary>腕の Muscle、指の Muscle、Generic（位置と BlendShape）とイベントを持つクリップ。</summary>
        private static CompiledClip MixedClip(bool withFinger = true, bool withGeneric = true, bool withArm = true)
        {
            var doc = new ClipDocument(60f, 60);
            if (withArm) doc.AddTrack(ArmMuscle, AutoCurve(0f, 0f, 1f, 0.5f));
            if (withFinger) doc.AddTrack(FingerMuscle, AutoCurve(0f, 0f, 1f, 1f));
            if (withGeneric)
            {
                doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 0f, 1f, 1f));
                doc.AddTrack(BlendShape("Body", "Smile"), AutoCurve(0f, 0f, 1f, 100f));
            }
            doc.SetEvents(new[] { new AnimationEventData { time = 0.5f, functionName = "OnHit" } });
            return DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Export);
        }

        private static List<ValidationIssue> Errors(IEnumerable<ValidationIssue> issues) => issues.Where(i => i.IsError).ToList();

        [Test]
        public void Action_GenericChannelsAreForeignErrors()
        {
            var profile = new ActionExportProfile();
            var issues = profile.Validate(MixedClip(), new ExportOptions()).ToList();
            var errors = Errors(issues);
            Assert.AreEqual(2, errors.Count, string.Join("\n", issues));
            Assert.IsTrue(errors.All(e => e.Code == ExportProfileBase.ForeignCode));
            CollectionAssert.AreEquivalent(new[] { Pos("Prop", 'x'), BlendShape("Body", "Smile") }, errors.Select(e => e.Channel));
        }

        [Test]
        public void Action_ExcludeForeign_DowngradesToInfoAndPlansHumanoidOnly()
        {
            var profile = new ActionExportProfile();
            var clip = MixedClip();
            var options = new ExportOptions { ExcludeForeign = true };
            var issues = profile.Validate(clip, options).ToList();
            Assert.IsEmpty(Errors(issues));
            Assert.AreEqual(2, issues.Count(i => i.Severity == ValidationSeverity.Info && i.Code == ExportProfileBase.ForeignCode));

            var targets = profile.Plan(clip, options).ToList();
            Assert.AreEqual(1, targets.Count);
            Assert.AreEqual("_Action", targets[0].Suffix);
            Assert.IsTrue(targets[0].IncludeEvents);
            CollectionAssert.AreEquivalent(new[] { ArmMuscle, FingerMuscle }, targets[0].Channels);
        }

        [Test]
        public void Fx_MuscleIsForeign_GenericIsIncluded()
        {
            var profile = new FxExportProfile();
            var clip = MixedClip();
            var errors = Errors(profile.Validate(clip, new ExportOptions()));
            CollectionAssert.AreEquivalent(new[] { ArmMuscle, FingerMuscle }, errors.Select(e => e.Channel));
            var target = profile.Plan(clip, new ExportOptions()).Single();
            CollectionAssert.AreEquivalent(new[] { Pos("Prop", 'x'), BlendShape("Body", "Smile") }, target.Channels);
            Assert.IsTrue(target.IncludeObjectReferences);
        }

        [Test]
        public void Gesture_FingersOnly_OtherHumanoidIsForeign_GenericWarns()
        {
            var profile = new GestureExportProfile();
            var clip = MixedClip();
            var issues = profile.Validate(clip, new ExportOptions()).ToList();
            var errors = Errors(issues);
            Assert.AreEqual(1, errors.Count, string.Join("\n", issues));
            Assert.AreEqual(ArmMuscle, errors[0].Channel);
            Assert.AreEqual(2, issues.Count(i => i.Code == GestureExportProfile.GenericIgnoredCode && i.Severity == ValidationSeverity.Warning));
            var target = profile.Plan(clip, new ExportOptions()).Single();
            CollectionAssert.AreEqual(new[] { FingerMuscle }, target.Channels);
            Assert.IsFalse(target.IncludeEvents);
        }

        [Test]
        public void Split_PlansActionAndFx_WithoutErrors()
        {
            var profile = new SplitExportProfile();
            var clip = MixedClip();
            Assert.IsEmpty(Errors(profile.Validate(clip, new ExportOptions())));
            var targets = profile.Plan(clip, new ExportOptions()).ToList();
            Assert.AreEqual(2, targets.Count);
            var action = targets.Single(t => t.Role == "action");
            var fx = targets.Single(t => t.Role == "fx");
            CollectionAssert.AreEquivalent(new[] { ArmMuscle, FingerMuscle }, action.Channels);
            CollectionAssert.AreEquivalent(new[] { Pos("Prop", 'x'), BlendShape("Body", "Smile") }, fx.Channels);
            Assert.IsTrue(action.IncludeEvents);
            Assert.IsFalse(fx.IncludeEvents, "events go to the action clip only");
        }

        [Test]
        public void Split_GenericOnly_PutsEventsIntoFx()
        {
            var targets = new SplitExportProfile().Plan(MixedClip(withFinger: false, withArm: false), new ExportOptions()).ToList();
            Assert.AreEqual(1, targets.Count);
            Assert.AreEqual("fx", targets[0].Role);
            Assert.IsTrue(targets[0].IncludeEvents);
        }

        [Test]
        public void EmptyResult_Warns()
        {
            var issues = new FxExportProfile().Validate(MixedClip(withGeneric: false), new ExportOptions { ExcludeForeign = true }).ToList();
            Assert.IsTrue(issues.Any(i => i.Code == ExportProfileBase.EmptyCode && i.Severity == ValidationSeverity.Warning));
        }

        [Test]
        public void BuiltInProfiles_AreRegistered()
        {
            var ids = ExportService.Profiles.Select(p => p.Id).ToList();
            CollectionAssert.IsSubsetOf(new[] { ActionExportProfile.ProfileId, GestureExportProfile.ProfileId, FxExportProfile.ProfileId, SplitExportProfile.ProfileId }, ids);
            Assert.IsInstanceOf<FxExportProfile>(ExportService.FindProfile(FxExportProfile.ProfileId));
        }

        [Test]
        public void ChangedPropertyList_GroupsByCategory()
        {
            var list = ChangedPropertyList.Build(MixedClip());
            Assert.AreEqual(4, list.Count);
            var groups = ChangedPropertyList.Group(list);
            Assert.AreEqual(2, groups[BindingCategory.Muscle].Count);
            Assert.AreEqual(1, groups[BindingCategory.Transform].Count);
            Assert.AreEqual(1, groups[BindingCategory.BlendShape].Count);
            Assert.AreEqual("Prop", groups[BindingCategory.Transform][0].Path);
            Assert.AreEqual("m_LocalPosition.x", groups[BindingCategory.Transform][0].PropertyName);
            var text = ChangedPropertyList.ToText(MixedClip());
            StringAssert.Contains("blendShape.Smile", text);
            StringAssert.Contains("Left Arm Down-Up", text);
        }
    }

    public class ExportServiceTests : CoreTestBase
    {
        private ExportRequest Request(CompiledClip compiled, IExportProfile profile, bool? overwrite = null) => new ExportRequest
        {
            Compiled = compiled,
            Profile = profile,
            Folder = TempAssetFolder + "/Export",
            BaseName = "Wave",
            Options = new ExportOptions(),
            Overwrite = overwrite,
            SessionId = "export-test",
            Backup = new BackupService(Path.Combine(TempDir, "Backups"), new ManualTimeSource()),
        };

        private static CompiledClip SplitClip()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(ArmMuscle, AutoCurve(0f, 0f, 1f, 0.5f));
            doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 0f, 1f, 1f));
            doc.SetEvents(new[] { new AnimationEventData { time = 0.25f, functionName = "OnHit" } });
            return DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Export);
        }

        [Test]
        public void Export_Split_WritesTwoClipsWithTheirChannels()
        {
            EnsureTempAssetFolder();
            var result = ExportService.Export(Request(SplitClip(), new SplitExportProfile()));
            Assert.IsTrue(result.Success, result.ErrorKey + "\n" + string.Join("\n", result.Issues));
            Assert.AreEqual(2, result.WrittenPaths.Count);

            var action = AssetDatabase.LoadAssetAtPath<AnimationClip>(TempAssetFolder + "/Export/Wave_Action.anim");
            var fx = AssetDatabase.LoadAssetAtPath<AnimationClip>(TempAssetFolder + "/Export/Wave_FX.anim");
            Assert.IsNotNull(action);
            Assert.IsNotNull(fx);
            Assert.AreEqual(1, AnimationUtility.GetCurveBindings(action).Length);
            Assert.AreEqual("Left Arm Down-Up", AnimationUtility.GetCurveBindings(action)[0].propertyName);
            Assert.AreEqual(1, AnimationUtility.GetAnimationEvents(action).Length);
            Assert.AreEqual(1, AnimationUtility.GetCurveBindings(fx).Length);
            Assert.AreEqual("Prop", AnimationUtility.GetCurveBindings(fx)[0].path);
            Assert.AreEqual(0, AnimationUtility.GetAnimationEvents(fx).Length);
        }

        [Test]
        public void Export_ValidationError_WritesNothing()
        {
            EnsureTempAssetFolder();
            var result = ExportService.Export(Request(SplitClip(), new ActionExportProfile()));
            Assert.IsFalse(result.Success);
            Assert.AreEqual("export.validationFailed", result.ErrorKey);
            Assert.IsEmpty(result.WrittenPaths);
            Assert.IsFalse(AssetDatabase.IsValidFolder(TempAssetFolder + "/Export"));
        }

        [Test]
        public void Export_ProtectedTarget_IsRefused()
        {
            EnsureTempAssetFolder();
            var request = Request(SplitClip(), new FxExportProfile { });
            request.Options.ExcludeForeign = true;
            request.ProtectedAssetPath = TempAssetFolder + "/Export/Wave_FX.anim";
            var result = ExportService.Export(request);
            Assert.IsFalse(result.Success);
            Assert.AreEqual("export.wouldOverwriteTarget", result.ErrorKey);
        }

        [Test]
        public void Export_Overwrite_KeepsGuidAndBacksUp()
        {
            EnsureTempAssetFolder();
            var request = Request(SplitClip(), new FxExportProfile(), overwrite: true);
            request.Options.ExcludeForeign = true;
            Assert.IsTrue(ExportService.Export(request).Success);
            var path = TempAssetFolder + "/Export/Wave_FX.anim";
            var guid = AssetDatabase.AssetPathToGUID(path);
            Assert.IsFalse(string.IsNullOrEmpty(guid));

            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(BlendShape("Body", "Smile"), AutoCurve(0f, 0f, 1f, 100f));
            var second = Request(DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Export), new FxExportProfile(), overwrite: true);
            second.Backup = request.Backup;
            var result = ExportService.Export(second);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.AreEqual(path, result.WrittenPaths.Single());
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path), "GUID is kept on overwrite");
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            var bindings = AnimationUtility.GetCurveBindings(clip);
            Assert.AreEqual(1, bindings.Length);
            Assert.AreEqual("blendShape.Smile", bindings[0].propertyName);

            var backups = request.Backup.List(guid);
            Assert.AreEqual(1, backups.Count);
            Assert.AreEqual(BackupReason.ExportOverwrite, backups[0].Reason);
        }

        [Test]
        public void Export_NoOverwrite_CreatesUniquePath()
        {
            EnsureTempAssetFolder();
            var first = Request(SplitClip(), new FxExportProfile(), overwrite: false);
            first.Options.ExcludeForeign = true;
            Assert.IsTrue(ExportService.Export(first).Success);
            var second = Request(SplitClip(), new FxExportProfile(), overwrite: false);
            second.Options.ExcludeForeign = true;
            var result = ExportService.Export(second);
            Assert.IsTrue(result.Success);
            Assert.AreNotEqual(TempAssetFolder + "/Export/Wave_FX.anim", result.WrittenPaths.Single());
        }

        [Test]
        public void ResetClip_UsesInitialValues_SkipsUnknownAndHumanoid()
        {
            var avatar = CreateGenericAvatar();
            var snapshot = InitialValueSnapshot.Capture(avatar.Root);

            // セッション中に値を変えても、リセット用クリップは記録した初期値を使う
            avatar.Prop.localPosition = new Vector3(9f, 9f, 9f);
            avatar.Body.SetBlendShapeWeight(0, 77f);

            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(ArmMuscle, AutoCurve(0f, 0f, 1f, 1f));
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'y'), AutoCurve(0f, 3f, 1f, 4f));
            doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 0f, 1f, 100f));
            doc.AddTrack(Active(GenericAvatar.AccessoryPath), AutoCurve(0f, 0f, 1f, 0f));
            doc.AddTrack(Pos("Missing", 'x'), AutoCurve(0f, 0f, 1f, 1f));
            var compiled = DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Export);

            var result = ResetClipBuilder.Build(compiled, snapshot, "Reset");
            Track(result.Clip);
            CollectionAssert.AreEquivalent(new[] { Pos(GenericAvatar.PropPath, 'y'), BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), Active(GenericAvatar.AccessoryPath) }, result.Written);
            CollectionAssert.AreEqual(new[] { Pos("Missing", 'x') }, result.Skipped);

            var clip = result.Clip;
            Assert.AreEqual(3, AnimationUtility.GetCurveBindings(clip).Length, "humanoid channels are not reset");
            var y = AnimationUtility.GetEditorCurve(clip, FloatBinding(Pos(GenericAvatar.PropPath, 'y')));
            Assert.AreEqual(GenericAvatar.PropInitialPosition.y, y.Evaluate(0f), 1e-6f);
            Assert.AreEqual(GenericAvatar.PropInitialPosition.y, y.Evaluate(1f / 60f), 1e-6f);
            var smile = AnimationUtility.GetEditorCurve(clip, FloatBinding(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName)));
            Assert.AreEqual(GenericAvatar.SmileInitial, smile[0].value, 1e-4f);
            var active = AnimationUtility.GetEditorCurve(clip, FloatBinding(Active(GenericAvatar.AccessoryPath)));
            Assert.AreEqual(1f, active[0].value, 1e-6f);
            Assert.AreEqual(AnimationUtility.TangentMode.Constant, AnimationUtility.GetKeyRightTangentMode(active, 0));
        }
    }
}
