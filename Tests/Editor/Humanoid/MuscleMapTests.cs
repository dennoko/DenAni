using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    public class MuscleMapTests
    {
        [Test]
        public void MuscleCount_MatchesHumanTrait()
        {
            Assert.AreEqual(HumanTrait.MuscleCount, MuscleMap.MuscleCount);
            Assert.AreEqual(HumanTrait.MuscleCount, MuscleMap.All.Count);
        }

        [Test]
        public void TraitNames_MatchHumanTraitOrder()
        {
            var names = HumanTrait.MuscleName;
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
                Assert.AreEqual(names[i], MuscleMap.GetTraitName(i), "index " + i);
        }

        [Test]
        public void Bones_MatchHumanTrait()
        {
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
                Assert.AreEqual((HumanBodyBones)HumanTrait.BoneFromMuscle(i), MuscleMap.GetBone(i), MuscleMap.GetTraitName(i));
        }

        [Test]
        public void Dof_MatchesHumanTraitMuscleFromBone()
        {
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
            {
                int dof = MuscleMap.GetDof(i);
                Assert.That(dof, Is.InRange(0, 2), MuscleMap.GetTraitName(i));
                Assert.AreEqual(i, HumanTrait.MuscleFromBone((int)MuscleMap.GetBone(i), dof), MuscleMap.GetTraitName(i));
            }
        }

        [Test]
        public void DefaultLimits_MatchHumanTrait()
        {
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
            {
                Assert.AreEqual(HumanTrait.GetMuscleDefaultMin(i), MuscleMap.GetDefaultMin(i));
                Assert.AreEqual(HumanTrait.GetMuscleDefaultMax(i), MuscleMap.GetDefaultMax(i));
                Assert.LessOrEqual(MuscleMap.GetDefaultMin(i), MuscleMap.GetDefaultMax(i));
            }
        }

        [Test]
        public void ClipNames_AreUnique_AndRoundTrip()
        {
            var seen = new HashSet<string>();
            foreach (var info in MuscleMap.All)
            {
                Assert.IsTrue(seen.Add(info.ClipName), info.ClipName);
                Assert.IsTrue(MuscleMap.TryGetIndexByClipName(info.ClipName, out int idx));
                Assert.AreEqual(info.Index, idx);
                Assert.IsTrue(MuscleMap.TryGetIndexByTraitName(info.TraitName, out idx));
                Assert.AreEqual(info.Index, idx);
                Assert.IsTrue(MuscleMap.TryGetIndex(info.Channel, out idx));
                Assert.AreEqual(info.Index, idx);
            }
            Assert.IsFalse(MuscleMap.TryGetIndex(ChannelId.Root(0), out _));
            Assert.IsFalse(MuscleMap.TryGetIndexByClipName("Nope", out _));
        }

        [Test]
        public void FingerClipNames_UseAnimationClipFormat()
        {
            var fingers = MuscleMap.All.Where(m => m.Part == HumanPart.LeftFingers || m.Part == HumanPart.RightFingers).ToList();
            Assert.AreEqual(40, fingers.Count);
            foreach (var m in fingers)
            {
                StringAssert.IsMatch(@"^(Left|Right)Hand\.(Thumb|Index|Middle|Ring|Little)\.(1 Stretched|2 Stretched|3 Stretched|Spread)$", m.ClipName);
                Assert.AreNotEqual(m.TraitName, m.ClipName);
            }
            foreach (var m in MuscleMap.All.Except(fingers)) Assert.AreEqual(m.TraitName, m.ClipName);
        }

        [Test]
        public void Mirror_IsAnInvolution_WithConsistentSigns()
        {
            foreach (var m in MuscleMap.All)
            {
                int mirror = MuscleMap.GetMirror(m.Index);
                Assert.AreEqual(m.Index, MuscleMap.GetMirror(mirror), m.TraitName);
                Assert.AreEqual(1f, MuscleMap.GetMirrorSign(m.Index) * MuscleMap.GetMirrorSign(mirror), m.TraitName);
                var other = MuscleMap.Get(mirror);
                Assert.AreEqual(MuscleMap.GetMirrorBone(m.Bone), other.Bone, m.TraitName);
                Assert.AreEqual(MuscleMap.GetMirrorPart(m.Part), other.Part, m.TraitName);
                switch (m.Side)
                {
                    case BodySide.Center:
                        Assert.AreEqual(m.Index, mirror);
                        break;
                    case BodySide.Left:
                        Assert.AreEqual(BodySide.Right, other.Side);
                        Assert.AreEqual(1f, m.MirrorSign);
                        break;
                    case BodySide.Right:
                        Assert.AreEqual(BodySide.Left, other.Side);
                        break;
                }
            }
        }

        [TestCase("Spine Left-Right", -1f)]
        [TestCase("Spine Twist Left-Right", -1f)]
        [TestCase("Spine Front-Back", 1f)]
        [TestCase("Head Turn Left-Right", -1f)]
        [TestCase("Jaw Left-Right", -1f)]
        [TestCase("Jaw Close", 1f)]
        public void CenterMuscleSigns(string trait, float sign)
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName(trait, out int i));
            Assert.AreEqual(sign, MuscleMap.GetMirrorSign(i));
        }

        [Test]
        public void Parts_CoverAllMuscles()
        {
            int total = 0;
            foreach (HumanPart part in Enum.GetValues(typeof(HumanPart)))
            {
                var list = MuscleMap.GetMusclesOfPart(part);
                total += list.Count;
                foreach (int i in list) Assert.AreEqual(part, MuscleMap.GetPart(i));
                CollectionAssert.IsOrdered(list);
            }
            Assert.AreEqual(MuscleMap.MuscleCount, total);
            Assert.AreEqual(0, MuscleMap.GetMusclesOfPart(HumanPart.Root).Count);
            Assert.AreEqual(0, MuscleMap.GetMusclesOfPart(HumanPart.IkGoals).Count);
        }

        [Test]
        public void MusclesOfBone()
        {
            CollectionAssert.AreEqual(new[] { 39, 40, 41 }, MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftUpperArm));
            Assert.AreEqual(0, MuscleMap.GetMusclesOfBone(HumanBodyBones.Hips).Count);
            int total = 0;
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++) total += MuscleMap.GetMusclesOfBone((HumanBodyBones)b).Count;
            Assert.AreEqual(MuscleMap.MuscleCount, total);
        }

        [Test]
        public void PartOfBone_AndMirrorBone()
        {
            Assert.AreEqual(HumanPart.Body, MuscleMap.GetPartOfBone(HumanBodyBones.Hips));
            Assert.AreEqual(HumanPart.LeftFingers, MuscleMap.GetPartOfBone(HumanBodyBones.LeftLittleDistal));
            Assert.AreEqual(HumanPart.RightFingers, MuscleMap.GetPartOfBone(HumanBodyBones.RightThumbProximal));
            Assert.Throws<ArgumentOutOfRangeException>(() => MuscleMap.GetPartOfBone(HumanBodyBones.LastBone));
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
            {
                var bone = (HumanBodyBones)b;
                Assert.AreEqual(bone, MuscleMap.GetMirrorBone(MuscleMap.GetMirrorBone(bone)), bone.ToString());
            }
            Assert.AreEqual(HumanBodyBones.RightIndexIntermediate, MuscleMap.GetMirrorBone(HumanBodyBones.LeftIndexIntermediate));
            Assert.AreEqual(HumanBodyBones.Spine, MuscleMap.GetMirrorBone(HumanBodyBones.Spine));
        }

        [Test]
        public void Get_OutOfRange_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => MuscleMap.Get(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => MuscleMap.Get(MuscleMap.MuscleCount));
            Assert.Throws<ArgumentOutOfRangeException>(() => MuscleMap.GetDof(MuscleMap.MuscleCount));
        }
    }

    public class HumanChannelsTests
    {
        [Test]
        public void ChannelLists_HaveExpectedCounts()
        {
            Assert.AreEqual(7, HumanChannels.RootChannels.Count);
            Assert.AreEqual(28, HumanChannels.IkGoalChannels.Count);
            Assert.AreEqual(MuscleMap.MuscleCount, HumanChannels.MuscleChannels.Count);
            Assert.AreEqual(7, HumanChannels.RootProperties.Count);
        }

        [Test]
        public void ClipProperty_RoundTripsForAllHumanoidChannels()
        {
            var all = HumanChannels.RootChannels.Concat(HumanChannels.IkGoalChannels).Concat(HumanChannels.MuscleChannels).ToList();
            var seen = new HashSet<string>();
            foreach (var ch in all)
            {
                var prop = HumanChannels.GetClipPropertyName(ch);
                Assert.IsNotNull(prop, ch.ToString());
                Assert.IsTrue(seen.Add(prop), prop);
                Assert.IsTrue(HumanChannels.TryParseClipProperty(prop, out var back), prop);
                Assert.AreEqual(ch, back);
            }
            CollectionAssert.AreEqual(HumanChannels.RootProperties, HumanChannels.RootChannels.Select(HumanChannels.GetClipPropertyName));
        }

        [Test]
        public void Accessors()
        {
            Assert.AreEqual("RootT.y", HumanChannels.GetClipPropertyName(HumanChannels.RootT(1)));
            Assert.AreEqual("RootQ.w", HumanChannels.GetClipPropertyName(HumanChannels.RootQ(3)));
            Assert.AreEqual("LeftHandT.z", HumanChannels.GetClipPropertyName(HumanChannels.IkGoalT(AvatarIKGoal.LeftHand, 2)));
            Assert.AreEqual("RightFootQ.x", HumanChannels.GetClipPropertyName(HumanChannels.IkGoalQ(AvatarIKGoal.RightFoot, 0)));
            Assert.AreEqual("RightFootQ.x", HumanChannels.GetIkGoalPropertyName(AvatarIKGoal.RightFoot, PoseComponent.QX));
            Assert.Throws<ArgumentOutOfRangeException>(() => HumanChannels.RootT(3));
            Assert.Throws<ArgumentOutOfRangeException>(() => HumanChannels.RootQ(4));
        }

        [Test]
        public void Mirror_IsAnInvolutionForAllHumanoidChannels()
        {
            var all = HumanChannels.RootChannels.Concat(HumanChannels.IkGoalChannels).Concat(HumanChannels.MuscleChannels);
            foreach (var ch in all)
            {
                Assert.IsTrue(HumanChannels.TryGetMirror(ch, out var m, out float s1), ch.ToString());
                Assert.IsTrue(HumanChannels.TryGetMirror(m, out var back, out float s2));
                Assert.AreEqual(ch, back);
                Assert.AreEqual(1f, s1 * s2);
                Assert.AreEqual(ch.Kind, m.Kind);
            }
        }

        [Test]
        public void Mirror_RootAndIkSigns()
        {
            float[] expected = { -1f, 1f, 1f, 1f, -1f, -1f, 1f };
            for (int c = 0; c < 7; c++)
            {
                HumanChannels.TryGetMirror(ChannelId.Root(c), out var m, out float s);
                Assert.AreEqual(ChannelId.Root(c), m);
                Assert.AreEqual(expected[c], s, ((PoseComponent)c).ToString());
                HumanChannels.TryGetMirror(ChannelId.IkGoal(AvatarIKGoal.LeftHand, (PoseComponent)c), out m, out s);
                Assert.AreEqual(ChannelId.IkGoal(AvatarIKGoal.RightHand, (PoseComponent)c), m);
                Assert.AreEqual(expected[c], s);
            }
            HumanChannels.TryGetMirror(ChannelId.IkGoal(AvatarIKGoal.RightFoot, PoseComponent.TY), out var foot, out _);
            Assert.AreEqual(ChannelId.IkGoal(AvatarIKGoal.LeftFoot, PoseComponent.TY), foot);
        }

        [Test]
        public void Mirror_BindingIsNotSupported()
        {
            var ch = ChannelId.ForBinding("A", typeof(Transform), "m_LocalPosition.x");
            Assert.IsFalse(HumanChannels.TryGetMirror(ch, out var m, out float s));
            Assert.IsFalse(m.IsValid);
            Assert.AreEqual(1f, s);
            Assert.IsFalse(HumanChannels.TryGetMirror(default, out _, out _));
        }

        [Test]
        public void TryGetPart()
        {
            Assert.IsTrue(HumanChannels.TryGetPart(ChannelId.Root(0), out var p));
            Assert.AreEqual(HumanPart.Root, p);
            Assert.IsTrue(HumanChannels.TryGetPart(ChannelId.IkGoalFromIndex(5), out p));
            Assert.AreEqual(HumanPart.IkGoals, p);
            Assert.IsTrue(HumanChannels.TryGetPart(ChannelId.Muscle(60), out p));
            Assert.AreEqual(HumanPart.LeftFingers, p);
            Assert.IsFalse(HumanChannels.TryGetPart(ChannelId.ForBinding("A", typeof(Transform), "m_LocalPosition.x"), out _));
        }
    }
}
