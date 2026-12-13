using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    /// <summary>
    /// Unity の API（AvatarBuilder、HumanPoseHandler、Transform）を使うテスト。TestAvatarFactory で作ったアバターで、
    /// 変換器の往復、非汚染、PoseProxy の後始末、非均一スケールでの作業領域と Transform の一致を確かめる。
    /// </summary>
    public class ConverterUnityTests
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();

        [TearDown]
        public void TearDown() => m_Cleanup.Dispose();

        private static IEnumerable<TestCaseData> Variants()
        {
            yield return new TestCaseData(TestAvatarOptions.TPose()).SetName("TPose");
            yield return new TestCaseData(TestAvatarOptions.APose()).SetName("APose");
            yield return new TestCaseData(TestAvatarOptions.NonUniformScale()).SetName("NonUniformScale");
            yield return new TestCaseData(TestAvatarOptions.WithHeight(1.1f)).SetName("Height1_1");
            yield return new TestCaseData(TestAvatarOptions.WithHeight(2.2f)).SetName("Height2_2");
            yield return new TestCaseData(TestAvatarOptions.Minimal()).SetName("Minimal");
            yield return new TestCaseData(new TestAvatarOptions { Name = "DenAniTestAvatar_Along", AxisStyle = TestBoneAxisStyle.AlongBone, Pose = TestRestPose.APose }).SetName("AlongBoneAPose");
            yield return new TestCaseData(new TestAvatarOptions { Name = "DenAniTestAvatar_Placed", RootPosition = new Vector3(1f, 0.5f, -2f), RootEuler = new Vector3(0f, 60f, 0f) }).SetName("PlacedRoot");
        }

        [TestCaseSource(nameof(Variants))]
        public void Factory_CreatesValidHumanoid(TestAvatarOptions options)
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.Create(options));
            Assert.IsTrue(avatar.Avatar.isValid);
            Assert.IsTrue(avatar.Avatar.isHuman);
            Assert.IsTrue(avatar.Animator.isHuman);
            Assert.AreSame(avatar.Find("Hips"), avatar.Animator.GetBoneTransform(HumanBodyBones.Hips));
            Assert.AreSame(avatar.GetBone(HumanBodyBones.LeftHand), avatar.Animator.GetBoneTransform(HumanBodyBones.LeftHand));
            Assert.AreEqual(avatar.Layout.Nodes.Count, avatar.Bones.Count);
            Assert.AreEqual(options.UpperChest, avatar.Animator.GetBoneTransform(HumanBodyBones.UpperChest) != null);
            Assert.Greater(avatar.Animator.humanScale, 0f);

            var root = avatar.Root;
            avatar.Dispose();
            Assert.IsTrue(root == null, "Dispose destroys the hierarchy");
            Assert.IsTrue(avatar.Avatar == null);
        }

        [Test]
        public void Factory_Heights_ScaleHumanScale()
        {
            var a = m_Cleanup.Add(TestAvatarFactory.CreateWithHeight(1.6f));
            var b = m_Cleanup.Add(TestAvatarFactory.CreateWithHeight(0.8f));
            Assert.AreEqual(0.5f, b.Animator.humanScale / a.Animator.humanScale, 1e-3f);
        }

        /// <summary>非均一スケールの階層で、作業領域のワールド値が Transform と一致する（Affine3 の規則が Unity と同じ）。</summary>
        [Test]
        public void Workspace_MatchesTransforms_WithNonUniformScale()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.Create(new TestAvatarOptions
            {
                Name = "DenAniTestAvatar_Shear",
                RootScale = new Vector3(1.1f, 0.9f, 1.05f),
                ArmatureScale = new Vector3(1f, 1.2f, 0.8f),
                RootEuler = new Vector3(0f, 30f, 0f),
            }));
            var ws = new ArrayPoseWorkspace(avatar.CreateTopology());
            avatar.CopyToWorkspace(ws);
            var rng = new TestRandom(10);
            for (int i = 1; i < ws.BoneCount; i++) ws.SetLocalRotation(i, PoseMath.Mul(ws.GetLocalRotation(i), rng.Rotation(45f)));
            avatar.CopyFromWorkspace(ws);
            for (int i = 0; i < ws.BoneCount; i++)
            {
                var t = avatar.Bones[i];
                Assert.Less(PoseMath.Length(t.position - ws.GetWorldPosition(i)), 1e-4f, t.name);
                Assert.Less(PoseMath.Angle(t.rotation, ws.GetWorldRotation(i)) * PoseMath.Rad2Deg, 0.01f, t.name);
            }
        }

        [TestCaseSource(nameof(Variants))]
        public void ProxyConverter_RoundTrip(TestAvatarOptions options)
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.Create(options));
            var converter = m_Cleanup.Add(avatar.CreateProxyConverter());
            Assert.AreEqual(avatar.Bones.Count, converter.Topology.BoneCount);

            var ws = converter.CreateWorkspace();
            var basePose = converter.ToMuscles(ws);
            var rng = new TestRandom(20);
            for (int trial = 0; trial < 5; trial++)
            {
                var pose = basePose.Clone();
                // 可動域の内側（±0.6）の値。手指と目も含める
                for (int i = 0; i < pose.Muscles.Length; i++) pose.Muscles[i] = rng.Range(-0.6f, 0.6f);
                // 無いボーン（Neck など）の Muscle も Unity は親子に振り分けて使うので、往復で比べるときは 0 にする
                for (int i = 0; i < pose.Muscles.Length; i++)
                    if (!converter.Topology.HasHumanBone(MuscleMap.GetBone(i))) pose.Muscles[i] = 0f;
                pose.BodyPosition = basePose.BodyPosition + rng.InsideUnitSphere() * 0.1f;
                pose.BodyRotation = PoseMath.Mul(rng.Rotation(20f), basePose.BodyRotation);
                converter.MusclesToWorkspace(pose, ws);
                var back = converter.ToMuscles(ws);
                float worst = 0f;
                string worstName = null;
                for (int i = 0; i < pose.Muscles.Length; i++)
                {
                    var bone = MuscleMap.GetBone(i);
                    if (!converter.Topology.HasHumanBone(bone)) continue; // 無いボーンの Muscle は保存されない
                    float d = Mathf.Abs(pose.Muscles[i] - back.Muscles[i]);
                    if (d > worst) { worst = d; worstName = MuscleMap.GetTraitName(i); }
                }
                Assert.Less(worst, 5e-3f, $"trial {trial}: worst muscle {worstName}");
                Assert.Less(PoseMath.Length(pose.BodyPosition - back.BodyPosition), 1e-3f, $"trial {trial}: body position");
                Assert.Less(PoseMath.Angle(pose.BodyRotation, back.BodyRotation) * PoseMath.Rad2Deg, 0.1f, $"trial {trial}: body rotation");
            }
        }

        [Test]
        public void ProxyConverter_DoesNotTouchSourceAvatar_AndCleansUp()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateAPose());
            var snapshot = avatar.TakeSnapshot();
            var converter = m_Cleanup.Add(avatar.CreateProxyConverter());
            var proxyRoot = converter.Proxy.Root.gameObject;
            Assert.AreEqual(HideFlags.HideAndDontSave, proxyRoot.hideFlags);
            Assert.AreNotSame(avatar.Root, proxyRoot);

            var ws = converter.CreateWorkspace();
            var pose = converter.ToMuscles(ws);
            for (int i = 0; i < pose.Muscles.Length; i++) pose.Muscles[i] = 0.3f;
            converter.MusclesToWorkspace(pose, ws);
            converter.WorkspaceToMuscles(ws, ref pose);
            CollectionAssert.IsEmpty(snapshot.Diff(), "the source avatar must not be modified");

            converter.Dispose();
            Assert.IsTrue(proxyRoot == null, "the proxy hierarchy is destroyed");
            Assert.Throws<System.ObjectDisposedException>(() => converter.MusclesToWorkspace(pose, ws));
            converter.Dispose(); // 2 回目は何もしない
        }

        [Test]
        public void ProxyConverter_KeepsNonHumanBones()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var converter = m_Cleanup.Add(avatar.CreateProxyConverter());
            var ws = converter.CreateWorkspace();
            int ear = avatar.Layout.IndexOf("Ear_L");
            var custom = PoseMath.AngleAxis(0.7f, new Vector3(1f, 0f, 0f));
            ws.SetLocalRotation(ear, custom);
            var pose = converter.ToMuscles(ws);
            pose.Muscles[0] = 0.5f;
            converter.MusclesToWorkspace(pose, ws);
            Assert.Less(PoseMath.Angle(custom, ws.GetLocalRotation(ear)), 1e-6f, "non-humanoid bones are not written by the converter");
        }

        /// <summary>
        /// Muscle は初期姿勢に依らない: 同じ Muscle を与えると、T ポーズと A ポーズのアバターで同じ姿勢になる。
        /// （Muscle が全部 0 の姿勢は T ポーズではなく、腕を斜め下に下ろした姿勢。Unity 上のテストで確認した）
        /// </summary>
        [Test]
        public void ProxyConverter_SameMuscles_GiveSamePose_ForTPoseAndAPoseAvatars()
        {
            var tAvatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var aAvatar = m_Cleanup.Add(TestAvatarFactory.CreateAPose());
            var tConv = m_Cleanup.Add(tAvatar.CreateProxyConverter());
            var aConv = m_Cleanup.Add(aAvatar.CreateProxyConverter());
            var tWs = tConv.CreateWorkspace();
            var aWs = aConv.CreateWorkspace();

            int armDownUp = MuscleIndex("Left Arm Down-Up");
            var tRest = tConv.ToMuscles(tWs);
            var aRest = aConv.ToMuscles(aWs);
            string rest = $"rest Arm Down-Up: T {tRest.Muscles[armDownUp]:F3}, A {aRest.Muscles[armDownUp]:F3}";
            Assert.Greater(tRest.Muscles[armDownUp] - aRest.Muscles[armDownUp], 0.2f, "the T pose has the arm higher than the A pose: " + rest);

            var rng = new TestRandom(50);
            for (int trial = 0; trial < 3; trial++)
            {
                var pose = tRest.Clone();
                for (int i = 0; i < pose.Muscles.Length; i++) pose.Muscles[i] = trial == 0 ? 0f : rng.Range(-0.5f, 0.5f);
                tConv.MusclesToWorkspace(pose, tWs);
                aConv.MusclesToWorkspace(pose, aWs);
                foreach (var (from, to) in new[]
                         {
                             (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftHand),
                             (HumanBodyBones.RightUpperArm, HumanBodyBones.RightHand),
                             (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot),
                         })
                {
                    Vector3 dt = PoseMath.Normalize(tWs.GetWorldPosition(tAvatar.IndexOf(to)) - tWs.GetWorldPosition(tAvatar.IndexOf(from)));
                    Vector3 da = PoseMath.Normalize(aWs.GetWorldPosition(aAvatar.IndexOf(to)) - aWs.GetWorldPosition(aAvatar.IndexOf(from)));
                    float angle = Mathf.Acos(Mathf.Clamp(PoseMath.Dot(dt, da), -1f, 1f)) * Mathf.Rad2Deg;
                    Assert.Less(angle, 2f, $"trial {trial}: {from}->{to} T {dt} vs A {da} ({rest})");
                }
            }
        }

        [Test]
        public void InternalConverter_MatchesProxy_WhenAvailable()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateAPose());
            var proxy = m_Cleanup.Add(avatar.CreateProxyConverter());
            if (!InternalPoseConverter.TryCreate(avatar.Avatar, proxy.Topology, out var internalConverter, out string error))
            {
                Assert.Ignore("InternalPoseConverter is not available: " + error);
                return;
            }
            m_Cleanup.Add(internalConverter);
            Assert.That(internalConverter.FloatsPerJoint, Is.EqualTo(7).Or.EqualTo(10));

            var wsP = proxy.CreateWorkspace();
            var wsI = internalConverter.CreateWorkspace();
            var pose = proxy.ToMuscles(wsP);
            var rng = new TestRandom(30);
            for (int i = 0; i < pose.Muscles.Length; i++) pose.Muscles[i] = rng.Range(-0.5f, 0.5f);
            proxy.MusclesToWorkspace(pose, wsP);
            internalConverter.MusclesToWorkspace(pose, wsI);
            // 内部の API の座標系（ルートの扱い）は公開文書に無いので、ここではボーンの相対位置（Hips 基準）で比べる
            int hips = avatar.IndexOf(HumanBodyBones.Hips);
            float worst = 0f;
            for (int i = 0; i < wsP.BoneCount; i++)
            {
                if (!proxy.Topology.IsHumanRelevant(i)) continue;
                Vector3 a = wsP.GetWorldPosition(i) - wsP.GetWorldPosition(hips);
                Vector3 b = wsI.GetWorldPosition(i) - wsI.GetWorldPosition(hips);
                worst = Mathf.Max(worst, PoseMath.Length(a - b));
            }
            Assert.Less(worst, 1e-3f, "PoC-5: internal and proxy converters should agree");
            var back = internalConverter.ToMuscles(wsI);
            for (int i = 0; i < pose.Muscles.Length; i++)
            {
                if (!proxy.Topology.HasHumanBone(MuscleMap.GetBone(i))) continue;
                Assert.AreEqual(pose.Muscles[i], back.Muscles[i], 5e-3f, MuscleMap.GetTraitName(i));
            }
        }

        [Test]
        public void PoseProxy_FromRootAndAvatar_ResolvesHumanBonesByName()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var proxy = m_Cleanup.Add(PoseProxy.Create(avatar.RootTransform, avatar.Avatar));
            Assert.AreEqual(avatar.Bones.Count, proxy.Topology.BoneCount);
            for (int h = 0; h < BoneTopology.HumanBoneCount; h++)
            {
                Assert.AreEqual(avatar.IndexOf((HumanBodyBones)h), proxy.Topology.GetBoneIndex((HumanBodyBones)h), ((HumanBodyBones)h).ToString());
            }
            for (int i = 0; i < proxy.Topology.BoneCount; i++) Assert.AreEqual(avatar.Bones[i].name, proxy.GetTransform(i).name);
        }

        private static int MuscleIndex(string traitName)
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName(traitName, out int i), traitName);
            return i;
        }
    }
}
