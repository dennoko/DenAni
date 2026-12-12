using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Model
{
    public class ChannelIdTests
    {
        [Test]
        public void Default_IsInvalid()
        {
            var ch = default(ChannelId);
            Assert.IsFalse(ch.IsValid);
            Assert.AreEqual(ChannelKind.None, ch.Kind);
            Assert.AreEqual(ChannelId.None, ch);
            Assert.AreEqual(string.Empty, ch.ToStableString());
            Assert.IsFalse(ChannelId.TryParse(string.Empty, out _));
        }

        [Test]
        public void Muscle_StableString_RoundTripsForAllMuscles()
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < HumanoidChannelNaming.MuscleCount; i++)
            {
                var ch = ChannelId.Muscle(i);
                string s = ch.ToStableString();
                Assert.IsTrue(s.StartsWith("muscle:"), s);
                Assert.IsTrue(seen.Add(s), "Duplicate stable string " + s);
                Assert.IsTrue(ChannelId.TryParse(s, out var parsed), s);
                Assert.AreEqual(ch, parsed);
                Assert.AreEqual(i, parsed.Index);
            }
        }

        [Test]
        public void Muscle_StableString_UsesClipName()
        {
            Assert.AreEqual("muscle:Left Arm Down-Up", ChannelId.Muscle(39).ToStableString());
            Assert.AreEqual("muscle:LeftHand.Thumb.1 Stretched", ChannelId.Muscle(55).ToStableString());
            Assert.AreEqual("muscle:LeftHand.Thumb.Spread", ChannelId.Muscle(56).ToStableString());
            Assert.AreEqual("muscle:RightHand.Little.3 Stretched", ChannelId.Muscle(94).ToStableString());
        }

        [Test]
        public void Muscle_Parse_AcceptsTraitNameToo()
        {
            Assert.IsTrue(ChannelId.TryParse("muscle:Left Thumb 1 Stretched", out var ch));
            Assert.AreEqual(ChannelId.Muscle(55), ch);
        }

        [TestCase(-1)]
        [TestCase(95)]
        public void Muscle_OutOfRange_Throws(int index)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ChannelId.Muscle(index));
        }

        [Test]
        public void Root_StableStrings()
        {
            string[] expected = { "root:T.x", "root:T.y", "root:T.z", "root:Q.x", "root:Q.y", "root:Q.z", "root:Q.w" };
            for (int i = 0; i < 7; i++)
            {
                var ch = ChannelId.Root(i);
                Assert.AreEqual(expected[i], ch.ToStableString());
                Assert.AreEqual((PoseComponent)i, ch.Component);
                Assert.IsTrue(ChannelId.TryParse(expected[i], out var parsed));
                Assert.AreEqual(ch, parsed);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => ChannelId.Root(7));
        }

        [Test]
        public void IkGoal_StableStrings_RoundTrip()
        {
            Assert.AreEqual("ikgoal:LeftFootT.x", ChannelId.IkGoal(AvatarIKGoal.LeftFoot, PoseComponent.TX).ToStableString());
            Assert.AreEqual("ikgoal:RightHandQ.w", ChannelId.IkGoal(AvatarIKGoal.RightHand, PoseComponent.QW).ToStableString());
            for (int i = 0; i < HumanoidChannelNaming.IkGoalChannelCount; i++)
            {
                var ch = ChannelId.IkGoalFromIndex(i);
                Assert.AreEqual(i / 7, ch.IkGoalIndex);
                Assert.AreEqual((PoseComponent)(i % 7), ch.Component);
                Assert.IsTrue(ChannelId.TryParse(ch.ToStableString(), out var parsed));
                Assert.AreEqual(ch, parsed);
            }
        }

        [Test]
        public void IkGoal_ParseRejectsRootAndMuscleNames()
        {
            Assert.IsFalse(ChannelId.TryParse("ikgoal:RootT.x", out _));
            Assert.IsFalse(ChannelId.TryParse("ikgoal:Left Arm Down-Up", out _));
        }

        [Test]
        public void Binding_RoundTrip_WithSpecialCharacters()
        {
            var cases = new[]
            {
                ("Armature/Hips", "m_LocalPosition.x"),
                ("", "m_IsActive"),
                ("weird|name\\with/slashes", "blendShape.a|b"),
                ("trailing\\", "p\\"),
                ("日本語/ボーン", "blendShape.笑顔"),
            };
            foreach (var (path, prop) in cases)
            {
                var ch = ChannelId.ForBinding(path, typeof(Transform), prop);
                string s = ch.ToStableString();
                Assert.IsTrue(s.StartsWith("bind:"), s);
                Assert.IsTrue(ChannelId.TryParse(s, out var parsed), s);
                Assert.AreEqual(ch, parsed, s);
                Assert.AreEqual(path, parsed.Binding.Path);
                Assert.AreEqual(prop, parsed.Binding.PropertyName);
            }
        }

        [TestCase("")]
        [TestCase("unknown:abc")]
        [TestCase("muscle:")]
        [TestCase("muscle:Not A Muscle")]
        [TestCase("root:T.q")]
        [TestCase("root:")]
        [TestCase("ikgoal:LeftKneeT.x")]
        [TestCase("bind:")]
        [TestCase("bind:a|b")]
        [TestCase("bind:a|b|c|d")]
        [TestCase("bind:a|b|c\\")]
        [TestCase("bind:a\\x|b|c")]
        [TestCase("MUSCLE:Left Arm Down-Up")]
        public void Parse_InvalidStrings_Fail(string text)
        {
            Assert.IsFalse(ChannelId.TryParse(text, out var ch), text);
            Assert.IsFalse(ch.IsValid);
            Assert.Throws<FormatException>(() => ChannelId.Parse(text));
        }

        [Test]
        public void Parse_Null_Fails()
        {
            Assert.IsFalse(ChannelId.TryParse(null, out _));
        }

        [Test]
        public void Binding_TypeNameIsNormalized()
        {
            var full = typeof(Transform).AssemblyQualifiedName; // Version などを含む
            var a = ChannelId.ForBinding("A", full, "m_LocalPosition.x");
            var b = ChannelId.ForBinding("A", "UnityEngine.Transform, UnityEngine.CoreModule", "m_LocalPosition.x");
            Assert.AreEqual(a, b);
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.AreEqual("UnityEngine.Transform", a.Binding.TypeFullName);
            Assert.AreEqual(typeof(Transform), a.Binding.ResolveType());
            Assert.IsTrue(a.Binding.IsTransform);
        }

        [Test]
        public void Binding_Helpers()
        {
            Assert.IsTrue(ModelTestUtil.Active("A").Binding.IsActiveToggle);
            Assert.IsTrue(ModelTestUtil.BlendShape("Body", "x").Binding.IsBlendShape);
            Assert.IsFalse(ModelTestUtil.Pos("A", 'x').Binding.IsBlendShape);
            Assert.IsNull(new BindingKey("A", "No.Such.Type, NoAssembly", "p").ResolveType());
        }

        [Test]
        public void Equality_DistinguishesKindsAndBindings()
        {
            Assert.AreNotEqual(ChannelId.Muscle(0), ChannelId.Root(0));
            Assert.AreNotEqual(ChannelId.Root(0), ChannelId.IkGoalFromIndex(0));
            Assert.AreNotEqual(ModelTestUtil.Pos("A", 'x'), ModelTestUtil.Pos("A", 'y'));
            Assert.AreNotEqual(ModelTestUtil.Pos("A", 'x'), ModelTestUtil.Pos("B", 'x'));
            Assert.AreNotEqual(ChannelId.ForBinding("A", typeof(Transform), "p"), ChannelId.ForBinding("A", typeof(GameObject), "p"));
            Assert.AreEqual(ChannelId.Muscle(3), ChannelId.Muscle(3));
            Assert.IsTrue(ChannelId.Muscle(3) == ChannelId.Muscle(3));
            Assert.IsTrue(ChannelId.Muscle(3) != ChannelId.Muscle(4));
        }

        [Test]
        public void Dictionary_KeysWorkAcrossKinds()
        {
            var d = new Dictionary<ChannelId, int>
            {
                [ChannelId.Muscle(1)] = 1,
                [ChannelId.Root(1)] = 2,
                [ChannelId.IkGoalFromIndex(1)] = 3,
                [ModelTestUtil.Pos("A", 'x')] = 4,
            };
            Assert.AreEqual(1, d[ChannelId.Muscle(1)]);
            Assert.AreEqual(2, d[ChannelId.Root(1)]);
            Assert.AreEqual(3, d[ChannelId.IkGoalFromIndex(1)]);
            Assert.AreEqual(4, d[ChannelId.Parse(ModelTestUtil.Pos("A", 'x').ToStableString())]);
        }

        [Test]
        public void CompareTo_IsDeterministicTotalOrder()
        {
            var list = new List<ChannelId>
            {
                ModelTestUtil.Pos("B", 'x'), ChannelId.IkGoalFromIndex(3), ChannelId.Root(2), ChannelId.Muscle(10),
                ModelTestUtil.Pos("A", 'y'), ChannelId.Muscle(2), ModelTestUtil.Pos("A", 'x'),
            };
            list.Sort();
            Assert.AreEqual(ChannelId.Muscle(2), list[0]);
            Assert.AreEqual(ChannelId.Muscle(10), list[1]);
            Assert.AreEqual(ChannelId.Root(2), list[2]);
            Assert.AreEqual(ChannelId.IkGoalFromIndex(3), list[3]);
            Assert.AreEqual(ModelTestUtil.Pos("A", 'x'), list[4]);
            Assert.AreEqual(ModelTestUtil.Pos("A", 'y'), list[5]);
            Assert.AreEqual(ModelTestUtil.Pos("B", 'x'), list[6]);
        }

        [Test]
        public void UnitySerialization_RoundTrip()
        {
            var holder = new ChannelHolder { channels = new List<ChannelId> { ChannelId.Muscle(7), ChannelId.Root(5), ChannelId.IkGoalFromIndex(20), ModelTestUtil.Pos("a|b", 'z') } };
            var json = JsonUtility.ToJson(holder);
            var back = JsonUtility.FromJson<ChannelHolder>(json);
            CollectionAssert.AreEqual(holder.channels, back.channels);
        }

        [Serializable]
        private sealed class ChannelHolder
        {
            public List<ChannelId> channels = new List<ChannelId>();
        }
    }

    public class HumanoidChannelNamingTests
    {
        [TestCase("Left Thumb 1 Stretched", "LeftHand.Thumb.1 Stretched")]
        [TestCase("Left Index Spread", "LeftHand.Index.Spread")]
        [TestCase("Right Little 3 Stretched", "RightHand.Little.3 Stretched")]
        [TestCase("Left Arm Down-Up", "Left Arm Down-Up")]
        [TestCase("Spine Front-Back", "Spine Front-Back")]
        [TestCase("Left Hand In-Out", "Left Hand In-Out")]
        public void TraitNameToClipName(string trait, string clip)
        {
            Assert.AreEqual(clip, HumanoidChannelNaming.TraitNameToClipName(trait));
        }

        [Test]
        public void ClipNames_AreUniqueAndResolvable()
        {
            var seen = new HashSet<string>();
            for (int i = 0; i < HumanoidChannelNaming.MuscleCount; i++)
            {
                var clip = HumanoidChannelNaming.GetMuscleClipName(i);
                Assert.IsTrue(seen.Add(clip), clip);
                Assert.IsTrue(HumanoidChannelNaming.TryGetMuscleIndexByClipName(clip, out int idx));
                Assert.AreEqual(i, idx);
                Assert.IsTrue(HumanoidChannelNaming.TryGetMuscleIndexByTraitName(HumanoidChannelNaming.GetMuscleTraitName(i), out idx));
                Assert.AreEqual(i, idx);
            }
        }

        [TestCase("RootT.x", ChannelKind.Root, 0)]
        [TestCase("RootQ.w", ChannelKind.Root, 6)]
        [TestCase("LeftFootT.x", ChannelKind.IkGoal, 0)]
        [TestCase("RightFootQ.y", ChannelKind.IkGoal, 11)]
        [TestCase("LeftHandT.z", ChannelKind.IkGoal, 16)]
        [TestCase("RightHandQ.w", ChannelKind.IkGoal, 27)]
        [TestCase("Left Arm Down-Up", ChannelKind.Muscle, 39)]
        [TestCase("LeftHand.Index.Spread", ChannelKind.Muscle, 60)]
        public void TryParseHumanoidProperty(string property, ChannelKind kind, int index)
        {
            Assert.IsTrue(HumanoidChannelNaming.TryParseHumanoidProperty(property, out var ch));
            Assert.AreEqual(kind, ch.Kind);
            Assert.AreEqual(index, ch.Index);
            Assert.AreEqual(property, HumanoidChannelNaming.GetHumanoidPropertyName(ch));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("T.x")]
        [TestCase("RootT.q")]
        [TestCase("MotionT.x")]
        [TestCase("Left Thumb 1 Stretched")] // HumanTrait 表記はクリップのプロパティ名ではない
        [TestCase("LeftKneeT.x")]
        public void TryParseHumanoidProperty_Rejects(string property)
        {
            Assert.IsFalse(HumanoidChannelNaming.TryParseHumanoidProperty(property, out _));
        }

        [Test]
        public void GetHumanoidPropertyName_BindingIsNull()
        {
            Assert.IsNull(HumanoidChannelNaming.GetHumanoidPropertyName(ModelTestUtil.Pos("A", 'x')));
            Assert.IsNull(HumanoidChannelNaming.GetHumanoidPropertyName(default));
        }
    }

    public class ChannelValuesTests
    {
        [Test]
        public void SetGetRemove()
        {
            var v = new ChannelValues();
            Assert.IsTrue(v.IsEmpty);
            v.Set(ChannelId.Muscle(1), 0.5f);
            v[ChannelId.Root(0)] = 2f;
            Assert.AreEqual(2, v.Count);
            Assert.AreEqual(0.5f, v[ChannelId.Muscle(1)]);
            Assert.IsTrue(v.TryGetValue(ChannelId.Root(0), out var r));
            Assert.AreEqual(2f, r);
            Assert.AreEqual(9f, v.GetOrDefault(ChannelId.Muscle(2), 9f));
            Assert.Throws<KeyNotFoundException>(() => { var _ = v[ChannelId.Muscle(2)]; });
            Assert.IsTrue(v.Remove(ChannelId.Muscle(1)));
            Assert.IsFalse(v.Remove(ChannelId.Muscle(1)));
            Assert.AreEqual(1, v.Count);
            v.Clear();
            Assert.IsTrue(v.IsEmpty);
        }

        [Test]
        public void InvalidChannel_Throws()
        {
            Assert.Throws<ArgumentException>(() => new ChannelValues().Set(default, 1f));
        }

        [Test]
        public void SetAll_Overlays_CopyFrom_Replaces()
        {
            var a = new ChannelValues();
            a.Set(ChannelId.Muscle(1), 1f);
            a.Set(ChannelId.Muscle(2), 2f);
            var b = new ChannelValues();
            b.Set(ChannelId.Muscle(2), 20f);
            b.Set(ChannelId.Muscle(3), 30f);

            var overlay = a.Clone();
            overlay.SetAll(b);
            Assert.AreEqual(3, overlay.Count);
            Assert.AreEqual(20f, overlay[ChannelId.Muscle(2)]);

            var copy = a.Clone();
            copy.CopyFrom(b);
            Assert.IsTrue(copy.ContentEquals(b));
            copy.CopyFrom(copy); // 自分自身は何もしない
            Assert.IsTrue(copy.ContentEquals(b));
        }

        [Test]
        public void ContentEquals_ComparesValuesExactly()
        {
            var a = new ChannelValues();
            a.Set(ChannelId.Muscle(1), 1f);
            var b = new ChannelValues();
            b.Set(ChannelId.Muscle(1), 1.0000001f);
            Assert.IsFalse(a.ContentEquals(b));
            b.Set(ChannelId.Muscle(1), 1f);
            Assert.IsTrue(a.ContentEquals(b));
            Assert.IsFalse(a.ContentEquals(null));
            var nan1 = new ChannelValues(); nan1.Set(ChannelId.Root(0), float.NaN);
            var nan2 = new ChannelValues(); nan2.Set(ChannelId.Root(0), float.NaN);
            Assert.IsTrue(nan1.ContentEquals(nan2));
        }

        [Test]
        public void UnitySerialization_RoundTrip()
        {
            var v = new ChannelValues();
            v.Set(ChannelId.Muscle(1), 0.25f);
            v.Set(ModelTestUtil.BlendShape("Body", "A"), 50f);
            var json = JsonUtility.ToJson(v);
            var back = JsonUtility.FromJson<ChannelValues>(json);
            Assert.IsTrue(v.ContentEquals(back), json);
        }
    }
}
