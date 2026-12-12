using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>
    /// 部位ごとの質量の近似（P2-FBIK-10）。値は体重に対する割合で、一般的な人体の部位質量の表（Dempster 系の概数）を元にする。
    /// 任意ボーン（UpperChest、Neck、Shoulder、Toes）が無いときは、その質量を親の Humanoid ボーンに足す。
    /// 各ボーンの質量は「そのボーンから子の関節までのセグメント」に置き、重心はセグメントの中点に置く。
    /// </summary>
    public sealed class BodyMassModel
    {
        private readonly float[] m_Mass = new float[BoneTopology.HumanBoneCount];
        private readonly int[] m_SegmentEnd = new int[BoneTopology.HumanBoneCount];
        private readonly BoneTopology m_Topology;

        /// <summary>体重に対する既定の割合。</summary>
        public static float DefaultFraction(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.Hips: return 0.142f;
                case HumanBodyBones.Spine: return 0.139f;
                case HumanBodyBones.Chest: return 0.11f;
                case HumanBodyBones.UpperChest: return 0.106f;
                case HumanBodyBones.Neck: return 0.02f;
                case HumanBodyBones.Head: return 0.061f;
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.RightShoulder: return 0.01f;
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.RightUpperArm: return 0.028f;
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.RightLowerArm: return 0.016f;
                case HumanBodyBones.LeftHand:
                case HumanBodyBones.RightHand: return 0.006f;
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.RightUpperLeg: return 0.1f;
                case HumanBodyBones.LeftLowerLeg:
                case HumanBodyBones.RightLowerLeg: return 0.0465f;
                case HumanBodyBones.LeftFoot:
                case HumanBodyBones.RightFoot: return 0.0125f;
                case HumanBodyBones.LeftToes:
                case HumanBodyBones.RightToes: return 0.002f;
                default: return 0f;
            }
        }

        /// <summary>構造から作る。</summary>
        public BodyMassModel(BoneTopology topology)
        {
            m_Topology = topology ?? throw new ArgumentNullException(nameof(topology));
            for (int h = 0; h < m_SegmentEnd.Length; h++) m_SegmentEnd[h] = -1;
            for (int h = 0; h < BoneTopology.HumanBoneCount; h++)
            {
                float f = DefaultFraction((HumanBodyBones)h);
                if (f <= 0f) continue;
                int bone = topology.GetBoneIndex((HumanBodyBones)h);
                int target = h;
                if (bone < 0)
                {
                    // 無いボーンの質量は、構造の上で最も近い親の Humanoid ボーンに足す
                    target = FallbackParent((HumanBodyBones)h, topology);
                    if (target < 0) continue;
                }
                m_Mass[target] += f;
            }
            // セグメントの終点: 最初の Humanoid の子（体幹は上方向の子を優先）。
            // 目と顎は頭の終点にしない（片目を終点にすると頭の重心が左右にずれる）
            for (int i = 0; i < topology.BoneCount; i++)
            {
                int h = topology.GetHumanBone(i);
                if (h < 0) continue;
                if (h == (int)HumanBodyBones.LeftEye || h == (int)HumanBodyBones.RightEye || h == (int)HumanBodyBones.Jaw) continue;
                int parentHuman = topology.GetHumanAncestor(i);
                if (parentHuman < 0) continue;
                int ph = topology.GetHumanBone(parentHuman);
                if (m_SegmentEnd[ph] < 0 || PreferAsSegmentEnd((HumanBodyBones)ph, (HumanBodyBones)h)) m_SegmentEnd[ph] = i;
            }
        }

        private static bool PreferAsSegmentEnd(HumanBodyBones parent, HumanBodyBones child)
        {
            // Hips → Spine、Chest/UpperChest → Neck を優先する
            if (parent == HumanBodyBones.Hips) return child == HumanBodyBones.Spine;
            if (parent == HumanBodyBones.Chest || parent == HumanBodyBones.UpperChest || parent == HumanBodyBones.Spine)
                return child == HumanBodyBones.Neck || child == HumanBodyBones.UpperChest || child == HumanBodyBones.Chest || child == HumanBodyBones.Head;
            if (parent == HumanBodyBones.Head) return false;
            return false;
        }

        private static int FallbackParent(HumanBodyBones bone, BoneTopology topology)
        {
            switch (bone)
            {
                case HumanBodyBones.UpperChest: return First(topology, HumanBodyBones.Chest, HumanBodyBones.Spine);
                case HumanBodyBones.Chest: return First(topology, HumanBodyBones.Spine);
                case HumanBodyBones.Neck: return First(topology, HumanBodyBones.Head);
                case HumanBodyBones.LeftShoulder: return First(topology, HumanBodyBones.LeftUpperArm);
                case HumanBodyBones.RightShoulder: return First(topology, HumanBodyBones.RightUpperArm);
                case HumanBodyBones.LeftToes: return First(topology, HumanBodyBones.LeftFoot);
                case HumanBodyBones.RightToes: return First(topology, HumanBodyBones.RightFoot);
                default: return -1;
            }
        }

        private static int First(BoneTopology t, params HumanBodyBones[] bones)
        {
            foreach (var b in bones) if (t.HasHumanBone(b)) return (int)b;
            return -1;
        }

        /// <summary>ボーンの質量（体重に対する割合。無いボーンは 0）。</summary>
        public float GetMass(HumanBodyBones bone) => m_Mass[(int)bone];

        /// <summary>質量の合計（ほぼ 1）。</summary>
        public float TotalMass
        {
            get
            {
                float s = 0f;
                for (int i = 0; i < m_Mass.Length; i++) s += m_Mass[i];
                return s;
            }
        }

        /// <summary>重心（ワールド）。</summary>
        public Vector3 ComputeCenterOfMass(IPoseWorkspace workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            Vector3 sum = Vector3.zero;
            float total = 0f;
            for (int h = 0; h < m_Mass.Length; h++)
            {
                float m = m_Mass[h];
                if (m <= 0f) continue;
                int bone = m_Topology.GetBoneIndex((HumanBodyBones)h);
                if (bone < 0) continue;
                Vector3 p = workspace.GetWorldPosition(bone);
                int end = m_SegmentEnd[h];
                Vector3 center = end >= 0 ? (p + workspace.GetWorldPosition(end)) * 0.5f : p;
                sum += center * m;
                total += m;
            }
            return total > 0f ? sum / total : Vector3.zero;
        }

        /// <summary>重心を床（法線 up、高さ height の平面）に投影する。</summary>
        public static Vector3 ProjectToGround(Vector3 centerOfMass, float floorHeight, Vector3 up)
        {
            Vector3 n = PoseMath.Normalize(up, new Vector3(0f, 1f, 0f));
            float h = PoseMath.Dot(centerOfMass, n) - floorHeight;
            return centerOfMass - n * h;
        }
    }
}
