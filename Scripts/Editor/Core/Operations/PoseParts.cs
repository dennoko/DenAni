using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// ポーズの部位（IM5 のポーズライブラリの「部位を限定」、IM6 の部位ごとの中割りで共有する）。
    /// Humanoid のチャンネルは <see cref="HumanPart"/> から、Binding は BlendShape と Transform（その他）に分ける。
    /// </summary>
    [Flags]
    public enum PoseParts
    {
        None = 0,
        /// <summary>RootT / RootQ（Hips の位置と向き）。</summary>
        Root = 1,
        /// <summary>体幹と頭（Spine、Chest、Neck、Head、目、顎）。</summary>
        Torso = 2,
        /// <summary>両腕。</summary>
        Arms = 4,
        /// <summary>両脚。</summary>
        Legs = 8,
        /// <summary>両手の指。</summary>
        Fingers = 16,
        /// <summary>BlendShape（表情）。</summary>
        Expression = 32,
        /// <summary>その他（Generic の Transform、そのほかのバインディング）。</summary>
        Other = 64,

        /// <summary>上半身（体幹、腕、指。Root と脚を含まない）。</summary>
        UpperBody = Torso | Arms | Fingers,
        /// <summary>全部。</summary>
        All = Root | Torso | Arms | Legs | Fingers | Expression | Other,
    }

    /// <summary>チャンネルの部位の判定。</summary>
    public static class PosePartsUtil
    {
        /// <summary>チャンネルの部位（1 つのビット）。IK ゴールは手なら腕、足なら脚。</summary>
        public static PoseParts Classify(ChannelId channel)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Root: return PoseParts.Root;
                case ChannelKind.Muscle:
                    switch (MuscleMap.GetPart(channel.Index))
                    {
                        case HumanPart.Root: return PoseParts.Root;
                        case HumanPart.Body:
                        case HumanPart.Head: return PoseParts.Torso;
                        case HumanPart.LeftArm:
                        case HumanPart.RightArm: return PoseParts.Arms;
                        case HumanPart.LeftLeg:
                        case HumanPart.RightLeg: return PoseParts.Legs;
                        case HumanPart.LeftFingers:
                        case HumanPart.RightFingers: return PoseParts.Fingers;
                        default: return PoseParts.Torso;
                    }
                case ChannelKind.IkGoal:
                    var goal = (AvatarIKGoal)channel.IkGoalIndex;
                    return goal == AvatarIKGoal.LeftHand || goal == AvatarIKGoal.RightHand ? PoseParts.Arms : PoseParts.Legs;
                case ChannelKind.Binding:
                    return channel.Binding.IsBlendShape ? PoseParts.Expression : PoseParts.Other;
                default:
                    return PoseParts.Other;
            }
        }

        /// <summary>チャンネルが parts に含まれるか。</summary>
        public static bool Includes(PoseParts parts, ChannelId channel) => (parts & Classify(channel)) != 0;
    }
}
