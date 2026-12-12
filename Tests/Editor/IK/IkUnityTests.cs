using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.IK
{
    /// <summary>
    /// 本物の Humanoid（TestAvatarFactory + ProxyPoseConverter）での IK のテスト。
    /// 曲げ方向の検出（T ポーズと A ポーズ）、IkBaker の誤差 &lt; 1 mm（Unity の Twist 分配と可動域を通した後）、非均一スケール。
    /// </summary>
    public class IkUnityTests
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();

        [TearDown]
        public void TearDown() => m_Cleanup.Dispose();

        private static IEnumerable<TestCaseData> Variants()
        {
            yield return new TestCaseData(TestAvatarOptions.TPose()).SetName("TPose");
            yield return new TestCaseData(TestAvatarOptions.APose()).SetName("APose");
            yield return new TestCaseData(new TestAvatarOptions { Name = "DenAniTestAvatar_AlongA", Pose = TestRestPose.APose, AxisStyle = TestBoneAxisStyle.AlongBone }).SetName("AlongBoneAPose");
            yield return new TestCaseData(TestAvatarOptions.NonUniformScale()).SetName("NonUniformScale");
            yield return new TestCaseData(TestAvatarOptions.WithHeight(1.1f)).SetName("Height1_1");
        }

        private (TestAvatar avatar, ProxyPoseConverter converter, RigDescriptor rig) Setup(TestAvatarOptions options)
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.Create(options));
            var converter = m_Cleanup.Add(avatar.CreateProxyConverter());
            var rig = RigAnalyzer.Analyze(converter, avatar.Avatar, avatar.Animator.humanScale);
            return (avatar, converter, rig);
        }

        [TestCaseSource(nameof(Variants))]
        public void BendDirection_IsDetected(TestAvatarOptions options)
        {
            var (_, converter, rig) = Setup(options);
            var ws = converter.CreateWorkspace();
            var zero = converter.ToMuscles(ws);
            System.Array.Clear(zero.Muscles, 0, zero.Muscles.Length);
            converter.MusclesToWorkspace(zero, ws);
            Vector3 forward = PoseMath.Rotate(ws.GetWorldRotation(0), new Vector3(0f, 0f, 1f));
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.GetLimb((LimbId)l);
                Assert.IsTrue(chain.BendDetected, chain.ToString());
                Vector3 pole = PoseMath.Normalize(PoseMath.Rotate(ws.GetWorldRotation(chain.ParentIndex), chain.PoleParentLocal));
                float dot = PoseMath.Dot(pole, forward);
                if (Limbs.IsArm(chain.Limb)) Assert.Less(dot, -0.7f, $"{chain.Limb}: elbow should bend backward, pole {pole}");
                else Assert.Greater(dot, 0.7f, $"{chain.Limb}: knee should bend forward, pole {pole}");
            }
            Assert.IsNotNull(rig.Limits);
            Assert.AreEqual(converter.Topology.BoneCount, rig.Topology.BoneCount);
        }

        [Test]
        public void CacheKey_IsStable_AndDependsOnDescription()
        {
            var a = m_Cleanup.Add(TestAvatarFactory.Create(TestAvatarOptions.TPose()));
            var b = m_Cleanup.Add(TestAvatarFactory.Create(TestAvatarOptions.TPose()));
            var c = m_Cleanup.Add(TestAvatarFactory.Create(new TestAvatarOptions { Height = 1.4f }));
            Assert.AreEqual(RigAnalyzer.ComputeCacheKey(a.Avatar), RigAnalyzer.ComputeCacheKey(b.Avatar));
            Assert.AreNotEqual(RigAnalyzer.ComputeCacheKey(a.Avatar), RigAnalyzer.ComputeCacheKey(c.Avatar));
        }

        [TestCaseSource(nameof(Variants))]
        public void TwoBone_OnRealRig_ReachesWithinTenthOfMillimeter(TestAvatarOptions options)
        {
            var (_, converter, rig) = Setup(options);
            var solver = new TwoBoneSolver(rig);
            var rng = new TestRandom(40);
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.GetLimb((LimbId)l);
                for (int i = 0; i < 10; i++)
                {
                    var ws = converter.CreateWorkspace();
                    Vector3 root = ws.GetWorldPosition(chain.UpperIndex);
                    // 今の長さで決める（非均一スケールでは解析時の長さと異なる）
                    float total = PoseMath.Length(ws.GetWorldPosition(chain.MidIndex) - root) + PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - ws.GetWorldPosition(chain.MidIndex));
                    Vector3 target = root + rng.OnUnitSphere() * (total * rng.Range(0.4f, 0.85f));
                    solver.SolveLimb(ws, chain, LimbSolveTarget.At(target));
                    Assert.Less(PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - target), 1e-4f, $"{chain.Limb} #{i}");
                }
            }
        }

        /// <summary>IkBaker の補正ループで、Muscle に焼き込んだ後の末端の誤差が 1 mm 未満になる（P1-IK-09）。</summary>
        [TestCaseSource(nameof(Variants))]
        public void IkBaker_HandAndFootTargets_ErrorBelowOneMillimeter(TestAvatarOptions options)
        {
            var (avatar, converter, rig) = Setup(options);
            var baker = new IkBaker(converter, rig);
            var solver = new TwoBoneSolver(rig);
            var rng = new TestRandom(41);
            float k = options.Height / 1.6f;
            var ws = converter.CreateWorkspace();
            var basePose = converter.ToMuscles(ws);
            // 自然な立ち姿（腕を下ろし、肘と膝を少し曲げる。Stretch は負の値で曲がる）
            SetMuscle(basePose, "Left Arm Down-Up", -0.4f);
            SetMuscle(basePose, "Right Arm Down-Up", -0.4f);
            SetMuscle(basePose, "Left Forearm Stretch", -0.2f);
            SetMuscle(basePose, "Right Forearm Stretch", -0.2f);
            SetMuscle(basePose, "Left Lower Leg Stretch", -0.3f);
            SetMuscle(basePose, "Right Lower Leg Stretch", -0.3f);
            converter.MusclesToWorkspace(basePose, ws);

            var effectors = new[] { IkEffector.LeftHand, IkEffector.RightHand, IkEffector.LeftFoot, IkEffector.RightFoot };
            float worst = 0f;
            foreach (var eff in effectors)
            {
                int bone = IkRequest.BoneIndexOf(rig, eff);
                Assert.IsTrue(IkRequest.TryGetLimb(eff, out var limb));
                var chain = rig.GetLimb(limb);
                for (int i = 0; i < 5; i++)
                {
                    Vector3 target = ws.GetWorldPosition(bone) + rng.InsideUnitSphere() * (0.1f * k);
                    // 届く目標にする（今の手足の長さの 90% 以内）
                    Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
                    float reach = 0.9f * (PoseMath.Length(ws.GetWorldPosition(chain.MidIndex) - a) + PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - ws.GetWorldPosition(chain.MidIndex)));
                    if (PoseMath.Length(target - a) > reach) target = a + PoseMath.Normalize(target - a) * reach;
                    var request = new IkRequest();
                    request.Set(eff, EffectorGoal.AtPosition(target));
                    var result = baker.Bake(basePose, request, solver, ws);
                    // 実際に再生される姿勢で測り直す
                    var check = converter.CreateWorkspace();
                    check.CopyFrom(ws);
                    converter.MusclesToWorkspace(result.Pose, check);
                    float error = PoseMath.Length(check.GetWorldPosition(bone) - target);
                    worst = Mathf.Max(worst, error);
                    Assert.Less(error, 1e-3f, $"{eff} #{i}: {error * 1000f:F3} mm after {result.Passes} passes (baker reported {result.PositionError * 1000f:F3} mm)");
                }
            }
            TestContext.WriteLine($"{avatar.Options.Name}: worst baked error {worst * 1000f:F4} mm");
        }

        [Test]
        public void IkBaker_DoesNotTouchSourceAvatar()
        {
            var (avatar, converter, rig) = Setup(TestAvatarOptions.APose());
            var snapshot = avatar.TakeSnapshot();
            var baker = new IkBaker(converter, rig);
            var ws = converter.CreateWorkspace();
            var basePose = converter.ToMuscles(ws);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(ws.GetWorldPosition(rig.GetBoneIndex(HumanBodyBones.LeftHand)) + new Vector3(0f, 0.1f, 0.1f)));
            baker.Bake(basePose, request, new TwoBoneSolver(rig));
            CollectionAssert.IsEmpty(snapshot.Diff());
        }

        private static void SetMuscle(HumanPoseData pose, string traitName, float value)
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName(traitName, out int i), traitName);
            pose.Muscles[i] = value;
        }
    }
}
