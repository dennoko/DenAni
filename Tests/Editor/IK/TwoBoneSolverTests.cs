using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.IK
{
    /// <summary>TwoBoneSolver のテスト（TestRig = FakeHumanoidConverter の上で。決定的）。</summary>
    public class TwoBoneSolverTests
    {
        /// <summary>到達誤差の上限（0.1 mm）。</summary>
        private const float ReachTolerance = 1e-4f;

        private static IEnumerable<TestCaseData> Variants()
        {
            yield return new TestCaseData(TestAvatarOptions.TPose()).SetName("TPose");
            yield return new TestCaseData(TestAvatarOptions.APose()).SetName("APose");
            yield return new TestCaseData(new TestAvatarOptions { AxisStyle = TestBoneAxisStyle.AlongBone, Pose = TestRestPose.APose }).SetName("AlongBoneAPose");
            yield return new TestCaseData(TestAvatarOptions.NonUniformScale()).SetName("NonUniformScale");
            yield return new TestCaseData(TestAvatarOptions.WithHeight(2.2f)).SetName("Height2_2");
            yield return new TestCaseData(new TestAvatarOptions { RootEuler = new Vector3(0f, 120f, 0f), RootPosition = new Vector3(2f, 0.3f, 1f) }).SetName("PlacedRoot");
        }

        private static Vector3 Forward(IPoseWorkspace ws) => PoseMath.Rotate(ws.GetWorldRotation(0), new Vector3(0f, 0f, 1f));

        /// <summary>中間の関節の、根元→末端の直線からのずれ（曲げの向き）。</summary>
        private static Vector3 ElbowOffset(IPoseWorkspace ws, LimbChain chain)
        {
            Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
            Vector3 b = ws.GetWorldPosition(chain.MidIndex);
            Vector3 c = ws.GetWorldPosition(chain.EndIndex);
            Vector3 line = PoseMath.Normalize(c - a);
            return PoseMath.RejectFrom(b - a, line);
        }

        private static Vector3 NaturalPole(IPoseWorkspace ws, LimbChain chain) =>
            PoseMath.Rotate(ws.GetWorldRotation(chain.ParentIndex), chain.PoleParentLocal);

        [TestCaseSource(nameof(Variants))]
        public void ReachableTargets_ErrorBelowTenthOfMillimeter(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var solver = new TwoBoneSolver(rig.Rig);
            var rng = new TestRandom(11);
            float worst = 0f;
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.Rig.GetLimb((LimbId)l);
                var ws = rig.CreateZeroPoseWorkspace();
                for (int i = 0; i < 40; i++)
                {
                    // 半分は直前の解から（KeepCurrent の経路）、半分はゼロ姿勢から
                    if (i % 2 == 0) ws = rig.CreateZeroPoseWorkspace();
                    Vector3 root = ws.GetWorldPosition(chain.UpperIndex);
                    float total = PoseMath.Length(ws.GetWorldPosition(chain.MidIndex) - root) + PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - ws.GetWorldPosition(chain.MidIndex));
                    Vector3 target = root + rng.OnUnitSphere() * (total * rng.Range(0.3f, 0.95f));
                    float error = solver.SolveLimb(ws, chain, LimbSolveTarget.At(target));
                    float measured = PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - target);
                    Assert.Less(measured, ReachTolerance, $"{chain.Limb} #{i}: target {target}, error {measured}");
                    Assert.AreEqual(measured, error, 1e-5f, "returned error equals the measured error");
                    worst = Mathf.Max(worst, measured);
                }
            }
            TestContext.WriteLine($"worst reach error: {worst * 1000f:F5} mm");
        }

        [TestCaseSource(nameof(Variants))]
        public void Solve_ViaRequest_MovesOnlyActiveLimbs(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var solver = new TwoBoneSolver(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            int leftHand = rig.Bone(HumanBodyBones.LeftHand);
            int rightHand = rig.Bone(HumanBodyBones.RightHand);
            int leftFoot = rig.Bone(HumanBodyBones.LeftFoot);
            Vector3 rightBefore = ws.GetWorldPosition(rightHand);
            Vector3 footBefore = ws.GetWorldPosition(leftFoot);
            // 肩から約 0.41 m（腕の長さ約 0.48 m の内側。届く目標）
            Vector3 target = ws.GetWorldPosition(leftHand) + PoseMath.Rotate(ws.GetWorldRotation(0), new Vector3(0.15f, -0.2f, 0.15f)) * (options.Height / 1.6f);

            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
            solver.Solve(ws, request);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(leftHand) - target), ReachTolerance);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(rightHand) - rightBefore), 1e-6f);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(leftFoot) - footBefore), 1e-6f);

            var mask = new bool[BoneTopology.HumanBoneCount];
            solver.MarkAffectedBones(request, mask);
            Assert.IsTrue(mask[(int)HumanBodyBones.LeftUpperArm] && mask[(int)HumanBodyBones.LeftLowerArm] && mask[(int)HumanBodyBones.LeftHand]);
            Assert.IsFalse(mask[(int)HumanBodyBones.RightUpperArm]);
            Assert.IsFalse(solver.AffectsRoot(request));
        }

        /// <summary>中間の関節はヒンジとして曲がる（曲げ軸が上位と中間のボーンで一致し続ける）。曲げの向きは自然な曲げ方向。</summary>
        [TestCaseSource(nameof(Variants))]
        public void BendsAsHinge_TowardNaturalPole(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var rng = new TestRandom(12);
            // 非均一スケール（せん断）では、中間のボーンを末端へ向ける回転の軸がヒンジ軸と厳密には一致しないので、許容を広げる
            bool sheared = options.RootScale != Vector3.one || options.ArmatureScale != Vector3.one;
            float hingeTolerance = sheared ? 2f : 0.05f;
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.Rig.GetLimb((LimbId)l);
                for (int i = 0; i < 20; i++)
                {
                    var ws = rig.CreateZeroPoseWorkspace();
                    Vector3 root = ws.GetWorldPosition(chain.UpperIndex);
                    Vector3 target = root + rng.OnUnitSphere() * (chain.TotalLength * rng.Range(0.4f, 0.9f));
                    TwoBoneSolver.SolveLimb(ws, chain, LimbSolveTarget.At(target, SwivelMode.Natural), 0.9999f, 4, 1e-6f);
                    Vector3 nUpper = PoseMath.Rotate(ws.GetWorldRotation(chain.UpperIndex), chain.BendNormalUpperLocal);
                    Vector3 nMid = PoseMath.Rotate(ws.GetWorldRotation(chain.MidIndex), chain.BendNormalMidLocal);
                    Assert.Less(PoseMath.AngleBetween(nUpper, nMid) * PoseMath.Rad2Deg, hingeTolerance, $"{chain.Limb} #{i}: hinge axes diverged");

                    Vector3 u = PoseMath.Normalize(target - root);
                    Vector3 pole = PoseMath.Normalize(PoseMath.RejectFrom(NaturalPole(ws, chain), u));
                    Vector3 offset = PoseMath.Normalize(ElbowOffset(ws, chain));
                    if (PoseMath.Length(PoseMath.RejectFrom(NaturalPole(ws, chain), u)) < 0.2f) continue; // ポールが軸とほぼ平行な目標は除く
                    Assert.Greater(PoseMath.Dot(offset, pole), 0.99f, $"{chain.Limb} #{i}: bent away from the natural pole");
                }
            }
        }

        /// <summary>届かない目標を連続して動かしても、中間の関節が反対側へ跳ばない。末端は目標の方向へ伸びきる。</summary>
        [TestCaseSource(nameof(Variants))]
        public void UnreachableTargets_DoNotFlip(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var solver = new TwoBoneSolver(rig.Rig);
            // 非均一スケール（せん断）では、伸ばしきった手足の向きが目標の方向から少しずれる（1° 未満）
            bool sheared = options.RootScale != Vector3.one || options.ArmatureScale != Vector3.one;
            float pointing = sheared ? 0.9998f : 0.99999f;
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.Rig.GetLimb((LimbId)l);
                var ws = rig.CreateZeroPoseWorkspace();
                Vector3 root = ws.GetWorldPosition(chain.UpperIndex);
                Vector3 fwd = Forward(ws);
                Vector3 up = PoseMath.Rotate(ws.GetWorldRotation(0), new Vector3(0f, 1f, 0f));
                Vector3 side = PoseMath.Cross(up, fwd);
                Vector3 prevOffset = Vector3.zero;
                // 届かない距離（全長の 1.5 倍）で、曲げ方向の軸（前後）に垂直な面の上を一周する。
                // 目標が曲げ方向の軸を通る場合は、どの解法でも曲げ平面が決まらない（特異点）ので、軸からは 60° 以上離す。
                for (int step = 0; step <= 72; step++)
                {
                    float t = step * 5f * PoseMath.Deg2Rad;
                    Vector3 dir = PoseMath.Normalize(side * Mathf.Cos(t) + up * Mathf.Sin(t) + fwd * (0.3f * Mathf.Sin(3f * t)));
                    // 届く・届かないの境界付近も交互に通す
                    float ratio = step % 3 == 0 ? 1.002f : 1.5f;
                    Vector3 target = root + dir * (chain.TotalLength * ratio);
                    solver.SolveLimb(ws, chain, LimbSolveTarget.At(target));

                    Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
                    Vector3 b = ws.GetWorldPosition(chain.MidIndex);
                    Vector3 end = ws.GetWorldPosition(chain.EndIndex);
                    // 非均一スケールでは見かけの長さが姿勢で変わるので、今の長さで判定する
                    float current = PoseMath.Length(b - a) + PoseMath.Length(end - b);
                    if (PoseMath.Length(target - a) >= current * solver.ReachRatio)
                    {
                        Assert.Greater(PoseMath.Length(end - a), current * 0.999f, $"{chain.Limb} step {step}: limb should be (nearly) straight");
                        Assert.Greater(PoseMath.Dot(PoseMath.Normalize(end - a), PoseMath.Normalize(target - a)), pointing, $"{chain.Limb} step {step}: end should point at the target");
                    }
                    else
                    {
                        Assert.Less(PoseMath.Length(end - target), ReachTolerance, $"{chain.Limb} step {step}: reachable target");
                    }

                    Vector3 offset = ElbowOffset(ws, chain);
                    Assert.Greater(PoseMath.Length(offset), 0f);
                    Vector3 n = PoseMath.Normalize(offset);
                    if (step > 0)
                    {
                        float jump = PoseMath.AngleBetween(prevOffset, n) * PoseMath.Rad2Deg;
                        Assert.Less(jump, 45f, $"{chain.Limb} step {step}: the bend direction flipped ({jump:F1}°)");
                    }
                    // 曲げは自然な曲げ方向の側にとどまる。KeepCurrent は今の曲げ平面を引き継ぐので、目標を動かすと曲げ平面は少しずつ回る
                    // （非均一スケールでは特に）。ここでは反対側（自然な曲げ方向と 90° 以上離れた側）へ行かないことだけを確かめる
                    Assert.Greater(PoseMath.Dot(n, PoseMath.Normalize(PoseMath.RejectFrom(NaturalPole(ws, chain), PoseMath.Normalize(end - a)))), 0f, $"{chain.Limb} step {step}: bent to the wrong side");
                    prevOffset = n;
                }
            }
        }

        [Test]
        public void StraightLimb_UnreachableTarget_BendsTowardNaturalPole()
        {
            var rig = TestRig.Create();
            var solver = new TwoBoneSolver(rig.Rig);
            for (int l = 0; l < Limbs.Count; l++)
            {
                var chain = rig.Rig.GetLimb((LimbId)l);
                var ws = rig.CreateZeroPoseWorkspace();
                Vector3 root = ws.GetWorldPosition(chain.UpperIndex);
                // 今の向きのまま遠くへ（まっすぐの手足に、届かない目標）
                Vector3 dir = PoseMath.Normalize(ws.GetWorldPosition(chain.EndIndex) - root);
                solver.SolveLimb(ws, chain, LimbSolveTarget.At(root + dir * chain.TotalLength * 3f));
                Vector3 pole = PoseMath.Normalize(PoseMath.RejectFrom(NaturalPole(ws, chain), dir));
                Assert.Greater(PoseMath.Dot(PoseMath.Normalize(ElbowOffset(ws, chain)), pole), 0.9f, chain.Limb.ToString());
            }
        }

        [Test]
        public void RotationGoal_IsApplied()
        {
            var rig = TestRig.Create(TestAvatarOptions.APose());
            var solver = new TwoBoneSolver(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            int hand = rig.Bone(HumanBodyBones.RightHand);
            Quaternion goalRot = PoseMath.Mul(PoseMath.AngleAxis(0.8f, new Vector3(0.3f, 1f, 0.2f)), ws.GetWorldRotation(hand));
            Vector3 goalPos = ws.GetWorldPosition(hand) + new Vector3(-0.1f, -0.2f, 0.15f);
            var request = new IkRequest();
            request.Set(IkEffector.RightHand, EffectorGoal.AtPose(goalPos, goalRot));
            solver.Solve(ws, request);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(hand) - goalPos), ReachTolerance);
            Assert.Less(PoseMath.Angle(ws.GetWorldRotation(hand), goalRot) * PoseMath.Rad2Deg, 0.01f);
        }

        [Test]
        public void PoleTarget_SetsBendDirection()
        {
            var rig = TestRig.Create();
            var solver = new TwoBoneSolver(rig.Rig);
            var ws = rig.CreateZeroPoseWorkspace();
            var chain = rig.Rig.GetLimb(LimbId.LeftArm);
            Vector3 root = ws.GetWorldPosition(chain.UpperIndex);
            Vector3 target = root + new Vector3(-0.25f, -0.2f, 0.1f);
            Vector3 polePos = root + new Vector3(-0.2f, 0.3f, 0f); // 肘を上へ
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
            request.Set(IkEffector.LeftElbow, EffectorGoal.AtPosition(polePos));
            solver.Solve(ws, request);
            Vector3 u = PoseMath.Normalize(target - root);
            Vector3 expected = PoseMath.Normalize(PoseMath.RejectFrom(polePos - root, u));
            Assert.Greater(PoseMath.Dot(PoseMath.Normalize(ElbowOffset(ws, chain)), expected), 0.999f);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - target), ReachTolerance);
        }

        [Test]
        public void NaturalSwivel_RotatesBendPlane()
        {
            var rig = TestRig.Create();
            var chain = rig.Rig.GetLimb(LimbId.RightLeg);
            var ws0 = rig.CreateZeroPoseWorkspace();
            Vector3 root = ws0.GetWorldPosition(chain.UpperIndex);
            Vector3 target = root + new Vector3(0f, -0.6f, 0.15f);
            var t = LimbSolveTarget.At(target, SwivelMode.Natural);
            TwoBoneSolver.SolveLimb(ws0, chain, t, 0.9999f, 4, 1e-6f);
            var ws1 = rig.CreateZeroPoseWorkspace();
            t.SwivelRadians = 30f * PoseMath.Deg2Rad;
            TwoBoneSolver.SolveLimb(ws1, chain, t, 0.9999f, 4, 1e-6f);
            float angle = PoseMath.AngleBetween(ElbowOffset(ws0, chain), ElbowOffset(ws1, chain)) * PoseMath.Rad2Deg;
            Assert.AreEqual(30f, angle, 0.1f);
            Assert.Less(PoseMath.Length(ws1.GetWorldPosition(chain.EndIndex) - target), ReachTolerance);

            // KeepCurrent はスウィベル角を足さない（解き直しても回転が積み重ならない）
            var keep = LimbSolveTarget.At(target, SwivelMode.KeepCurrent);
            keep.SwivelRadians = 1f;
            Vector3 before = ElbowOffset(ws1, chain);
            TwoBoneSolver.SolveLimb(ws1, chain, keep, 0.9999f, 4, 1e-6f);
            Assert.Less(PoseMath.AngleBetween(before, ElbowOffset(ws1, chain)) * PoseMath.Rad2Deg, 0.01f);
        }

        [Test]
        public void PartialWeight_MovesPartway()
        {
            var rig = TestRig.Create();
            var ws = rig.CreateZeroPoseWorkspace();
            var chain = rig.Rig.GetLimb(LimbId.LeftLeg);
            Vector3 start = ws.GetWorldPosition(chain.EndIndex);
            Vector3 target = start + new Vector3(0f, 0.2f, 0.2f);
            var t = LimbSolveTarget.At(target);
            t.PositionWeight = 0.5f;
            TwoBoneSolver.SolveLimb(ws, chain, t, 0.9999f, 4, 1e-6f);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - (start + (target - start) * 0.5f)), ReachTolerance);
            t.PositionWeight = 0f;
            Vector3 now = ws.GetWorldPosition(chain.EndIndex);
            TwoBoneSolver.SolveLimb(ws, chain, t, 0.9999f, 4, 1e-6f);
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(chain.EndIndex) - now), 1e-6f);
        }

        [Test]
        public void IkAnchor_RoundTrip()
        {
            var rng = new TestRandom(13);
            Vector3 fp = rng.InsideUnitSphere();
            Quaternion fr = rng.Rotation();
            Vector3 wp = rng.InsideUnitSphere();
            Quaternion wr = rng.Rotation();
            var anchor = IkAnchor.FromWorld(wp, wr, fp, fr);
            anchor.ToWorld(fp, fr, out var p, out var r);
            Assert.Less(PoseMath.Length(p - wp), 1e-5f);
            Assert.Less(PoseMath.Angle(r, wr) * PoseMath.Rad2Deg, 1e-2f);
        }

        [Test]
        public void IkRequest_HelpersAndCopy()
        {
            Assert.AreEqual(IkEffector.RightFoot, IkRequest.EndEffectorOf(LimbId.RightLeg));
            Assert.AreEqual(IkEffector.LeftKnee, IkRequest.PoleEffectorOf(LimbId.LeftLeg));
            Assert.IsTrue(IkRequest.TryGetLimb(IkEffector.RightHand, out var limb));
            Assert.AreEqual(LimbId.RightArm, limb);
            Assert.IsFalse(IkRequest.TryGetLimb(IkEffector.Head, out _));

            var rig = TestRig.Create(TestAvatarOptions.Minimal());
            Assert.AreEqual(rig.Bone(HumanBodyBones.Chest), IkRequest.BoneIndexOf(rig.Rig, IkEffector.Chest));

            var r = new IkRequest();
            r.Set(IkEffector.Hips, EffectorGoal.AtPosition(new Vector3(1f, 2f, 3f)));
            r.SetSwivel(LimbId.LeftArm, 0.5f);
            r.LookAt = LookAtGoal.At(Vector3.one);
            var c = r.Clone();
            r.Clear();
            Assert.IsFalse(r.IsActive(IkEffector.Hips));
            Assert.IsTrue(c.IsActive(IkEffector.Hips));
            Assert.AreEqual(0.5f, c.GetSwivel(LimbId.LeftArm));
            Assert.IsTrue(c.LookAt.Active);
        }
    }
}
