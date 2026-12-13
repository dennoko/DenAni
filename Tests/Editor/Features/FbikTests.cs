using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Editor.Features.Fbik;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.IK.Xpbd;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>全身 IK とセッションの上書きバッファの接続（TestRig の上で。シーンを使わない）。</summary>
    public class FbikTests
    {
        private TestRig m_Rig;
        private FbikController m_Controller;

        [SetUp]
        public void SetUp()
        {
            m_Rig = TestRig.Create();
            m_Controller = new FbikController(m_Rig.Converter, m_Rig.Rig);
        }

        [TearDown]
        public void TearDown() => m_Controller.Dispose();

        private static ChannelValues StandingPose()
        {
            var v = new ChannelValues();
            v.Set(ChannelId.Root(1), 0.95f);
            v.Set(ChannelId.Root(6), 1f);
            return v;
        }

        [Test]
        public void Drag_WritesInteraction_EndCommitsToPending()
        {
            var overrides = new ChannelOverrideBuffer();
            m_Controller.BeginDrag(StandingPose(), IkEffector.LeftHand);
            Assert.IsTrue(m_Controller.IsDragging);
            var start = m_Controller.GetEffectorStartPosition();
            var target = start + new Vector3(0.05f, 0.15f, 0.1f);

            var r = m_Controller.UpdateDrag(target, null, overrides);
            Assert.IsTrue(overrides.HasInteraction);
            Assert.IsFalse(overrides.HasPending);
            Assert.Greater(r.Values.Count, 0);
            Assert.LessOrEqual(m_Controller.Solver.IterationsOverride, m_Controller.Budget.MaxIterations);

            var end = m_Controller.EndDrag(target, null, overrides);
            Assert.IsFalse(m_Controller.IsDragging);
            Assert.IsFalse(overrides.HasInteraction);
            Assert.IsTrue(overrides.HasPending);
            Assert.AreEqual(0, m_Controller.Solver.IterationsOverride, "the final solve uses the configured iterations");
            Assert.Less(end.PositionError, 0.05f, "the hand reaches a nearby target");

            // 解いた姿勢では手が目標の近くにある
            var solved = StandingPose();
            overrides.ApplyTo(solved);
            var pose = PoseSampling.ToHumanPose(solved);
            var ws = m_Rig.CreateWorkspace(pose);
            Assert.Less(Vector3.Distance(target, ws.GetWorldPosition(m_Rig.Bone(HumanBodyBones.LeftHand))), 0.05f);
        }

        [Test]
        public void Cancel_ClearsInteraction()
        {
            var overrides = new ChannelOverrideBuffer();
            m_Controller.BeginDrag(StandingPose(), IkEffector.RightFoot);
            m_Controller.UpdateDrag(m_Controller.GetEffectorStartPosition() + Vector3.forward * 0.1f, null, overrides);
            Assert.IsTrue(overrides.HasInteraction);
            m_Controller.CancelDrag(overrides);
            Assert.IsTrue(overrides.IsEmpty);
            Assert.IsFalse(m_Controller.IsDragging);
            Assert.Throws<System.InvalidOperationException>(() => m_Controller.UpdateDrag(Vector3.zero, null, overrides));
        }

        [Test]
        public void SettingsAndCenterOfMass()
        {
            var settings = new FbikSettingsExtension { Iterations = 7, RootLead = 2f, Stiffness = FbikStiffness.Stiff, TwoBoneSnap = false };
            var xs = new XpbdSettings();
            settings.ApplyTo(xs);
            Assert.AreEqual(7, xs.Iterations);
            Assert.AreEqual(1f, xs.RootLead);
            Assert.IsFalse(xs.TwoBoneSnap);
            Assert.Less(xs.StiffnessCompliance, new XpbdSettings().StiffnessCompliance);

            m_Controller.ApplySettings(settings, null, null);
            Assert.AreEqual(7, m_Controller.Solver.Settings.Iterations);

            var com = m_Controller.ComputeCenterOfMass(StandingPose());
            Assert.That(com.y, Is.InRange(0.5f, 1.3f), "the center of mass is around the hips");
            var ground = CenterOfMass.ProjectToGround(com, 0f);
            Assert.AreEqual(0f, ground.y, 1e-5f);
            Assert.AreEqual(com.x, ground.x, 1e-5f);
        }
    }
}
