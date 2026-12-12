using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.IK
{
    /// <summary>RigAnalyzer と BendAxisDetector、LookAtSolver、PelvisFollow のテスト（TestRig の上で）。</summary>
    public class RigAnalyzerTests
    {
        private static IEnumerable<TestCaseData> Variants()
        {
            yield return new TestCaseData(TestAvatarOptions.TPose()).SetName("TPose");
            yield return new TestCaseData(TestAvatarOptions.APose()).SetName("APose");
            yield return new TestCaseData(new TestAvatarOptions { Pose = TestRestPose.APose, AxisStyle = TestBoneAxisStyle.AlongBone, APoseArmAngle = 55f }).SetName("AlongBoneAPose55");
            yield return new TestCaseData(new TestAvatarOptions { RootEuler = new Vector3(0f, 90f, 0f) }).SetName("RotatedRoot");
            yield return new TestCaseData(TestAvatarOptions.NonUniformScale()).SetName("NonUniformScale");
        }

        /// <summary>曲げ方向の検出: 肘は後ろ、膝は前（アバターの向きとボーンの軸の向きによらない）。</summary>
        [TestCaseSource(nameof(Variants))]
        public void BendDirection_ElbowsBack_KneesForward(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var ws = rig.CreateZeroPoseWorkspace();
            Vector3 forward = PoseMath.Rotate(ws.GetWorldRotation(0), new Vector3(0f, 0f, 1f));
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.Rig.GetLimb((LimbId)l);
                Assert.IsTrue(chain.BendDetected, chain.ToString());
                Vector3 pole = PoseMath.Rotate(ws.GetWorldRotation(chain.ParentIndex), chain.PoleParentLocal);
                float dot = PoseMath.Dot(PoseMath.Normalize(pole), forward);
                if (Limbs.IsArm(chain.Limb)) Assert.Less(dot, -0.99f, $"{chain.Limb}: elbow should bend backward (pole {pole})");
                else Assert.Greater(dot, 0.99f, $"{chain.Limb}: knee should bend forward (pole {pole})");

                // 曲げ軸は 3 つの空間で同じワールドの向きを表す
                Vector3 n0 = PoseMath.Rotate(ws.GetWorldRotation(chain.UpperIndex), chain.BendNormalUpperLocal);
                Vector3 n1 = PoseMath.Rotate(ws.GetWorldRotation(chain.MidIndex), chain.BendNormalMidLocal);
                Vector3 n2 = PoseMath.Rotate(ws.GetWorldRotation(chain.ParentIndex), chain.BendNormalParentLocal);
                Assert.Less(PoseMath.AngleBetween(n0, n1), 1e-3f);
                Assert.Less(PoseMath.AngleBetween(n0, n2), 1e-3f);
                Assert.Less(Mathf.Abs(PoseMath.Dot(n0, PoseMath.Normalize(pole))), 1e-3f, "bend normal is perpendicular to the pole");
            }
        }

        [Test]
        public void BendDirection_IsMirrorSymmetric()
        {
            var rig = TestRig.Create(TestAvatarOptions.APose());
            var ws = rig.CreateZeroPoseWorkspace();
            foreach (var (left, right) in new[] { (LimbId.LeftArm, LimbId.RightArm), (LimbId.LeftLeg, LimbId.RightLeg) })
            {
                var l = rig.Rig.GetLimb(left);
                var r = rig.Rig.GetLimb(right);
                Vector3 pl = PoseMath.Rotate(ws.GetWorldRotation(l.ParentIndex), l.PoleParentLocal);
                Vector3 pr = PoseMath.Rotate(ws.GetWorldRotation(r.ParentIndex), r.PoleParentLocal);
                Assert.Less(PoseMath.Length(new Vector3(-pl.x, pl.y, pl.z) - pr), 1e-3f);
                Assert.AreEqual(l.UpperLength, r.UpperLength, 1e-5f);
                Assert.AreEqual(l.LowerLength, r.LowerLength, 1e-5f);
            }
        }

        [Test]
        public void Analyze_FillsSegmentLengthsScaleAndHead()
        {
            var options = TestAvatarOptions.WithHeight(2f);
            var rig = TestRig.Create(options);
            float k = 2f / 1.6f;
            var arm = rig.Rig.GetLimb(LimbId.LeftArm);
            // 設計: UpperArm (0.13) → LowerArm (0.38, z −0.01) → Hand (0.61)
            Assert.AreEqual(Mathf.Sqrt(0.25f * 0.25f + 0.01f * 0.01f) * k, arm.UpperLength, 1e-4f);
            Assert.AreEqual(Mathf.Sqrt(0.23f * 0.23f + 0.01f * 0.01f) * k, arm.LowerLength, 1e-4f);
            Assert.AreEqual(0.95f * k, rig.Rig.HumanScale, 1e-4f, "approximated by the hips height");
            Assert.AreEqual(1.5f * k * 1.1f, rig.Rig.Height, 1e-3f);
            Assert.AreEqual(1f, rig.Rig.RootScale.x, 1e-6f);
            Assert.Less(PoseMath.Length(rig.Rig.HeadForwardLocal - new Vector3(0f, 0f, 1f)), 1e-4f);
            Assert.IsTrue(rig.Rig.HasBone(HumanBodyBones.UpperChest));
            Assert.AreEqual(rig.Bone(HumanBodyBones.UpperChest), rig.Rig.TopTorso);
            Assert.IsNotNull(rig.Rig.Mass);
            Assert.IsNotNull(rig.Rig.DefaultStiffness);
        }

        [Test]
        public void Analyze_MinimalRig_UsesFallbacks()
        {
            var rig = TestRig.Create(TestAvatarOptions.Minimal());
            Assert.IsFalse(rig.Rig.HasBone(HumanBodyBones.UpperChest));
            Assert.AreEqual(-1, rig.Rig.Neck);
            Assert.AreEqual(rig.Bone(HumanBodyBones.Chest), rig.Rig.TopTorso);
            // 目が無ければ注視の原点は頭
            Assert.AreEqual(Vector3.zero, rig.Rig.LookOriginHeadLocal);
            Assert.AreEqual(rig.Bone(HumanBodyBones.Chest), rig.Rig.GetLimb(LimbId.LeftArm).ParentIndex, "arm parent is the chest when there is no shoulder");
        }

        [Test]
        public void Validate_ReportsMissingBones()
        {
            var defs = new List<BoneDefinition>
            {
                new BoneDefinition("Root", -1, -1, Vector3.zero, PoseMath.Identity, Vector3.one),
                new BoneDefinition("Hips", 0, (int)HumanBodyBones.Hips, new Vector3(0f, 1f, 0f), PoseMath.Identity, Vector3.one),
            };
            var topo = BoneTopology.Create(defs);
            Assert.IsFalse(RigAnalyzer.Validate(topo, out string missing));
            StringAssert.Contains("LeftHand", missing);
            Assert.IsTrue(RigAnalyzer.Validate(TestSkeletonLayout.Create(TestAvatarOptions.Minimal()).CreateTopology(), out missing));
            Assert.IsNull(missing);
        }

        [Test]
        public void Fnv1a_IsDeterministic()
        {
            Assert.AreEqual(unchecked((int)2166136261u), RigAnalyzer.Fnv1a(string.Empty));
            Assert.AreEqual(unchecked((int)0xE40C292Cu), RigAnalyzer.Fnv1a("a"));
            Assert.AreEqual(RigAnalyzer.Fnv1a("DenAni"), RigAnalyzer.Fnv1a("DenAni"));
            Assert.AreNotEqual(RigAnalyzer.Fnv1a("DenAni"), RigAnalyzer.Fnv1a("DenAnj"));
        }

        // ---------------- LookAtSolver ----------------

        [Test]
        public void LookAt_AimsHeadAtTarget_AndSplitsBetweenNeckAndHead()
        {
            var rig = TestRig.Create();
            var solver = new LookAtSolver(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            int neck = rig.Rig.Neck, head = rig.Rig.Head;
            Quaternion neck0 = ws.GetWorldRotation(neck);
            Quaternion head0 = ws.GetWorldRotation(head);
            Vector3 target = ws.GetWorldPosition(head) + new Vector3(0.8f, 0.4f, 1.5f);
            var request = new IkRequest { LookAt = LookAtGoal.At(target) };
            solver.Solve(ws, request);
            Assert.Less(LookAtSolver.MeasureError(ws, rig.Rig, target, out _), 1e-3f);
            float neckAngle = PoseMath.Angle(neck0, ws.GetWorldRotation(neck));
            float headAngle = PoseMath.Angle(head0, ws.GetWorldRotation(head));
            Assert.Greater(neckAngle, 0.2f * headAngle, "the neck takes part of the rotation");
            Assert.Less(neckAngle, 0.6f * headAngle, "the head takes the rest");

            var mask = new bool[BoneTopology.HumanBoneCount];
            solver.MarkAffectedBones(request, mask);
            Assert.IsTrue(mask[(int)HumanBodyBones.Neck] && mask[(int)HumanBodyBones.Head]);
            Assert.IsFalse(mask[(int)HumanBodyBones.LeftEye]);
        }

        [Test]
        public void LookAt_IsClampedByLimits()
        {
            var rig = TestRig.Create(null, MuscleLimits.Uniform(-10f, 10f));
            var solver = new LookAtSolver(rig.Rig);
            Assert.AreEqual(10f, solver.HeadMaxDegrees);
            var ws = rig.CreateZeroPoseWorkspace();
            Quaternion neck0 = ws.GetWorldRotation(rig.Rig.Neck);
            Quaternion head0 = ws.GetWorldRotation(rig.Rig.Head);
            Vector3 target = ws.GetWorldPosition(rig.Rig.Head) + new Vector3(2f, 0f, 0.2f); // ほぼ真横
            solver.Solve(ws, new IkRequest { LookAt = LookAtGoal.At(target) });
            Quaternion neckDelta = PoseMath.Mul(ws.GetWorldRotation(rig.Rig.Neck), PoseMath.Inverse(neck0));
            Assert.LessOrEqual(PoseMath.Angle(neckDelta) * PoseMath.Rad2Deg, 10.01f);
            Quaternion headLocalDelta = PoseMath.Mul(PoseMath.Inverse(PoseMath.Mul(neckDelta, head0)), ws.GetWorldRotation(rig.Rig.Head));
            Assert.LessOrEqual(PoseMath.Angle(headLocalDelta) * PoseMath.Rad2Deg, 10.01f);
            Assert.Greater(LookAtSolver.MeasureError(ws, rig.Rig, target, out _), 0.1f, "cannot reach with the limits");

            solver.ClampToLimits = false;
            ws = rig.CreateZeroPoseWorkspace();
            solver.Solve(ws, new IkRequest { LookAt = LookAtGoal.At(target) });
            Assert.Less(LookAtSolver.MeasureError(ws, rig.Rig, target, out _), 1e-3f);
        }

        [Test]
        public void LookAt_Eyes_AimAtTarget()
        {
            var rig = TestRig.Create();
            var solver = new LookAtSolver(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            Vector3 target = ws.GetWorldPosition(rig.Rig.Head) + new Vector3(0.3f, 0.1f, 1f);
            solver.Solve(ws, new IkRequest { LookAt = LookAtGoal.At(target, useEyes: true) });
            foreach (var (eye, local) in new[] { (HumanBodyBones.LeftEye, rig.Rig.LeftEyeForwardLocal), (HumanBodyBones.RightEye, rig.Rig.RightEyeForwardLocal) })
            {
                int bone = rig.Bone(eye);
                Vector3 fwd = PoseMath.Rotate(ws.GetWorldRotation(bone), local);
                Assert.Less(PoseMath.AngleBetween(fwd, target - ws.GetWorldPosition(bone)) * PoseMath.Rad2Deg, 0.05f, eye.ToString());
            }
        }

        [Test]
        public void LookAt_WithoutNeck_UsesHeadOnly()
        {
            var rig = TestRig.Create(TestAvatarOptions.Minimal());
            var solver = new LookAtSolver(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            Vector3 target = ws.GetWorldPosition(rig.Rig.Head) + new Vector3(-0.5f, -0.3f, 1.2f);
            solver.Solve(ws, new IkRequest { LookAt = LookAtGoal.At(target) });
            Assert.Less(LookAtSolver.MeasureError(ws, rig.Rig, target, out _), 1e-3f);
        }

        // ---------------- PelvisFollow ----------------

        [TestCase(false)]
        [TestCase(true)]
        public void PelvisFollow_MovesHips_KeepsPinnedFeet(bool nonUniform)
        {
            var rig = TestRig.Create(nonUniform ? TestAvatarOptions.NonUniformScale() : TestAvatarOptions.TPose());
            var solver = new PelvisFollow(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            int lf = rig.Bone(HumanBodyBones.LeftFoot), rf = rig.Bone(HumanBodyBones.RightFoot), hips = rig.Bone(HumanBodyBones.Hips);
            Vector3 lf0 = ws.GetWorldPosition(lf), rf0 = ws.GetWorldPosition(rf);
            Quaternion lfr0 = ws.GetWorldRotation(lf);

            var request = new IkRequest();
            PelvisFollow.PinLimbs(request, ws, rig.Rig);
            Vector3 hipsTarget = ws.GetWorldPosition(hips) + new Vector3(0.05f, -0.15f, 0.04f);
            Quaternion hipsRot = PoseMath.AngleAxis(0.2f, new Vector3(0f, 1f, 0f));
            request.Set(IkEffector.Hips, EffectorGoal.AtPose(hipsTarget, PoseMath.Mul(hipsRot, ws.GetWorldRotation(hips))));
            solver.Solve(ws, request);

            Assert.Less(PoseMath.Length(ws.GetWorldPosition(hips) - hipsTarget), 1e-5f);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(lf) - lf0), 1e-4f);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(rf) - rf0), 1e-4f);
            Assert.Less(PoseMath.Angle(ws.GetWorldRotation(lf), lfr0) * PoseMath.Rad2Deg, 0.01f, "foot rotation is pinned too");
            Assert.IsTrue(solver.AffectsRoot(request));
            var mask = new bool[BoneTopology.HumanBoneCount];
            solver.MarkAffectedBones(request, mask);
            Assert.IsTrue(mask[(int)HumanBodyBones.Hips] && mask[(int)HumanBodyBones.LeftLowerLeg] && mask[(int)HumanBodyBones.RightFoot]);
        }

        [Test]
        public void CompositeSolver_AppliesInOrder_AndCombinesMasks()
        {
            var rig = TestRig.Create();
            var composite = new CompositeSolver(new PelvisFollow(rig.Rig), new LookAtSolver(rig.Rig));
            var ws = rig.CreateZeroPoseWorkspace();
            var request = new IkRequest();
            PelvisFollow.PinLimbs(request, ws, rig.Rig);
            request.Set(IkEffector.Hips, EffectorGoal.AtPosition(ws.GetWorldPosition(rig.Rig.Hips) + new Vector3(0f, -0.1f, 0f)));
            Vector3 target = ws.GetWorldPosition(rig.Rig.Head) + new Vector3(0f, -0.5f, 1f);
            request.LookAt = LookAtGoal.At(target);
            composite.Solve(ws, request);
            Assert.Less(LookAtSolver.MeasureError(ws, rig.Rig, target, out _), 1e-3f);
            var mask = new bool[BoneTopology.HumanBoneCount];
            composite.MarkAffectedBones(request, mask);
            Assert.IsTrue(mask[(int)HumanBodyBones.Head] && mask[(int)HumanBodyBones.Hips]);
            Assert.IsTrue(composite.AffectsRoot(request));
            Assert.Throws<ArgumentException>(() => new CompositeSolver(null, null));
        }
    }
}
