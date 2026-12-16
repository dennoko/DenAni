using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.IK.Solvers;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>IM7: 手首のトラックボール（Ctrl）、ハンドルの空間、回転ギズモの結果。</summary>
    public class IkRotationUiTests
    {
        [Test]
        public void CtrlOnEffector_RetargetsToWristBone()
        {
            var effector = new PickCandidate(PickKind.IkEffector, 0, new Vector2(10f, 20f), 12f, 3f);
            Assert.IsFalse(PoseToolMath.TryRetargetToWristTrackball(effector, false, 5, out _));
            Assert.IsFalse(PoseToolMath.TryRetargetToWristTrackball(effector, true, -1, out _));
            Assert.IsTrue(PoseToolMath.TryRetargetToWristTrackball(effector, true, 5, out var bone));
            Assert.AreEqual(PickKind.Bone, bone.Kind);
            Assert.AreEqual(5, bone.Id);
            Assert.AreEqual(effector.Screen, bone.Screen);

            var detail = new PickCandidate(PickKind.IkDetail, 4, Vector2.zero, 10f, 3f);
            Assert.IsFalse(PoseToolMath.TryRetargetToWristTrackball(detail, true, 5, out _));
        }

        [Test]
        public void HandleFrame_FollowsSpace()
        {
            var handle = Quaternion.Euler(10f, 20f, 30f);
            var obj = Quaternion.Euler(0f, 90f, 0f);
            Assert.AreEqual(0f, Quaternion.Angle(handle, PoseToolMath.ResolveHandleFrame(null, true, handle, null)), 1e-3f);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, PoseToolMath.ResolveHandleFrame(null, false, handle, null)), 1e-3f);
            Assert.AreEqual(0f, Quaternion.Angle(handle, PoseToolMath.ResolveHandleFrame(IkHandleSpace.Local, false, handle, null)), 1e-3f);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, PoseToolMath.ResolveHandleFrame(IkHandleSpace.World, true, handle, null)), 1e-3f);
            Assert.AreEqual(0f, Quaternion.Angle(obj, PoseToolMath.ResolveHandleFrame(IkHandleSpace.Object, false, handle, obj)), 1e-3f);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, PoseToolMath.ResolveHandleFrame(IkHandleSpace.Object, false, handle, null)), 1e-3f);
        }

        [Test]
        public void HandleRotationTarget_AppliesWorldDelta()
        {
            var start = Quaternion.Euler(0f, 30f, 0f);
            var display = Quaternion.Euler(10f, 20f, 30f);
            var delta = Quaternion.AngleAxis(45f, Vector3.up);
            var result = PoseToolMath.ResolveHandleRotationTarget(start, display, delta * display);
            Assert.AreEqual(0f, Quaternion.Angle(delta * start, result), 1e-3f);
            Assert.AreEqual(0f, Quaternion.Angle(start, PoseToolMath.ResolveHandleRotationTarget(start, display, display)), 1e-3f);
        }

        [Test]
        public void SpaceState_IsPerHandle_AndObjectNeedsReference()
        {
            var go = new GameObject("DenAniIkSpaceTest") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                IkToolState.SetSpace(IkHandle.LeftHand, null);
                IkToolState.SetSpace(IkHandle.RightHand, null);
                IkToolState.SetSpace(IkHandle.LeftHand, IkHandleSpace.Local);
                Assert.AreEqual(IkHandleSpace.Local, IkToolState.GetSpace(IkHandle.LeftHand));
                Assert.IsNull(IkToolState.GetSpace(IkHandle.RightHand));
                // 基準オブジェクトが無ければ Object にしない
                IkToolState.SetSpace(IkHandle.RightHand, IkHandleSpace.Object, null);
                Assert.IsNull(IkToolState.GetSpace(IkHandle.RightHand));
                IkToolState.SetSpace(IkHandle.RightHand, IkHandleSpace.Object, go.transform);
                Assert.AreEqual(IkHandleSpace.Object, IkToolState.GetSpace(IkHandle.RightHand));
                Assert.AreSame(go.transform, IkToolState.GetReferenceObject(IkHandle.RightHand));
                IkToolState.SetSpace(IkHandle.RightHand, IkHandleSpace.World);
                Assert.IsNull(IkToolState.GetReferenceObject(IkHandle.RightHand));
            }
            finally
            {
                IkToolState.SetSpace(IkHandle.LeftHand, null);
                IkToolState.SetSpace(IkHandle.RightHand, null);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void IkStrings_HaveBothLanguages()
        {
            foreach (var key in new[]
            {
                "ui.scene.menu.ikSpace", "ui.scene.menu.ikSpace.follow", "ui.scene.menu.ikSpace.local", "ui.scene.menu.ikSpace.world",
                "ui.scene.menu.ikSpace.object", "ui.scene.menu.ikSpace.objectNone", "ui.scene.menu.distributeTwist",
            })
            {
                Assert.IsTrue(SceneUiText.Keys.Contains(key), key);
            }
        }
    }
}
