using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>関節のピン止め（Docs/Impl/PIN_DESIGN.md）。</summary>
    public class JointPinTests
    {
        private TestRig m_Rig;
        private HumanoidPoseContext m_Context;
        private ClipDocument m_Doc;
        private ViewportState m_Viewport;
        private CommandBus m_Bus;
        private HumanPoseData m_Base;

        [SetUp]
        public void SetUp()
        {
            m_Rig = TestRig.Create();
            m_Context = new HumanoidPoseContext(m_Rig.Converter, m_Rig.Rig, m_Rig.ZeroPose);
            m_Doc = new ClipDocument(60f, 60);
            m_Viewport = new ViewportState();
            m_Bus = new CommandBus(m_Doc, new History()) { Viewport = m_Viewport };
            // 肘と膝を少し曲げた姿勢を基準にする
            m_Base = m_Rig.ZeroPose.Clone();
            foreach (var name in new[] { "Left Forearm Stretch", "Right Forearm Stretch", "Left Lower Leg Stretch", "Right Lower Leg Stretch" })
                m_Base.Muscles[MuscleByClipName(name).Index] = 0.4f;
        }

        private JointPin Pin(PinJoint joint)
        {
            Assert.IsTrue(JointPinOperation.TryCapture(m_Context.Converter, m_Context.Rig, m_Base, joint, out var pin));
            m_Viewport.Pins.Set(pin);
            return pin;
        }

        private ChannelValues Apply(ChannelValues proposed, params PinJoint[] manipulated) =>
            JointPinOperation.Apply(m_Context.Converter, m_Context.Rig, m_Base, proposed, m_Viewport.Pins, manipulated);

        private Vector3 PositionOf(PinJoint joint, IReadOnlyChannelValues values)
        {
            var pose = m_Base.Clone();
            foreach (var kv in values)
            {
                if (kv.Key.Kind == ChannelKind.Muscle) pose.Muscles[kv.Key.Index] = kv.Value;
                else if (kv.Key.Index < 3)
                {
                    var p = pose.BodyPosition;
                    p[kv.Key.Index] = kv.Value;
                    pose.BodyPosition = p;
                }
                else
                {
                    var q = pose.BodyRotation;
                    q[kv.Key.Index - 3] = kv.Value;
                    pose.BodyRotation = q;
                }
            }
            var ws = m_Context.CreateWorkspace(pose);
            return ws.GetWorldPosition(m_Context.Rig.GetBoneIndex(JointPinOperation.BoneOf(joint)));
        }

        private static ChannelValues One(string muscle, float value)
        {
            var v = new ChannelValues();
            v.Set(MuscleByClipName(muscle), value);
            return v;
        }

        [Test]
        public void NoPins_LeavesTheValuesAsTheyAre()
        {
            var result = Apply(One("Left Arm Down-Up", 0.5f));
            Assert.AreEqual(1, result.Count);
        }

        [Test]
        public void WristPin_HoldsWhileTheSpineAndUpperArmMove()
        {
            var pin = Pin(PinJoint.LeftHand);
            foreach (var proposed in new[] { One("Spine Front-Back", 0.2f), One("Left Arm Down-Up", 0.15f) })
            {
                Assert.Greater(Vector3.Distance(PositionOf(PinJoint.LeftHand, proposed), pin.Position), 0.01f, "the edit moves the unpinned wrist");
                var result = Apply(proposed);
                Assert.Less(Vector3.Distance(PositionOf(PinJoint.LeftHand, result), pin.Position), 0.01f);
            }
        }

        [Test]
        public void ElbowPin_HoldsWhileTheUpperArmRotates()
        {
            var pin = Pin(PinJoint.LeftElbow);
            var proposed = One("Left Arm Front-Back", 0.4f);
            Assert.Greater(Vector3.Distance(PositionOf(PinJoint.LeftElbow, proposed), pin.Position), 0.01f);
            Assert.Less(Vector3.Distance(PositionOf(PinJoint.LeftElbow, Apply(proposed)), pin.Position), 0.01f);
        }

        [Test]
        public void SatisfiedPin_AddsNothing()
        {
            Pin(PinJoint.LeftFoot);
            var result = Apply(new ChannelValues());
            Assert.AreEqual(0, result.Count);
        }

        [Test]
        public void ManipulatedJoint_IsNotHeld_AndThePinFollows_AndUndoBringsItBack()
        {
            var pin = Pin(PinJoint.LeftHand);
            var proposed = One("Left Hand Down-Up", 0.6f);
            var manipulated = JointPinOperation.ManipulatedBy(proposed.Channels);
            CollectionAssert.Contains(manipulated, PinJoint.LeftHand);
            var result = JointPinOperation.Apply(m_Context.Converter, m_Context.Rig, m_Base, proposed, m_Viewport.Pins, manipulated);
            Assert.AreEqual(1, result.Count, "rotating the pinned wrist itself is not undone by its pin");

            using (m_Viewport.Overrides.Record())
            {
                JointPinOperation.Follow(m_Context.Converter, m_Context.Rig, m_Base, result, m_Viewport.Pins, manipulated);
                m_Viewport.Overrides.SetPending(result);
            }
            Assert.IsTrue(m_Viewport.Pins.TryGet(PinJoint.LeftHand, out var moved));
            Assert.Greater(Quaternion.Angle(moved.Rotation, pin.Rotation), 5f);
            Assert.AreEqual(1, m_Bus.History.Count);

            Assert.IsTrue(m_Bus.Undo());
            Assert.IsTrue(m_Viewport.Pins.TryGet(PinJoint.LeftHand, out var undone));
            Assert.IsTrue(undone.SameTarget(pin));
            Assert.IsTrue(m_Bus.Redo());
            m_Viewport.Pins.TryGet(PinJoint.LeftHand, out var redone);
            Assert.IsTrue(redone.SameTarget(moved));

            m_Viewport.Pins.Remove(PinJoint.LeftHand);
            m_Bus.Undo();
            Assert.IsFalse(m_Viewport.Pins.IsPinned(PinJoint.LeftHand), "undo does not bring back a removed pin");
        }

        [Test]
        public void IkDrag_OfTheHips_HoldsThePinnedWrist()
        {
            var overrides = m_Viewport.Overrides;
            var drag = IkDragOperation.Begin(m_Context, m_Doc, overrides, 0, IkHandle.Hips);
            var ws = m_Context.CreateWorkspace(m_Context.RestPose);
            int hand = m_Context.Rig.GetBoneIndex(HumanBodyBones.LeftHand);
            Assert.IsTrue(JointPinOperation.TryCapture(m_Context.Converter, m_Context.Rig, m_Context.RestPose, PinJoint.LeftHand, out var pin));
            m_Viewport.Pins.Set(pin);
            drag.Pins = m_Viewport.Pins;
            drag.Update(drag.StartPosition + new Vector3(0f, -0.04f, 0f));

            var pose = m_Context.RestPose.Clone();
            foreach (var kv in overrides.Interaction)
                if (kv.Key.Kind == ChannelKind.Muscle) pose.Muscles[kv.Key.Index] = kv.Value;
                else if (kv.Key.Index < 3)
                {
                    var p = pose.BodyPosition;
                    p[kv.Key.Index] = kv.Value;
                    pose.BodyPosition = p;
                }
            m_Rig.Converter.MusclesToWorkspace(pose, ws);
            Assert.Less(Vector3.Distance(ws.GetWorldPosition(hand), pin.Position), 0.01f);
            drag.Cancel();
        }
    }
}
