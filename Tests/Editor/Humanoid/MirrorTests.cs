using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    /// <summary>HumanoidMirror、MirrorNameResolver、GenericMirror のテスト（純ロジック）。</summary>
    public class MirrorTests
    {
        private static ChannelValues RandomHumanoidValues(TestRandom rng)
        {
            var v = new ChannelValues();
            for (int i = 0; i < MuscleMap.MuscleCount; i++) v.Set(ChannelId.Muscle(i), rng.Range(-1f, 1f));
            foreach (var ch in HumanChannels.RootChannels) v.Set(ch, rng.Range(-1f, 1f));
            foreach (var ch in HumanChannels.IkGoalChannels) v.Set(ch, rng.Range(-1f, 1f));
            return v;
        }

        // ---------------- HumanoidMirror ----------------

        [Test]
        public void HumanoidMirror_Channels_IsInvolution()
        {
            var src = RandomHumanoidValues(new TestRandom(1));
            var once = HumanoidMirror.Mirror(src);
            var twice = HumanoidMirror.Mirror(once);
            Assert.AreEqual(src.Count, once.Count);
            Assert.IsTrue(src.ContentEquals(twice));
            Assert.IsFalse(src.ContentEquals(once));
        }

        [Test]
        public void HumanoidMirror_Channels_SwapsSidesAndSigns()
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Left Arm Down-Up", out int leftArm));
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Right Arm Down-Up", out int rightArm));
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Spine Left-Right", out int spineLr));
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Spine Front-Back", out int spineFb));
            var src = new ChannelValues();
            src.Set(ChannelId.Muscle(leftArm), 0.3f);
            src.Set(ChannelId.Muscle(spineLr), 0.4f);
            src.Set(ChannelId.Muscle(spineFb), 0.5f);
            src.Set(HumanChannels.RootT(0), 0.6f);
            src.Set(HumanChannels.RootQ(1), 0.7f);
            src.Set(HumanChannels.RootQ(3), 0.8f);
            var binding = ChannelId.ForBinding("Armature/Hair", BindingKey.TransformTypeName, "m_LocalPosition.x");
            src.Set(binding, 1f);

            var m = HumanoidMirror.Mirror(src);
            Assert.AreEqual(0.3f, m[ChannelId.Muscle(rightArm)]);
            Assert.IsFalse(m.Contains(ChannelId.Muscle(leftArm)));
            Assert.AreEqual(-0.4f, m[ChannelId.Muscle(spineLr)]);
            Assert.AreEqual(0.5f, m[ChannelId.Muscle(spineFb)]);
            Assert.AreEqual(-0.6f, m[HumanChannels.RootT(0)]);
            Assert.AreEqual(-0.7f, m[HumanChannels.RootQ(1)]);
            Assert.AreEqual(0.8f, m[HumanChannels.RootQ(3)]);
            Assert.IsFalse(m.Contains(binding), "Binding channels are dropped unless keepOthers");
            Assert.AreEqual(1f, HumanoidMirror.Mirror(src, keepOthers: true)[binding]);
        }

        [Test]
        public void HumanoidMirror_Pose_IsInvolution_AndInPlace()
        {
            var rng = new TestRandom(2);
            var pose = HumanPoseData.Create();
            for (int i = 0; i < pose.Muscles.Length; i++) pose.Muscles[i] = rng.Range(-1f, 1f);
            pose.BodyPosition = rng.InsideUnitSphere();
            pose.BodyRotation = rng.Rotation();
            var once = HumanPoseData.Create();
            HumanoidMirror.Mirror(pose, ref once);
            var twice = once.Clone();
            HumanoidMirror.Mirror(twice, ref twice); // 同じインスタンスでもよい
            HumanPoseData.MaxDifference(pose, twice, out float dm, out float dp, out float dr);
            Assert.AreEqual(0f, dm);
            Assert.AreEqual(0f, dp);
            Assert.Less(dr, 1e-3f);
            Assert.AreEqual(-pose.BodyPosition.x, once.BodyPosition.x);
        }

        [Test]
        public void HumanoidMirror_Keys_IsInvolution_AndKeepsConstantTangents()
        {
            var keys = new[]
            {
                new Key(0f, 0.5f, 0.1f, -0.2f),
                new Key(1f, -0.25f, float.PositiveInfinity, float.PositiveInfinity),
                new Key(2f, 0.75f, 2f, 3f),
            };
            var once = HumanoidMirror.MirrorKeys(keys, -1f);
            Assert.AreEqual(-0.5f, once[0].Value);
            Assert.AreEqual(-0.1f, once[0].InTangent);
            Assert.AreEqual(0.2f, once[0].OutTangent);
            Assert.IsTrue(float.IsPositiveInfinity(once[1].InTangent));
            Assert.IsTrue(float.IsPositiveInfinity(once[1].OutTangent));
            var twice = HumanoidMirror.MirrorKeys(once, -1f);
            for (int i = 0; i < keys.Length; i++) Assert.AreEqual(keys[i], twice[i]);
        }

        [Test]
        public void HumanoidMirror_KeySets_MoveToMirrorChannels()
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Left Upper Leg Front-Back", out int leftLeg));
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Right Upper Leg Front-Back", out int rightLeg));
            var binding = ChannelId.ForBinding("Armature/Tail", BindingKey.TransformTypeName, "m_LocalRotation.x");
            var src = new Dictionary<ChannelId, IReadOnlyList<Key>>
            {
                { ChannelId.Muscle(leftLeg), new[] { new Key(0f, 0.2f), new Key(1f, 0.4f) } },
                { HumanChannels.RootT(0), new[] { new Key(0f, 1f) } },
                { binding, new[] { new Key(0f, 1f) } },
            };
            var result = HumanoidMirror.MirrorKeySets(src);
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual(0.4f, result[ChannelId.Muscle(rightLeg)][1].Value);
            Assert.AreEqual(-1f, result[HumanChannels.RootT(0)][0].Value);
        }

        [Test]
        public void HumanoidMirror_Part_OnlyReturnsOppositePart()
        {
            var src = RandomHumanoidValues(new TestRandom(3));
            var right = HumanoidMirror.MirrorPart(src, HumanPart.LeftArm);
            Assert.Greater(right.Count, 0);
            foreach (var kv in right)
            {
                Assert.IsTrue(HumanChannels.TryGetPart(kv.Key, out var part));
                Assert.AreEqual(HumanPart.RightArm, part, kv.Key.ToString());
            }
            var body = HumanoidMirror.MirrorPart(src, HumanPart.Body);
            foreach (var kv in body)
            {
                HumanChannels.TryGetPart(kv.Key, out var part);
                Assert.AreEqual(HumanPart.Body, part);
            }
        }

        /// <summary>
        /// Muscle の反転が、姿勢の鏡映（アバターの YZ 平面）になっていること。左右で軸の符号を反転した FakeHumanoidConverter で、
        /// MuscleMap の反転の符号（Left-Right 系の Muscle、RootT.x、RootQ）が幾何学的に正しいかを確かめる。
        /// </summary>
        [TestCase(TestRestPose.TPose, TestBoneAxisStyle.Identity)]
        [TestCase(TestRestPose.APose, TestBoneAxisStyle.Identity)]
        [TestCase(TestRestPose.TPose, TestBoneAxisStyle.AlongBone)]
        public void HumanoidMirror_Pose_IsGeometricMirror(TestRestPose restPose, TestBoneAxisStyle axisStyle)
        {
            var rig = TestRig.Create(new TestAvatarOptions { Pose = restPose, AxisStyle = axisStyle });
            var rng = new TestRandom(4);
            var all = new List<HumanBodyBones>(TestRig.BodyBones) { HumanBodyBones.LeftEye, HumanBodyBones.RightEye, HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightThumbIntermediate };
            var pose = rig.RandomPose(rng, 0.5f, all.ToArray());
            pose.BodyPosition += new Vector3(0.1f, -0.05f, 0.08f);
            pose.BodyRotation = rng.Rotation(30f);
            var mirrored = HumanPoseData.Create();
            HumanoidMirror.Mirror(pose, ref mirrored);

            var a = rig.CreateWorkspace(pose);
            var b = rig.CreateWorkspace(mirrored);
            var topo = rig.Topology;
            for (int h = 0; h < BoneTopology.HumanBoneCount; h++)
            {
                int bone = topo.GetBoneIndex((HumanBodyBones)h);
                int mirrorBone = topo.GetBoneIndex(MuscleMap.GetMirrorBone((HumanBodyBones)h));
                if (bone < 0 || mirrorBone < 0) continue;
                Vector3 expected = HumanoidMirror.MirrorPosition(a.GetWorldPosition(bone));
                Vector3 actual = b.GetWorldPosition(mirrorBone);
                Assert.Less(PoseMath.Length(expected - actual), 1e-4f, $"{(HumanBodyBones)h}: expected {expected}, actual {actual}");
            }
        }

        // ---------------- MirrorNameResolver ----------------

        [TestCase("Ear_L", "Ear_R", BodySide.Left)]
        [TestCase("Ear_R", "Ear_L", BodySide.Right)]
        [TestCase("Hand.L.001", "Hand.R.001", BodySide.Left)]
        [TestCase("Breast.r", "Breast.l", BodySide.Right)]
        [TestCase("L_Foot", "R_Foot", BodySide.Left)]
        [TestCase("LeftEye", "RightEye", BodySide.Left)]
        [TestCase("hair_right_01", "hair_left_01", BodySide.Right)]
        [TestCase("SKIRT_LEFT", "SKIRT_RIGHT", BodySide.Left)]
        [TestCase("左袖", "右袖", BodySide.Left)]
        [TestCase("Sleeve_L_01", "Sleeve_R_01", BodySide.Left)]
        [TestCase("Skirt.r.tip", "Skirt.l.tip", BodySide.Right)]
        [TestCase("Ear_L01", "Ear_R01", BodySide.Left)]
        [TestCase("Ribbon(R)", "Ribbon(L)", BodySide.Right)]
        [TestCase("HandL", "HandR", BodySide.Left)]
        [TestCase("LEar", "REar", BodySide.Left)]
        [TestCase("Sode_Hidari", "Sode_Migi", BodySide.Left)]
        public void NameResolver_Mirrors(string name, string expected, BodySide side)
        {
            var r = new MirrorNameResolver();
            Assert.IsTrue(r.TryGetMirrorName(name, out var m, out var s));
            Assert.AreEqual(expected, m);
            Assert.AreEqual(side, s);
            Assert.AreEqual(name, r.GetMirrorName(m), "involution");
        }

        [TestCase("Hair")]
        [TestCase("Tail_End")]
        [TestCase("LowerLeg")]
        [TestCase("Armature")]
        [TestCase("Collar")]
        [TestCase("")]
        public void NameResolver_CenterNames_AreUnchanged(string name)
        {
            var r = new MirrorNameResolver();
            Assert.IsFalse(r.TryGetMirrorName(name, out var m, out var side));
            Assert.AreEqual(name, m);
            Assert.AreEqual(BodySide.Center, side);
        }

        [Test]
        public void NameResolver_CustomRules_AndErrors()
        {
            var r = new MirrorNameResolver(new[]
            {
                new MirrorNameRule("(?<side>Hidari|Migi)$", "Hidari", "Migi"),
                new MirrorNameRule("(", "a", "b"),          // 不正な正規表現
                new MirrorNameRule("(?<x>A|B)", "A", "B"),  // side が無い
            });
            Assert.AreEqual(2, r.Errors.Count);
            Assert.AreEqual("SodeMigi", r.GetMirrorName("SodeHidari"));
            Assert.AreEqual("Ear_R", r.GetMirrorName("Ear_L"), "defaults are appended");
            Assert.AreEqual("Armature/Hips/UpperLeg_R/LowerLeg_R", r.GetMirrorPath("Armature/Hips/UpperLeg_L/LowerLeg_L"));

            var noDefaults = new MirrorNameResolver(null, includeDefaults: false);
            Assert.AreEqual("Ear_L", noDefaults.GetMirrorName("Ear_L"));
        }

        // ---------------- GenericMirror ----------------

        private static readonly string[] s_GenericBones = { "Ear_L", "EarTip_L", "Ear_R", "EarTip_R", "Breast_L", "Breast_R", "Hair", "Tail", "Tail_End" };

        [TestCase(TestBoneAxisStyle.Identity)]
        [TestCase(TestBoneAxisStyle.AlongBone)]
        public void GenericMirror_MapsBindPoseToItself(TestBoneAxisStyle axisStyle)
        {
            var layout = TestSkeletonLayout.Create(new TestAvatarOptions { AxisStyle = axisStyle });
            var topo = layout.CreateTopology();
            var mirror = new GenericMirror(topo);
            Assert.AreEqual(layout.IndexOf("Ear_R"), mirror.GetMirrorBone(layout.IndexOf("Ear_L")));
            Assert.AreEqual(layout.IndexOf("Hair"), mirror.GetMirrorBone(layout.IndexOf("Hair")));
            Assert.AreEqual(topo.GetBoneIndex(HumanBodyBones.RightHand), mirror.GetMirrorBone(topo.GetBoneIndex(HumanBodyBones.LeftHand)));
            for (int b = 1; b < topo.BoneCount; b++)
            {
                int a = mirror.GetMirrorBone(b);
                mirror.MirrorLocal(a, topo.GetBindLocalPosition(a), topo.GetBindLocalRotation(a), topo.GetBindLocalScale(a), out int dst, out var p, out var q, out _);
                Assert.AreEqual(b, dst);
                Assert.Less(PoseMath.Length(p - topo.GetBindLocalPosition(b)), 1e-5f, topo.GetName(b));
                Assert.Less(PoseMath.Angle(q, topo.GetBindLocalRotation(b)) * PoseMath.Rad2Deg, 1e-2f, topo.GetName(b));
            }
        }

        [TestCase(TestBoneAxisStyle.Identity)]
        [TestCase(TestBoneAxisStyle.AlongBone)]
        public void GenericMirror_Workspace_IsInvolution_AndGeometricMirror(TestBoneAxisStyle axisStyle)
        {
            var layout = TestSkeletonLayout.Create(new TestAvatarOptions { AxisStyle = axisStyle });
            var topo = layout.CreateTopology();
            var mirror = new GenericMirror(topo);
            var rng = new TestRandom(5);
            var src = new ArrayPoseWorkspace(topo);
            for (int b = 1; b < topo.BoneCount; b++)
            {
                src.SetLocalRotation(b, PoseMath.Mul(topo.GetBindLocalRotation(b), rng.Rotation(40f)));
                src.SetLocalPosition(b, topo.GetBindLocalPosition(b) + rng.InsideUnitSphere() * 0.01f);
            }
            var once = new ArrayPoseWorkspace(topo);
            mirror.MirrorWorkspace(src, once, includeHumanBones: true);
            var twice = new ArrayPoseWorkspace(topo);
            mirror.MirrorWorkspace(once, twice, includeHumanBones: true);
            for (int b = 1; b < topo.BoneCount; b++)
            {
                Assert.Less(PoseMath.Length(twice.GetLocalPosition(b) - src.GetLocalPosition(b)), 1e-5f, topo.GetName(b));
                Assert.Less(PoseMath.Angle(twice.GetLocalRotation(b), src.GetLocalRotation(b)) * PoseMath.Rad2Deg, 1e-2f, topo.GetName(b));
                // 鏡映: 相手のボーンのワールド位置を YZ 平面で反転した位置
                Vector3 expected = HumanoidMirror.MirrorPosition(src.GetWorldPosition(mirror.GetMirrorBone(b)));
                Assert.Less(PoseMath.Length(once.GetWorldPosition(b) - expected), 1e-4f, topo.GetName(b));
            }
        }

        [Test]
        public void GenericMirror_Workspace_SkipsHumanBonesByDefault()
        {
            var layout = TestSkeletonLayout.Create();
            var topo = layout.CreateTopology();
            var mirror = new GenericMirror(topo);
            var src = new ArrayPoseWorkspace(topo);
            int earL = layout.IndexOf("Ear_L"), earR = layout.IndexOf("Ear_R");
            int handL = topo.GetBoneIndex(HumanBodyBones.LeftHand);
            src.SetLocalRotation(earL, PoseMath.AngleAxis(0.5f, new Vector3(0f, 0f, 1f)));
            src.SetLocalRotation(handL, PoseMath.AngleAxis(0.5f, new Vector3(0f, 0f, 1f)));
            var dst = new ArrayPoseWorkspace(topo);
            mirror.MirrorWorkspace(src, dst);
            Assert.Greater(PoseMath.Angle(dst.GetLocalRotation(earR)), 0.4f);
            Assert.AreEqual(0f, PoseMath.Angle(dst.GetLocalRotation(topo.GetBoneIndex(HumanBodyBones.RightHand)), topo.GetBindLocalRotation(topo.GetBoneIndex(HumanBodyBones.RightHand))), 1e-6f);
        }

        [Test]
        public void GenericMirror_Channels_IsInvolution()
        {
            var layout = TestSkeletonLayout.Create(new TestAvatarOptions { AxisStyle = TestBoneAxisStyle.AlongBone });
            var topo = layout.CreateTopology();
            var mirror = new GenericMirror(topo);
            var current = new ArrayPoseWorkspace(topo);
            var rng = new TestRandom(6);
            string earL = topo.GetPath(layout.IndexOf("Ear_L"));
            string earR = topo.GetPath(layout.IndexOf("Ear_R"));
            string tail = topo.GetPath(layout.IndexOf("Tail"));

            var src = new ChannelValues();
            Quaternion q = PoseMath.Mul(topo.GetBindLocalRotation(layout.IndexOf("Ear_L")), rng.Rotation(50f));
            for (int c = 0; c < 4; c++) src.Set(TransformProperty.Channel(earL, TransformProperty.QuaternionPrefix, c), q[c]);
            src.Set(TransformProperty.Channel(earL, TransformProperty.PositionPrefix, 1), 0.123f); // 一部の成分だけ
            Vector3 e = new Vector3(10f, 20f, 30f);
            for (int c = 0; c < 3; c++) src.Set(TransformProperty.Channel(tail, TransformProperty.EulerRawPrefix, c), e[c]);
            src.Set(ChannelId.Muscle(0), 1f); // Transform 以外は出力しない

            var once = mirror.MirrorChannels(src, current);
            Assert.IsTrue(once.Contains(TransformProperty.Channel(earR, TransformProperty.QuaternionPrefix, 3)));
            Assert.IsTrue(once.Contains(TransformProperty.Channel(earR, TransformProperty.PositionPrefix, 0)), "all position components are written");
            Assert.IsFalse(once.Contains(ChannelId.Muscle(0)));
            Assert.IsTrue(once.Contains(TransformProperty.Channel(tail, TransformProperty.EulerRawPrefix, 0)));

            var twice = mirror.MirrorChannels(once, current, eulerReference: src);
            Quaternion back = new Quaternion(
                twice[TransformProperty.Channel(earL, TransformProperty.QuaternionPrefix, 0)],
                twice[TransformProperty.Channel(earL, TransformProperty.QuaternionPrefix, 1)],
                twice[TransformProperty.Channel(earL, TransformProperty.QuaternionPrefix, 2)],
                twice[TransformProperty.Channel(earL, TransformProperty.QuaternionPrefix, 3)]);
            Assert.Less(PoseMath.Angle(q, back) * PoseMath.Rad2Deg, 1e-2f);
            Assert.Greater(PoseMath.Dot(q, back), 0f, "quaternion sign is kept");
            Assert.AreEqual(0.123f, twice[TransformProperty.Channel(earL, TransformProperty.PositionPrefix, 1)], 1e-5f);
            for (int c = 0; c < 3; c++) Assert.AreEqual(e[c], twice[TransformProperty.Channel(tail, TransformProperty.EulerRawPrefix, c)], 1e-2f);
        }

        [TestCase("m_LocalRotation.w", TransformPropertyKind.Quaternion, 3)]
        [TestCase("m_LocalPosition.y", TransformPropertyKind.Position, 1)]
        [TestCase("localEulerAnglesRaw.z", TransformPropertyKind.Euler, 2)]
        [TestCase("localEulerAngles.x", TransformPropertyKind.Euler, 0)]
        [TestCase("m_LocalScale.x", TransformPropertyKind.Scale, 0)]
        public void TransformProperty_Parses(string property, TransformPropertyKind kind, int component)
        {
            Assert.IsTrue(TransformProperty.TryParse(property, out var k, out int c, out _));
            Assert.AreEqual(kind, k);
            Assert.AreEqual(component, c);
        }

        [TestCase("m_LocalPosition.w")]
        [TestCase("m_LocalPosition")]
        [TestCase("m_IsActive")]
        [TestCase("blendShape.Smile")]
        public void TransformProperty_RejectsOthers(string property)
        {
            Assert.IsFalse(TransformProperty.TryParse(property, out _, out _, out _));
        }
    }
}
