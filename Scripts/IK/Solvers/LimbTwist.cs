using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>
    /// 手足の末端のねじれ（前腕・下腿の軸まわりの回転）の分配（IM7、P2-IKR-01）。純粋な関数。
    /// 手首・足首の Muscle は軸まわりのねじれを表せない（前腕・下腿の Twist だけが表せる）ので、
    /// 末端の目標回転のうち「中間ボーンの軸まわりのねじれ」の成分を、中間ボーン（前腕・下腿）へ移す。
    /// </summary>
    public static class LimbTwist
    {
        /// <summary>分配するねじれの既定の上限（度。前腕・下腿の Twist の可動域の目安）。</summary>
        public const float DefaultMaxDegrees = 80f;

        /// <summary>
        /// 中間ボーンのねじれを足すワールドの回転を求める。戻り値 r を中間ボーンの回転の左から掛ける（mid' = r × mid）と、
        /// 末端の目標回転 endTarget は、軸 axisWorld（中間 → 末端の向き）まわりのねじれを share の割合だけ中間ボーンが引き受けた分、
        /// 中間ボーンからの相対回転で「軸の傾きだけ」に近づく。
        /// 軸まわりのねじれは maxRadians（絶対値）で制限する。ねじれが無い、軸が不正なら単位回転。
        /// </summary>
        public static Quaternion ComputeMidRoll(Quaternion midWorld, Quaternion endTargetWorld, Vector3 axisWorld, float share, float maxRadians)
        {
            if (share <= 0f) return PoseMath.Identity;
            Vector3 axis = PoseMath.Normalize(axisWorld, Vector3.zero);
            if (axis == Vector3.zero) return PoseMath.Identity;
            float angle = MeasureRoll(midWorld, endTargetWorld, axis);
            float a = angle * Math.Min(1f, share);
            float limit = Math.Max(0f, maxRadians);
            if (a > limit) a = limit;
            else if (a < -limit) a = -limit;
            if (Math.Abs(a) < 1e-7f) return PoseMath.Identity;
            return PoseMath.AngleAxis(a, axis);
        }

        /// <summary>
        /// 末端の目標回転の、中間ボーンの軸まわりのねじれの角度（ラジアン、-π..π）。
        /// 中間ボーンから見た相対回転を「ねじれ → 軸の傾き」の順（q = twist × swing）に分けたときのねじれ。
        /// </summary>
        public static float MeasureRoll(Quaternion midWorld, Quaternion endTargetWorld, Vector3 unitAxisWorld)
        {
            Quaternion inv = PoseMath.Inverse(PoseMath.Normalize(midWorld));
            Quaternion rel = PoseMath.Normalize(PoseMath.Mul(inv, PoseMath.Normalize(endTargetWorld)));
            Vector3 axisLocal = PoseMath.Normalize(PoseMath.Rotate(inv, unitAxisWorld), Vector3.zero);
            if (axisLocal == Vector3.zero) return 0f;
            // q = twist × swing なので q^-1 = swing^-1 × twist^-1。逆の回転を「スウィング × ツイスト」に分ければ、ツイストは twist^-1
            PoseMath.SwingTwist(PoseMath.Inverse(rel), axisLocal, out _, out Quaternion twistInv);
            Quaternion twist = PoseMath.Inverse(twistInv);
            float s = PoseMath.Dot(new Vector3(twist.x, twist.y, twist.z), axisLocal);
            float angle = 2f * (float)Math.Atan2(s, twist.w);
            const float Pi = (float)Math.PI;
            if (angle > Pi) angle -= 2f * Pi;
            else if (angle < -Pi) angle += 2f * Pi;
            return angle;
        }

        /// <summary>
        /// ねじれのうち中間ボーンへ移す割合。アバターの Twist の設定（既定 0.5）を使い、
        /// 0.5 以上なら全量、0 に近いほど末端側に残す（Twist が小さい = ねじれが末端のボーン寄りに分配される）。
        /// </summary>
        public static float MidShare(TwistSettings twist, LimbId limb)
        {
            float lower;
            switch (limb)
            {
                case LimbId.LeftArm:
                case LimbId.RightArm: lower = twist.LowerArm; break;
                default: lower = twist.LowerLeg; break;
            }
            float v = lower * 2f;
            return v < 0f ? 0f : v > 1f ? 1f : v;
        }
    }
}
