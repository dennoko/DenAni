using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.IK
{
    /// <summary>IM7: 末端のねじれの分配（LimbTwist、TwoBoneSolver の TwistShare）。</summary>
    public class LimbTwistTests
    {
        private static readonly Vector3 AxisX = new Vector3(1f, 0f, 0f);

        [Test]
        public void MeasureRoll_FindsTwistAboutAxis()
        {
            var target = PoseMath.Mul(PoseMath.AngleAxis(40f * PoseMath.Deg2Rad, AxisX), PoseMath.AngleAxis(20f * PoseMath.Deg2Rad, new Vector3(0f, 1f, 0f)));
            float roll = LimbTwist.MeasureRoll(PoseMath.Identity, target, AxisX);
            Assert.AreEqual(40f, roll * PoseMath.Rad2Deg, 0.01f);
        }

        [Test]
        public void ComputeMidRoll_RemovesTheTwist()
        {
            var mid = PoseMath.AngleAxis(30f * PoseMath.Deg2Rad, new Vector3(0f, 0f, 1f));
            var axis = PoseMath.Rotate(mid, AxisX);
            var target = PoseMath.Mul(PoseMath.Mul(mid, PoseMath.AngleAxis(-50f * PoseMath.Deg2Rad, AxisX)), PoseMath.AngleAxis(15f * PoseMath.Deg2Rad, new Vector3(0f, 0f, 1f)));
            var roll = LimbTwist.ComputeMidRoll(mid, target, axis, 1f, 3f);
            var newMid = PoseMath.Mul(roll, mid);
            Assert.AreEqual(0f, LimbTwist.MeasureRoll(newMid, target, axis) * PoseMath.Rad2Deg, 0.01f);
            // 軸そのものは動かない
            Assert.Less(PoseMath.Length(PoseMath.Rotate(newMid, AxisX) - axis), 1e-5f);
        }

        [Test]
        public void ComputeMidRoll_ClampsAndScalesByShare()
        {
            var target = PoseMath.AngleAxis(100f * PoseMath.Deg2Rad, AxisX);
            var clamped = LimbTwist.ComputeMidRoll(PoseMath.Identity, target, AxisX, 1f, 80f * PoseMath.Deg2Rad);
            Assert.AreEqual(80f, PoseMath.Angle(clamped) * PoseMath.Rad2Deg, 0.01f);
            var half = LimbTwist.ComputeMidRoll(PoseMath.Identity, target, AxisX, 0.5f, 3f);
            Assert.AreEqual(50f, PoseMath.Angle(half) * PoseMath.Rad2Deg, 0.01f);
            var none = LimbTwist.ComputeMidRoll(PoseMath.Identity, target, AxisX, 0f, 3f);
            Assert.AreEqual(0f, PoseMath.Angle(none), 1e-6f);
        }

        [Test]
        public void MidShare_UsesAvatarTwistSettings()
        {
            var t = TwistSettings.Default;
            Assert.AreEqual(1f, LimbTwist.MidShare(t, LimbId.LeftArm), 1e-6f);
            t.LowerLeg = 0.25f;
            Assert.AreEqual(0.5f, LimbTwist.MidShare(t, LimbId.RightLeg), 1e-6f);
            t.LowerArm = 0f;
            Assert.AreEqual(0f, LimbTwist.MidShare(t, LimbId.LeftArm), 1e-6f);
        }

        [Test]
        public void Solver_DistributesEndTwistToForearm_AndKeepsDefaultBehaviorWithoutShare()
        {
            var rig = TestRig.Create(TestAvatarOptions.TPose());
            var solver = new TwoBoneSolver(rig.Rig);
            var chain = rig.Rig.GetLimb(LimbId.LeftArm);

            var ws0 = rig.CreateZeroPoseWorkspace();
            Vector3 end0 = ws0.GetWorldPosition(chain.EndIndex);
            Vector3 mid0 = ws0.GetWorldPosition(chain.MidIndex);
            Vector3 axis = PoseMath.Normalize(end0 - mid0);
            var targetRot = PoseMath.Mul(PoseMath.AngleAxis(60f * PoseMath.Deg2Rad, axis), ws0.GetWorldRotation(chain.EndIndex));

            // 分配なし: 前腕は動かない
            var wsA = rig.CreateZeroPoseWorkspace();
            var goalA = LimbSolveTarget.At(end0);
            goalA.UseRotation = true;
            goalA.Rotation = targetRot;
            solver.SolveLimb(wsA, chain, goalA);
            Assert.Less(PoseMath.Angle(wsA.GetWorldRotation(chain.MidIndex), ws0.GetWorldRotation(chain.MidIndex)) * PoseMath.Rad2Deg, 2f);

            // 分配あり: 前腕がねじれ、末端の位置と回転は変わらない
            var wsB = rig.CreateZeroPoseWorkspace();
            var goalB = goalA;
            goalB.TwistShare = 1f;
            solver.SolveLimb(wsB, chain, goalB);
            float midTurn = PoseMath.Angle(wsB.GetWorldRotation(chain.MidIndex), ws0.GetWorldRotation(chain.MidIndex)) * PoseMath.Rad2Deg;
            Assert.AreEqual(60f, midTurn, 5f);
            Assert.Less(PoseMath.Length(wsB.GetWorldPosition(chain.EndIndex) - end0), 1e-3f);
            Assert.Less(PoseMath.Angle(wsB.GetWorldRotation(chain.EndIndex), targetRot) * PoseMath.Rad2Deg, 0.01f);
        }

        [Test]
        public void EffectorGoal_AtPose_DefaultsToNoTwist()
        {
            Assert.AreEqual(0f, EffectorGoal.AtPose(Vector3.zero, PoseMath.Identity).TwistShare);
            Assert.AreEqual(1f, EffectorGoal.AtPose(Vector3.zero, PoseMath.Identity, 1f).TwistShare);
        }
    }
}
