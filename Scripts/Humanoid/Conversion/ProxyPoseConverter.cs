using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Conversion
{
    /// <summary>
    /// プロキシ骨格と <c>HumanPoseHandler(avatar, root)</c> を使う変換器（Phase 1 の既定）。
    /// 境界で、作業領域の配列とプロキシの Transform を相互にコピーする（Humanoid のボーンとその祖先だけ）。
    /// メインスレッドから使うこと。
    /// </summary>
    public sealed class ProxyPoseConverter : IHumanoidPoseConverter
    {
        private readonly PoseProxy m_Proxy;
        private readonly bool m_OwnsProxy;
        private HumanPoseHandler m_Handler;
        private HumanPose m_Pose;

        /// <summary>既存のプロキシから作る。ownsProxy が true なら Dispose でプロキシも破棄する。</summary>
        public ProxyPoseConverter(PoseProxy proxy, bool ownsProxy = true)
        {
            m_Proxy = proxy ?? throw new ArgumentNullException(nameof(proxy));
            if (proxy.IsDisposed) throw new ObjectDisposedException(nameof(PoseProxy));
            m_OwnsProxy = ownsProxy;
            m_Handler = new HumanPoseHandler(proxy.Avatar, proxy.Root);
            m_Pose = new HumanPose { muscles = new float[MuscleMap.MuscleCount] };
        }

        /// <summary>Animator からプロキシを作り、変換器を作る（プロキシは変換器が所有する）。</summary>
        public static ProxyPoseConverter Create(Animator animator) => new ProxyPoseConverter(PoseProxy.Create(animator), true);

        /// <summary>アバタールートと Avatar からプロキシを作り、変換器を作る。</summary>
        public static ProxyPoseConverter Create(Transform avatarRoot, Avatar avatar) => new ProxyPoseConverter(PoseProxy.Create(avatarRoot, avatar), true);

        public BoneTopology Topology => m_Proxy.Topology;

        /// <summary>内部のプロキシ（診断とテスト用）。</summary>
        public PoseProxy Proxy => m_Proxy;

        public void MusclesToWorkspace(in HumanPoseData pose, IPoseWorkspace workspace)
        {
            ThrowIfDisposed();
            CheckWorkspace(workspace);
            var bones = m_Proxy.Topology.HumanRelevantBones;
            // 祖先（Armature など）とルートの値を作業領域に合わせてから姿勢を設定する
            m_Proxy.ReadFromWorkspace(workspace, bones);
            int n = Math.Min(MuscleMap.MuscleCount, pose.Muscles?.Length ?? 0);
            for (int i = 0; i < m_Pose.muscles.Length; i++) m_Pose.muscles[i] = i < n ? pose.Muscles[i] : 0f;
            m_Pose.bodyPosition = pose.BodyPosition;
            m_Pose.bodyRotation = PoseMath.Normalize(pose.BodyRotation);
            m_Handler.SetHumanPose(ref m_Pose);
            m_Proxy.WriteToWorkspace(workspace, bones);
        }

        public void WorkspaceToMuscles(IPoseWorkspace workspace, ref HumanPoseData pose)
        {
            ThrowIfDisposed();
            CheckWorkspace(workspace);
            m_Proxy.ReadFromWorkspace(workspace, m_Proxy.Topology.HumanRelevantBones);
            m_Handler.GetHumanPose(ref m_Pose);
            pose.EnsureAllocated();
            pose.CopyFrom(in m_Pose);
        }

        private void CheckWorkspace(IPoseWorkspace workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (workspace.BoneCount != m_Proxy.Topology.BoneCount) throw new ArgumentException("The workspace does not match the converter topology.", nameof(workspace));
        }

        private void ThrowIfDisposed()
        {
            if (m_Handler == null || m_Proxy.IsDisposed) throw new ObjectDisposedException(nameof(ProxyPoseConverter));
        }

        public void Dispose()
        {
            if (m_Handler != null)
            {
                m_Handler.Dispose();
                m_Handler = null;
            }
            if (m_OwnsProxy) m_Proxy.Dispose();
        }
    }
}
