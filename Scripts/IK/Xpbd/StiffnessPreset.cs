using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>
    /// ボーンごとの剛性（P2-FBIK-03、P2-FBIK-07）。位置の剛性は「元の位置に留まる強さ」、回転の剛性は「関節が曲がりにくい強さ」（0..1）。
    /// 除外したボーンはソルバの対象から外れ、まったく動かない（逆質量 0）。
    /// シリアライズでき、セッション内とプロジェクト設定のプリセットに保存できる（保存は Editor 側で行う）。
    /// </summary>
    [Serializable]
    public sealed class StiffnessPreset
    {
        [SerializeField] private float[] m_Position = new float[BoneTopology.HumanBoneCount];
        [SerializeField] private float[] m_Rotation = new float[BoneTopology.HumanBoneCount];
        [SerializeField] private bool[] m_Excluded = new bool[BoneTopology.HumanBoneCount];

        private void EnsureArrays()
        {
            if (m_Position == null || m_Position.Length != BoneTopology.HumanBoneCount) m_Position = Resize(m_Position);
            if (m_Rotation == null || m_Rotation.Length != BoneTopology.HumanBoneCount) m_Rotation = Resize(m_Rotation);
            if (m_Excluded == null || m_Excluded.Length != BoneTopology.HumanBoneCount)
            {
                var e = new bool[BoneTopology.HumanBoneCount];
                if (m_Excluded != null) Array.Copy(m_Excluded, e, Math.Min(e.Length, m_Excluded.Length));
                m_Excluded = e;
            }
        }

        private static float[] Resize(float[] a)
        {
            var r = new float[BoneTopology.HumanBoneCount];
            if (a != null) Array.Copy(a, r, Math.Min(r.Length, a.Length));
            return r;
        }

        /// <summary>位置の剛性（0..1）。</summary>
        public float GetPosition(HumanBodyBones bone)
        {
            EnsureArrays();
            return m_Position[(int)bone];
        }

        /// <summary>回転の剛性（0..1）。</summary>
        public float GetRotation(HumanBodyBones bone)
        {
            EnsureArrays();
            return m_Rotation[(int)bone];
        }

        /// <summary>ソルバの対象から除外するか。</summary>
        public bool IsExcluded(HumanBodyBones bone)
        {
            EnsureArrays();
            return m_Excluded[(int)bone];
        }

        public void Set(HumanBodyBones bone, float position, float rotation)
        {
            EnsureArrays();
            m_Position[(int)bone] = Clamp01(position);
            m_Rotation[(int)bone] = Clamp01(rotation);
        }

        public void SetExcluded(HumanBodyBones bone, bool excluded)
        {
            EnsureArrays();
            m_Excluded[(int)bone] = excluded;
        }

        /// <summary>複製。</summary>
        public StiffnessPreset Clone()
        {
            EnsureArrays();
            var c = new StiffnessPreset();
            Array.Copy(m_Position, c.m_Position, m_Position.Length);
            Array.Copy(m_Rotation, c.m_Rotation, m_Rotation.Length);
            Array.Copy(m_Excluded, c.m_Excluded, m_Excluded.Length);
            return c;
        }

        /// <summary>
        /// 既定のプリセット: Hips を高め（0.8）にし、腰椎、胸椎、肩、四肢の末端へ向かって段階的に柔らかくする。
        /// </summary>
        public static StiffnessPreset CreateDefault()
        {
            var p = new StiffnessPreset();
            p.Set(HumanBodyBones.Hips, 0.8f, 0.8f);
            p.Set(HumanBodyBones.Spine, 0.6f, 0.6f);
            p.Set(HumanBodyBones.Chest, 0.5f, 0.55f);
            p.Set(HumanBodyBones.UpperChest, 0.45f, 0.5f);
            p.Set(HumanBodyBones.Neck, 0.4f, 0.4f);
            p.Set(HumanBodyBones.Head, 0.35f, 0.3f);
            foreach (bool left in new[] { true, false })
            {
                p.Set(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, 0.4f, 0.5f);
                p.Set(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, 0.25f, 0.2f);
                p.Set(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, 0.15f, 0.1f);
                p.Set(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, 0.1f, 0.1f);
                p.Set(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, 0.4f, 0.3f);
                p.Set(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, 0.3f, 0.2f);
                p.Set(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, 0.25f, 0.2f);
                p.Set(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes, 0.1f, 0.1f);
            }
            return p;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
