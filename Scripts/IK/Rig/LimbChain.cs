using System;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Rig
{
    /// <summary>手足のチェーン。</summary>
    public enum LimbId
    {
        LeftArm = 0,
        RightArm = 1,
        LeftLeg = 2,
        RightLeg = 3,
    }

    /// <summary>LimbId の補助。</summary>
    public static class Limbs
    {
        /// <summary>チェーンの数。</summary>
        public const int Count = 4;

        /// <summary>根元のボーン（UpperArm / UpperLeg）。</summary>
        public static HumanBodyBones Upper(LimbId limb)
        {
            switch (limb)
            {
                case LimbId.LeftArm: return HumanBodyBones.LeftUpperArm;
                case LimbId.RightArm: return HumanBodyBones.RightUpperArm;
                case LimbId.LeftLeg: return HumanBodyBones.LeftUpperLeg;
                case LimbId.RightLeg: return HumanBodyBones.RightUpperLeg;
                default: throw new ArgumentOutOfRangeException(nameof(limb));
            }
        }

        /// <summary>中間の関節（LowerArm / LowerLeg）。</summary>
        public static HumanBodyBones Mid(LimbId limb)
        {
            switch (limb)
            {
                case LimbId.LeftArm: return HumanBodyBones.LeftLowerArm;
                case LimbId.RightArm: return HumanBodyBones.RightLowerArm;
                case LimbId.LeftLeg: return HumanBodyBones.LeftLowerLeg;
                case LimbId.RightLeg: return HumanBodyBones.RightLowerLeg;
                default: throw new ArgumentOutOfRangeException(nameof(limb));
            }
        }

        /// <summary>末端（Hand / Foot）。</summary>
        public static HumanBodyBones End(LimbId limb)
        {
            switch (limb)
            {
                case LimbId.LeftArm: return HumanBodyBones.LeftHand;
                case LimbId.RightArm: return HumanBodyBones.RightHand;
                case LimbId.LeftLeg: return HumanBodyBones.LeftFoot;
                case LimbId.RightLeg: return HumanBodyBones.RightFoot;
                default: throw new ArgumentOutOfRangeException(nameof(limb));
            }
        }

        /// <summary>曲げ方向の検出に使う Stretch の Muscle（HumanTrait 表記）。</summary>
        public static string StretchMuscleName(LimbId limb)
        {
            switch (limb)
            {
                case LimbId.LeftArm: return "Left Forearm Stretch";
                case LimbId.RightArm: return "Right Forearm Stretch";
                case LimbId.LeftLeg: return "Left Lower Leg Stretch";
                case LimbId.RightLeg: return "Right Lower Leg Stretch";
                default: throw new ArgumentOutOfRangeException(nameof(limb));
            }
        }

        /// <summary>腕か。</summary>
        public static bool IsArm(LimbId limb) => limb == LimbId.LeftArm || limb == LimbId.RightArm;

        /// <summary>左側か。</summary>
        public static bool IsLeft(LimbId limb) => limb == LimbId.LeftArm || limb == LimbId.LeftLeg;
    }

    /// <summary>
    /// 1 本の手足のチェーン（RigDescriptor の一部）。インデックスは BoneTopology のボーンのインデックス。
    /// 曲げ軸（ヒンジ軸）と自然な曲げ方向（ポール）は、全 Muscle を 0 にした姿勢から <see cref="BendAxisDetector"/> が求める。
    /// </summary>
    public sealed class LimbChain
    {
        public LimbChain(LimbId limb, int parentIndex, int upperIndex, int midIndex, int endIndex)
        {
            Limb = limb;
            ParentIndex = parentIndex;
            UpperIndex = upperIndex;
            MidIndex = midIndex;
            EndIndex = endIndex;
        }

        public LimbId Limb { get; }
        /// <summary>根元のボーンの親（腕なら Shoulder か Chest、脚なら Hips）。</summary>
        public int ParentIndex { get; }
        public int UpperIndex { get; }
        public int MidIndex { get; }
        public int EndIndex { get; }

        /// <summary>上位セグメントの長さ（解析時のワールドの長さ）。</summary>
        public float UpperLength { get; internal set; }
        /// <summary>下位セグメントの長さ。</summary>
        public float LowerLength { get; internal set; }
        /// <summary>全長。</summary>
        public float TotalLength => UpperLength + LowerLength;

        /// <summary>曲げ軸（ヒンジ軸）を上位ボーンのローカル空間で表したもの。</summary>
        public Vector3 BendNormalUpperLocal { get; internal set; }
        /// <summary>曲げ軸を中間ボーンのローカル空間で表したもの。</summary>
        public Vector3 BendNormalMidLocal { get; internal set; }
        /// <summary>曲げ軸を親ボーンのローカル空間で表したもの。</summary>
        public Vector3 BendNormalParentLocal { get; internal set; }
        /// <summary>自然な曲げ方向（中間の関節が出る向き）を親ボーンのローカル空間で表したもの。</summary>
        public Vector3 PoleParentLocal { get; internal set; }
        /// <summary>Stretch の Muscle から検出できたか（false なら解剖学的な既定値を使った）。</summary>
        public bool BendDetected { get; internal set; }

        public override string ToString() => $"{Limb} (upper {UpperLength:F3}, lower {LowerLength:F3}, detected {BendDetected})";
    }
}
