using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>接地（足の裏のモデル、足の接地、全身の高さ合わせ）。</summary>
    public class GroundingModelTests
    {
        private TestRig m_Rig;
        private HumanoidPoseContext m_Context;
        private FootSoleModel m_Sole;

        [SetUp]
        public void SetUp()
        {
            m_Rig = TestRig.Create();
            m_Context = new HumanoidPoseContext(m_Rig.Converter, m_Rig.Rig, m_Rig.ZeroPose);
            m_Sole = GroundingOperation.CreateSoleModel(m_Context);
        }

        private static readonly HumanBodyBones[] SoleBones =
        {
            HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        };

        private ArrayPoseWorkspace Workspace(in HumanPoseData pose) => m_Context.CreateWorkspace(pose);

        private float ContactHeight(IPoseWorkspace ws, HumanBodyBones bone)
        {
            Assert.IsTrue(m_Sole.TryGetContact(ws, m_Rig.Topology, bone, out var c), bone.ToString());
            return m_Sole.HeightOf(c);
        }

        private float UpAngle(IPoseWorkspace ws, HumanBodyBones bone)
        {
            Assert.IsTrue(m_Sole.TryGetUp(ws, m_Rig.Topology, bone, out var up), bone.ToString());
            return Vector3.Angle(up, m_Sole.GroundNormal);
        }

        private static HashSet<ChannelId> LegChannels(GroundFoot foot)
        {
            var set = new HashSet<ChannelId>();
            var bones = foot == GroundFoot.Left
                ? new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes }
                : new[] { HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes };
            foreach (var b in bones)
                foreach (int m in MuscleMap.GetMusclesOfBone(b)) set.Add(ChannelId.Muscle(m));
            return set;
        }

        /// <summary>体を下げた（脚を曲げないと地面に届く）乱数の姿勢。</summary>
        private HumanPoseData LoweredPose(int seed, float lower)
        {
            var pose = m_Rig.RandomPose(new TestRandom(seed), 0.25f);
            pose.BodyPosition -= new Vector3(0f, lower, 0f);
            return pose;
        }

        [Test]
        public void SoleModel_TheBindPoseStandsOnTheGround()
        {
            var bind = new ArrayPoseWorkspace(m_Rig.Topology);
            Assert.AreEqual(new Vector3(0f, 1f, 0f), m_Sole.GroundNormal, "the ground faces the avatar root's up");
            foreach (var bone in SoleBones)
            {
                Assert.AreEqual(0f, ContactHeight(bind, bone), 1e-4f, bone + ": the sole touches the ground in the bind pose");
                Assert.AreEqual(0f, UpAngle(bind, bone), 0.01f, bone + ": the sole is level in the bind pose");
            }
            Assert.IsTrue(m_Sole.TryGetLowestHeight(bind, m_Rig.Topology, out float lowest));
            Assert.AreEqual(0f, lowest, 1e-4f);
        }

        [Test]
        public void SoleModel_WithoutToes_UsesTheFeetOnly()
        {
            var rig = TestRig.Create(new TestAvatarOptions { Toes = false });
            var context = new HumanoidPoseContext(rig.Converter, rig.Rig, rig.ZeroPose);
            var sole = GroundingOperation.CreateSoleModel(context);
            Assert.IsTrue(sole.TryGet(HumanBodyBones.LeftFoot, out _, out _));
            Assert.IsFalse(sole.TryGet(HumanBodyBones.LeftToes, out _, out _));
            var ws = new ArrayPoseWorkspace(rig.Topology);
            Assert.IsTrue(sole.TryGetLowestHeight(ws, rig.Topology, out float lowest));
            Assert.AreEqual(0f, lowest, 1e-4f);
        }

        [Test]
        public void TryGetFootOfBone_MapsLegBonesToTheirSide()
        {
            Assert.IsTrue(GroundingOperation.TryGetFootOfBone((int)HumanBodyBones.RightLowerLeg, out var foot));
            Assert.AreEqual(GroundFoot.Right, foot);
            Assert.IsTrue(GroundingOperation.TryGetFootOfBone((int)HumanBodyBones.LeftToes, out foot));
            Assert.AreEqual(GroundFoot.Left, foot);
            Assert.IsFalse(GroundingOperation.TryGetFootOfBone((int)HumanBodyBones.Hips, out _));
            Assert.IsFalse(GroundingOperation.TryGetFootOfBone(-1, out _));
        }

        [TestCase(GroundFoot.Right, 11)]
        [TestCase(GroundFoot.Left, 12)]
        [TestCase(GroundFoot.Right, 13)]
        public void PlantFoot_LevelsTheFootOnTheGround_AndChangesOnlyThatLeg(GroundFoot foot, int seed)
        {
            var current = LoweredPose(seed, 0.08f);
            var values = GroundingOperation.ComputePlantFoot(m_Context, m_Sole, current, foot, out float error);
            Assert.IsNotNull(values);
            Assert.Greater(values.Count, 0);
            Assert.LessOrEqual(error, GroundingOperation.ReachTolerance, "reachable after lowering the body");

            var allowed = LegChannels(foot);
            foreach (var kv in values) Assert.IsTrue(allowed.Contains(kv.Key), "only the planted leg changes: " + kv.Key);

            var ws = Workspace(GroundingOperation.Apply(current, values));
            var footBone = GroundingOperation.FootBone(foot);
            var toesBone = GroundingOperation.ToesBone(foot);
            Assert.AreEqual(0f, ContactHeight(ws, footBone), 0.003f, "the sole is at ground height");
            Assert.Less(UpAngle(ws, footBone), 1.5f, "the foot is level with the ground");
            Assert.Less(UpAngle(ws, toesBone), 3f, "the toes are level too");
            Assert.AreEqual(0f, ContactHeight(ws, toesBone), 0.005f, "so the toes touch the ground as well");
        }

        [Test]
        public void PlantFoot_KeepsTheFootHeading()
        {
            var current = LoweredPose(21, 0.08f);
            var before = Workspace(current);
            int footIndex = m_Rig.Bone(HumanBodyBones.RightFoot);
            var forwardBefore = Vector3.ProjectOnPlane(before.GetWorldRotation(footIndex) * Vector3.forward, Vector3.up);
            var values = GroundingOperation.ComputePlantFoot(m_Context, m_Sole, current, GroundFoot.Right, out _);
            var after = Workspace(GroundingOperation.Apply(current, values));
            var forwardAfter = Vector3.ProjectOnPlane(after.GetWorldRotation(footIndex) * Vector3.forward, Vector3.up);
            Assert.Less(Vector3.Angle(forwardBefore, forwardAfter), 20f, "leveling uses the smallest rotation, so the foot keeps pointing the same way");
        }

        [Test]
        public void PlantFoot_ReportsWhenTheGroundIsOutOfReach()
        {
            var current = m_Rig.ZeroPose;
            current.BodyPosition += new Vector3(0f, 0.5f, 0f);
            var values = GroundingOperation.ComputePlantFoot(m_Context, m_Sole, current, GroundFoot.Left, out float error);
            Assert.IsNotNull(values);
            Assert.Greater(error, GroundingOperation.ReachTolerance, "the leg cannot reach a ground half a meter below");
        }

        [TestCase(0.12f, 31)]
        [TestCase(-0.06f, 32)]
        [TestCase(0.3f, 33)]
        public void GroundBody_PutsTheLowestSoleOnTheGround_WithoutChangingThePose(float offset, int seed)
        {
            var current = m_Rig.RandomPose(new TestRandom(seed), 0.3f);
            current.BodyPosition += new Vector3(0f, offset, 0f);
            Assert.IsTrue(m_Sole.TryGetLowestHeight(Workspace(current), m_Rig.Topology, out float before));

            var values = GroundingOperation.ComputeGroundBody(m_Context, m_Sole, current, out float delta);
            Assert.Greater(values.Count, 0);
            Assert.AreEqual(-before, delta, 1e-5f);
            foreach (var kv in values) Assert.AreEqual(ChannelKind.Root, kv.Key.Kind, "only RootT / RootQ change: " + kv.Key);

            var moved = GroundingOperation.Apply(current, values);
            Assert.IsTrue(m_Sole.TryGetLowestHeight(Workspace(moved), m_Rig.Topology, out float after));
            Assert.AreEqual(0f, after, GroundingOperation.AlreadyGroundedTolerance, "the lowest sole is at ground height");
            CollectionAssert.AreEqual(current.Muscles, moved.Muscles, "the pose itself is unchanged");

            var again = GroundingOperation.ComputeGroundBody(m_Context, m_Sole, moved, out _);
            Assert.AreEqual(0, again.Count, "nothing to do once grounded (or within the tolerance)");
        }

        [Test]
        public void GroundBody_AlreadyGrounded_ReturnsNoValues()
        {
            var values = GroundingOperation.ComputeGroundBody(m_Context, m_Sole, m_Rig.ZeroPose, out float delta);
            // ゼロ姿勢はバインドポーズと同じ高さとは限らないので、1 回合わせてからもう一度
            var grounded = GroundingOperation.Apply(m_Rig.ZeroPose, values);
            Assert.AreEqual(0, GroundingOperation.ComputeGroundBody(m_Context, m_Sole, grounded, out delta).Count);
            Assert.AreEqual(0f, delta);
        }
    }

    /// <summary>接地のセッションの操作（キー / 未登録の変更、Undo）。</summary>
    public class GroundingSessionTests : CoreTestBase
    {
        private TestRig m_Rig;
        private EditSession m_Session;

        [SetUp]
        public void SetUpSession()
        {
            m_Rig = TestRig.Create();
            var avatar = AvatarContext.Capture(CreateGenericAvatar().Root);
            avatar.SetService(typeof(HumanoidPoseService), new HumanoidPoseService(m_Rig.Converter, m_Rig.Rig));
            var doc = new ClipDocument(60f, 60);
            m_Session = new EditSession(null, doc, avatar, null, EditTargetMode.Direct);
            m_Session.Viewport.Time.SetFrame(10);
            // 体を持ち上げた姿勢を未登録の変更にする
            var pose = m_Rig.ZeroPose;
            pose.BodyPosition += new Vector3(0f, 0.1f, 0f);
            var root = new ChannelValues();
            pose.WriteRootChannels(root);
            m_Session.Overrides.SetPending(root);
        }

        [Test]
        public void GroundBody_AsKeys_KeysTheRoot_AndUndoes()
        {
            var result = GroundingOperation.GroundBody(m_Session, true, out float delta);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.IsTrue(result.Executed);
            Assert.Less(delta, -0.05f, "moved down");
            Assert.AreEqual(1, m_Session.History.Count, "one undo step");
            Assert.IsTrue(m_Session.Document.TryGetTrackByChannel(ChannelId.Root(1), out var track));
            Assert.GreaterOrEqual(track.Curve.FindKeyIndex(FrameMath.FrameToTime(10, 60f)), 0, "keyed at the current frame");
            Assert.IsFalse(m_Session.Overrides.Pending.Contains(ChannelId.Root(1)), "the keyed channels leave the unkeyed changes");
            Assert.IsTrue(m_Session.Commands.Undo());
            Assert.AreEqual(0, m_Session.Document.Tracks.Count);
        }

        [Test]
        public void PlantFoot_WithoutAutoKey_LeavesUnkeyedChanges()
        {
            // 体を下げて、脚を曲げれば届くようにする
            var pose = m_Rig.ZeroPose;
            pose.BodyPosition -= new Vector3(0f, 0.08f, 0f);
            var root = new ChannelValues();
            pose.WriteRootChannels(root);
            m_Session.Overrides.SetPending(root);

            var result = GroundingOperation.PlantFoot(m_Session, GroundFoot.Right, false);
            Assert.IsTrue(result.Success, result.ErrorKey);
            Assert.AreEqual(0, result.Warnings.Count, "reachable");
            Assert.AreEqual(0, m_Session.Document.Tracks.Count, "no key without auto key");
            Assert.AreEqual(1, m_Session.History.Count, "the unkeyed change is one undo step");
            int knee = MuscleMap.GetMusclesOfBone(HumanBodyBones.RightLowerLeg)[0];
            Assert.IsTrue(m_Session.Overrides.Pending.Contains(ChannelId.Muscle(knee)), "the right knee bends as an unkeyed change");
            int leftKnee = MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftLowerLeg)[0];
            Assert.IsFalse(m_Session.Overrides.Pending.Contains(ChannelId.Muscle(leftKnee)), "the other leg is untouched");
        }

        [Test]
        public void Operations_WithoutHumanoid_ReportAnError()
        {
            var session = new EditSession(null, new ClipDocument(60f, 60), null, null, EditTargetMode.Direct);
            Assert.AreEqual("op.notHumanoid", GroundingOperation.PlantFoot(session, GroundFoot.Left, true).ErrorKey);
            Assert.AreEqual("op.notHumanoid", GroundingOperation.GroundBody(session, true).ErrorKey);
        }
    }
}
