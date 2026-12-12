using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Humanoid
{
    /// <summary>BoneTopology と ArrayPoseWorkspace の純ロジックのテスト（Unity のネイティブ API を使わない）。</summary>
    public class PoseWorkspaceTests
    {
        private static BoneDefinition Def(string name, int parent, int human = -1, float y = 0.1f) =>
            new BoneDefinition(name, parent, human, new Vector3(0f, parent < 0 ? 0f : y, 0f), PoseMath.Identity, Vector3.one);

        [Test]
        public void Topology_RejectsNonPreOrder()
        {
            // 0 ─ 1 ─ 3 の 3 が、兄弟 2 の後ろに来ている（部分木が連続しない）
            var defs = new[] { Def("Root", -1), Def("A", 0), Def("B", 0), Def("C", 1) };
            Assert.Throws<ArgumentException>(() => BoneTopology.Create(defs));
        }

        [Test]
        public void Topology_RejectsForwardParentAndBadRoot()
        {
            Assert.Throws<ArgumentException>(() => BoneTopology.Create(new[] { Def("Root", -1), Def("A", 2), Def("B", 0) }));
            Assert.Throws<ArgumentException>(() => BoneTopology.Create(new[] { Def("Root", 0) }));
            Assert.Throws<ArgumentException>(() => BoneTopology.Create(new BoneDefinition[0]));
        }

        [Test]
        public void Topology_RejectsDuplicateHumanBone()
        {
            var defs = new[] { Def("Root", -1), Def("A", 0, (int)HumanBodyBones.Hips), Def("B", 1, (int)HumanBodyBones.Hips) };
            Assert.Throws<ArgumentException>(() => BoneTopology.Create(defs));
        }

        [Test]
        public void Topology_PathsSubtreesAndHumanBones()
        {
            var layout = TestSkeletonLayout.Create();
            var topo = layout.CreateTopology();
            Assert.AreEqual(layout.Nodes.Count, topo.BoneCount);
            Assert.AreEqual(string.Empty, topo.GetPath(0));
            int lowerArm = topo.GetBoneIndex(HumanBodyBones.LeftLowerArm);
            Assert.AreEqual("Armature/Hips/Spine/Chest/UpperChest/Shoulder_L/UpperArm_L/LowerArm_L", topo.GetPath(lowerArm));
            for (int i = 0; i < topo.BoneCount; i++) Assert.AreEqual(i, topo.FindByPath(topo.GetPath(i)), topo.GetPath(i));
            Assert.AreEqual(-1, topo.FindByPath("Armature/Nope"));

            int upperArm = topo.GetBoneIndex(HumanBodyBones.LeftUpperArm);
            int hand = topo.GetBoneIndex(HumanBodyBones.LeftHand);
            int upperLeg = topo.GetBoneIndex(HumanBodyBones.LeftUpperLeg);
            Assert.IsTrue(topo.IsInSubtree(hand, upperArm));
            Assert.IsTrue(topo.IsInSubtree(upperArm, upperArm));
            Assert.IsFalse(topo.IsInSubtree(hand, upperLeg));
            Assert.IsFalse(topo.IsInSubtree(upperArm, hand));
            // 前順: 子孫は [bone + 1, SubtreeEnd) に連続して並ぶ
            for (int i = 0; i < topo.BoneCount; i++)
            {
                for (int j = 0; j < topo.BoneCount; j++)
                {
                    bool descendant = false;
                    for (int a = j; a >= 0; a = topo.GetParent(a)) if (a == i) descendant = true;
                    Assert.AreEqual(descendant, topo.IsInSubtree(j, i), $"{topo.GetName(j)} in {topo.GetName(i)}");
                }
            }

            Assert.AreEqual((int)HumanBodyBones.LeftLowerArm, topo.GetHumanBone(lowerArm));
            Assert.AreEqual(upperArm, topo.GetHumanAncestor(lowerArm));
            Assert.IsTrue(topo.IsHumanRelevant(0));
            Assert.IsTrue(topo.IsHumanRelevant(topo.FindByPath("Armature")));
            Assert.IsFalse(topo.IsHumanRelevant(layout.IndexOf("Ear_L")));
            Assert.IsFalse(topo.IsHumanRelevant(layout.IndexOf("Tail")));
            CollectionAssert.DoesNotContain(topo.HumanRelevantBones, layout.IndexOf("Hair"));
        }

        [Test]
        public void Workspace_StartsAtBindPose_AndResets()
        {
            var topo = TestSkeletonLayout.Create(TestAvatarOptions.APose()).CreateTopology();
            var ws = new ArrayPoseWorkspace(topo);
            for (int i = 0; i < topo.BoneCount; i++)
            {
                Assert.AreEqual(topo.GetBindLocalPosition(i), ws.GetLocalPosition(i));
                Assert.AreEqual(topo.GetBindLocalRotation(i), ws.GetLocalRotation(i));
            }
            int arm = topo.GetBoneIndex(HumanBodyBones.LeftUpperArm);
            var before = ws.GetWorldPosition(topo.GetBoneIndex(HumanBodyBones.LeftHand));
            ws.SetLocalRotation(arm, PoseMath.AngleAxis(1f, new Vector3(0f, 1f, 0f)));
            Assert.Greater(PoseMath.Length(ws.GetWorldPosition(topo.GetBoneIndex(HumanBodyBones.LeftHand)) - before), 0.1f);
            ws.ResetToBindPose();
            Assert.Less(PoseMath.Length(ws.GetWorldPosition(topo.GetBoneIndex(HumanBodyBones.LeftHand)) - before), 1e-6f);
        }

        /// <summary>ワールド値をボーンの親子の積で直接求める（キャッシュを使わない基準）。</summary>
        private static void ReferenceWorld(IPoseWorkspace ws, int bone, out Affine3 matrix, out Quaternion rotation)
        {
            var chain = new List<int>();
            for (int a = bone; a >= 0; a = ws.Topology.GetParent(a)) chain.Add(a);
            matrix = Affine3.Identity;
            rotation = PoseMath.Identity;
            for (int k = chain.Count - 1; k >= 0; k--)
            {
                int b = chain[k];
                matrix = matrix.Multiply(Affine3.FromTrs(ws.GetLocalPosition(b), ws.GetLocalRotation(b), ws.GetLocalScale(b)));
                rotation = PoseMath.Normalize(PoseMath.Mul(rotation, ws.GetLocalRotation(b)));
            }
        }

        [Test]
        public void Workspace_WorldCache_StaysConsistent_UnderRandomEdits()
        {
            var topo = TestSkeletonLayout.Create(TestAvatarOptions.NonUniformScale()).CreateTopology();
            var ws = new ArrayPoseWorkspace(topo);
            var rng = new TestRandom(1234);
            for (int step = 0; step < 400; step++)
            {
                int bone = rng.Range(0, topo.BoneCount);
                switch (rng.Range(0, 5))
                {
                    case 0: ws.SetLocalRotation(bone, rng.Rotation(60f)); break;
                    case 1: ws.SetLocalPosition(bone, ws.GetLocalPosition(bone) + rng.InsideUnitSphere() * 0.01f); break;
                    case 2: ws.SetLocalScale(bone, new Vector3(rng.Range(0.8f, 1.2f), rng.Range(0.8f, 1.2f), rng.Range(0.8f, 1.2f))); break;
                    case 3: if (bone > 0) ws.SetWorldRotation(bone, rng.Rotation()); break;
                    default: ws.GetWorldPosition(bone); break; // 途中で読み、キャッシュを部分的に有効にする
                }
                int probe = rng.Range(0, topo.BoneCount);
                ReferenceWorld(ws, probe, out var m, out var r);
                Assert.Less(PoseMath.Length(ws.GetWorldPosition(probe) - m.T), 1e-5f, $"step {step}, bone {topo.GetName(probe)}");
                Assert.Less(PoseMath.Angle(ws.GetWorldRotation(probe), r) * PoseMath.Rad2Deg, 1e-3f, $"step {step}, bone {topo.GetName(probe)}");
            }
        }

        [Test]
        public void Workspace_SetWorldRotationAndPosition_RoundTrip_WithNonUniformScale()
        {
            var topo = TestSkeletonLayout.Create(TestAvatarOptions.NonUniformScale()).CreateTopology();
            var ws = new ArrayPoseWorkspace(topo);
            var rng = new TestRandom(7);
            for (int i = 0; i < 50; i++)
            {
                int bone = rng.Range(1, topo.BoneCount);
                ws.SetLocalRotation(topo.GetParent(bone), rng.Rotation(90f));
                Quaternion q = rng.Rotation();
                Vector3 p = rng.InsideUnitSphere() + new Vector3(0f, 1f, 0f);
                ws.SetWorldRotation(bone, q);
                ws.SetWorldPosition(bone, p);
                Assert.Less(PoseMath.Angle(ws.GetWorldRotation(bone), q) * PoseMath.Rad2Deg, 1e-3f);
                Assert.Less(PoseMath.Length(ws.GetWorldPosition(bone) - p), 1e-5f);
            }
        }

        [Test]
        public void Workspace_CopyFromAndClone_AreIndependent()
        {
            var topo = TestSkeletonLayout.Create().CreateTopology();
            var a = new ArrayPoseWorkspace(topo);
            int arm = topo.GetBoneIndex(HumanBodyBones.RightUpperArm);
            int hand = topo.GetBoneIndex(HumanBodyBones.RightHand);
            a.SetLocalRotation(arm, PoseMath.AngleAxis(0.5f, new Vector3(0f, 0f, 1f)));
            var b = a.Clone();
            Assert.Less(PoseMath.Length(a.GetWorldPosition(hand) - b.GetWorldPosition(hand)), 1e-7f);
            b.SetLocalRotation(arm, PoseMath.Identity);
            Assert.Greater(PoseMath.Length(a.GetWorldPosition(hand) - b.GetWorldPosition(hand)), 0.05f);

            // 別の実装からの CopyFrom（インターフェース経由の経路）
            var c = new ArrayPoseWorkspace(topo);
            c.CopyFrom(new InterfaceOnlyWorkspace(a));
            for (int i = 0; i < topo.BoneCount; i++) Assert.Less(PoseMath.Length(a.GetWorldPosition(i) - c.GetWorldPosition(i)), 1e-6f);

            var other = new ArrayPoseWorkspace(BoneTopology.Create(new[] { Def("Root", -1) }));
            Assert.Throws<ArgumentException>(() => a.CopyFrom(other));
        }

        [Test]
        public void Affine3_InverseAndComposition()
        {
            var rng = new TestRandom(99);
            for (int i = 0; i < 100; i++)
            {
                var m = Affine3.FromTrs(rng.InsideUnitSphere(), rng.Rotation(), new Vector3(rng.Range(0.5f, 2f), rng.Range(0.5f, 2f), rng.Range(0.5f, 2f)));
                var n = Affine3.FromTrs(rng.InsideUnitSphere(), rng.Rotation(), new Vector3(rng.Range(0.5f, 2f), rng.Range(0.5f, 2f), rng.Range(0.5f, 2f)));
                Vector3 p = rng.InsideUnitSphere();
                Assert.IsTrue(m.TryInverseMultiplyPoint(m.MultiplyPoint(p), out var back));
                Assert.Less(PoseMath.Length(back - p), 1e-5f);
                var mn = m.Multiply(n);
                Assert.Less(PoseMath.Length(mn.MultiplyPoint(p) - m.MultiplyPoint(n.MultiplyPoint(p))), 1e-5f);
            }
            var singular = Affine3.FromTrs(Vector3.zero, PoseMath.Identity, new Vector3(1f, 0f, 1f));
            Assert.IsFalse(singular.TryInverseMultiplyVector(new Vector3(1f, 1f, 1f), out _));
        }

        /// <summary>ArrayPoseWorkspace 以外の実装（CopyFrom のインターフェース経由の経路を通すため）。読み取り専用。</summary>
        private sealed class InterfaceOnlyWorkspace : IPoseWorkspace
        {
            private readonly IPoseWorkspace m_Inner;
            public InterfaceOnlyWorkspace(IPoseWorkspace inner) { m_Inner = inner; }
            public BoneTopology Topology => m_Inner.Topology;
            public int BoneCount => m_Inner.BoneCount;
            public Vector3 GetLocalPosition(int bone) => m_Inner.GetLocalPosition(bone);
            public void SetLocalPosition(int bone, Vector3 value) => throw new NotSupportedException();
            public Quaternion GetLocalRotation(int bone) => m_Inner.GetLocalRotation(bone);
            public void SetLocalRotation(int bone, Quaternion value) => throw new NotSupportedException();
            public Vector3 GetLocalScale(int bone) => m_Inner.GetLocalScale(bone);
            public void SetLocalScale(int bone, Vector3 value) => throw new NotSupportedException();
            public Vector3 GetWorldPosition(int bone) => m_Inner.GetWorldPosition(bone);
            public Quaternion GetWorldRotation(int bone) => m_Inner.GetWorldRotation(bone);
            public Affine3 GetWorldMatrix(int bone) => m_Inner.GetWorldMatrix(bone);
            public void SetWorldRotation(int bone, Quaternion value) => throw new NotSupportedException();
            public void SetWorldPosition(int bone, Vector3 value) => throw new NotSupportedException();
            public void CopyFrom(IPoseWorkspace other) => throw new NotSupportedException();
        }
    }
}
