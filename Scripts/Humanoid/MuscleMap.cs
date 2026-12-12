using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid
{
    /// <summary>
    /// Humanoid の部位。トラックツリーのグループ（P1-TL-02）と、全身図の部位選択（P1-POSE-11）に使う。
    /// </summary>
    public enum HumanPart
    {
        /// <summary>RootT / RootQ。</summary>
        Root = 0,
        /// <summary>体幹（Hips、Spine、Chest、UpperChest）。</summary>
        Body = 1,
        /// <summary>頭部（Neck、Head、目、顎）。</summary>
        Head = 2,
        LeftArm = 3,
        RightArm = 4,
        LeftLeg = 5,
        RightLeg = 6,
        LeftFingers = 7,
        RightFingers = 8,
        /// <summary>IK ゴール。</summary>
        IkGoals = 9,
    }

    /// <summary>左右の区別。</summary>
    public enum BodySide
    {
        Center = 0,
        Left = 1,
        Right = 2,
    }

    /// <summary>1 つの Muscle の情報。</summary>
    public readonly struct MuscleInfo
    {
        internal MuscleInfo(int index, string traitName, string clipName, HumanBodyBones bone, HumanPart part, BodySide side, int mirrorIndex, float mirrorSign)
        {
            Index = index;
            TraitName = traitName;
            ClipName = clipName;
            Bone = bone;
            Part = part;
            Side = side;
            MirrorIndex = mirrorIndex;
            MirrorSign = mirrorSign;
        }

        /// <summary>HumanTrait のインデックス。</summary>
        public int Index { get; }
        /// <summary>HumanTrait.MuscleName の表記。</summary>
        public string TraitName { get; }
        /// <summary>AnimationClip のプロパティ名。</summary>
        public string ClipName { get; }
        /// <summary>所属ボーン（HumanTrait.BoneFromMuscle と同じ）。</summary>
        public HumanBodyBones Bone { get; }
        /// <summary>UI グループ（部位）。</summary>
        public HumanPart Part { get; }
        public BodySide Side { get; }
        /// <summary>ミラーの相手（中心の Muscle は自分自身）。</summary>
        public int MirrorIndex { get; }
        /// <summary>ミラーするときに掛ける符号（中心の Left-Right 系は −1、それ以外は +1）。</summary>
        public float MirrorSign { get; }
        /// <summary>チャンネル。</summary>
        public ChannelId Channel => ChannelId.Muscle(Index);

        public override string ToString() => $"Muscle[{Index}] {TraitName} ({Bone}, {Part})";
    }

    /// <summary>
    /// 全 Muscle の「インデックス ⇔ クリップ名 ⇔ 所属ボーン ⇔ UI グループ ⇔ ミラーの相手と符号」の静的な表。
    /// 名前とボーンは Unity 2022.3 の HumanTrait と同じ（テストで HumanTrait と照合する）。
    /// 可動域の既定値と DoF は HumanTrait から読む（メインスレッドから呼ぶこと）。
    /// </summary>
    public static class MuscleMap
    {
        /// <summary>Muscle の数（HumanTrait.MuscleCount）。</summary>
        public const int MuscleCount = HumanoidChannelNaming.MuscleCount;

        private static readonly MuscleInfo[] s_Infos;
        private static readonly Dictionary<HumanBodyBones, int[]> s_ByBone;
        private static readonly Dictionary<HumanPart, int[]> s_ByPart;
        private static int[] s_Dof;

        static MuscleMap()
        {
            var bones = BuildBoneTable();
            s_Infos = new MuscleInfo[MuscleCount];
            for (int i = 0; i < MuscleCount; i++)
            {
                string trait = HumanoidChannelNaming.GetMuscleTraitName(i);
                var side = trait.StartsWith("Left ", StringComparison.Ordinal) ? BodySide.Left
                    : trait.StartsWith("Right ", StringComparison.Ordinal) ? BodySide.Right : BodySide.Center;

                int mirror = i;
                float sign = 1f;
                if (side == BodySide.Center)
                {
                    if (trait.EndsWith("Left-Right", StringComparison.Ordinal)) sign = -1f;
                }
                else
                {
                    string other = side == BodySide.Left ? "Right " + trait.Substring(5) : "Left " + trait.Substring(6);
                    if (!HumanoidChannelNaming.TryGetMuscleIndexByTraitName(other, out mirror))
                        throw new InvalidOperationException($"Mirror muscle not found for '{trait}'.");
                }

                s_Infos[i] = new MuscleInfo(i, trait, HumanoidChannelNaming.GetMuscleClipName(i), bones[i], GetPartOfBone(bones[i]), side, mirror, sign);
            }

            var byBone = new Dictionary<HumanBodyBones, List<int>>();
            var byPart = new Dictionary<HumanPart, List<int>>();
            foreach (var info in s_Infos)
            {
                if (!byBone.TryGetValue(info.Bone, out var bl)) byBone[info.Bone] = bl = new List<int>();
                bl.Add(info.Index);
                if (!byPart.TryGetValue(info.Part, out var pl)) byPart[info.Part] = pl = new List<int>();
                pl.Add(info.Index);
            }
            s_ByBone = new Dictionary<HumanBodyBones, int[]>();
            foreach (var kv in byBone) s_ByBone[kv.Key] = kv.Value.ToArray();
            s_ByPart = new Dictionary<HumanPart, int[]>();
            foreach (var kv in byPart) s_ByPart[kv.Key] = kv.Value.ToArray();
        }

        private static HumanBodyBones[] BuildBoneTable()
        {
            var b = new HumanBodyBones[MuscleCount];
            void Fill(int start, int count, HumanBodyBones bone) { for (int i = 0; i < count; i++) b[start + i] = bone; }

            Fill(0, 3, HumanBodyBones.Spine);
            Fill(3, 3, HumanBodyBones.Chest);
            Fill(6, 3, HumanBodyBones.UpperChest);
            Fill(9, 3, HumanBodyBones.Neck);
            Fill(12, 3, HumanBodyBones.Head);
            Fill(15, 2, HumanBodyBones.LeftEye);
            Fill(17, 2, HumanBodyBones.RightEye);
            Fill(19, 2, HumanBodyBones.Jaw);
            Fill(21, 3, HumanBodyBones.LeftUpperLeg);
            Fill(24, 2, HumanBodyBones.LeftLowerLeg);
            Fill(26, 2, HumanBodyBones.LeftFoot);
            Fill(28, 1, HumanBodyBones.LeftToes);
            Fill(29, 3, HumanBodyBones.RightUpperLeg);
            Fill(32, 2, HumanBodyBones.RightLowerLeg);
            Fill(34, 2, HumanBodyBones.RightFoot);
            Fill(36, 1, HumanBodyBones.RightToes);
            Fill(37, 2, HumanBodyBones.LeftShoulder);
            Fill(39, 3, HumanBodyBones.LeftUpperArm);
            Fill(42, 2, HumanBodyBones.LeftLowerArm);
            Fill(44, 2, HumanBodyBones.LeftHand);
            Fill(46, 2, HumanBodyBones.RightShoulder);
            Fill(48, 3, HumanBodyBones.RightUpperArm);
            Fill(51, 2, HumanBodyBones.RightLowerArm);
            Fill(53, 2, HumanBodyBones.RightHand);

            // 手指: 各指 4 つ（1 Stretched, Spread, 2 Stretched, 3 Stretched）→ Proximal, Proximal, Intermediate, Distal
            int[] segment = { 0, 0, 1, 2 };
            for (int side = 0; side < 2; side++)
            {
                int firstBone = side == 0 ? (int)HumanBodyBones.LeftThumbProximal : (int)HumanBodyBones.RightThumbProximal;
                for (int finger = 0; finger < 5; finger++)
                    for (int j = 0; j < 4; j++)
                        b[55 + side * 20 + finger * 4 + j] = (HumanBodyBones)(firstBone + finger * 3 + segment[j]);
            }
            return b;
        }

        /// <summary>全 Muscle の情報（インデックスの順）。</summary>
        public static IReadOnlyList<MuscleInfo> All => s_Infos;

        public static MuscleInfo Get(int index)
        {
            if ((uint)index >= MuscleCount) throw new ArgumentOutOfRangeException(nameof(index));
            return s_Infos[index];
        }

        public static string GetClipName(int index) => Get(index).ClipName;
        public static string GetTraitName(int index) => Get(index).TraitName;
        public static HumanBodyBones GetBone(int index) => Get(index).Bone;
        public static HumanPart GetPart(int index) => Get(index).Part;
        public static int GetMirror(int index) => Get(index).MirrorIndex;
        public static float GetMirrorSign(int index) => Get(index).MirrorSign;

        /// <summary>クリップ名から Muscle を探す。</summary>
        public static bool TryGetIndexByClipName(string clipName, out int index) => HumanoidChannelNaming.TryGetMuscleIndexByClipName(clipName, out index);

        /// <summary>HumanTrait 表記の名前から Muscle を探す。</summary>
        public static bool TryGetIndexByTraitName(string traitName, out int index) => HumanoidChannelNaming.TryGetMuscleIndexByTraitName(traitName, out index);

        /// <summary>チャンネルが Muscle ならインデックスを返す。</summary>
        public static bool TryGetIndex(ChannelId channel, out int index)
        {
            index = channel.Kind == ChannelKind.Muscle ? channel.Index : -1;
            return index >= 0;
        }

        /// <summary>ボーンに属する Muscle（インデックスの順。無ければ空）。</summary>
        public static IReadOnlyList<int> GetMusclesOfBone(HumanBodyBones bone) => s_ByBone.TryGetValue(bone, out var a) ? a : Array.Empty<int>();

        /// <summary>部位に属する Muscle（インデックスの順。無ければ空）。</summary>
        public static IReadOnlyList<int> GetMusclesOfPart(HumanPart part) => s_ByPart.TryGetValue(part, out var a) ? a : Array.Empty<int>();

        /// <summary>ボーンの部位。</summary>
        public static HumanPart GetPartOfBone(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.Hips:
                case HumanBodyBones.Spine:
                case HumanBodyBones.Chest:
                case HumanBodyBones.UpperChest:
                    return HumanPart.Body;
                case HumanBodyBones.Neck:
                case HumanBodyBones.Head:
                case HumanBodyBones.LeftEye:
                case HumanBodyBones.RightEye:
                case HumanBodyBones.Jaw:
                    return HumanPart.Head;
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.LeftHand:
                    return HumanPart.LeftArm;
                case HumanBodyBones.RightShoulder:
                case HumanBodyBones.RightUpperArm:
                case HumanBodyBones.RightLowerArm:
                case HumanBodyBones.RightHand:
                    return HumanPart.RightArm;
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.LeftLowerLeg:
                case HumanBodyBones.LeftFoot:
                case HumanBodyBones.LeftToes:
                    return HumanPart.LeftLeg;
                case HumanBodyBones.RightUpperLeg:
                case HumanBodyBones.RightLowerLeg:
                case HumanBodyBones.RightFoot:
                case HumanBodyBones.RightToes:
                    return HumanPart.RightLeg;
            }
            int v = (int)bone;
            if (v >= (int)HumanBodyBones.LeftThumbProximal && v <= (int)HumanBodyBones.LeftLittleDistal) return HumanPart.LeftFingers;
            if (v >= (int)HumanBodyBones.RightThumbProximal && v <= (int)HumanBodyBones.RightLittleDistal) return HumanPart.RightFingers;
            throw new ArgumentOutOfRangeException(nameof(bone), $"Unsupported bone {bone}.");
        }

        /// <summary>左右反対のボーン（中心のボーンは自分自身）。</summary>
        public static HumanBodyBones GetMirrorBone(HumanBodyBones bone)
        {
            string name = bone.ToString();
            string other;
            if (name.StartsWith("Left", StringComparison.Ordinal)) other = "Right" + name.Substring(4);
            else if (name.StartsWith("Right", StringComparison.Ordinal)) other = "Left" + name.Substring(5);
            else return bone;
            return (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), other);
        }

        /// <summary>左右反対の部位（中心の部位は自分自身）。</summary>
        public static HumanPart GetMirrorPart(HumanPart part)
        {
            switch (part)
            {
                case HumanPart.LeftArm: return HumanPart.RightArm;
                case HumanPart.RightArm: return HumanPart.LeftArm;
                case HumanPart.LeftLeg: return HumanPart.RightLeg;
                case HumanPart.RightLeg: return HumanPart.LeftLeg;
                case HumanPart.LeftFingers: return HumanPart.RightFingers;
                case HumanPart.RightFingers: return HumanPart.LeftFingers;
                default: return part;
            }
        }

        /// <summary>HumanTrait.GetMuscleDefaultMin（度）。</summary>
        public static float GetDefaultMin(int index)
        {
            Get(index);
            return HumanTrait.GetMuscleDefaultMin(index);
        }

        /// <summary>HumanTrait.GetMuscleDefaultMax（度）。</summary>
        public static float GetDefaultMax(int index)
        {
            Get(index);
            return HumanTrait.GetMuscleDefaultMax(index);
        }

        /// <summary>Muscle が所属ボーンのどの DoF（0..2）か（HumanTrait.MuscleFromBone の逆引き）。見つからなければ -1。</summary>
        public static int GetDof(int index)
        {
            Get(index);
            if (s_Dof == null) s_Dof = BuildDofTable();
            return s_Dof[index];
        }

        private static int[] BuildDofTable()
        {
            var dof = new int[MuscleCount];
            for (int i = 0; i < dof.Length; i++) dof[i] = -1;
            for (int bone = 0; bone < HumanTrait.BoneCount; bone++)
            {
                for (int d = 0; d < 3; d++)
                {
                    int m = HumanTrait.MuscleFromBone(bone, d);
                    if (m >= 0 && m < MuscleCount) dof[m] = d;
                }
            }
            return dof;
        }
    }
}
