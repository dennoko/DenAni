using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>
    /// 頭の注視（ARCHITECTURE.md §10.3、P1-IK-05）。首と頭（任意で目）に回転を配分する（既定 0.4 / 0.6）。
    /// 首から順に、頭の前方向を注視点へ向ける最小の回転のうち、残りの配分に対する割合だけを適用する。
    /// 最後の頭で残りをすべて適用するので、可動域で制限されない限り、頭の前方向は注視点を正確に向く。
    /// 各ボーンの回転角は可動域（Nod / Turn の Muscle の範囲の大きい方）で制限する。Neck が無ければ頭がすべてを受け持つ。
    /// </summary>
    public sealed class LookAtSolver : IPoseSolver
    {
        private readonly RigDescriptor m_Rig;
        private readonly float m_NeckMax;
        private readonly float m_HeadMax;
        private readonly float m_EyeMax;

        public LookAtSolver(RigDescriptor rig)
        {
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
            m_NeckMax = LimitFor(rig, "Neck Nod Down-Up", "Neck Turn Left-Right", 40f);
            m_HeadMax = LimitFor(rig, "Head Nod Down-Up", "Head Turn Left-Right", 40f);
            m_EyeMax = LimitFor(rig, "Left Eye Down-Up", "Left Eye In-Out", 20f);
        }

        /// <summary>可動域による制限を行うか（既定 true）。</summary>
        public bool ClampToLimits { get; set; } = true;

        /// <summary>首の最大回転角（度）。</summary>
        public float NeckMaxDegrees => m_NeckMax;
        /// <summary>頭の最大回転角（度）。</summary>
        public float HeadMaxDegrees => m_HeadMax;
        /// <summary>目の最大回転角（度）。</summary>
        public float EyeMaxDegrees => m_EyeMax;

        private static float LimitFor(RigDescriptor rig, string a, string b, float fallback)
        {
            if (rig.Limits == null) return fallback;
            float r = 0f;
            if (MuscleMap.TryGetIndexByTraitName(a, out int ia)) r = Math.Max(r, rig.Limits.GetMaxAbs(ia));
            if (MuscleMap.TryGetIndexByTraitName(b, out int ib)) r = Math.Max(r, rig.Limits.GetMaxAbs(ib));
            return r > 0f ? r : fallback;
        }

        public void Solve(IPoseWorkspace workspace, IkRequest request)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (request == null) throw new ArgumentNullException(nameof(request));
            var goal = request.LookAt;
            if (!goal.Active) return;
            float weight = Clamp01(goal.Weight);
            if (weight <= 0f) return;
            int head = m_Rig.Head;
            if (head < 0) return;
            int neck = m_Rig.Neck;

            float neckW = neck >= 0 ? Math.Max(0f, goal.NeckWeight) : 0f;
            float headW = Math.Max(0f, goal.HeadWeight);
            if (neckW + headW <= 0f) headW = 1f;
            float remaining = neckW + headW;

            if (neck >= 0 && neckW > 0f)
            {
                ApplyStep(workspace, neck, goal.Target, weight * neckW / remaining, m_NeckMax);
                remaining -= neckW;
            }
            Quaternion headBefore = workspace.GetWorldRotation(head);
            ApplyStep(workspace, head, goal.Target, weight * headW / remaining, float.PositiveInfinity);
            if (weight >= 1f)
            {
                // 注視の原点（目の中点）は頭と一緒に回るので、数回繰り返して収束させる
                for (int i = 0; i < 3; i++) ApplyStep(workspace, head, goal.Target, 1f, float.PositiveInfinity);
            }
            if (ClampToLimits)
            {
                Quaternion delta = PoseMath.Mul(workspace.GetWorldRotation(head), PoseMath.Inverse(headBefore));
                delta = PoseMath.ClampAngle(delta, m_HeadMax * PoseMath.Deg2Rad);
                workspace.SetWorldRotation(head, PoseMath.Mul(delta, headBefore));
            }

            if (goal.UseEyes)
            {
                AimEye(workspace, m_Rig.GetBoneIndex(HumanBodyBones.LeftEye), m_Rig.LeftEyeForwardLocal, goal.Target, weight);
                AimEye(workspace, m_Rig.GetBoneIndex(HumanBodyBones.RightEye), m_Rig.RightEyeForwardLocal, goal.Target, weight);
            }
        }

        private void ApplyStep(IPoseWorkspace ws, int bone, Vector3 target, float fraction, float maxDegrees)
        {
            int head = m_Rig.Head;
            Quaternion headRot = ws.GetWorldRotation(head);
            Vector3 origin = ws.GetWorldPosition(head) + PoseMath.Rotate(headRot, m_Rig.LookOriginHeadLocal);
            Vector3 forward = PoseMath.Rotate(headRot, m_Rig.HeadForwardLocal);
            Vector3 desired = target - origin;
            if (PoseMath.Length(desired) < 1e-6f) return;
            Quaternion full = PoseMath.FromTo(forward, desired);
            Quaternion step = PoseMath.Fraction(full, Clamp01(fraction));
            if (ClampToLimits && !float.IsInfinity(maxDegrees)) step = PoseMath.ClampAngle(step, maxDegrees * PoseMath.Deg2Rad);
            ws.SetWorldRotation(bone, PoseMath.Mul(step, ws.GetWorldRotation(bone)));
        }

        private void AimEye(IPoseWorkspace ws, int eye, Vector3 forwardLocal, Vector3 target, float weight)
        {
            if (eye < 0) return;
            Quaternion rot = ws.GetWorldRotation(eye);
            Vector3 forward = PoseMath.Rotate(rot, forwardLocal);
            Vector3 desired = target - ws.GetWorldPosition(eye);
            if (PoseMath.Length(desired) < 1e-6f) return;
            Quaternion step = PoseMath.Fraction(PoseMath.FromTo(forward, desired), weight);
            if (ClampToLimits) step = PoseMath.ClampAngle(step, m_EyeMax * PoseMath.Deg2Rad);
            ws.SetWorldRotation(eye, PoseMath.Mul(step, rot));
        }

        public void MarkAffectedBones(IkRequest request, bool[] mask)
        {
            if (!request.LookAt.Active) return;
            mask[(int)HumanBodyBones.Neck] = true;
            mask[(int)HumanBodyBones.Head] = true;
            if (request.LookAt.UseEyes)
            {
                mask[(int)HumanBodyBones.LeftEye] = true;
                mask[(int)HumanBodyBones.RightEye] = true;
            }
        }

        public bool AffectsRoot(IkRequest request) => false;

        /// <summary>注視の誤差（注視点から、頭の前方向の半直線までの距離）。</summary>
        public static float MeasureError(IPoseWorkspace ws, RigDescriptor rig, Vector3 target, out Vector3 aimPoint)
        {
            int head = rig.Head;
            Quaternion headRot = ws.GetWorldRotation(head);
            Vector3 origin = ws.GetWorldPosition(head) + PoseMath.Rotate(headRot, rig.LookOriginHeadLocal);
            Vector3 forward = PoseMath.Normalize(PoseMath.Rotate(headRot, rig.HeadForwardLocal), new Vector3(0f, 0f, 1f));
            float dist = PoseMath.Length(target - origin);
            aimPoint = origin + forward * dist;
            return PoseMath.Length(target - aimPoint);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
