using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    /// <summary>
    /// 変換器の契約（往復、Humanoid 以外のボーンに触れない）と HumanPoseData のテスト。
    /// テスト用の FakeHumanoidConverter で確かめる（ほかのテストの前提になるため）。Unity の変換器は ConverterUnityTests。
    /// </summary>
    public class FakeConverterTests
    {
        [TestCase(TestRestPose.TPose, TestBoneAxisStyle.Identity)]
        [TestCase(TestRestPose.APose, TestBoneAxisStyle.Identity)]
        [TestCase(TestRestPose.APose, TestBoneAxisStyle.AlongBone)]
        public void RoundTrip_MusclesToWorkspaceToMuscles(TestRestPose restPose, TestBoneAxisStyle axisStyle)
        {
            var rig = TestRig.Create(new TestAvatarOptions { Pose = restPose, AxisStyle = axisStyle, RootEuler = new Vector3(0f, 25f, 0f), RootPosition = new Vector3(0.3f, 0f, -1f) });
            var rng = new TestRandom(3);
            for (int trial = 0; trial < 10; trial++)
            {
                var pose = rig.RandomPose(rng, 0.8f);
                pose.BodyPosition += rng.InsideUnitSphere() * 0.1f;
                pose.BodyRotation = rng.Rotation(40f);
                var ws = rig.CreateWorkspace(pose);
                var back = rig.Converter.ToMuscles(ws);
                HumanPoseData.MaxDifference(pose, back, out float dm, out float dp, out float dr);
                Assert.Less(dm, 1e-4f, $"trial {trial}");
                Assert.Less(dp, 1e-5f, $"trial {trial}");
                Assert.Less(dr, 1e-2f, $"trial {trial}");
            }
        }

        [Test]
        public void MusclesToWorkspace_DoesNotTouchNonHumanBones()
        {
            var rig = TestRig.Create();
            var ws = rig.CreateZeroPoseWorkspace();
            int ear = rig.Layout.IndexOf("Ear_L");
            var q = PoseMath.AngleAxis(0.3f, new Vector3(0f, 0f, 1f));
            ws.SetLocalRotation(ear, q);
            rig.Converter.MusclesToWorkspace(rig.RandomPose(new TestRandom(1), 0.5f), ws);
            Assert.AreEqual(0f, PoseMath.Angle(q, ws.GetLocalRotation(ear)), 1e-7f);
        }

        [Test]
        public void ZeroPose_IsTPose_ForAPoseLayout()
        {
            var rig = TestRig.Create(TestAvatarOptions.APose());
            var bind = new ArrayPoseWorkspace(rig.Topology);
            int upper = rig.Bone(HumanBodyBones.LeftUpperArm), hand = rig.Bone(HumanBodyBones.LeftHand);
            Vector3 bindDir = PoseMath.Normalize(bind.GetWorldPosition(hand) - bind.GetWorldPosition(upper));
            Assert.Less(bindDir.y, -0.5f, "bind pose is the A pose");
            var zero = rig.CreateZeroPoseWorkspace();
            Vector3 zeroDir = PoseMath.Normalize(zero.GetWorldPosition(hand) - zero.GetWorldPosition(upper));
            Assert.Less(Mathf.Abs(zeroDir.y), 1e-4f, "muscle zero is the T pose");
        }

        [Test]
        public void HumanPoseData_Channels_RoundTrip()
        {
            var rng = new TestRandom(9);
            var pose = HumanPoseData.Create();
            for (int i = 0; i < pose.Muscles.Length; i++) pose.Muscles[i] = rng.Range(-1f, 1f);
            pose.BodyPosition = rng.InsideUnitSphere();
            pose.BodyRotation = rng.Rotation();
            var values = new ChannelValues();
            pose.WriteChannels(values);
            Assert.AreEqual(MuscleMap.MuscleCount + 7, values.Count);
            var back = HumanPoseData.FromChannels(values, HumanPoseData.Create());
            HumanPoseData.MaxDifference(pose, back, out float dm, out float dp, out float dr);
            Assert.AreEqual(0f, dm);
            Assert.AreEqual(0f, dp);
            Assert.Less(dr, 1e-3f);

            // 一部のチャンネルだけなら、残りは fallback の値
            var partial = new ChannelValues();
            partial.Set(ChannelId.Muscle(3), 0.25f);
            partial.Set(HumanChannels.RootT(1), 2f);
            var merged = HumanPoseData.FromChannels(partial, pose);
            Assert.AreEqual(0.25f, merged.Muscles[3]);
            Assert.AreEqual(pose.Muscles[4], merged.Muscles[4]);
            Assert.AreEqual(2f, merged.BodyPosition.y);
            Assert.AreEqual(pose.BodyPosition.x, merged.BodyPosition.x);
            Assert.AreNotSame(pose.Muscles, merged.Muscles, "FromChannels makes a deep copy");
        }

        [Test]
        public void HumanPoseData_CloneAndCopy_AreDeep()
        {
            var a = HumanPoseData.Create();
            a.Muscles[0] = 1f;
            var b = a.Clone();
            b.Muscles[0] = 2f;
            Assert.AreEqual(1f, a.Muscles[0]);
            var c = default(HumanPoseData);
            Assert.IsFalse(c.IsValid);
            c.CopyFrom(a);
            Assert.IsTrue(c.IsValid);
            Assert.AreNotSame(a.Muscles, c.Muscles);
            Assert.AreEqual(1f, c.Muscles[0]);
            Assert.AreEqual(1f, c.BodyRotation.w);
        }
    }
}
