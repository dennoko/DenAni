using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Contacts;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.IK.Xpbd;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.IK
{
    /// <summary>XpbdBodySolver と XPBD のカーネル、剛性、質量モデルのテスト（TestRig の上で。決定的）。</summary>
    public class XpbdTests
    {
        private static IEnumerable<TestCaseData> Variants()
        {
            yield return new TestCaseData(TestAvatarOptions.TPose()).SetName("TPose");
            yield return new TestCaseData(TestAvatarOptions.APose()).SetName("APose");
            yield return new TestCaseData(TestAvatarOptions.Minimal()).SetName("Minimal");
            yield return new TestCaseData(TestAvatarOptions.NonUniformScale()).SetName("NonUniformScale");
        }

        /// <summary>立った姿勢（腕を下ろし、肘と膝を少し曲げる）。</summary>
        private static ArrayPoseWorkspace StandingPose(TestRig rig)
        {
            var pose = rig.ZeroPose;
            Set(pose.Muscles, "Left Arm Down-Up", -0.6f);
            Set(pose.Muscles, "Right Arm Down-Up", -0.6f);
            Set(pose.Muscles, "Left Forearm Stretch", -0.3f);
            Set(pose.Muscles, "Right Forearm Stretch", -0.3f);
            Set(pose.Muscles, "Left Lower Leg Stretch", -0.1f);
            Set(pose.Muscles, "Right Lower Leg Stretch", -0.1f);
            return rig.CreateWorkspace(pose);
        }

        private static void Set(float[] muscles, string traitName, float value)
        {
            Assert.IsTrue(Dennokoworks.DenAni.Humanoid.MuscleMap.TryGetIndexByTraitName(traitName, out int i), traitName);
            muscles[i] = value;
        }

        private static Vector3 ReachPoint(TestRig rig, IPoseWorkspace ws, LimbId limb, Vector3 rootSpaceDir, float fraction)
        {
            var chain = rig.Rig.GetLimb(limb);
            Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
            float len = PoseMath.Length(ws.GetWorldPosition(chain.MidIndex) - a) + PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - ws.GetWorldPosition(chain.MidIndex));
            return a + PoseMath.Normalize(PoseMath.Rotate(ws.GetWorldRotation(0), rootSpaceDir)) * (len * fraction);
        }

        private static Dictionary<int, float> HumanBoneLengths(TestRig rig, IPoseWorkspace ws)
        {
            var lengths = new Dictionary<int, float>();
            var topo = rig.Topology;
            for (int i = 0; i < topo.BoneCount; i++)
            {
                if (topo.GetHumanBone(i) < 0) continue;
                int p = topo.GetHumanAncestor(i);
                if (p < 0) continue;
                lengths[i] = PoseMath.Length(ws.GetWorldPosition(i) - ws.GetWorldPosition(p));
            }
            return lengths;
        }

        [TestCaseSource(nameof(Variants))]
        public void Converges_ToEffectors_AndPreservesBoneLengths(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var solver = new XpbdBodySolver(rig.Rig);
            var ws = StandingPose(rig);
            var lengths0 = HumanBoneLengths(rig, ws);
            int lh = rig.Bone(HumanBodyBones.LeftHand), rh = rig.Bone(HumanBodyBones.RightHand);
            // 肩から腕の長さの 75〜80% の距離（体が多少動いても届く）
            Vector3 lt = ReachPoint(rig, ws, LimbId.LeftArm, new Vector3(-0.3f, -0.5f, 0.8f), 0.8f);
            Vector3 rt = ReachPoint(rig, ws, LimbId.RightArm, new Vector3(0.2f, -0.2f, 1f), 0.75f);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(lt));
            request.Set(IkEffector.RightHand, EffectorGoal.AtPosition(rt));
            solver.Solve(ws, request);

            Assert.Less(PoseMath.Length(ws.GetWorldPosition(lh) - lt), 1e-4f, "left hand (after the Two-Bone snap)");
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(rh) - rt), 1e-4f, "right hand (after the Two-Bone snap)");
            Assert.AreEqual(20, solver.LastIterations);

            if (options.RootScale == Vector3.one && options.ArmatureScale == Vector3.one)
            {
                // 回転だけで姿勢を作るので、ボーン長は変わらない（均一スケールのとき）
                foreach (var kv in HumanBoneLengths(rig, ws))
                    Assert.AreEqual(lengths0[kv.Key], kv.Value, 1e-5f, rig.Topology.GetName(kv.Key));
            }
        }

        /// <summary>
        /// 反復を増やすと、粒子の段階のエフェクタの誤差と剛な拘束（ボーン長、骨盤と胸郭）の誤差が減る（収束する）。
        /// 既定の 20 回では数 cm の残差が残る（姿勢保持の拘束とのつり合い）ので、手足の末端は Two-Bone のスナップで合わせる。
        /// </summary>
        [Test]
        public void MoreIterations_ReduceParticleErrors()
        {
            var rig = TestRig.Create();
            float prevRigid = float.MaxValue, prevEffector = float.MaxValue;
            float rigid = 0f, effector = 0f;
            foreach (int iterations in new[] { 5, 20, 80, 320 })
            {
                var solver = new XpbdBodySolver(rig.Rig, new XpbdSettings { Iterations = iterations, TwoBoneSnap = false });
                var ws = StandingPose(rig);
                Vector3 target = ReachPoint(rig, ws, LimbId.LeftArm, new Vector3(-0.4f, -0.4f, 0.6f), 0.85f);
                var request = new IkRequest();
                request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
                solver.Solve(ws, request);
                var b = solver.Buffers;
                rigid = XpbdKernels.MaxDistanceError(new ReadOnlySpan<Vector3>(b.X, 0, b.ParticleCount), new ReadOnlySpan<DistanceConstraint>(b.Distances, 0, b.DistanceCount));
                effector = PoseMath.Length(b.X[solver.GetParticle(HumanBodyBones.LeftHand)] - target);
                TestContext.WriteLine($"{iterations} iterations: rigid {rigid * 1000f:F2} mm, effector {effector * 1000f:F2} mm");
                Assert.Less(rigid, prevRigid, $"{iterations} iterations: rigid error decreases");
                Assert.Less(effector, prevEffector, $"{iterations} iterations: effector error decreases");
                prevRigid = rigid;
                prevEffector = effector;
            }
            Assert.Less(rigid, 5e-3f, "rigid constraints after 320 iterations");
            Assert.Less(effector, 5e-3f, "effector after 320 iterations");
        }

        [Test]
        public void WithoutSnap_ReconstructionFollowsParticles()
        {
            var rig = TestRig.Create();
            var solver = new XpbdBodySolver(rig.Rig, new XpbdSettings { TwoBoneSnap = false, Iterations = 80 });
            var ws = StandingPose(rig);
            int lh = rig.Bone(HumanBodyBones.LeftHand);
            Vector3 start = ws.GetWorldPosition(lh);
            Vector3 target = ReachPoint(rig, ws, LimbId.LeftArm, new Vector3(-0.4f, -0.4f, 0.6f), 0.85f);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
            var lengths0 = HumanBoneLengths(rig, ws);
            solver.Solve(ws, request);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(lh) - target), 0.2f * PoseMath.Length(start - target), "the reconstructed hand moved most of the way");
            // 回転の再構成の結果（FK）は粒子の位置に近い（差は粒子の段階のボーン長の残差の程度）
            var b = solver.Buffers;
            float rigid = XpbdKernels.MaxDistanceError(new ReadOnlySpan<Vector3>(b.X, 0, b.ParticleCount), new ReadOnlySpan<DistanceConstraint>(b.Distances, 0, b.DistanceCount));
            for (int i = 0; i < solver.ParticleCount; i++)
            {
                int bone = solver.GetParticleBone(i);
                Assert.Less(PoseMath.Length(ws.GetWorldPosition(bone) - b.X[i]), 4f * rigid + 1e-3f, rig.Topology.GetName(bone));
            }
            foreach (var kv in HumanBoneLengths(rig, ws))
                Assert.AreEqual(lengths0[kv.Key], kv.Value, 1e-5f, "bone lengths are kept by the rotation-only reconstruction: " + rig.Topology.GetName(kv.Key));
        }

        [Test]
        public void RootLead_MovesHipsTowardUnreachableTarget()
        {
            var rig = TestRig.Create();
            int hips = rig.Bone(HumanBodyBones.Hips), lh = rig.Bone(HumanBodyBones.LeftHand);
            var ws0 = StandingPose(rig);
            Vector3 hips0 = ws0.GetWorldPosition(hips);
            Vector3 target = ws0.GetWorldPosition(rig.Bone(HumanBodyBones.LeftUpperArm)) + new Vector3(-0.2f, -0.1f, 0.7f); // 腕の長さより遠い
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));

            var withLead = new XpbdBodySolver(rig.Rig, new XpbdSettings { RootLead = 0.5f });
            var ws1 = StandingPose(rig);
            withLead.Solve(ws1, request);
            var noLead = new XpbdBodySolver(rig.Rig, new XpbdSettings { RootLead = 0f });
            var ws2 = StandingPose(rig);
            noLead.Solve(ws2, request);

            Vector3 moved = ws1.GetWorldPosition(hips) - hips0;
            Assert.Greater(PoseMath.Dot(moved, new Vector3(0f, 0f, 1f)), 0.02f, "hips lead toward the target");
            Assert.Less(PoseMath.Length(ws1.GetWorldPosition(lh) - target), PoseMath.Length(ws2.GetWorldPosition(lh) - target), "root lead gets closer");
        }

        [Test]
        public void ExcludedHips_DoNotMove()
        {
            var rig = TestRig.Create();
            var stiffness = StiffnessPreset.CreateDefault();
            stiffness.SetExcluded(HumanBodyBones.Hips, true);
            var solver = new XpbdBodySolver(rig.Rig, null, stiffness);
            var ws = StandingPose(rig);
            int hips = rig.Bone(HumanBodyBones.Hips);
            Vector3 p0 = ws.GetWorldPosition(hips);
            Quaternion r0 = ws.GetWorldRotation(hips);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(ws.GetWorldPosition(rig.Bone(HumanBodyBones.LeftHand)) + new Vector3(0f, 0f, 0.8f)));
            solver.Solve(ws, request);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(hips) - p0), 1e-6f);
            Assert.Less(PoseMath.Angle(ws.GetWorldRotation(hips), r0), 1e-5f);
            Assert.IsFalse(solver.AffectsRoot(request));
            var mask = new bool[BoneTopology.HumanBoneCount];
            solver.MarkAffectedBones(request, mask);
            Assert.IsFalse(mask[(int)HumanBodyBones.Hips]);
            Assert.IsTrue(mask[(int)HumanBodyBones.Spine]);
            Assert.IsFalse(mask[(int)HumanBodyBones.LeftIndexProximal], "fingers are not particles");
        }

        [Test]
        public void Floor_FeetDoNotPenetrate()
        {
            var rig = TestRig.Create();
            int lf = rig.Bone(HumanBodyBones.LeftFoot), lt = rig.Bone(HumanBodyBones.LeftToes);
            var request = new IkRequest();
            var ws0 = StandingPose(rig);
            Vector3 below = ws0.GetWorldPosition(lf) + new Vector3(0f, -0.25f, 0.1f);
            request.Set(IkEffector.LeftFoot, EffectorGoal.AtPosition(below));

            // 床なし: 足は床（y = 0）より下へ行く（目標は脚の長さより遠いので、ルート先行で腰も下がる）
            var free = new XpbdBodySolver(rig.Rig);
            var wsFree = StandingPose(rig);
            free.Solve(wsFree, request);
            Assert.Less(wsFree.GetWorldPosition(lf).y, 0.02f);

            // 床あり: 粒子の半径（足首の高さ）より下へは行かない
            var solver = new XpbdBodySolver(rig.Rig, new XpbdSettings { UseFloor = true, FloorHeight = 0f });
            var ws = StandingPose(rig);
            solver.Solve(ws, request);
            float footRadius = solver.Buffers.Radius[solver.GetParticle(HumanBodyBones.LeftFoot)];
            float toeRadius = solver.Buffers.Radius[solver.GetParticle(HumanBodyBones.LeftToes)];
            Assert.Greater(footRadius, 0.05f);
            Assert.GreaterOrEqual(ws.GetWorldPosition(lf).y, footRadius - 1e-3f, "foot");
            Assert.GreaterOrEqual(ws.GetWorldPosition(lt).y, toeRadius - 1e-3f, "toes");
            var b = solver.Buffers;
            Assert.Less(XpbdKernels.MaxContactViolation(new ReadOnlySpan<Vector3>(b.X, 0, b.ParticleCount), new ReadOnlySpan<ContactConstraint>(b.Contacts, 0, b.ContactCount)), 1e-3f);
            // 目標の無い右足も、腰が下がっても床に入らない（床に触れた手足は粒子の位置へスナップする）
            int rf = rig.Bone(HumanBodyBones.RightFoot), rt = rig.Bone(HumanBodyBones.RightToes);
            Assert.GreaterOrEqual(ws.GetWorldPosition(rf).y, footRadius - 1e-3f, "right foot");
            Assert.GreaterOrEqual(ws.GetWorldPosition(rt).y, toeRadius - 1e-3f, "right toes");
            // 他のボーンも床の下には無い
            for (int i = 0; i < rig.Topology.BoneCount; i++)
                if (rig.Topology.GetHumanBone(i) >= 0) Assert.GreaterOrEqual(ws.GetWorldPosition(i).y, -1e-3f, rig.Topology.GetName(i));
        }

        [Test]
        public void BodyCapsules_KeepHandOutOfTorso()
        {
            var rig = TestRig.Create();
            var solver = new XpbdBodySolver(rig.Rig, new XpbdSettings { UseBodyCapsules = true });
            var ws = StandingPose(rig);
            int lh = rig.Bone(HumanBodyBones.LeftHand);
            int hips = rig.Bone(HumanBodyBones.Hips), top = rig.Rig.TopTorso;
            // 胴体の中心（Spine の位置）へ手を入れようとする
            Vector3 inside = ws.GetWorldPosition(rig.Bone(HumanBodyBones.Spine)) + new Vector3(0f, 0.05f, 0f);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(inside));
            solver.Solve(ws, request);
            var torso = solver.BodyCapsules.Capsules[0];
            float handRadius = solver.Buffers.Radius[solver.GetParticle(HumanBodyBones.LeftHand)];
            Vector3 hand = ws.GetWorldPosition(lh);
            Vector3 q = BodyCapsules.ClosestPointOnSegment(ws.GetWorldPosition(hips), ws.GetWorldPosition(top), hand);
            Assert.GreaterOrEqual(PoseMath.Length(hand - q), torso.InnerRadius + handRadius - 5e-3f);

            // カプセルなしなら中まで入る
            var free = new XpbdBodySolver(rig.Rig);
            var ws2 = StandingPose(rig);
            free.Solve(ws2, request);
            Assert.Less(PoseMath.Length(ws2.GetWorldPosition(lh) - inside), 1e-3f);
        }

        [Test]
        public void IkBaker_WithXpbd_BakesWithinOneMillimeter()
        {
            var rig = TestRig.Create(TestAvatarOptions.APose());
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var solver = new XpbdBodySolver(rig.Rig);
            var basePose = rig.ZeroPose;
            Set(basePose.Muscles, "Left Arm Down-Up", -0.6f);
            Set(basePose.Muscles, "Right Arm Down-Up", -0.6f);
            Set(basePose.Muscles, "Left Forearm Stretch", -0.3f);
            Set(basePose.Muscles, "Right Forearm Stretch", -0.3f);
            var ws = rig.CreateWorkspace(basePose);
            int lh = rig.Bone(HumanBodyBones.LeftHand);
            Vector3 target = ws.GetWorldPosition(lh) + new Vector3(0f, 0.15f, 0.2f);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
            var result = baker.Bake(basePose, request, solver);
            Assert.Less(result.PositionError, 1e-3f, $"passes {result.Passes}");
            var check = rig.CreateWorkspace(result.Pose);
            Assert.Less(PoseMath.Length(check.GetWorldPosition(lh) - target), 1e-3f);
        }

        // ---------------- カーネル ----------------

        [Test]
        public void Kernel_Distance_RigidIsExact_CompliantIsPartial()
        {
            var x = new[] { new Vector3(0f, 0f, 0f), new Vector3(2f, 0f, 0f) };
            var w = new[] { 1f, 1f };
            var c = new[] { new DistanceConstraint(0, 1, 1f, 0f) };
            var lambda = new float[1];
            XpbdKernels.SolveDistance(x, w, c, lambda);
            Assert.AreEqual(1f, PoseMath.Length(x[1] - x[0]), 1e-6f);
            Assert.AreEqual(0.5f, x[0].x, 1e-6f, "equal inverse masses move equally");

            x = new[] { new Vector3(0f, 0f, 0f), new Vector3(2f, 0f, 0f) };
            w = new[] { 0f, 1f };
            c = new[] { new DistanceConstraint(0, 1, 1f, 1f) };
            lambda = new float[1];
            XpbdKernels.SolveDistance(x, w, c, lambda);
            Assert.AreEqual(0f, x[0].x, "a fixed particle does not move");
            Assert.AreEqual(1.5f, x[1].x, 1e-6f, "α = 1, w = 1: half of the violation");
            Assert.Less(lambda[0], 0f);
        }

        [Test]
        public void Kernel_Contact_PushesOutOnly()
        {
            var x = new[] { new Vector3(0f, -0.1f, 0f), new Vector3(1f, 0.5f, 0f) };
            var w = new[] { 1f, 1f };
            var c = new[]
            {
                new ContactConstraint(0, new Vector3(0f, 1f, 0f), Vector3.zero, 0.05f, 0f),
                new ContactConstraint(1, new Vector3(0f, 1f, 0f), Vector3.zero, 0.05f, 0f),
            };
            var lambda = new float[2];
            XpbdKernels.SolveContact(x, w, c, lambda);
            Assert.AreEqual(0.05f, x[0].y, 1e-6f);
            Assert.AreEqual(0.5f, x[1].y, "a particle outside is not pulled in");
            Assert.AreEqual(0f, XpbdKernels.MaxContactViolation(x, c), 1e-6f);
        }

        [Test]
        public void Kernel_Hinge_PushesMidToPoleSide()
        {
            // 肘が曲げ方向と逆側に出ている
            var x = new[] { new Vector3(0f, 0f, 0f), new Vector3(0.5f, 0f, 0.1f), new Vector3(1f, 0f, 0f) };
            var w = new[] { 1f, 1f, 1f };
            var c = new[] { new HingeConstraint { Root = 0, Mid = 1, End = 2, Pole = new Vector3(0f, 0f, -1f), Margin = 0.01f } };
            XpbdKernels.SolveHinge(x, w, c);
            Assert.LessOrEqual(x[1].z, -0.01f * PoseMath.Length(x[1] - x[0]) + 1e-5f);
        }

        [Test]
        public void Kernel_Cone_LimitsAngle()
        {
            var x = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, 1f, 0f) }; // 90°
            var w = new[] { 0f, 0f, 1f };
            float cosMax = Mathf.Cos(30f * PoseMath.Deg2Rad);
            var c = new[] { new ConeConstraint { A = 0, B = 1, C = 2, CosMax = cosMax, Compliance = 0f } };
            var lambda = new float[1];
            XpbdKernels.SolveCone(x, w, c, lambda);
            float angle = PoseMath.AngleBetween(x[1] - x[0], x[2] - x[1]) * PoseMath.Rad2Deg;
            Assert.AreEqual(30f, angle, 0.01f);
            Assert.AreEqual(1f, PoseMath.Length(x[2] - x[1]), 1e-5f);
        }

        [Test]
        public void Kernel_Point_RigidReachesTarget()
        {
            var x = new[] { new Vector3(1f, 2f, 3f) };
            var w = new[] { 2f };
            var c = new[] { new PointConstraint(0, Vector3.zero, 0f) };
            var lambda = new float[1];
            XpbdKernels.SolvePoint(x, w, c, lambda);
            Assert.Less(PoseMath.Length(x[0]), 1e-6f);
        }

        [Test]
        public void FloorPlane_CollectsNearbyParticles_AndProjectsOut()
        {
            var floor = new FloorPlane(0.5f) { Margin = 0.1f };
            var positions = new[] { new Vector3(0f, 0.55f, 0f), new Vector3(0f, 2f, 0f), new Vector3(0f, 0.4f, 0f) };
            var radii = new[] { 0.02f, 0.02f, 0.02f };
            var flags = new[] { ContactParticleFlags.Environment, ContactParticleFlags.Environment, ContactParticleFlags.BodyQuery };
            var output = new ContactConstraint[8];
            int n = floor.Collect(positions, radii, flags, output);
            Assert.AreEqual(1, n, "only the nearby Environment particle");
            Assert.AreEqual(0, output[0].Particle);
            Assert.AreEqual(0.52f, floor.ProjectOut(new Vector3(0f, 0.1f, 0f), 0.02f).y, 1e-6f);
            floor.Enabled = false;
            Assert.AreEqual(0, floor.Collect(positions, radii, flags, output));
        }

        [Test]
        public void BodyCapsules_CollectInnerAndOuter()
        {
            var caps = new BodyCapsules();
            caps.Capsules.Add(new BodyCapsule(0, 1, 0.1f, 0.15f));
            var positions = new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0.12f, 0.5f, 0f), new Vector3(1f, 0.5f, 0f) };
            var radii = new[] { 0f, 0f, 0.01f, 0.01f };
            var flags = new[] { ContactParticleFlags.BodyQuery, ContactParticleFlags.BodyQuery, ContactParticleFlags.BodyQuery, ContactParticleFlags.BodyQuery };
            var output = new ContactConstraint[8];
            int n = caps.Collect(positions, radii, flags, output);
            Assert.AreEqual(2, n, "inner + outer for the near particle; the capsule's own particles are skipped");
            Assert.AreEqual(0f, output[0].Compliance);
            Assert.AreEqual(0.11f, output[0].Radius, 1e-6f);
            Assert.AreEqual(caps.OuterCompliance, output[1].Compliance);
            Assert.Less(PoseMath.Length(output[0].Normal - new Vector3(1f, 0f, 0f)), 1e-5f);
            Assert.AreEqual(new Vector3(0f, 0.5f, 0f), BodyCapsules.ClosestPointOnSegment(positions[0], positions[1], positions[2]));
            Assert.AreEqual(new Vector3(0f, 1f, 0f), BodyCapsules.ClosestPointOnSegment(positions[0], positions[1], new Vector3(0f, 3f, 0f)));
        }

        // ---------------- 設定、剛性、質量 ----------------

        [Test]
        public void Settings_ComplianceFromStiffness()
        {
            var s = new XpbdSettings { StiffnessCompliance = 0.02f };
            Assert.AreEqual(-1f, s.ComplianceFromStiffness(0f));
            Assert.AreEqual(0f, s.ComplianceFromStiffness(1f));
            Assert.AreEqual(0.02f, s.ComplianceFromStiffness(0.5f), 1e-7f);
            Assert.Greater(s.ComplianceFromStiffness(0.2f), s.ComplianceFromStiffness(0.8f));
            var clone = s.Clone();
            clone.Iterations = 3;
            Assert.AreEqual(20, s.Iterations);
        }

        [Test]
        public void IterationBudget_AdaptsToElapsedTime()
        {
            var budget = new XpbdIterationBudget(20, 4, 10.0);
            Assert.AreEqual(20, budget.Current);
            Assert.AreEqual(10, budget.Report(20.0));
            Assert.AreEqual(4, budget.Report(100.0));
            Assert.AreEqual(5, budget.Report(1.0));
            for (int i = 0; i < 20; i++) budget.Report(1.0);
            Assert.AreEqual(20, budget.Current);
            budget.Report(50.0);
            budget.Reset();
            Assert.AreEqual(20, budget.Current);
        }

        [Test]
        public void StiffnessPreset_ClampsAndClones()
        {
            var p = StiffnessPreset.CreateDefault();
            Assert.AreEqual(0.8f, p.GetPosition(HumanBodyBones.Hips));
            p.Set(HumanBodyBones.Head, 2f, -1f);
            Assert.AreEqual(1f, p.GetPosition(HumanBodyBones.Head));
            Assert.AreEqual(0f, p.GetRotation(HumanBodyBones.Head));
            var c = p.Clone();
            c.SetExcluded(HumanBodyBones.Head, true);
            Assert.IsFalse(p.IsExcluded(HumanBodyBones.Head));
            Assert.IsTrue(c.IsExcluded(HumanBodyBones.Head));
        }

        [Test]
        public void BodyMass_TotalsAndCenterOfMass()
        {
            var full = TestRig.Create();
            var minimal = TestRig.Create(TestAvatarOptions.Minimal());
            Assert.AreEqual(1f, full.Rig.Mass.TotalMass, 0.05f);
            Assert.AreEqual(full.Rig.Mass.TotalMass, minimal.Rig.Mass.TotalMass, 1e-5f, "missing optional bones give their mass to a parent");
            Assert.Greater(minimal.Rig.Mass.GetMass(HumanBodyBones.Chest), full.Rig.Mass.GetMass(HumanBodyBones.Chest));
            Assert.AreEqual(0f, minimal.Rig.Mass.GetMass(HumanBodyBones.UpperChest));

            var ws = full.CreateZeroPoseWorkspace();
            Vector3 com = full.Rig.Mass.ComputeCenterOfMass(ws);
            Assert.AreEqual(0f, com.x, 1e-4f, "symmetric pose");
            Assert.That(com.y, Is.InRange(0.8f, 1.2f));
            Vector3 ground = BodyMassModel.ProjectToGround(com, 0f, new Vector3(0f, 1f, 0f));
            Assert.AreEqual(0f, ground.y, 1e-6f);
            Assert.AreEqual(com.z, ground.z, 1e-6f);

            // 右腕を前に出すと重心が前へ動く
            var pose = full.ZeroPose;
            Set(pose.Muscles, "Right Arm Front-Back", 0.8f);
            Vector3 com2 = full.Rig.Mass.ComputeCenterOfMass(full.CreateWorkspace(pose));
            Assert.Greater(com2.z, com.z);
        }

        [Test]
        public void RotationReconstructor_SwingKeepsTwist()
        {
            Quaternion boneOld = PoseMath.AngleAxis(0.4f, new Vector3(1f, 0f, 0f)); // 骨の軸（X）まわりのツイスト
            Vector3 dirOld = new Vector3(1f, 0f, 0f);
            Vector3 dirNew = PoseMath.Normalize(new Vector3(1f, 1f, 0f));
            Quaternion rot = RotationReconstructor.Swing(PoseMath.Identity, PoseMath.Identity, boneOld, dirOld, dirNew);
            Assert.Less(PoseMath.Length(PoseMath.Rotate(PoseMath.Mul(rot, PoseMath.Inverse(boneOld)), dirOld) - dirNew), 1e-5f);
            PoseMath.SwingTwist(PoseMath.Mul(PoseMath.Inverse(PoseMath.FromTo(dirOld, dirNew)), rot), dirOld, out _, out var twist);
            Assert.AreEqual(0.4f, PoseMath.Angle(twist), 1e-4f);

            Quaternion parentDelta = PoseMath.AngleAxis(0.5f, new Vector3(0f, 1f, 0f));
            Quaternion carried = RotationReconstructor.Carry(parentDelta, PoseMath.Identity, boneOld);
            Assert.Less(PoseMath.Angle(carried, PoseMath.Mul(parentDelta, boneOld)), 1e-5f);
        }
    }
}
