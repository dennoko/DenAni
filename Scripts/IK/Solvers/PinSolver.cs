using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>
    /// ピン止めした関節を目標へ戻すソルバ（Docs/Impl/PIN_DESIGN.md）。腰 → 手足の順に解く。
    /// 肘・膝の目標があれば上腕（太もも）を向けて関節を置き、末端の目標は前腕（すね）を向ける。
    /// 末端だけなら Two-Bone IK で、今の肘・膝の向きを保つ。
    /// </summary>
    public sealed class PinSolver : IPoseSolver
    {
        private readonly RigDescriptor m_Rig;

        public PinSolver(RigDescriptor rig)
        {
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
        }

        public void Solve(IPoseWorkspace workspace, IkRequest request)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (request == null) throw new ArgumentNullException(nameof(request));
            ref var hips = ref request[IkEffector.Hips];
            if (hips.Active && m_Rig.Hips >= 0)
            {
                workspace.SetWorldPosition(m_Rig.Hips, hips.Position);
                if (hips.UseRotation) workspace.SetWorldRotation(m_Rig.Hips, hips.Rotation);
            }
            for (int l = 0; l < Limbs.Count; l++) SolveLimb(workspace, request, (LimbId)l);
        }

        private void SolveLimb(IPoseWorkspace ws, IkRequest request, LimbId limb)
        {
            ref var end = ref request[IkRequest.EndEffectorOf(limb)];
            ref var mid = ref request[IkRequest.PoleEffectorOf(limb)];
            if (!end.Active && !mid.Active) return;
            var chain = m_Rig.GetLimb(limb);
            var target = TwoBoneSolver.BuildTarget(request, limb, m_Rig);
            target.HasPole = false;
            target.Mode = SwivelMode.KeepCurrent;
            if (mid.Active)
            {
                AimUpper(ws, chain, mid.Position, end.Active ? end.Position : (Vector3?)null);
                if (!end.Active) return;
                Vector3 m = ws.GetWorldPosition(chain.MidIndex);
                Quaternion q = PoseMath.FromTo(ws.GetWorldPosition(chain.EndIndex) - m, end.Position - m);
                ws.SetWorldRotation(chain.MidIndex, PoseMath.Normalize(PoseMath.Mul(q, ws.GetWorldRotation(chain.MidIndex))));
                target.PositionWeight = 0f; // 回転（とねじれの分配）だけを合わせる
            }
            TwoBoneSolver.SolveLimb(ws, chain, target, 0.9999f, 12, 1e-5f);
        }

        // 中間の関節を midTarget へ向ける。末端の目標があれば、肘・膝の曲がる面がそれを通るようにねじりも合わせる
        private static void AimUpper(IPoseWorkspace ws, LimbChain chain, Vector3 midTarget, Vector3? endTarget)
        {
            Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
            Vector3 dirCur = ws.GetWorldPosition(chain.MidIndex) - a;
            Vector3 dirNew = midTarget - a;
            if (PoseMath.Length(dirCur) < 1e-7f || PoseMath.Length(dirNew) < 1e-7f) return;
            Quaternion rot = ws.GetWorldRotation(chain.UpperIndex);
            Quaternion q = PoseMath.FromTo(dirCur, dirNew);
            if (endTarget.HasValue)
            {
                Vector3 normal = PoseMath.Cross(dirNew, endTarget.Value - midTarget);
                if (PoseMath.Length(normal) > 1e-4f * PoseMath.Length(dirNew) * PoseMath.Length(dirNew))
                    q = PoseMath.FrameRotation(dirCur, PoseMath.Rotate(rot, chain.BendNormalUpperLocal), dirNew, normal);
            }
            ws.SetWorldRotation(chain.UpperIndex, PoseMath.Normalize(PoseMath.Mul(q, rot)));
        }

        public void MarkAffectedBones(IkRequest request, bool[] mask)
        {
            if (request.IsActive(IkEffector.Hips)) mask[(int)HumanBodyBones.Hips] = true;
            for (int l = 0; l < Limbs.Count; l++)
            {
                var limb = (LimbId)l;
                if (!request.IsActive(IkRequest.EndEffectorOf(limb)) && !request.IsActive(IkRequest.PoleEffectorOf(limb))) continue;
                mask[(int)Limbs.Upper(limb)] = true;
                mask[(int)Limbs.Mid(limb)] = true;
                mask[(int)Limbs.End(limb)] = true;
            }
        }

        public bool AffectsRoot(IkRequest request) => request.IsActive(IkEffector.Hips);
    }
}
