using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Unity.Collections;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Conversion
{
    /// <summary>
    /// GameObject を作らない変換器（実験的。ARCHITECTURE.md §8.2）。
    /// <c>HumanPoseHandler(Avatar, string[] jointPaths)</c> と <c>Get/SetInternalHumanPose</c>、
    /// <c>Get/SetInternalAvatarPose</c>（NativeArray 版）を使う。
    /// 関節のパスは Humanoid のボーンとその祖先（ルートは空文字）。
    /// 関節ごとの float の数（7: 位置 + 回転、または 10: 位置 + 回転 + スケール）は公開文書に明記が無いため、
    /// 作成時に試して決める（<see cref="FloatsPerJoint"/>）。
    /// 精度と速度が ProxyPoseConverter と同等と確認できるまでは既定にしない（PoC-5）。
    /// </summary>
    public sealed class InternalPoseConverter : IHumanoidPoseConverter
    {
        private readonly BoneTopology m_Topology;
        private readonly int[] m_Joints;
        private HumanPoseHandler m_Handler;
        private NativeArray<float> m_AvatarPose;
        private HumanPose m_Pose;

        private InternalPoseConverter(BoneTopology topology, int[] joints, HumanPoseHandler handler, NativeArray<float> avatarPose, int floatsPerJoint)
        {
            m_Topology = topology;
            m_Joints = joints;
            m_Handler = handler;
            m_AvatarPose = avatarPose;
            FloatsPerJoint = floatsPerJoint;
            m_Pose = new HumanPose { muscles = new float[MuscleMap.MuscleCount] };
        }

        /// <summary>関節ごとの float の数（7 または 10）。</summary>
        public int FloatsPerJoint { get; }

        public BoneTopology Topology => m_Topology;

        /// <summary>作れなければ false と理由を返す（例外は外に出さない）。</summary>
        public static bool TryCreate(Avatar avatar, BoneTopology topology, out InternalPoseConverter converter, out string error)
        {
            converter = null;
            error = null;
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                error = "A valid humanoid Avatar is required.";
                return false;
            }
            if (topology == null)
            {
                error = "Topology is null.";
                return false;
            }
            var joints = new List<int>(topology.HumanRelevantBones);
            var paths = new string[joints.Count];
            for (int i = 0; i < paths.Length; i++) paths[i] = topology.GetPath(joints[i]);

            HumanPoseHandler handler = null;
            try
            {
                handler = new HumanPoseHandler(avatar, paths);
                foreach (int stride in new[] { 7, 10 })
                {
                    var array = new NativeArray<float>(joints.Count * stride, Allocator.Persistent);
                    try
                    {
                        handler.GetInternalAvatarPose(array);
                        converter = new InternalPoseConverter(topology, joints.ToArray(), handler, array, stride);
                        return true;
                    }
                    catch (Exception e)
                    {
                        array.Dispose();
                        error = e.Message;
                    }
                }
                handler.Dispose();
                error = "Could not determine the avatar pose layout: " + error;
                return false;
            }
            catch (Exception e)
            {
                handler?.Dispose();
                error = e.Message;
                return false;
            }
        }

        public void MusclesToWorkspace(in HumanPoseData pose, IPoseWorkspace workspace)
        {
            ThrowIfDisposed();
            CheckWorkspace(workspace);
            WriteAvatarPose(workspace);
            m_Handler.SetInternalAvatarPose(m_AvatarPose);
            int n = Math.Min(MuscleMap.MuscleCount, pose.Muscles?.Length ?? 0);
            for (int i = 0; i < m_Pose.muscles.Length; i++) m_Pose.muscles[i] = i < n ? pose.Muscles[i] : 0f;
            m_Pose.bodyPosition = pose.BodyPosition;
            m_Pose.bodyRotation = PoseMath.Normalize(pose.BodyRotation);
            m_Handler.SetInternalHumanPose(ref m_Pose);
            m_Handler.GetInternalAvatarPose(m_AvatarPose);
            ReadAvatarPose(workspace);
        }

        public void WorkspaceToMuscles(IPoseWorkspace workspace, ref HumanPoseData pose)
        {
            ThrowIfDisposed();
            CheckWorkspace(workspace);
            WriteAvatarPose(workspace);
            m_Handler.SetInternalAvatarPose(m_AvatarPose);
            m_Handler.GetInternalHumanPose(ref m_Pose);
            pose.EnsureAllocated();
            pose.CopyFrom(in m_Pose);
        }

        private void WriteAvatarPose(IPoseWorkspace ws)
        {
            int s = FloatsPerJoint;
            for (int k = 0; k < m_Joints.Length; k++)
            {
                int b = m_Joints[k];
                int o = k * s;
                Vector3 p = ws.GetLocalPosition(b);
                Quaternion q = ws.GetLocalRotation(b);
                m_AvatarPose[o] = p.x; m_AvatarPose[o + 1] = p.y; m_AvatarPose[o + 2] = p.z;
                m_AvatarPose[o + 3] = q.x; m_AvatarPose[o + 4] = q.y; m_AvatarPose[o + 5] = q.z; m_AvatarPose[o + 6] = q.w;
                if (s >= 10)
                {
                    Vector3 sc = ws.GetLocalScale(b);
                    m_AvatarPose[o + 7] = sc.x; m_AvatarPose[o + 8] = sc.y; m_AvatarPose[o + 9] = sc.z;
                }
            }
        }

        private void ReadAvatarPose(IPoseWorkspace ws)
        {
            int s = FloatsPerJoint;
            for (int k = 0; k < m_Joints.Length; k++)
            {
                int b = m_Joints[k];
                if (b == 0) continue; // ルート（ワールドでの配置）は作業領域の値を保つ
                int o = k * s;
                ws.SetLocalPosition(b, new Vector3(m_AvatarPose[o], m_AvatarPose[o + 1], m_AvatarPose[o + 2]));
                ws.SetLocalRotation(b, new Quaternion(m_AvatarPose[o + 3], m_AvatarPose[o + 4], m_AvatarPose[o + 5], m_AvatarPose[o + 6]));
            }
        }

        private void CheckWorkspace(IPoseWorkspace workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (workspace.BoneCount != m_Topology.BoneCount) throw new ArgumentException("The workspace does not match the converter topology.", nameof(workspace));
        }

        private void ThrowIfDisposed()
        {
            if (m_Handler == null) throw new ObjectDisposedException(nameof(InternalPoseConverter));
        }

        public void Dispose()
        {
            if (m_Handler != null)
            {
                m_Handler.Dispose();
                m_Handler = null;
            }
            if (m_AvatarPose.IsCreated) m_AvatarPose.Dispose();
        }
    }
}
