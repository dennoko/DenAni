using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid
{
    /// <summary>
    /// Humanoid のチャンネル（RootT/Q、IK ゴール、Muscle）のプロパティ名の定数と、ChannelId との相互変換。
    /// クリップでは、これらのカーブはパスが空で型が Animator のバインディングになる。
    /// </summary>
    public static class HumanChannels
    {
        public const string RootTx = "RootT.x";
        public const string RootTy = "RootT.y";
        public const string RootTz = "RootT.z";
        public const string RootQx = "RootQ.x";
        public const string RootQy = "RootQ.y";
        public const string RootQz = "RootQ.z";
        public const string RootQw = "RootQ.w";

        /// <summary>Humanoid のカーブのバインディングの型（Animator）。</summary>
        public static readonly Type AnimatorType = typeof(Animator);

        /// <summary>RootT / RootQ のプロパティ名（成分の順: T.xyz, Q.xyzw）。</summary>
        public static readonly IReadOnlyList<string> RootProperties = new[] { RootTx, RootTy, RootTz, RootQx, RootQy, RootQz, RootQw };

        private static readonly ChannelId[] s_RootChannels;
        private static readonly ChannelId[] s_IkGoalChannels;
        private static readonly ChannelId[] s_MuscleChannels;

        static HumanChannels()
        {
            s_RootChannels = new ChannelId[HumanoidChannelNaming.PoseComponentCount];
            for (int i = 0; i < s_RootChannels.Length; i++) s_RootChannels[i] = ChannelId.Root(i);
            s_IkGoalChannels = new ChannelId[HumanoidChannelNaming.IkGoalChannelCount];
            for (int i = 0; i < s_IkGoalChannels.Length; i++) s_IkGoalChannels[i] = ChannelId.IkGoalFromIndex(i);
            s_MuscleChannels = new ChannelId[MuscleMap.MuscleCount];
            for (int i = 0; i < s_MuscleChannels.Length; i++) s_MuscleChannels[i] = ChannelId.Muscle(i);
        }

        /// <summary>RootT.xyz と RootQ.xyzw のチャンネル（成分の順）。</summary>
        public static IReadOnlyList<ChannelId> RootChannels => s_RootChannels;
        /// <summary>全 IK ゴールのチャンネル（goal*7+component の順）。</summary>
        public static IReadOnlyList<ChannelId> IkGoalChannels => s_IkGoalChannels;
        /// <summary>全 Muscle のチャンネル（インデックスの順）。</summary>
        public static IReadOnlyList<ChannelId> MuscleChannels => s_MuscleChannels;

        /// <summary>RootT の成分（axis: 0=x, 1=y, 2=z）。</summary>
        public static ChannelId RootT(int axis)
        {
            if ((uint)axis > 2) throw new ArgumentOutOfRangeException(nameof(axis));
            return s_RootChannels[axis];
        }

        /// <summary>RootQ の成分（axis: 0=x, 1=y, 2=z, 3=w）。</summary>
        public static ChannelId RootQ(int axis)
        {
            if ((uint)axis > 3) throw new ArgumentOutOfRangeException(nameof(axis));
            return s_RootChannels[3 + axis];
        }

        /// <summary>IK ゴールの位置の成分。</summary>
        public static ChannelId IkGoalT(AvatarIKGoal goal, int axis)
        {
            if ((uint)axis > 2) throw new ArgumentOutOfRangeException(nameof(axis));
            return ChannelId.IkGoal(goal, (PoseComponent)axis);
        }

        /// <summary>IK ゴールの回転の成分。</summary>
        public static ChannelId IkGoalQ(AvatarIKGoal goal, int axis)
        {
            if ((uint)axis > 3) throw new ArgumentOutOfRangeException(nameof(axis));
            return ChannelId.IkGoal(goal, (PoseComponent)(3 + axis));
        }

        /// <summary>IK ゴールのプロパティ名（例: "LeftFootT.x"）。</summary>
        public static string GetIkGoalPropertyName(AvatarIKGoal goal, PoseComponent component) =>
            HumanoidChannelNaming.GetIkGoalPropertyName((int)goal, component);

        /// <summary>Humanoid のチャンネルのクリップのプロパティ名（Binding や無効なチャンネルは null）。</summary>
        public static string GetClipPropertyName(ChannelId channel) => HumanoidChannelNaming.GetHumanoidPropertyName(channel);

        /// <summary>クリップのプロパティ名（Animator 型・パスが空のカーブ）を Humanoid のチャンネルに変換する。</summary>
        public static bool TryParseClipProperty(string propertyName, out ChannelId channel) =>
            HumanoidChannelNaming.TryParseHumanoidProperty(propertyName, out channel);

        /// <summary>チャンネルの部位。Binding などの Humanoid 以外は false。</summary>
        public static bool TryGetPart(ChannelId channel, out HumanPart part)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle: part = MuscleMap.GetPart(channel.Index); return true;
                case ChannelKind.Root: part = HumanPart.Root; return true;
                case ChannelKind.IkGoal: part = HumanPart.IkGoals; return true;
                default: part = default; return false;
            }
        }

        /// <summary>
        /// Humanoid のチャンネルの左右反転の相手と符号（値は mirrored = sign × value）。
        /// Muscle は MuscleMap に従う。RootT.x は −1。RootQ は (x, −y, −z, w)。
        /// IK ゴールは左右のゴールを入れ替え、T.x は −1、Q は (x, −y, −z, w)。Binding は false（Generic のミラーは別）。
        /// </summary>
        public static bool TryGetMirror(ChannelId channel, out ChannelId mirrored, out float sign)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle:
                {
                    var info = MuscleMap.Get(channel.Index);
                    mirrored = ChannelId.Muscle(info.MirrorIndex);
                    sign = info.MirrorSign;
                    return true;
                }
                case ChannelKind.Root:
                    mirrored = channel;
                    sign = ComponentMirrorSign(channel.Component);
                    return true;
                case ChannelKind.IkGoal:
                {
                    int goal = channel.IkGoalIndex;
                    int other;
                    switch ((AvatarIKGoal)goal)
                    {
                        case AvatarIKGoal.LeftFoot: other = (int)AvatarIKGoal.RightFoot; break;
                        case AvatarIKGoal.RightFoot: other = (int)AvatarIKGoal.LeftFoot; break;
                        case AvatarIKGoal.LeftHand: other = (int)AvatarIKGoal.RightHand; break;
                        default: other = (int)AvatarIKGoal.LeftHand; break;
                    }
                    mirrored = ChannelId.IkGoal(other, channel.Component);
                    sign = ComponentMirrorSign(channel.Component);
                    return true;
                }
                default:
                    mirrored = default;
                    sign = 1f;
                    return false;
            }
        }

        private static float ComponentMirrorSign(PoseComponent c) =>
            c == PoseComponent.TX || c == PoseComponent.QY || c == PoseComponent.QZ ? -1f : 1f;
    }
}
