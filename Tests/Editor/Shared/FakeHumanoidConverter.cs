using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Shared
{
    /// <summary>
    /// テスト用の簡易な変換器（Unity のネイティブ API を使わない）。ソルバ、IkBaker、区間ベイク、ミラーなどの
    /// ロジックを、アバター無しで決定的にテストするために使う。Unity の Muscle 空間を厳密に再現するものではない。
    /// 規則:
    /// <list type="bullet">
    /// <item>Muscle 0 は T ポーズ（Avatar の骨格の記述）。各 Muscle は、T ポーズでのワールドの軸（アバターの X / Y / Z）まわりの回転で、角度は 値 × 範囲。</item>
    /// <item>1 本のボーンの回転は Euler（Z → X → Y の順）で合成し、逆変換は Euler に分解して割り当ての無い軸を捨てる（可動域外は捨てない）。</item>
    /// <item>左右対称: 右の Muscle は左の軸と同じで、Y と Z の軸の符号を反転する（同じ値で鏡像の姿勢になる）。</item>
    /// <item>BodyPosition は Hips のルート空間での位置、BodyRotation は Hips の T ポーズからの回転（ルート空間）。Twist の分配はしない。</item>
    /// </list>
    /// </summary>
    public sealed class FakeHumanoidConverter : IHumanoidPoseConverter
    {
        private struct Dof
        {
            public int Muscle;
            public int Axis; // 0=X 1=Y 2=Z
            public float Scale; // 角度（度）= 値 × Scale
        }

        private readonly BoneTopology m_Topology;
        private readonly Quaternion[] m_TPoseLocal;
        private readonly Quaternion[] m_TPoseWorldRootSpace; // ルート空間での T ポーズのワールド回転
        private readonly List<Dof>[] m_Dofs = new List<Dof>[BoneTopology.HumanBoneCount];
        private readonly int m_Hips;

        /// <summary>レイアウトから作る。</summary>
        public FakeHumanoidConverter(TestSkeletonLayout layout) : this(layout.CreateTopology(), layout.GetTPoseLocalRotations(), layout.GetTPoseWorldRotations()) { }

        /// <summary>構造と T ポーズの回転から作る。</summary>
        public FakeHumanoidConverter(BoneTopology topology, Quaternion[] tposeLocalRotations, Quaternion[] tposeWorldRotations)
        {
            m_Topology = topology ?? throw new ArgumentNullException(nameof(topology));
            m_TPoseLocal = (Quaternion[])tposeLocalRotations.Clone();
            m_TPoseWorldRootSpace = new Quaternion[topology.BoneCount];
            Quaternion rootInv = PoseMath.Inverse(tposeWorldRotations[0]);
            for (int i = 0; i < m_TPoseWorldRootSpace.Length; i++) m_TPoseWorldRootSpace[i] = PoseMath.Normalize(PoseMath.Mul(rootInv, tposeWorldRotations[i]));
            m_Hips = topology.GetBoneIndex(HumanBodyBones.Hips);
            BuildDofTable();
        }

        public BoneTopology Topology => m_Topology;

        private void Add(string traitName, int axis, float scale)
        {
            if (!MuscleMap.TryGetIndexByTraitName(traitName, out int m)) throw new InvalidOperationException(traitName);
            var bone = MuscleMap.GetBone(m);
            (m_Dofs[(int)bone] ??= new List<Dof>()).Add(new Dof { Muscle = m, Axis = axis, Scale = scale });
        }

        private void AddSided(string suffix, int axis, float scale)
        {
            Add("Left " + suffix, axis, scale);
            // 鏡像: X 軸まわりは同じ符号、Y と Z 軸まわりは逆
            Add("Right " + suffix, axis, axis == 0 ? scale : -scale);
        }

        private void BuildDofTable()
        {
            foreach (var b in new[] { "Spine", "Chest", "UpperChest" })
            {
                Add(b + " Front-Back", 0, 40f);
                Add(b + " Left-Right", 2, 40f);
                Add(b + " Twist Left-Right", 1, 40f);
            }
            foreach (var b in new[] { "Neck", "Head" })
            {
                Add(b + " Nod Down-Up", 0, -40f);
                Add(b + " Tilt Left-Right", 2, 40f);
                Add(b + " Turn Left-Right", 1, 40f);
            }
            AddSided("Eye Down-Up", 0, -15f);
            AddSided("Eye In-Out", 1, 20f);
            Add("Jaw Close", 0, 10f);
            Add("Jaw Left-Right", 1, 10f);

            AddSided("Upper Leg Front-Back", 0, -90f);
            AddSided("Upper Leg In-Out", 2, 60f);
            AddSided("Upper Leg Twist In-Out", 1, 60f);
            AddSided("Lower Leg Stretch", 0, -80f); // 負の値で膝が曲がる（足が後ろへ）
            AddSided("Lower Leg Twist In-Out", 1, 60f);
            AddSided("Foot Up-Down", 0, -50f);
            AddSided("Foot Twist In-Out", 1, 30f);
            AddSided("Toes Up-Down", 0, -50f);

            AddSided("Shoulder Down-Up", 2, -20f);
            AddSided("Shoulder Front-Back", 1, 20f);
            AddSided("Arm Down-Up", 2, -80f);
            AddSided("Arm Front-Back", 1, 80f);
            AddSided("Arm Twist In-Out", 0, 80f);
            AddSided("Forearm Stretch", 1, -80f); // 負の値で肘が曲がる（手が前へ）
            AddSided("Forearm Twist In-Out", 0, 80f);
            AddSided("Hand Down-Up", 2, -60f);
            AddSided("Hand In-Out", 1, 40f);

            foreach (var f in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                // 左手の指は −X 向き。曲げ（Stretched が負）は手のひら側（−Y）へ: +Z まわり
                Add($"Left {f} 1 Stretched", 2, -60f);
                Add($"Left {f} Spread", 1, 20f);
                Add($"Left {f} 2 Stretched", 2, -60f);
                Add($"Left {f} 3 Stretched", 2, -60f);
                Add($"Right {f} 1 Stretched", 2, 60f);
                Add($"Right {f} Spread", 1, -20f);
                Add($"Right {f} 2 Stretched", 2, 60f);
                Add($"Right {f} 3 Stretched", 2, 60f);
            }
        }

        public void MusclesToWorkspace(in HumanPoseData pose, IPoseWorkspace workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (workspace.BoneCount != m_Topology.BoneCount) throw new ArgumentException("Topology mismatch.");
            var muscles = pose.Muscles;
            // 体の中心（Hips）
            if (m_Hips >= 0)
            {
                Affine3 root = workspace.GetWorldMatrix(0);
                Quaternion rootRot = workspace.GetWorldRotation(0);
                workspace.SetWorldPosition(m_Hips, root.MultiplyPoint(pose.BodyPosition));
                Quaternion hipsRootSpace = PoseMath.Mul(PoseMath.Normalize(pose.BodyRotation), m_TPoseWorldRootSpace[m_Hips]);
                workspace.SetWorldRotation(m_Hips, PoseMath.Mul(rootRot, hipsRootSpace));
            }
            for (int h = 0; h < BoneTopology.HumanBoneCount; h++)
            {
                var dofs = m_Dofs[h];
                int bone = m_Topology.GetBoneIndex((HumanBodyBones)h);
                if (bone < 0 || dofs == null || h == (int)HumanBodyBones.Hips) continue;
                Vector3 euler = Vector3.zero;
                foreach (var d in dofs)
                {
                    float v = muscles != null && d.Muscle < muscles.Length ? muscles[d.Muscle] : 0f;
                    euler[d.Axis] += v * d.Scale;
                }
                Quaternion e = PoseMath.EulerToQuaternion(euler);
                Quaternion c = m_TPoseWorldRootSpace[bone];
                // ローカル = T ポーズのローカル × (ボーンの空間に写した Euler の回転)
                Quaternion delta = PoseMath.Mul(PoseMath.Inverse(c), PoseMath.Mul(e, c));
                workspace.SetLocalRotation(bone, PoseMath.Mul(m_TPoseLocal[bone], delta));
            }
        }

        public void WorkspaceToMuscles(IPoseWorkspace workspace, ref HumanPoseData pose)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            pose.EnsureAllocated();
            Array.Clear(pose.Muscles, 0, pose.Muscles.Length);
            if (m_Hips >= 0)
            {
                Affine3 root = workspace.GetWorldMatrix(0);
                root.TryInverseMultiplyPoint(workspace.GetWorldPosition(m_Hips), out var body);
                pose.BodyPosition = body;
                Quaternion rootInv = PoseMath.Inverse(workspace.GetWorldRotation(0));
                Quaternion hipsRootSpace = PoseMath.Mul(rootInv, workspace.GetWorldRotation(m_Hips));
                pose.BodyRotation = PoseMath.Normalize(PoseMath.Mul(hipsRootSpace, PoseMath.Inverse(m_TPoseWorldRootSpace[m_Hips])));
            }
            for (int h = 0; h < BoneTopology.HumanBoneCount; h++)
            {
                var dofs = m_Dofs[h];
                int bone = m_Topology.GetBoneIndex((HumanBodyBones)h);
                if (bone < 0 || dofs == null || h == (int)HumanBodyBones.Hips) continue;
                Quaternion delta = PoseMath.Mul(PoseMath.Inverse(m_TPoseLocal[bone]), workspace.GetLocalRotation(bone));
                Quaternion c = m_TPoseWorldRootSpace[bone];
                Quaternion e = PoseMath.Mul(c, PoseMath.Mul(delta, PoseMath.Inverse(c)));
                Vector3 euler = PoseMath.QuaternionToEuler(e);
                foreach (var d in dofs) pose.Muscles[d.Muscle] = euler[d.Axis] / d.Scale;
            }
        }

        public void Dispose() { }
    }
}
