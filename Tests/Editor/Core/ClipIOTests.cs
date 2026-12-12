using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    public class BindingClassifierTests
    {
        [Test]
        public void Categorize_KnownKinds()
        {
            Assert.AreEqual(BindingCategory.Muscle, BindingClassifier.Categorize(ArmMuscle));
            Assert.AreEqual(BindingCategory.Root, BindingClassifier.Categorize(ChannelId.Root(PoseComponent.TY)));
            Assert.AreEqual(BindingCategory.IkGoal, BindingClassifier.Categorize(ChannelId.IkGoal(AvatarIKGoal.LeftFoot, PoseComponent.TX)));
            Assert.AreEqual(BindingCategory.Transform, BindingClassifier.Categorize(Pos("Prop", 'x')));
            Assert.AreEqual(BindingCategory.BlendShape, BindingClassifier.Categorize(BlendShape("Body", "Smile")));
            Assert.AreEqual(BindingCategory.ActiveToggle, BindingClassifier.Categorize(Active("Accessory")));
            Assert.AreEqual(BindingCategory.OtherFloat, BindingClassifier.Categorize(ChannelId.ForBinding("Light", typeof(Light), "m_Intensity")));
        }

        [Test]
        public void Categorize_MaterialAndUnresolvedType_ArePassthrough()
        {
            Assert.AreEqual(BindingCategory.Passthrough, BindingClassifier.Categorize(ChannelId.ForBinding("Body", typeof(SkinnedMeshRenderer), "material._Color.r")));
            Assert.AreEqual(BindingCategory.Passthrough, BindingClassifier.Categorize(ChannelId.ForBinding("X", "No.Such.Type, NoSuchAssembly", "m_Value")));
        }

        [Test]
        public void EditorBinding_RoundTrips()
        {
            var channels = new[]
            {
                ArmMuscle, FingerMuscle, ChannelId.Root(PoseComponent.QW), ChannelId.IkGoal(AvatarIKGoal.RightHand, PoseComponent.TZ),
                Pos("Armature/Hips", 'y'), BlendShape("Body", "Smile"), Active("Accessory"),
            };
            foreach (var ch in channels)
            {
                Assert.IsTrue(BindingClassifier.TryGetEditorBinding(ch, out var b), ch.ToString());
                Assert.AreEqual(ch, BindingClassifier.ToChannelId(b), ch.ToString());
            }
        }

        [Test]
        public void EditorBinding_UnresolvedType_IsNotWritable()
        {
            Assert.IsFalse(BindingClassifier.TryGetEditorBinding(ChannelId.ForBinding("X", "No.Such.Type, NoSuchAssembly", "m_Value"), out _));
        }

        [Test]
        public void HumanoidBinding_MapsToMuscleChannel()
        {
            var b = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "Left Arm Down-Up");
            Assert.AreEqual(ArmMuscle, BindingClassifier.ToChannelId(b));
            var root = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.y");
            Assert.AreEqual(ChannelId.Root(PoseComponent.TY), BindingClassifier.ToChannelId(root));
        }
    }

    public class ClipIOTests : CoreTestBase
    {
        private static readonly EditorCurveBinding s_PropX = EditorCurveBinding.FloatCurve("Prop", typeof(Transform), "m_LocalPosition.x");
        private static readonly EditorCurveBinding s_Smile = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.Smile");
        private static readonly EditorCurveBinding s_Active = EditorCurveBinding.FloatCurve("Accessory", typeof(GameObject), "m_IsActive");
        private static readonly EditorCurveBinding s_Material = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "material._Color.r");
        private static readonly EditorCurveBinding s_Muscle = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "Left Arm Down-Up");
        private static readonly EditorCurveBinding s_RootTy = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.y");
        private static readonly EditorCurveBinding s_Sprite = EditorCurveBinding.PPtrCurve("Prop", typeof(SpriteRenderer), "m_Sprite");

        private static AnimationCurve SmileCurve()
        {
            var c = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.5f, 100f), new Keyframe(1f, 20f));
            for (int i = 0; i < c.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.ClampedAuto);
            }
            return c;
        }

        private static AnimationCurve ActiveCurve()
        {
            var c = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.5f, 0f), new Keyframe(1f, 1f));
            for (int i = 0; i < c.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.Constant);
            }
            return c;
        }

        private static AnimationCurve PropCurve()
        {
            var c = new AnimationCurve(new Keyframe(0f, 0f, 0f, 2f), new Keyframe(1f, 1f, -1f, 0.5f));
            AnimationUtility.SetKeyBroken(c, 1, true);
            c.preWrapMode = WrapMode.ClampForever;
            c.postWrapMode = WrapMode.Loop;
            return c;
        }

        /// <summary>Transform、BlendShape、有効状態、マテリアル（Passthrough）、Muscle、RootT、ObjectReference、イベント、設定を持つクリップ。</summary>
        private void FillRichClip(AnimationClip clip)
        {
            AnimationUtility.SetEditorCurve(clip, s_PropX, PropCurve());
            AnimationUtility.SetEditorCurve(clip, s_Smile, SmileCurve());
            AnimationUtility.SetEditorCurve(clip, s_Active, ActiveCurve());
            AnimationUtility.SetEditorCurve(clip, s_Material, AnimationCurve.Linear(0f, 0.2f, 1f, 0.8f));
            AnimationUtility.SetEditorCurve(clip, s_Muscle, AnimationCurve.Linear(0f, -0.5f, 1f, 0.5f));
            AnimationUtility.SetEditorCurve(clip, s_RootTy, AnimationCurve.Linear(0f, 1f, 1f, 1.1f));
            AnimationUtility.SetObjectReferenceCurve(clip, s_Sprite, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = null },
                new ObjectReferenceKeyframe { time = 0.5f, value = null },
            });
            AnimationUtility.SetAnimationEvents(clip, new[]
            {
                new AnimationEvent { time = 0.5f, functionName = "OnStep", intParameter = 3, floatParameter = 1.5f, stringParameter = "left" },
            });
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.cycleOffset = 0.25f;
            settings.mirror = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
        }

        [Test]
        public void Read_CopiesTracksEventsSettingsAndClassification()
        {
            var clip = CreateClip("Rich", 30f);
            FillRichClip(clip);

            var read = ClipReader.Read(clip);
            var doc = read.Document;

            Assert.AreEqual(30f, doc.FrameRate);
            Assert.AreEqual(6, doc.Tracks.Count);
            Assert.IsTrue(doc.ContainsChannel(ArmMuscle));
            Assert.IsTrue(doc.ContainsChannel(ChannelId.Root(PoseComponent.TY)));
            Assert.IsTrue(doc.TryGetTrackByChannel(ChannelId.ForBinding("Body", typeof(SkinnedMeshRenderer), "material._Color.r"), out var material));
            Assert.IsTrue(material.Passthrough, "material properties are passthrough");
            Assert.IsTrue(doc.TryGetTrackByChannel(Pos("Prop", 'x'), out var prop));
            Assert.IsFalse(prop.Passthrough);
            Assert.AreEqual(WrapMode.Loop, prop.Curve.PostWrapMode);
            Assert.IsTrue(prop.Curve[1].Broken);

            Assert.AreEqual(1, doc.Events.Count);
            Assert.AreEqual("OnStep", doc.Events[0].functionName);
            Assert.AreEqual(3, doc.Events[0].intParameter);
            Assert.IsTrue(doc.Settings.loopTime);
            Assert.AreEqual(0.25f, doc.Settings.cycleOffset, 1e-6f);
            Assert.IsTrue(doc.Settings.mirror);
            Assert.AreEqual(1, doc.ObjectReferenceTracks.Count);
            Assert.AreEqual(2, doc.ObjectReferenceTracks[0].Keys.Count);
            Assert.AreEqual(30, doc.LengthFrames, "1 second at 30 fps");

            var categories = read.Bindings.Select(b => b.Category).ToList();
            CollectionAssert.Contains(categories, BindingCategory.ObjectReference);
            CollectionAssert.Contains(categories, BindingCategory.Passthrough);
            CollectionAssert.Contains(categories, BindingCategory.Muscle);
        }

        [Test]
        public void RoundTrip_ReadCompileWrite_ReproducesClip()
        {
            var source = CreateClip("Source", 30f);
            FillRichClip(source);
            var doc = ClipReader.Read(source).Document;
            var compiled = DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Save);

            var dest = CreateClip("Dest", 60f);
            var applied = CompiledClipApplier.WriteFull(dest, compiled);
            Assert.AreEqual(6, applied.Written);
            Assert.AreEqual(1, applied.ObjectReferencesWritten);

            Assert.AreEqual(30f, dest.frameRate, 1e-6f);
            var sourceBindings = AnimationUtility.GetCurveBindings(source);
            var destBindings = AnimationUtility.GetCurveBindings(dest);
            CollectionAssert.AreEquivalent(sourceBindings, destBindings);
            foreach (var b in sourceBindings)
            {
                var expected = AnimationUtility.GetEditorCurve(source, b);
                var actual = AnimationUtility.GetEditorCurve(dest, b);
                AssertKeysEqual(expected, actual, b.path + "/" + b.propertyName);
                Assert.AreEqual(expected.preWrapMode, actual.preWrapMode, b.propertyName + " preWrap");
                Assert.AreEqual(expected.postWrapMode, actual.postWrapMode, b.propertyName + " postWrap");
                for (int i = 0; i < expected.length; i++)
                {
                    Assert.AreEqual(AnimationUtility.GetKeyLeftTangentMode(expected, i), AnimationUtility.GetKeyLeftTangentMode(actual, i), $"{b.propertyName} key {i} left mode");
                    Assert.AreEqual(AnimationUtility.GetKeyRightTangentMode(expected, i), AnimationUtility.GetKeyRightTangentMode(actual, i), $"{b.propertyName} key {i} right mode");
                    Assert.AreEqual(AnimationUtility.GetKeyBroken(expected, i), AnimationUtility.GetKeyBroken(actual, i), $"{b.propertyName} key {i} broken");
                }
            }

            CollectionAssert.AreEquivalent(AnimationUtility.GetObjectReferenceCurveBindings(source), AnimationUtility.GetObjectReferenceCurveBindings(dest));
            var events = AnimationUtility.GetAnimationEvents(dest);
            Assert.AreEqual(1, events.Length);
            Assert.AreEqual("OnStep", events[0].functionName);
            Assert.AreEqual(0.5f, events[0].time, 1e-6f);
            Assert.AreEqual(1.5f, events[0].floatParameter, 1e-6f);
            Assert.AreEqual("left", events[0].stringParameter);

            var s = AnimationUtility.GetAnimationClipSettings(dest);
            Assert.IsTrue(s.loopTime);
            Assert.IsTrue(s.mirror);
            Assert.AreEqual(0.25f, s.cycleOffset, 1e-6f);
        }

        [Test]
        public void RoundTrip_Passthrough_IsWrittenBackUnchanged()
        {
            var source = CreateClip("Source");
            AnimationUtility.SetEditorCurve(source, s_Material, new AnimationCurve(new Keyframe(0f, 0.1f, 3f, -2f), new Keyframe(0.75f, 0.9f)));
            var doc = ClipReader.Read(source).Document;
            Assert.IsTrue(doc.Tracks[0].Passthrough);
            var compiled = DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Save);
            Assert.IsTrue(compiled.Curves[doc.Tracks[0].Channel].IsPassthrough);

            var dest = CreateClip("Dest");
            CompiledClipApplier.WriteFull(dest, compiled);
            AssertKeysEqual(AnimationUtility.GetEditorCurve(source, s_Material), AnimationUtility.GetEditorCurve(dest, s_Material), "passthrough");
        }

        [Test]
        public void WriteFull_RemovesCurvesNotInDocument()
        {
            var dest = CreateClip("Dest");
            AnimationUtility.SetEditorCurve(dest, s_Smile, AnimationCurve.Linear(0f, 0f, 1f, 1f));
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 1f, 1f, 2f));
            var applied = CompiledClipApplier.WriteFull(dest, DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Save));
            Assert.AreEqual(1, applied.Removed);
            Assert.IsNull(AnimationUtility.GetEditorCurve(dest, s_Smile));
            Assert.IsNotNull(AnimationUtility.GetEditorCurve(dest, s_PropX));
        }

        [Test]
        public void Read_WithAvatar_ReportsMissingPath()
        {
            var avatar = CreateGenericAvatar();
            var clip = CreateClip();
            AnimationUtility.SetEditorCurve(clip, s_PropX, AnimationCurve.Linear(0f, 0f, 1f, 1f));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Missing/Node", typeof(Transform), "m_LocalPosition.y"), AnimationCurve.Linear(0f, 0f, 1f, 1f));

            var read = ClipReader.Read(clip, avatar.Root);
            var missing = read.Issues.Where(i => i.Code == ClipReader.MissingPathCode).ToList();
            Assert.AreEqual(1, missing.Count, string.Join("\n", read.Issues));
            Assert.AreEqual(Pos("Missing/Node", 'y'), missing[0].Channel);
            Assert.IsFalse(read.Bindings.Single(b => b.Binding.path == "Prop").IsMissing);
        }

        [Test]
        public void Read_CountsOffFrameKeys()
        {
            var clip = CreateClip("OffFrame", 60f);
            AnimationUtility.SetEditorCurve(clip, s_PropX, new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.01f, 1f), new Keyframe(0.5f, 2f)));
            var read = ClipReader.Read(clip);
            Assert.AreEqual(1, read.OffFrameKeyCount);
            Assert.IsTrue(read.Issues.Any(i => i.Code == ClipReader.OffFrameKeysCode));
        }

        [Test]
        public void ClipWriter_FirstWriteIsFull_ThenOnlyDiffs()
        {
            var clip = CreateClipAsset("DiffTarget", c =>
            {
                AnimationUtility.SetEditorCurve(c, s_PropX, AnimationCurve.Linear(0f, 0f, 1f, 1f));
                AnimationUtility.SetEditorCurve(c, s_Smile, AnimationCurve.Linear(0f, 0f, 1f, 100f));
            });
            var path = AssetDatabase.GetAssetPath(clip);
            var guid = AssetDatabase.AssetPathToGUID(path);

            var doc = ClipReader.Read(clip).Document;
            var bus = new CommandBus(doc, new History());
            var compiler = DocumentCompiler.CreateDefault(doc);
            bus.DocumentChanged += e => compiler.NotifyChanged(e.Changes);
            var writer = new ClipWriter();

            var first = writer.Write(clip, compiler.Compile(CompileMode.Save));
            Assert.IsTrue(first.Success, first.ErrorKey);
            Assert.IsFalse(first.WasDiff);

            // BlendShape だけを変える
            Assert.IsTrue(doc.TryGetTrackByChannel(BlendShape("Body", "Smile"), out var smile));
            bus.Execute(SetKeysCommand.Create(doc, smile.Id, new[] { new Key(0f, 5f), new Key(1f, 50f) }));
            var second = writer.Write(clip, compiler.Compile(CompileMode.Save));
            Assert.IsTrue(second.Success, second.ErrorKey);
            Assert.IsTrue(second.WasDiff);
            Assert.AreEqual(1, second.Applied.Written, "only the changed curve is written");
            Assert.AreEqual(0, second.Applied.Removed);
            var smileCurve = AnimationUtility.GetEditorCurve(clip, s_Smile);
            Assert.AreEqual(5f, smileCurve[0].value, 1e-6f);
            Assert.AreEqual(50f, smileCurve[1].value, 1e-6f);
            AssertKeysEqual(AnimationCurve.Linear(0f, 0f, 1f, 1f), AnimationUtility.GetEditorCurve(clip, s_PropX), "untouched");

            // トラックを消すとカーブも消える
            Assert.IsTrue(doc.TryGetTrackByChannel(Pos("Prop", 'x'), out var prop));
            bus.Execute(new RemoveTrackCommand(prop.Id));
            var third = writer.Write(clip, compiler.Compile(CompileMode.Save));
            Assert.IsTrue(third.WasDiff);
            Assert.AreEqual(1, third.Applied.Removed);
            Assert.IsNull(AnimationUtility.GetEditorCurve(clip, s_PropX));

            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path), "GUID is kept");
            var reloaded = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            Assert.AreEqual(50f, AnimationUtility.GetEditorCurve(reloaded, s_Smile)[1].value, 1e-6f);
        }

        [Test]
        public void ClipWriter_Reset_FallsBackToFullWrite()
        {
            var clip = CreateClipAsset("ResetTarget", c => AnimationUtility.SetEditorCurve(c, s_PropX, AnimationCurve.Linear(0f, 0f, 1f, 1f)));
            var doc = ClipReader.Read(clip).Document;
            var compiler = DocumentCompiler.CreateDefault(doc);
            var writer = new ClipWriter();
            Assert.IsFalse(writer.Write(clip, compiler.Compile(CompileMode.Save)).WasDiff);
            Assert.IsTrue(writer.Write(clip, compiler.Compile(CompileMode.Save)).WasDiff);
            writer.Reset();
            Assert.IsFalse(writer.Write(clip, compiler.Compile(CompileMode.Save)).WasDiff);
        }

        [Test]
        public void ClipWriter_NotAnAsset_IsNotWritable()
        {
            var clip = CreateClip();
            Assert.IsFalse(ClipWriter.IsWritable(clip, out var reason));
            Assert.AreEqual("save.notAnAsset", reason);
            var doc = new ClipDocument(60f, 60);
            var result = new ClipWriter().Write(clip, DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Save));
            Assert.IsFalse(result.Success);
            Assert.AreEqual("save.notAnAsset", result.ErrorKey);
        }

        [Test]
        public void ClipWriter_AssetClip_IsWritable()
        {
            var clip = CreateClipAsset("Writable");
            Assert.IsTrue(ClipWriter.IsWritable(clip, out var reason), reason);
        }

        [Test]
        public void ToAnimationCurve_KeepsStoredTangents()
        {
            var keys = new List<Key>
            {
                new Key(0f, 0f) { LeftTangentMode = TangentMode.Free, RightTangentMode = TangentMode.Free, InTangent = 0.5f, OutTangent = 0.5f },
                new Key(1f, 1f) { LeftTangentMode = TangentMode.Linear, RightTangentMode = TangentMode.Constant, Broken = true, InTangent = 1f, OutTangent = float.PositiveInfinity },
            };
            var curve = CompiledClipApplier.ToAnimationCurve(keys, WrapMode.ClampForever, WrapMode.PingPong);
            Assert.AreEqual(0.5f, curve[0].outTangent, 1e-6f);
            Assert.AreEqual(1f, curve[1].inTangent, 1e-6f);
            Assert.IsTrue(float.IsPositiveInfinity(curve[1].outTangent));
            Assert.AreEqual(AnimationUtility.TangentMode.Linear, AnimationUtility.GetKeyLeftTangentMode(curve, 1));
            Assert.AreEqual(AnimationUtility.TangentMode.Constant, AnimationUtility.GetKeyRightTangentMode(curve, 1));
            Assert.IsTrue(AnimationUtility.GetKeyBroken(curve, 1));
            Assert.AreEqual(WrapMode.PingPong, curve.postWrapMode);
        }
    }
}
