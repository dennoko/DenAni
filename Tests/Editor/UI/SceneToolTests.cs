using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.Features.Fbik.UI;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;
using DenAniLanguage = Dennokoworks.DenAni.Editor.Core.Localization.DenAniLanguage;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>R2a: ポーズツールの計算（トラックボール、カメラの平面への投影、当たり判定、クリックとドラッグ、状態の見た目）。</summary>
    public class PoseToolMathTests
    {
        private const float Eps = 1e-4f;

        [Test]
        public void IsDrag_UsesTheThreshold()
        {
            Assert.IsFalse(PoseToolMath.IsDrag(Vector2.zero, Vector2.zero));
            Assert.IsFalse(PoseToolMath.IsDrag(Vector2.zero, new Vector2(4f, 0f)), "exactly the threshold is still a click");
            Assert.IsTrue(PoseToolMath.IsDrag(Vector2.zero, new Vector2(3f, 3f)), "4.24 px");
            Assert.IsTrue(PoseToolMath.IsDrag(new Vector2(10f, 10f), new Vector2(10f, 15f)));
            Assert.IsFalse(PoseToolMath.IsDrag(Vector2.zero, new Vector2(5f, 0f), 6f));
        }

        [Test]
        public void Trackball_NoMovement_IsIdentity()
        {
            var q = PoseToolMath.TrackballDelta(Vector2.zero, Vector3.right, Vector3.up);
            Assert.Less(Quaternion.Angle(Quaternion.identity, q), Eps);
        }

        [Test]
        public void Trackball_TheFrontPointFollowsTheMouse()
        {
            // カメラは +Z を向く（右 = +X、上 = +Y）。手前の点は -Z
            var front = new Vector3(0f, 0f, -1f);
            var right = PoseToolMath.TrackballDelta(new Vector2(10f, 0f), Vector3.right, Vector3.up);
            Assert.AreEqual(10f * PoseToolMath.TrackballDegreesPerPixel, Quaternion.Angle(Quaternion.identity, right), 1e-3f, "angle = pixels x speed");
            Assert.Greater((right * front).x, 0.01f, "drag right -> the front moves right");
            Assert.AreEqual(0f, (right * front).y, Eps);

            var down = PoseToolMath.TrackballDelta(new Vector2(0f, 10f), Vector3.right, Vector3.up);
            Assert.Less((down * front).y, -0.01f, "drag down (GUI y grows downward) -> the front moves down");
            Assert.AreEqual(0f, (down * front).x, Eps);
        }

        [Test]
        public void Trackball_IsRelativeToTheCamera()
        {
            // カメラを Y 軸まわりに 90 度回す: 前 = +X、右 = -Z
            var cam = Quaternion.Euler(0f, 90f, 0f);
            var camRight = cam * Vector3.right;
            var camUp = cam * Vector3.up;
            var front = -(cam * Vector3.forward);
            var q = PoseToolMath.TrackballDelta(new Vector2(20f, 0f), camRight, camUp);
            Assert.Greater(Vector3.Dot(q * front, camRight), 0.01f);
            Assert.AreEqual(0f, Vector3.Dot(q * front, camUp), Eps);
        }

        [Test]
        public void Trackball_Accumulates()
        {
            var half = PoseToolMath.TrackballDelta(new Vector2(6f, -4f), Vector3.right, Vector3.up);
            var twice = PoseToolMath.AccumulateTrackball(half, new Vector2(6f, -4f), Vector3.right, Vector3.up);
            var full = PoseToolMath.TrackballDelta(new Vector2(12f, -8f), Vector3.right, Vector3.up);
            Assert.Less(Quaternion.Angle(full, twice), 1e-2f, "same direction: the angles add up");
            var back = PoseToolMath.AccumulateTrackball(twice, new Vector2(-12f, 8f), Vector3.right, Vector3.up);
            Assert.Less(Quaternion.Angle(Quaternion.identity, back), 1e-2f, "moving back returns to the start");
        }

        [Test]
        public void ProjectToPlane_HitsParallelAndBehind()
        {
            Assert.IsTrue(PoseToolMath.TryProjectToPlane(new Vector3(1f, 2f, -10f), Vector3.forward, new Vector3(0f, 0f, 5f), Vector3.forward, out var hit));
            Assert.AreEqual(new Vector3(1f, 2f, 5f), hit);
            Assert.IsFalse(PoseToolMath.TryProjectToPlane(Vector3.zero, Vector3.right, new Vector3(0f, 0f, 5f), Vector3.forward, out _), "parallel");
            Assert.IsFalse(PoseToolMath.TryProjectToPlane(Vector3.zero, Vector3.back, new Vector3(0f, 0f, 5f), Vector3.forward, out _), "behind the ray");
            Assert.IsFalse(PoseToolMath.TryProjectToPlane(Vector3.zero, Vector3.forward, Vector3.zero, Vector3.zero, out _), "no normal");
        }

        [Test]
        public void DragOnCameraPlane_KeepsTheGrabOffset_AndStaysOnThePlane()
        {
            var start = new Vector3(1f, 2f, 5f);
            // 平行な光線（正射影）: つかんだ位置は効果器から x に +0.1 ずれている
            Assert.IsTrue(PoseToolMath.DragOnCameraPlane(start, Vector3.forward,
                new Vector3(1.1f, 2f, -10f), Vector3.forward, new Vector3(2.1f, 2.5f, -10f), Vector3.forward, out var target));
            Assert.AreEqual(2f, target.x, Eps);
            Assert.AreEqual(2.5f, target.y, Eps);
            Assert.AreEqual(5f, target.z, Eps);

            // 透視: 光線は 1 点から出る。結果はエフェクタを通りカメラの前方向に垂直な平面の上
            var eye = new Vector3(0f, 1f, -5f);
            var startDir = (start - eye).normalized;
            var dir = (new Vector3(3f, 0f, 5f) - eye).normalized;
            Assert.IsTrue(PoseToolMath.DragOnCameraPlane(start, Vector3.forward, eye, startDir, eye, dir, out target));
            Assert.AreEqual(5f, target.z, Eps);
            Assert.AreEqual(3f, target.x, 1e-3f);
            Assert.AreEqual(0f, target.y, 1e-3f);

            Assert.IsFalse(PoseToolMath.DragOnCameraPlane(start, Vector3.forward, eye, startDir, eye, Vector3.right, out target), "parallel ray");
            Assert.AreEqual(start, target, "unchanged when it cannot project");
        }

        [Test]
        public void Pick_EffectorBeatsBone_AtTheSamePlace()
        {
            var list = new List<PickCandidate>
            {
                new PickCandidate(PickKind.Bone, 3, new Vector2(100f, 100f), 9f, 1f),
                new PickCandidate(PickKind.IkEffector, 0, new Vector2(102f, 100f), 12f, 1f),
            };
            Assert.AreEqual(1, PoseToolMath.Pick(list, new Vector2(100f, 100f)), "the effector wins even if the bone is nearer");
            Assert.AreEqual(-1, PoseToolMath.Pick(list, new Vector2(130f, 100f)), "outside every radius");
        }

        [Test]
        public void Pick_DetailBeatsBone_AndRingExcludesTheCenter()
        {
            var list = new List<PickCandidate>
            {
                new PickCandidate(PickKind.Bone, 0, new Vector2(0f, 0f), 9f, 1f),
                // 腰の IK の輪（半径 15 px ± 5）
                new PickCandidate(PickKind.IkDetail, (int)IkHandle.Hips, new Vector2(0f, 0f), 20f, 1f, 10f),
            };
            Assert.AreEqual(0, PoseToolMath.Pick(list, new Vector2(2f, 0f)), "the center of the ring is the hips dot");
            Assert.AreEqual(1, PoseToolMath.Pick(list, new Vector2(15f, 0f)), "on the ring");
            Assert.AreEqual(-1, PoseToolMath.Pick(list, new Vector2(25f, 0f)));

            var pole = new List<PickCandidate>
            {
                new PickCandidate(PickKind.Bone, 0, new Vector2(0f, 0f), 9f, 1f),
                new PickCandidate(PickKind.IkDetail, (int)IkHandle.LeftElbow, new Vector2(5f, 0f), 10f, 1f),
            };
            Assert.AreEqual(1, PoseToolMath.Pick(pole, new Vector2(0f, 0f)), "detail handles (shown with Alt) beat bones");
        }

        [Test]
        public void Pick_SameKind_NearestThenFrontmost_AndIgnoresBehindCamera()
        {
            var list = new List<PickCandidate>
            {
                new PickCandidate(PickKind.Bone, 0, new Vector2(0f, 0f), 9f, 2f),
                new PickCandidate(PickKind.Bone, 1, new Vector2(4f, 0f), 9f, 2f),
                new PickCandidate(PickKind.Bone, 2, new Vector2(4f, 0f), 9f, 1f),
                new PickCandidate(PickKind.IkEffector, 0, new Vector2(3f, 0f), 12f, -1f),
            };
            Assert.AreEqual(2, PoseToolMath.Pick(list, new Vector2(3f, 0f)), "nearest, then the one in front; the effector behind the camera is ignored");
            Assert.AreEqual(0, PoseToolMath.Pick(list, new Vector2(1f, 0f)));
            Assert.AreEqual(-1, PoseToolMath.Pick(null, Vector2.zero));
        }

        [Test]
        public void BoneStyle_FollowsTheStateColors()
        {
            var normal = PoseToolMath.ResolveBoneStyle(BoneStatus.None, false);
            Assert.AreEqual(UiColors.Normal, normal.Fill);
            Assert.IsFalse(normal.KeyRim);

            var pending = PoseToolMath.ResolveBoneStyle(BoneStatus.Pending | BoneStatus.KeyedAtCurrentFrame, true);
            Assert.AreEqual(UiColors.Pending, pending.Fill, "pending wins over selection");
            Assert.IsTrue(pending.KeyRim, "the key rim is shown together with the fill");
            Assert.Greater(pending.Scale, normal.Scale);
            Assert.Greater(pending.LineThickness, normal.LineThickness, "pending is drawn thicker");

            var selected = PoseToolMath.ResolveBoneStyle(BoneStatus.KeyedAtCurrentFrame, true);
            Assert.AreEqual(UiColors.Selected, selected.Fill);
            Assert.IsTrue(selected.KeyRim);

            Assert.AreEqual(UiColors.Locked, PoseToolMath.ResolveBoneStyle(BoneStatus.Locked, false).Fill);
            var keyed = PoseToolMath.ResolveBoneStyle(BoneStatus.KeyedAtCurrentFrame, false);
            Assert.AreEqual(UiColors.Normal, keyed.Fill);
            Assert.IsTrue(keyed.KeyRim);
        }
    }

    /// <summary>R2a: ポーズツールの登録、文字列、オーバーレイ。</summary>
    public class PoseToolRegistrationTests
    {
        [Test]
        public void PoseTool_IsTheStandardTool_AndOldToolsAreHidden()
        {
            var tools = UiRegistry.GetSceneTools().Select(t => t.Id).ToList();
            Assert.Contains(PoseTool.ToolId, tools);
            Assert.IsInstanceOf<PoseTool>(UiRegistry.FindSceneTool(PoseTool.ToolId));
            Assert.AreEqual(0, tools.IndexOf(PoseTool.ToolId), "first in the list");
            foreach (var old in new[] { "denani.tool.select", "denani.tool.fk", "denani.tool.ik" })
                CollectionAssert.DoesNotContain(tools, old, old);
            Assert.AreEqual(PoseTool.ToolId, IkTool.ToolId, "the IK panel's tool toggle turns on the pose tool");
        }

        [Test]
        public void FbikTool_StaysAsADetailTool()
        {
            var tools = UiRegistry.GetSceneTools().Select(t => t.Id).ToList();
            Assert.Contains(FbikTool.ToolId, tools);
            Assert.Greater(tools.IndexOf(FbikTool.ToolId), tools.IndexOf(PoseTool.ToolId));
        }

        [Test]
        public void Strings_AreRegisteredInBothLanguages()
        {
            SceneUiText.EnsureRegistered();
            Assert.Greater(SceneUiText.Keys.Count, 20);
            foreach (var key in SceneUiText.Keys)
            {
                StringAssert.StartsWith("ui.scene.", key);
                Assert.IsTrue(L10n.Contains(key), key);
                Assert.AreNotEqual(key, L10n.Get(key, DenAniLanguage.Japanese), key);
                Assert.AreNotEqual(key, L10n.Get(key, DenAniLanguage.English), key);
            }
            Assert.IsTrue(L10n.Contains(new PoseTool().TitleKey));
            foreach (HumanPart part in System.Enum.GetValues(typeof(HumanPart)))
                Assert.IsTrue(L10n.Contains("ui.scene.part." + part), part.ToString());
            foreach (var h in IkTool.AllHandles)
                Assert.IsTrue(L10n.Contains("ui.scene.ik." + h), h.ToString());
        }

        [Test]
        public void SceneOverlay_CanBeBuilt_WithAndWithoutSession_AndEverythingHasATooltip()
        {
            foreach (bool hasSession in new[] { false, true })
            {
                var root = new VisualElement();
                DenAniSceneOverlay.Build(root, hasSession);
                var toggles = root.Query<Toggle>().ToList();
                Assert.GreaterOrEqual(toggles.Count, 3, "pose tool, bones, details");
                foreach (var t in toggles) Assert.IsFalse(string.IsNullOrEmpty(t.tooltip), t.label);
                foreach (var b in root.Query<Button>().ToList()) Assert.IsFalse(string.IsNullOrEmpty(b.tooltip), b.text);
                Assert.AreEqual(hasSession, toggles[0].enabledSelf, "the pose tool toggle needs a session");
                Assert.IsTrue(root.Query<Button>().ToList().Any(b => b.text == UiText.Get(new FbikTool().TitleKey)), "FBIK is listed under other tools");
            }
        }

        [Test]
        public void PoseTool_CanBeCreatedAndDeactivated_WithoutAScene()
        {
            var tool = new PoseTool();
            Assert.DoesNotThrow(() => tool.OnDeactivate());
            Assert.IsFalse(tool.Fk.IsDragging);
            Assert.IsFalse(tool.Ik.IsDragging);
        }

        [Test]
        public void ShowIkDetails_DefaultsOff_AndIsStored()
        {
            var saved = DenAniUserPrefs.Store;
            DenAniUserPrefs.Store = new MemoryPrefsStore();
            try
            {
                Assert.IsFalse(DenAniUserPrefs.ShowIkDetails);
                DenAniUserPrefs.ShowIkDetails = true;
                Assert.IsTrue(DenAniUserPrefs.ShowIkDetails);
            }
            finally
            {
                DenAniUserPrefs.Store = null;
                if (!(saved is EditorPrefsStore)) DenAniUserPrefs.Store = saved;
            }
        }
    }

    /// <summary>R2a: 右クリックのメニューとコピー・貼り付けのロジック（<see cref="PoseToolActions"/>）。</summary>
    public class PoseToolActionsTests : CoreTestBase
    {
        private ClipDocument m_Doc;
        private Track m_Arm;
        private EditSession m_Session;
        private IReadOnlyChannelValues m_SavedClipboard;

        private static readonly HumanBodyBones ArmBone = MuscleMap.GetBone(ArmMuscle.Index);

        [SetUp]
        public void SetUp()
        {
            m_SavedClipboard = PoseClipboard.Current;
            m_Doc = new ClipDocument(60f, 60);
            m_Arm = m_Doc.AddTrack(ArmMuscle, AutoCurve(T(0), 0.5f, T(30), -0.2f));
            m_Session = new EditSession(null, m_Doc, null, null, EditTargetMode.Direct);
        }

        [TearDown]
        public void TearDown()
        {
            PoseClipboard.Set(m_SavedClipboard);
        }

        private static List<SceneBone> FakeBones(params HumanBodyBones[] bones) =>
            bones.Select(b => new SceneBone { HumanBone = (int)b, Path = "Armature/" + b, Parent = -1 }).ToList();

        [Test]
        public void ChannelsOfBone_HumanAndHips()
        {
            var arm = PoseToolActions.ChannelsOfBone(m_Doc, (int)ArmBone, "x");
            CollectionAssert.AreEquivalent(MuscleMap.GetMusclesOfBone(ArmBone).Select(ChannelId.Muscle), arm);
            CollectionAssert.Contains(arm, ArmMuscle);
            var hips = PoseToolActions.ChannelsOfBone(m_Doc, (int)HumanBodyBones.Hips, "x");
            Assert.AreEqual(7, hips.Count);
            Assert.IsTrue(hips.All(c => c.Kind == ChannelKind.Root));
        }

        [Test]
        public void Reset_HumanBone_UsesRestOrZero()
        {
            var zero = PoseToolActions.ComputeHumanBoneReset(ArmBone, null);
            Assert.AreEqual(MuscleMap.GetMusclesOfBone(ArmBone).Count, zero.Count);
            Assert.IsTrue(zero.All(kv => kv.Value == 0f));

            var rest = HumanPoseData.Create();
            rest.Muscles[ArmMuscle.Index] = 0.3f;
            rest.BodyPosition = new Vector3(0f, 0.9f, 0.1f);
            var withRest = PoseToolActions.ComputeHumanBoneReset(ArmBone, rest);
            Assert.AreEqual(0.3f, withRest[ArmMuscle], 1e-6f);

            var hips = PoseToolActions.ComputeHumanBoneReset(HumanBodyBones.Hips, rest);
            Assert.AreEqual(7, hips.Count);
            Assert.AreEqual(0.9f, hips[ChannelId.Root(1)], 1e-6f);
            Assert.AreEqual(1f, hips[ChannelId.Root(6)], 1e-6f, "RootQ.w of the rest pose");
            var hipsNoRest = PoseToolActions.ComputeHumanBoneReset(HumanBodyBones.Hips, null);
            Assert.AreEqual(4, hipsNoRest.Count, "without a rest pose only the rotation is reset");
        }

        [Test]
        public void ResetBone_PutsAPendingPose()
        {
            int n = PoseToolActions.ResetBone(m_Session, (int)ArmBone, "x");
            Assert.AreEqual(MuscleMap.GetMusclesOfBone(ArmBone).Count, n);
            Assert.IsTrue(m_Session.Overrides.Pending.TryGetValue(ArmMuscle, out float v));
            Assert.AreEqual(0f, v);
            Assert.AreEqual(1, m_Session.History.Count, "one undo step");
            Assert.IsInstanceOf<Dennokoworks.DenAni.Model.Commands.EditPendingCommand>(m_Session.History.PeekUndo(), "a pending pose, not a key");
        }

        [Test]
        public void ResetBone_Generic_UsesTheInitialValues()
        {
            var avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(T(0), 2f));
            var session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            session.Overrides.SetPending(Pos(GenericAvatar.PropPath, 'y'), 9f);
            int n = PoseToolActions.ResetBone(session, SelectionState.NoHumanBone, GenericAvatar.PropPath);
            Assert.AreEqual(2, n, "the keyed x and the pending y");
            Assert.AreEqual(GenericAvatar.PropInitialPosition.x, session.Overrides.Pending[Pos(GenericAvatar.PropPath, 'x')], 1e-6f);
            Assert.AreEqual(GenericAvatar.PropInitialPosition.y, session.Overrides.Pending[Pos(GenericAvatar.PropPath, 'y')], 1e-6f);
        }

        [Test]
        public void MirrorParts_OnlyForSidedBones()
        {
            Assert.IsTrue(PoseToolActions.TryGetMirrorParts((int)HumanBodyBones.LeftLowerArm, out var src, out var dst));
            Assert.AreEqual(HumanPart.LeftArm, src);
            Assert.AreEqual(HumanPart.RightArm, dst);
            Assert.IsTrue(PoseToolActions.TryGetMirrorParts((int)HumanBodyBones.RightIndexProximal, out src, out dst));
            Assert.AreEqual(HumanPart.LeftFingers, dst);
            Assert.IsFalse(PoseToolActions.TryGetMirrorParts((int)HumanBodyBones.Spine, out _, out _), "center parts have no other side");
            Assert.IsFalse(PoseToolActions.TryGetMirrorParts(SelectionState.NoHumanBone, out _, out _), "generic bones");
        }

        [Test]
        public void MirrorToOtherSide_WritesTheMirroredPart()
        {
            Assert.IsTrue(PoseToolActions.TryGetPart((int)ArmBone, out var part));
            var result = PoseToolActions.MirrorToOtherSide(m_Session, part, asKeys: false);
            Assert.IsTrue(result.Success, result.ErrorKey);
            int mirror = MuscleMap.GetMirror(ArmMuscle.Index);
            float sign = MuscleMap.GetMirrorSign(ArmMuscle.Index);
            Assert.IsTrue(m_Session.Overrides.Pending.TryGetValue(ChannelId.Muscle(mirror), out float v));
            Assert.AreEqual(0.5f * sign, v, 1e-5f);
            Assert.IsFalse(m_Session.Overrides.Pending.Contains(ArmMuscle), "the source side is unchanged");
        }

        [Test]
        public void SelectPart_SelectsTheBonesOfThePart()
        {
            var bones = FakeBones(HumanBodyBones.Hips, HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
                HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftIndexProximal);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, PoseToolActions.GetPartBoneIndices(bones, HumanPart.LeftArm));

            Assert.IsTrue(PoseToolActions.SelectPart(m_Session, bones, HumanPart.LeftArm, (int)HumanBodyBones.LeftLowerArm));
            var sel = m_Session.Viewport.Selection;
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4 }.Select(i => bones[i].Path), sel.BonePaths);
            Assert.AreEqual((int)HumanBodyBones.LeftLowerArm, sel.ActiveHumanBone, "the clicked bone stays the center");
            Assert.AreEqual(bones[3].Path, sel.BonePaths.Last());
            CollectionAssert.Contains(sel.Tracks, m_Arm.Id, "the tracks of the part are selected");
            Assert.IsFalse(PoseToolActions.SelectPart(m_Session, bones, HumanPart.RightLeg), "no bones of the part");
        }

        [Test]
        public void DeleteKeysAtFrame_RemovesOnlyThatFrame_AndUndoes()
        {
            var channels = PoseToolActions.ChannelsOfBone(m_Doc, (int)ArmBone, "x");
            Assert.AreEqual(0, PoseToolActions.CollectKeysAtFrame(m_Doc, channels, 10).Count);
            Assert.IsFalse(PoseToolActions.BuildDeleteKeysAtFrame(m_Doc, channels, 10).HasCommand);

            var keys = PoseToolActions.CollectKeysAtFrame(m_Doc, channels, 30);
            Assert.AreEqual(1, keys.Count);
            var result = PoseToolActions.BuildDeleteKeysAtFrame(m_Doc, channels, 30);
            Assert.IsTrue(OperationRunner.Run(m_Session, result));
            Assert.AreEqual(1, m_Arm.Curve.Count);
            Assert.Less(m_Arm.Curve.FindKeyIndex(T(30)), 0);
            Assert.IsTrue(m_Session.Commands.Undo());
            Assert.AreEqual(2, m_Arm.Curve.Count);

            m_Doc.SetTrackLocked(m_Arm.Id, true);
            Assert.AreEqual(0, PoseToolActions.CollectKeysAtFrame(m_Doc, channels, 30).Count, "locked tracks are left alone");
        }

        [Test]
        public void CopyAndPaste_UseThePartsOfTheSelectedBones()
        {
            Assert.IsFalse(PoseToolActions.HasBoneSelection(m_Session));
            Assert.AreEqual(0, PoseToolActions.CopyPose(m_Session), "nothing selected");

            SceneBones.SelectMany(m_Session, FakeBones(ArmBone), (int)ArmBone);
            Assert.IsTrue(PoseToolActions.HasBoneSelection(m_Session));
            var channels = PoseToolActions.CollectCopyChannels(m_Session);
            CollectionAssert.AreEquivalent(MuscleMap.GetMusclesOfPart(HumanPart.LeftArm).Select(ChannelId.Muscle), channels);

            m_Session.Overrides.SetPending(MuscleByClipName("Left Forearm Stretch"), 0.7f);
            int n = PoseToolActions.CopyPose(m_Session);
            Assert.AreEqual(channels.Count, n);
            Assert.AreEqual(0.5f, PoseClipboard.Current.First(kv => kv.Key == ArmMuscle).Value, 1e-5f);
            Assert.AreEqual(0.7f, PoseClipboard.Current.First(kv => kv.Key == MuscleByClipName("Left Forearm Stretch")).Value, 1e-5f,
                "the pending pose is copied");

            m_Session.Overrides.ClearAll();
            m_Session.Viewport.Time.SetFrame(30);
            var result = PoseToolActions.PastePose(m_Session, asKeys: false);
            Assert.IsTrue(result.Executed);
            Assert.AreEqual(0.5f, m_Session.Overrides.Pending[ArmMuscle], 1e-5f);

            SceneBones.SelectMany(m_Session, FakeBones(HumanBodyBones.Hips), (int)HumanBodyBones.Hips);
            Assert.IsTrue(PoseToolActions.CollectCopyChannels(m_Session).Any(c => c.Kind == ChannelKind.Root), "the hips add the root");
        }
    }
}
