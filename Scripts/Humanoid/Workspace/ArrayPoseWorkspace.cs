using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Workspace
{
    /// <summary>
    /// 配列だけで作った作業領域。ソルバが操作する唯一のワークスペース。
    /// ローカル値を書き換えると、そのボーンの部分木のワールドキャッシュを無効にする（前順なので部分木は連続した範囲）。
    /// ワールド値は読まれたときに、親から順に計算する。アロケーションは作成時だけ。
    /// </summary>
    public sealed class ArrayPoseWorkspace : IPoseWorkspace
    {
        private readonly BoneTopology m_Topology;
        private readonly Vector3[] m_LocalPositions;
        private readonly Quaternion[] m_LocalRotations;
        private readonly Vector3[] m_LocalScales;
        private readonly Quaternion[] m_WorldRotations;
        private readonly Affine3[] m_WorldMatrices;
        private readonly bool[] m_Dirty;

        /// <summary>バインドポーズで初期化して作る。</summary>
        public ArrayPoseWorkspace(BoneTopology topology)
        {
            m_Topology = topology ?? throw new ArgumentNullException(nameof(topology));
            int n = topology.BoneCount;
            m_LocalPositions = new Vector3[n];
            m_LocalRotations = new Quaternion[n];
            m_LocalScales = new Vector3[n];
            m_WorldRotations = new Quaternion[n];
            m_WorldMatrices = new Affine3[n];
            m_Dirty = new bool[n];
            ResetToBindPose();
        }

        public BoneTopology Topology => m_Topology;
        public int BoneCount => m_LocalPositions.Length;

        /// <summary>すべてのボーンをバインドポーズに戻す。</summary>
        public void ResetToBindPose()
        {
            for (int i = 0; i < m_LocalPositions.Length; i++)
            {
                m_LocalPositions[i] = m_Topology.GetBindLocalPosition(i);
                m_LocalRotations[i] = m_Topology.GetBindLocalRotation(i);
                m_LocalScales[i] = m_Topology.GetBindLocalScale(i);
                m_Dirty[i] = true;
            }
        }

        /// <summary>1 本のボーンをバインドポーズに戻す。</summary>
        public void ResetBoneToBindPose(int bone)
        {
            m_LocalPositions[bone] = m_Topology.GetBindLocalPosition(bone);
            m_LocalRotations[bone] = m_Topology.GetBindLocalRotation(bone);
            m_LocalScales[bone] = m_Topology.GetBindLocalScale(bone);
            MarkDirty(bone);
        }

        public Vector3 GetLocalPosition(int bone) => m_LocalPositions[bone];

        public void SetLocalPosition(int bone, Vector3 value)
        {
            m_LocalPositions[bone] = value;
            MarkDirty(bone);
        }

        public Quaternion GetLocalRotation(int bone) => m_LocalRotations[bone];

        public void SetLocalRotation(int bone, Quaternion value)
        {
            m_LocalRotations[bone] = PoseMath.Normalize(value);
            MarkDirty(bone);
        }

        public Vector3 GetLocalScale(int bone) => m_LocalScales[bone];

        public void SetLocalScale(int bone, Vector3 value)
        {
            m_LocalScales[bone] = value;
            MarkDirty(bone);
        }

        /// <summary>ローカルの位置と回転をまとめて設定する。</summary>
        public void SetLocalPose(int bone, Vector3 position, Quaternion rotation)
        {
            m_LocalPositions[bone] = position;
            m_LocalRotations[bone] = PoseMath.Normalize(rotation);
            MarkDirty(bone);
        }

        /// <summary>ローカルの位置、回転、スケールをまとめて設定する。</summary>
        public void SetLocalTrs(int bone, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            m_LocalPositions[bone] = position;
            m_LocalRotations[bone] = PoseMath.Normalize(rotation);
            m_LocalScales[bone] = scale;
            MarkDirty(bone);
        }

        public Vector3 GetWorldPosition(int bone)
        {
            EnsureWorld(bone);
            return m_WorldMatrices[bone].T;
        }

        public Quaternion GetWorldRotation(int bone)
        {
            EnsureWorld(bone);
            return m_WorldRotations[bone];
        }

        public Affine3 GetWorldMatrix(int bone)
        {
            EnsureWorld(bone);
            return m_WorldMatrices[bone];
        }

        public void SetWorldRotation(int bone, Quaternion value)
        {
            int parent = m_Topology.GetParent(bone);
            Quaternion local = parent < 0 ? value : PoseMath.Mul(PoseMath.Inverse(GetWorldRotation(parent)), value);
            SetLocalRotation(bone, local);
        }

        public void SetWorldPosition(int bone, Vector3 value)
        {
            int parent = m_Topology.GetParent(bone);
            if (parent < 0)
            {
                SetLocalPosition(bone, value);
                return;
            }
            var m = GetWorldMatrix(parent);
            if (m.TryInverseMultiplyPoint(value, out var local)) SetLocalPosition(bone, local);
        }

        public void CopyFrom(IPoseWorkspace other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            if (ReferenceEquals(other, this)) return;
            if (other.BoneCount != BoneCount) throw new ArgumentException("Bone count mismatch.", nameof(other));
            if (other is ArrayPoseWorkspace a)
            {
                Array.Copy(a.m_LocalPositions, m_LocalPositions, m_LocalPositions.Length);
                Array.Copy(a.m_LocalRotations, m_LocalRotations, m_LocalRotations.Length);
                Array.Copy(a.m_LocalScales, m_LocalScales, m_LocalScales.Length);
                Array.Copy(a.m_WorldRotations, m_WorldRotations, m_WorldRotations.Length);
                Array.Copy(a.m_WorldMatrices, m_WorldMatrices, m_WorldMatrices.Length);
                Array.Copy(a.m_Dirty, m_Dirty, m_Dirty.Length);
                return;
            }
            for (int i = 0; i < m_LocalPositions.Length; i++)
            {
                m_LocalPositions[i] = other.GetLocalPosition(i);
                m_LocalRotations[i] = other.GetLocalRotation(i);
                m_LocalScales[i] = other.GetLocalScale(i);
                m_Dirty[i] = true;
            }
        }

        /// <summary>指定したボーンだけローカル値を写す。</summary>
        public void CopyBonesFrom(IPoseWorkspace other, System.Collections.Generic.IReadOnlyList<int> bones)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            for (int k = 0; k < bones.Count; k++)
            {
                int i = bones[k];
                m_LocalPositions[i] = other.GetLocalPosition(i);
                m_LocalRotations[i] = other.GetLocalRotation(i);
                m_LocalScales[i] = other.GetLocalScale(i);
                MarkDirty(i);
            }
        }

        /// <summary>複製を作る。</summary>
        public ArrayPoseWorkspace Clone()
        {
            var c = new ArrayPoseWorkspace(m_Topology);
            c.CopyFrom(this);
            return c;
        }

        private void MarkDirty(int bone)
        {
            // 「親が Dirty なら子孫も Dirty」が常に成り立つので、すでに Dirty なら部分木も Dirty
            if (m_Dirty[bone]) return;
            int end = m_Topology.GetSubtreeEnd(bone);
            for (int i = bone; i < end; i++) m_Dirty[i] = true;
        }

        private void EnsureWorld(int bone)
        {
            if (!m_Dirty[bone]) return;
            int parent = m_Topology.GetParent(bone);
            Quaternion localRot = m_LocalRotations[bone];
            var local = Affine3.FromTrs(m_LocalPositions[bone], localRot, m_LocalScales[bone]);
            if (parent < 0)
            {
                m_WorldRotations[bone] = localRot;
                m_WorldMatrices[bone] = local;
            }
            else
            {
                EnsureWorld(parent);
                m_WorldRotations[bone] = PoseMath.Normalize(PoseMath.Mul(m_WorldRotations[parent], localRot));
                m_WorldMatrices[bone] = m_WorldMatrices[parent].Multiply(local);
            }
            m_Dirty[bone] = false;
        }
    }
}
