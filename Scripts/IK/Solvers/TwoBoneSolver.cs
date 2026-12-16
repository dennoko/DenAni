using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>手足 1 本の目標。</summary>
    public struct LimbSolveTarget
    {
        /// <summary>末端の目標位置（ワールド）。</summary>
        public Vector3 Position;
        /// <summary>末端の目標回転（UseRotation のとき）。</summary>
        public Quaternion Rotation;
        public bool UseRotation;
        /// <summary>位置の重み（0..1）。</summary>
        public float PositionWeight;
        /// <summary>回転の重み（0..1）。</summary>
        public float RotationWeight;
        /// <summary>末端のねじれを中間ボーンへ分配する割合（0..1。0 で分配しない）。</summary>
        public float TwistShare;
        /// <summary>分配するねじれの上限（ラジアン。0 以下なら <see cref="LimbTwist.DefaultMaxDegrees"/>）。</summary>
        public float MaxTwistRadians;
        /// <summary>スウィベルの決め方。</summary>
        public SwivelMode Mode;
        /// <summary>スウィベル角（ラジアン）。</summary>
        public float SwivelRadians;
        /// <summary>ポールの目標（肘・膝のハンドル）を使うか。</summary>
        public bool HasPole;
        /// <summary>ポールの目標位置（ワールド）。</summary>
        public Vector3 PolePosition;

        /// <summary>位置だけの目標。</summary>
        public static LimbSolveTarget At(Vector3 position, SwivelMode mode = SwivelMode.KeepCurrent) =>
            new LimbSolveTarget { Position = position, Rotation = PoseMath.Identity, PositionWeight = 1f, RotationWeight = 1f, Mode = mode };
    }

    /// <summary>
    /// 解析的な Two-Bone IK（ARCHITECTURE.md §10.3、P1-IK-04）。
    /// 余弦定理で中間の関節の位置を求める。曲げ平面は、根元から目標への軸と曲げ方向（ポール）で決まる平面で、
    /// 上位ボーンは「上位セグメントの向き」と「ヒンジ軸」の 2 方向を合わせるように回すので、肘・膝はヒンジとして曲がる。
    /// 到達距離は (L1 + L2) × <see cref="ReachRatio"/> で止め、届かないときは伸ばした姿勢で止まる（ポールが決定的なのでフリップしない）。
    /// 非均一スケールで見かけのセグメント長が姿勢により変わる場合に備え、末端の誤差が <see cref="Tolerance"/> 以下になるまで目標を補正して解き直す。
    /// </summary>
    public sealed class TwoBoneSolver : IPoseSolver
    {
        private readonly RigDescriptor m_Rig;

        public TwoBoneSolver(RigDescriptor rig)
        {
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
        }

        /// <summary>到達距離の上限（全長に対する比）。</summary>
        public float ReachRatio { get; set; } = 0.9999f;

        /// <summary>解き直しの最大回数。</summary>
        public int MaxRefineIterations { get; set; } = 12;

        /// <summary>解き直しを止める末端の誤差（ワールドの長さ）。</summary>
        public float Tolerance { get; set; } = 1e-5f;

        /// <summary>RigDescriptor。</summary>
        public RigDescriptor Rig => m_Rig;

        public void Solve(IPoseWorkspace workspace, IkRequest request)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (request == null) throw new ArgumentNullException(nameof(request));
            for (int l = 0; l < Limbs.Count; l++)
            {
                var limb = (LimbId)l;
                if (!request.IsActive(IkRequest.EndEffectorOf(limb))) continue;
                var target = BuildTarget(request, limb, m_Rig);
                SolveLimb(workspace, m_Rig.GetLimb(limb), target);
            }
        }

        public void MarkAffectedBones(IkRequest request, bool[] mask)
        {
            for (int l = 0; l < Limbs.Count; l++)
            {
                var limb = (LimbId)l;
                if (!request.IsActive(IkRequest.EndEffectorOf(limb))) continue;
                mask[(int)Limbs.Upper(limb)] = true;
                mask[(int)Limbs.Mid(limb)] = true;
                mask[(int)Limbs.End(limb)] = true;
            }
        }

        public bool AffectsRoot(IkRequest request) => false;

        /// <summary>要求から手足の目標を作る。</summary>
        public static LimbSolveTarget BuildTarget(IkRequest request, LimbId limb) => BuildTarget(request, limb, null);

        /// <summary>要求から手足の目標を作る。rig を渡すと、ねじれの分配の割合にアバターの Twist の設定を掛ける（<see cref="LimbTwist.MidShare"/>）。</summary>
        public static LimbSolveTarget BuildTarget(IkRequest request, LimbId limb, RigDescriptor rig)
        {
            ref var g = ref request[IkRequest.EndEffectorOf(limb)];
            ref var pole = ref request[IkRequest.PoleEffectorOf(limb)];
            return new LimbSolveTarget
            {
                Position = g.Position,
                Rotation = g.Rotation,
                UseRotation = g.UseRotation,
                PositionWeight = g.PositionWeight,
                RotationWeight = g.RotationWeight,
                TwistShare = rig != null ? g.TwistShare * LimbTwist.MidShare(rig.Twist, limb) : g.TwistShare,
                Mode = request.SwivelMode,
                SwivelRadians = request.GetSwivel(limb),
                HasPole = pole.Active,
                PolePosition = pole.Position,
            };
        }

        /// <summary>手足 1 本を解く。戻り値は末端の位置の誤差（ワールドの長さ。届かない場合は残りの距離）。</summary>
        public float SolveLimb(IPoseWorkspace ws, LimbChain chain, in LimbSolveTarget target) =>
            SolveLimb(ws, chain, target, ReachRatio, MaxRefineIterations, Tolerance);

        /// <summary>手足 1 本を解く（設定を引数で渡す版。PelvisFollow や XPBD のスナップから使う）。</summary>
        public static float SolveLimb(IPoseWorkspace ws, LimbChain chain, in LimbSolveTarget target, float reachRatio, int maxRefineIterations, float tolerance)
        {
            if (ws == null) throw new ArgumentNullException(nameof(ws));
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            Vector3 current = ws.GetWorldPosition(chain.EndIndex);
            float pw = Clamp01(target.PositionWeight);
            Vector3 goal = current + (target.Position - current) * pw;
            Vector3 effective = goal;
            float error = PoseMath.Length(goal - current);

            if (pw > 0f)
            {
                int passes = Math.Max(1, maxRefineIterations);
                // 曲げ方向は最初の解で決め、解き直しでは変えない（非均一スケールでは解き直すたびに中間の関節が
                // 曲げ平面から少しずれるので、KeepCurrent で毎回求め直すと平面が揺れて収束しない）
                Vector3 fixedPole = Vector3.zero;
                // 解き直しは単調に減るとは限らないので、いちばん誤差の小さかった解を残す
                float bestError = float.MaxValue;
                Quaternion bestUpper = PoseMath.Identity, bestMid = PoseMath.Identity;
                int bestPass = -1;
                // 解き直しは毎回同じ初期姿勢から始める（直前の解から始めると、非均一スケールでは結果が経路に依存して収束しない）
                Quaternion startUpper = ws.GetLocalRotation(chain.UpperIndex);
                Quaternion startMid = ws.GetLocalRotation(chain.MidIndex);
                for (int it = 0; it < passes; it++)
                {
                    if (it > 0)
                    {
                        ws.SetLocalRotation(chain.UpperIndex, startUpper);
                        ws.SetLocalRotation(chain.MidIndex, startMid);
                    }
                    fixedPole = SolveOnce(ws, chain, effective, target, reachRatio, it == 0 ? (Vector3?)null : fixedPole);
                    Vector3 end = ws.GetWorldPosition(chain.EndIndex);
                    Vector3 e = goal - end;
                    error = PoseMath.Length(e);
                    if (error < bestError)
                    {
                        bestError = error;
                        bestUpper = ws.GetLocalRotation(chain.UpperIndex);
                        bestMid = ws.GetLocalRotation(chain.MidIndex);
                        bestPass = it;
                    }
                    if (error <= tolerance) break;
                    // 届かない場合は解き直しても変わらない
                    Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
                    float l1 = PoseMath.Length(ws.GetWorldPosition(chain.MidIndex) - a);
                    float l2 = PoseMath.Length(end - ws.GetWorldPosition(chain.MidIndex));
                    float d = PoseMath.Length(goal - a);
                    if (d >= (l1 + l2) * reachRatio || d <= Math.Abs(l1 - l2)) break;
                    effective += e;
                }
                if (bestPass >= 0 && bestError < error)
                {
                    ws.SetLocalRotation(chain.UpperIndex, bestUpper);
                    ws.SetLocalRotation(chain.MidIndex, bestMid);
                    error = bestError;
                }
            }

            if (target.UseRotation)
            {
                float rw = Clamp01(target.RotationWeight);
                if (rw > 0f)
                {
                    Quaternion cur = ws.GetWorldRotation(chain.EndIndex);
                    Quaternion endRot = PoseMath.Slerp(cur, PoseMath.Normalize(target.Rotation), rw);
                    if (target.TwistShare > 0f)
                    {
                        // 軸まわりのねじれは手首・足首の Muscle に無いので、前腕・下腿へ移す（末端は軸の上にあるので位置は動かない）
                        Vector3 midPos = ws.GetWorldPosition(chain.MidIndex);
                        Vector3 axis = ws.GetWorldPosition(chain.EndIndex) - midPos;
                        float max = target.MaxTwistRadians > 0f ? target.MaxTwistRadians : LimbTwist.DefaultMaxDegrees * PoseMath.Deg2Rad;
                        Quaternion midRot = ws.GetWorldRotation(chain.MidIndex);
                        Quaternion roll = LimbTwist.ComputeMidRoll(midRot, endRot, axis, target.TwistShare, max);
                        ws.SetWorldRotation(chain.MidIndex, PoseMath.Normalize(PoseMath.Mul(roll, midRot)));
                    }
                    ws.SetWorldRotation(chain.EndIndex, endRot);
                }
            }
            return error;
        }

        /// <summary>1 回解く。戻り値は使った曲げ方向（解き直しで使う）。</summary>
        private static Vector3 SolveOnce(IPoseWorkspace ws, LimbChain chain, Vector3 target, in LimbSolveTarget t, float reachRatio, Vector3? fixedPole)
        {
            Vector3 a = ws.GetWorldPosition(chain.UpperIndex);
            Vector3 b = ws.GetWorldPosition(chain.MidIndex);
            Vector3 c = ws.GetWorldPosition(chain.EndIndex);
            float l1 = PoseMath.Length(b - a);
            float l2 = PoseMath.Length(c - b);
            if (l1 < 1e-7f || l2 < 1e-7f) return fixedPole ?? Vector3.zero;

            Quaternion parentRot = ws.GetWorldRotation(chain.ParentIndex);
            Vector3 toT = target - a;
            float d = PoseMath.Length(toT);
            Vector3 u = d > 1e-7f ? toT / d : PoseMath.Normalize(c - a, PoseMath.Normalize(b - a));

            float minD = Math.Abs(l1 - l2) + 1e-4f * (l1 + l2);
            float maxD = (l1 + l2) * reachRatio;
            float dc = Math.Max(minD, Math.Min(maxD, d));

            Vector3 pole = Vector3.zero;
            if (fixedPole.HasValue)
            {
                Vector3 p = PoseMath.RejectFrom(fixedPole.Value, u);
                if (PoseMath.Length(p) > 1e-3f) pole = PoseMath.Normalize(p);
            }
            if (pole == Vector3.zero) pole = ComputePole(ws, chain, t, a, b, c, u, parentRot, l1);
            float cosA = (l1 * l1 + dc * dc - l2 * l2) / (2f * l1 * dc);
            cosA = Math.Max(-1f, Math.Min(1f, cosA));
            float sinA = (float)Math.Sqrt(Math.Max(0f, 1f - cosA * cosA));
            Vector3 midTarget = a + (u * cosA + pole * sinA) * l1;
            Vector3 endTarget = a + u * dc;

            // 上位ボーン: 上位セグメントの向きとヒンジ軸を合わせる
            Quaternion upperRot = ws.GetWorldRotation(chain.UpperIndex);
            Vector3 dirCur = (b - a) / l1;
            Vector3 nCur = PoseMath.Rotate(upperRot, chain.BendNormalUpperLocal);
            Vector3 dirNew = PoseMath.Normalize(midTarget - a, u);
            Vector3 nNew = PoseMath.Normalize(PoseMath.Cross(pole, u), nCur);
            Quaternion q = PoseMath.FrameRotation(dirCur, nCur, dirNew, nNew);
            ws.SetWorldRotation(chain.UpperIndex, PoseMath.Mul(q, upperRot));

            // 下位ボーン: 末端を目標へ向ける
            Vector3 b2 = ws.GetWorldPosition(chain.MidIndex);
            Vector3 c2 = ws.GetWorldPosition(chain.EndIndex);
            Quaternion q2 = PoseMath.FromTo(c2 - b2, endTarget - b2);
            ws.SetWorldRotation(chain.MidIndex, PoseMath.Mul(q2, ws.GetWorldRotation(chain.MidIndex)));
            return pole;
        }

        /// <summary>曲げ方向（u に垂直な単位ベクトル）を求める。</summary>
        private static Vector3 ComputePole(IPoseWorkspace ws, LimbChain chain, in LimbSolveTarget t, Vector3 a, Vector3 b, Vector3 c, Vector3 u, Quaternion parentRot, float l1)
        {
            Vector3 p = Vector3.zero;
            bool found = false;
            if (t.HasPole)
            {
                p = PoseMath.RejectFrom(t.PolePosition - a, u);
                found = PoseMath.Length(p) > 1e-4f * l1;
                if (found) return PoseMath.Normalize(p, PoseMath.AnyPerpendicular(u));
            }
            if (t.Mode == SwivelMode.KeepCurrent)
            {
                Vector3 line = PoseMath.Normalize(c - a, u);
                Vector3 offset = PoseMath.RejectFrom(b - a, line);
                if (PoseMath.Length(offset) > 1e-3f * l1)
                {
                    p = PoseMath.RejectFrom(offset, u);
                    // 逆に反っている（過伸展）ときは、同じ曲げ平面の曲げる側を使う。
                    // ずれの側をそのまま使うと、ヒンジ軸を合わせるために上位ボーンが 180° ねじれる（フリップ）。
                    Vector3 hinge = PoseMath.Rotate(ws.GetWorldRotation(chain.UpperIndex), chain.BendNormalUpperLocal);
                    if (PoseMath.Dot(PoseMath.Cross(b - a, c - b), hinge) < 0f) p = -p;
                    found = PoseMath.Length(p) > 1e-4f * l1;
                    // 今の曲げ平面を保つ（スウィベル角は足さない。足すと解き直しのたびに回転が積み重なる）
                    if (found) return PoseMath.Normalize(p, PoseMath.AnyPerpendicular(u));
                }
            }
            p = PoseMath.RejectFrom(PoseMath.Rotate(parentRot, chain.PoleParentLocal), u);
            if (PoseMath.Length(p) < 1e-3f)
                p = PoseMath.Cross(u, PoseMath.Rotate(parentRot, chain.BendNormalParentLocal));
            p = PoseMath.Normalize(p, PoseMath.AnyPerpendicular(u));
            // スウィベル角は Natural のときだけ使う（親ボーンの空間で固定した基準からの角度なので、何度解いても同じ結果になる）
            if (t.Mode == SwivelMode.Natural && t.SwivelRadians != 0f) p = PoseMath.Rotate(PoseMath.AngleAxis(t.SwivelRadians, u), p);
            return p;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
