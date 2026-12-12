using System;
using Dennokoworks.DenAni.Humanoid;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Rig
{
    /// <summary>
    /// Muscle ごとの可動域（度）。Muscle 値 -1 が Min、+1 が Max に対応する。
    /// 既定値は HumanTrait、アバター固有の値は humanDescription の HumanLimit から作る。
    /// </summary>
    public sealed class MuscleLimits
    {
        private readonly float[] m_Min;
        private readonly float[] m_Max;

        /// <summary>配列から作る（長さは MuscleMap.MuscleCount）。</summary>
        public MuscleLimits(float[] minDegrees, float[] maxDegrees)
        {
            if (minDegrees == null || maxDegrees == null) throw new ArgumentNullException(minDegrees == null ? nameof(minDegrees) : nameof(maxDegrees));
            if (minDegrees.Length != MuscleMap.MuscleCount || maxDegrees.Length != MuscleMap.MuscleCount)
                throw new ArgumentException("Arrays must have MuscleMap.MuscleCount elements.");
            m_Min = (float[])minDegrees.Clone();
            m_Max = (float[])maxDegrees.Clone();
        }

        /// <summary>最小（度）。</summary>
        public float GetMin(int muscle) => m_Min[muscle];

        /// <summary>最大（度）。</summary>
        public float GetMax(int muscle) => m_Max[muscle];

        /// <summary>0 からの最大の振れ幅（度）。</summary>
        public float GetMaxAbs(int muscle) => Math.Max(Math.Abs(m_Min[muscle]), Math.Abs(m_Max[muscle]));

        /// <summary>全 Muscle を同じ範囲にする（テスト用）。</summary>
        public static MuscleLimits Uniform(float minDegrees, float maxDegrees)
        {
            var min = new float[MuscleMap.MuscleCount];
            var max = new float[MuscleMap.MuscleCount];
            for (int i = 0; i < min.Length; i++)
            {
                min[i] = minDegrees;
                max[i] = maxDegrees;
            }
            return new MuscleLimits(min, max);
        }

        /// <summary>HumanTrait の既定値（メインスレッドから呼ぶこと）。</summary>
        public static MuscleLimits FromHumanTrait()
        {
            var min = new float[MuscleMap.MuscleCount];
            var max = new float[MuscleMap.MuscleCount];
            for (int i = 0; i < min.Length; i++)
            {
                min[i] = MuscleMap.GetDefaultMin(i);
                max[i] = MuscleMap.GetDefaultMax(i);
            }
            return new MuscleLimits(min, max);
        }

        /// <summary>
        /// humanDescription の HumanLimit（useDefaultValues が false のもの）で既定値を上書きする。
        /// HumanLimit の min / max の x, y, z は、そのボーンの DoF 0, 1, 2 に対応する。
        /// </summary>
        public static MuscleLimits FromHumanDescription(HumanDescription description)
        {
            var defaults = FromHumanTrait();
            var min = defaults.m_Min;
            var max = defaults.m_Max;
            if (description.human == null) return defaults;
            var names = HumanTrait.BoneName;
            foreach (var hb in description.human)
            {
                if (hb.limit.useDefaultValues) continue;
                int bone = Array.IndexOf(names, hb.humanName);
                if (bone < 0) continue;
                for (int dof = 0; dof < 3; dof++)
                {
                    int m = HumanTrait.MuscleFromBone(bone, dof);
                    if (m < 0 || m >= MuscleMap.MuscleCount) continue;
                    min[m] = hb.limit.min[dof];
                    max[m] = hb.limit.max[dof];
                }
            }
            return new MuscleLimits(min, max);
        }
    }

    /// <summary>アバターの Twist 分配の設定（humanDescription の値。P1-IK-09）。</summary>
    [Serializable]
    public struct TwistSettings
    {
        public float UpperArm;
        public float LowerArm;
        public float UpperLeg;
        public float LowerLeg;

        /// <summary>Unity の既定値（すべて 0.5）。</summary>
        public static TwistSettings Default => new TwistSettings { UpperArm = 0.5f, LowerArm = 0.5f, UpperLeg = 0.5f, LowerLeg = 0.5f };

        /// <summary>humanDescription から読む。</summary>
        public static TwistSettings FromHumanDescription(HumanDescription d) =>
            new TwistSettings { UpperArm = d.upperArmTwist, LowerArm = d.lowerArmTwist, UpperLeg = d.upperLegTwist, LowerLeg = d.lowerLegTwist };
    }
}
