using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>
    /// 簡易的な骨盤の追従（ARCHITECTURE.md §10.3、P1-IK-06）。
    /// Hips のエフェクタの位置（と回転）に Hips を動かし、固定した手足（有効な末端のエフェクタ。通常は両足）を
    /// <see cref="TwoBoneSolver"/> で元の位置に戻す。固定する位置は、Hips を動かす前に <see cref="PinLimbs"/> で記録しておく。
    /// </summary>
    public sealed class PelvisFollow : IPoseSolver
    {
        private readonly RigDescriptor m_Rig;
        private readonly TwoBoneSolver m_TwoBone;

        public PelvisFollow(RigDescriptor rig)
        {
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
            m_TwoBone = new TwoBoneSolver(rig);
        }

        /// <summary>手足の解に使う TwoBoneSolver（設定を変えられる）。</summary>
        public TwoBoneSolver TwoBone => m_TwoBone;

        /// <summary>今の姿勢の両足（feet）と両手（hands）の位置と回転を、固定の目標として要求に記録する。</summary>
        public static void PinLimbs(IkRequest request, IPoseWorkspace workspace, RigDescriptor rig, bool feet = true, bool hands = false)
        {
            if (feet)
            {
                request.PinToCurrent(workspace, rig, IkEffector.LeftFoot);
                request.PinToCurrent(workspace, rig, IkEffector.RightFoot);
            }
            if (hands)
            {
                request.PinToCurrent(workspace, rig, IkEffector.LeftHand);
                request.PinToCurrent(workspace, rig, IkEffector.RightHand);
            }
        }

        public void Solve(IPoseWorkspace workspace, IkRequest request)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (request == null) throw new ArgumentNullException(nameof(request));
            ref var hips = ref request[IkEffector.Hips];
            int hipsBone = m_Rig.Hips;
            if (hips.Active && hipsBone >= 0)
            {
                float pw = Clamp01(hips.PositionWeight);
                if (pw > 0f)
                {
                    Vector3 cur = workspace.GetWorldPosition(hipsBone);
                    workspace.SetWorldPosition(hipsBone, cur + (hips.Position - cur) * pw);
                }
                if (hips.UseRotation)
                {
                    float rw = Clamp01(hips.RotationWeight);
                    if (rw > 0f) workspace.SetWorldRotation(hipsBone, PoseMath.Slerp(workspace.GetWorldRotation(hipsBone), hips.Rotation, rw));
                }
            }
            m_TwoBone.Solve(workspace, request);
        }

        public void MarkAffectedBones(IkRequest request, bool[] mask)
        {
            if (request.IsActive(IkEffector.Hips)) mask[(int)HumanBodyBones.Hips] = true;
            m_TwoBone.MarkAffectedBones(request, mask);
        }

        public bool AffectsRoot(IkRequest request) => request.IsActive(IkEffector.Hips);

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
