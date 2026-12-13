using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;
using static Dennokoworks.DenAni.Tests.Features.FeatureTestUtil;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>VRC モジュールの SDK に依存しない部分（Core/Vrc）。SDK の型を使う部分はハンドオフの手動確認。</summary>
    public class VrcSupportTests
    {
        private readonly List<Object> m_Created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in m_Created) if (o != null) Object.DestroyImmediate(o);
            m_Created.Clear();
        }

        private Transform Make(string name, Transform parent = null)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            if (parent != null) go.transform.SetParent(parent, false);
            else m_Created.Add(go);
            return go.transform;
        }

        [Test]
        public void PhysBoneCoverage_FindsAnimatedTransformsOutsideIgnoredBranches()
        {
            var root = Make("Avatar");
            var hair = Make("Hair", root);
            var a = Make("A", hair);
            var a1 = Make("A1", a);
            var b = Make("B", hair);
            var b1 = Make("B1", b);
            var other = Make("Other", root);

            var pbIgnoringB = new PhysBoneInfo(null, hair, new[] { b }, false);
            var affected = PhysBoneCoverage.GetAffected(pbIgnoringB);
            CollectionAssert.AreEquivalent(new[] { hair, a, a1 }, affected);

            var doc = new ClipDocument(Fps, 10);
            doc.AddTrack(ChannelId.ForBinding("Hair/A/A1", typeof(Transform), "m_LocalRotation.x"), Constant(0f));
            doc.AddTrack(ChannelId.ForBinding("Hair/B/B1", typeof(Transform), "m_LocalRotation.x"), Constant(0f));
            doc.AddTrack(ChannelId.ForBinding("Other", typeof(GameObject), "m_IsActive"), Constant(1f));
            var compiled = DocumentCompiler.CreateDefault(doc).Compile(CompileMode.Save);
            var animated = PhysBoneCoverage.GetAnimatedTransforms(compiled, root.gameObject);
            CollectionAssert.AreEquivalent(new[] { a1, b1 }, animated, "only transform bindings count");

            var conflicts = PhysBoneCoverage.FindConflicts(new[]
            {
                pbIgnoringB,
                new PhysBoneInfo(null, b, null, false),
                new PhysBoneInfo(null, hair, null, true),
                new PhysBoneInfo(null, other, null, false),
            }, animated);
            Assert.AreEqual(2, conflicts.Count, "animated PhysBones and unrelated ones are not reported");
            CollectionAssert.AreEqual(new[] { a1 }, conflicts[0].AnimatedTransforms);
            CollectionAssert.AreEqual(new[] { b1 }, conflicts[1].AnimatedTransforms);
        }

        [Test]
        public void WriteDefaultsScanner_DetectsMixedSettings()
        {
            var controller = new AnimatorController { name = "FX", hideFlags = HideFlags.DontSave };
            m_Created.Add(controller);
            controller.AddLayer("Base");
            controller.AddLayer("Toggle");
            var clip = new AnimationClip { hideFlags = HideFlags.DontSave };
            m_Created.Add(clip);
            var layers = controller.layers;
            var s1 = layers[0].stateMachine.AddState("Idle");
            s1.writeDefaultValues = true;
            s1.motion = clip;
            var s2 = layers[1].stateMachine.AddState("On");
            s2.writeDefaultValues = true;
            s2.motion = clip;
            var sub = layers[1].stateMachine.AddStateMachine("Sub");
            var s3 = sub.AddState("Off");
            s3.writeDefaultValues = false;
            s3.motion = clip;
            var empty = layers[1].stateMachine.AddState("Empty");
            empty.writeDefaultValues = false;

            var report = WriteDefaultsScanner.Scan(controller, ignoreEmptyStates: true);
            Assert.AreEqual(3, report.States.Count, "sub state machines are scanned; empty states skipped");
            Assert.IsTrue(report.IsMixed);
            Assert.AreEqual(2, report.OnCount);
            Assert.AreEqual(1, report.OffCount);
            Assert.AreEqual("Off", report.Minority[0].State);

            Assert.AreEqual(4, WriteDefaultsScanner.Scan(controller).States.Count);
            s3.writeDefaultValues = true;
            Assert.IsFalse(WriteDefaultsScanner.Scan(controller, true).IsMixed);
            Assert.AreEqual(0, WriteDefaultsScanner.Scan(null).States.Count);
        }

        [Test]
        public void EmulatorDetector_MatchesKnownTypeNames()
        {
            Assert.IsTrue(EmulatorDetector.IsEmulatorTypeName("Lyuma.Av3Emulator.Runtime.LyumaAv3Emulator"));
            Assert.IsTrue(EmulatorDetector.IsEmulatorTypeName("BlackStartX.GestureManager.GestureManager"));
            Assert.IsFalse(EmulatorDetector.IsEmulatorTypeName("GestureManager"));
            Assert.IsFalse(EmulatorDetector.IsEmulatorTypeName(null));
            Assert.IsFalse(EmulatorDetector.IsEmulatorType(typeof(Animator)));
            var go = Make("NotAnEmulator");
            var anim = go.gameObject.AddComponent<Animator>();
            Assert.IsEmpty(EmulatorDetector.Filter(new Behaviour[] { anim, null }));
        }
    }
}
