using System;
using System.Collections.Generic;

namespace Dennokoworks.DenAni.Model.Channels
{
    /// <summary>
    /// Humanoid チャンネルの名前の表（Muscle 名、RootT/Q、IK ゴールのプロパティ名）。
    /// ChannelId の安定した文字列表現とジャーナルが Muscle をクリップ名で保存するために Model に置く。
    /// 所属ボーン、UI グループ、ミラーなどの情報は Humanoid アセンブリの MuscleMap が持つ。
    /// </summary>
    public static class HumanoidChannelNaming
    {
        /// <summary>Muscle の数（HumanTrait.MuscleCount と同じ）。</summary>
        public const int MuscleCount = 95;
        /// <summary>T.xyz + Q.xyzw の成分数。</summary>
        public const int PoseComponentCount = 7;
        /// <summary>IK ゴールの数（AvatarIKGoal と同じ順序: LeftFoot, RightFoot, LeftHand, RightHand）。</summary>
        public const int IkGoalCount = 4;
        /// <summary>IK ゴールのチャンネル数（4 × 7）。</summary>
        public const int IkGoalChannelCount = IkGoalCount * PoseComponentCount;

        // HumanTrait.MuscleName と同じ順序（Unity 2022.3）。テストで HumanTrait と一致することを確かめる。
        private static readonly string[] s_TraitNames =
        {
            "Spine Front-Back", "Spine Left-Right", "Spine Twist Left-Right",
            "Chest Front-Back", "Chest Left-Right", "Chest Twist Left-Right",
            "UpperChest Front-Back", "UpperChest Left-Right", "UpperChest Twist Left-Right",
            "Neck Nod Down-Up", "Neck Tilt Left-Right", "Neck Turn Left-Right",
            "Head Nod Down-Up", "Head Tilt Left-Right", "Head Turn Left-Right",
            "Left Eye Down-Up", "Left Eye In-Out", "Right Eye Down-Up", "Right Eye In-Out",
            "Jaw Close", "Jaw Left-Right",
            "Left Upper Leg Front-Back", "Left Upper Leg In-Out", "Left Upper Leg Twist In-Out",
            "Left Lower Leg Stretch", "Left Lower Leg Twist In-Out",
            "Left Foot Up-Down", "Left Foot Twist In-Out", "Left Toes Up-Down",
            "Right Upper Leg Front-Back", "Right Upper Leg In-Out", "Right Upper Leg Twist In-Out",
            "Right Lower Leg Stretch", "Right Lower Leg Twist In-Out",
            "Right Foot Up-Down", "Right Foot Twist In-Out", "Right Toes Up-Down",
            "Left Shoulder Down-Up", "Left Shoulder Front-Back",
            "Left Arm Down-Up", "Left Arm Front-Back", "Left Arm Twist In-Out",
            "Left Forearm Stretch", "Left Forearm Twist In-Out",
            "Left Hand Down-Up", "Left Hand In-Out",
            "Right Shoulder Down-Up", "Right Shoulder Front-Back",
            "Right Arm Down-Up", "Right Arm Front-Back", "Right Arm Twist In-Out",
            "Right Forearm Stretch", "Right Forearm Twist In-Out",
            "Right Hand Down-Up", "Right Hand In-Out",
            "Left Thumb 1 Stretched", "Left Thumb Spread", "Left Thumb 2 Stretched", "Left Thumb 3 Stretched",
            "Left Index 1 Stretched", "Left Index Spread", "Left Index 2 Stretched", "Left Index 3 Stretched",
            "Left Middle 1 Stretched", "Left Middle Spread", "Left Middle 2 Stretched", "Left Middle 3 Stretched",
            "Left Ring 1 Stretched", "Left Ring Spread", "Left Ring 2 Stretched", "Left Ring 3 Stretched",
            "Left Little 1 Stretched", "Left Little Spread", "Left Little 2 Stretched", "Left Little 3 Stretched",
            "Right Thumb 1 Stretched", "Right Thumb Spread", "Right Thumb 2 Stretched", "Right Thumb 3 Stretched",
            "Right Index 1 Stretched", "Right Index Spread", "Right Index 2 Stretched", "Right Index 3 Stretched",
            "Right Middle 1 Stretched", "Right Middle Spread", "Right Middle 2 Stretched", "Right Middle 3 Stretched",
            "Right Ring 1 Stretched", "Right Ring Spread", "Right Ring 2 Stretched", "Right Ring 3 Stretched",
            "Right Little 1 Stretched", "Right Little Spread", "Right Little 2 Stretched", "Right Little 3 Stretched",
        };

        private static readonly string[] s_ComponentSuffix = { "T.x", "T.y", "T.z", "Q.x", "Q.y", "Q.z", "Q.w" };
        private static readonly string[] s_GoalNames = { "LeftFoot", "RightFoot", "LeftHand", "RightHand" };
        private static readonly string[] s_FingerNames = { "Thumb", "Index", "Middle", "Ring", "Little" };

        private static readonly string[] s_ClipNames;
        private static readonly Dictionary<string, int> s_ByClipName;
        private static readonly Dictionary<string, int> s_ByTraitName;

        static HumanoidChannelNaming()
        {
            s_ClipNames = new string[s_TraitNames.Length];
            s_ByClipName = new Dictionary<string, int>(StringComparer.Ordinal);
            s_ByTraitName = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < s_TraitNames.Length; i++)
            {
                s_ClipNames[i] = TraitNameToClipName(s_TraitNames[i]);
                s_ByTraitName[s_TraitNames[i]] = i;
                s_ByClipName[s_ClipNames[i]] = i;
            }
        }

        /// <summary>HumanTrait.MuscleName と同じ表記の Muscle 名。</summary>
        public static string GetMuscleTraitName(int index)
        {
            if ((uint)index >= MuscleCount) throw new ArgumentOutOfRangeException(nameof(index));
            return s_TraitNames[index];
        }

        /// <summary>AnimationClip のプロパティ名としての Muscle 名（手指は "LeftHand.Thumb.1 Stretched" 形式）。</summary>
        public static string GetMuscleClipName(int index)
        {
            if ((uint)index >= MuscleCount) throw new ArgumentOutOfRangeException(nameof(index));
            return s_ClipNames[index];
        }

        /// <summary>クリップ名から Muscle のインデックスを得る。</summary>
        public static bool TryGetMuscleIndexByClipName(string clipName, out int index)
        {
            index = -1;
            return clipName != null && s_ByClipName.TryGetValue(clipName, out index);
        }

        /// <summary>HumanTrait 表記の名前から Muscle のインデックスを得る。</summary>
        public static bool TryGetMuscleIndexByTraitName(string traitName, out int index)
        {
            index = -1;
            return traitName != null && s_ByTraitName.TryGetValue(traitName, out index);
        }

        /// <summary>クリップ名と HumanTrait 表記のどちらでも受け付けて Muscle のインデックスを得る。</summary>
        public static bool TryGetMuscleIndex(string name, out int index)
        {
            return TryGetMuscleIndexByClipName(name, out index) || TryGetMuscleIndexByTraitName(name, out index);
        }

        /// <summary>
        /// HumanTrait 表記をクリップのプロパティ名に変換する。手指以外はそのまま。
        /// 例: "Left Thumb 1 Stretched" → "LeftHand.Thumb.1 Stretched"、"Left Index Spread" → "LeftHand.Index.Spread"。
        /// </summary>
        public static string TraitNameToClipName(string traitName)
        {
            if (string.IsNullOrEmpty(traitName)) return traitName;
            string side;
            string rest;
            if (traitName.StartsWith("Left ", StringComparison.Ordinal)) { side = "LeftHand"; rest = traitName.Substring(5); }
            else if (traitName.StartsWith("Right ", StringComparison.Ordinal)) { side = "RightHand"; rest = traitName.Substring(6); }
            else return traitName;

            foreach (var finger in s_FingerNames)
            {
                if (rest.StartsWith(finger + " ", StringComparison.Ordinal))
                {
                    return side + "." + finger + "." + rest.Substring(finger.Length + 1);
                }
            }
            return traitName;
        }

        /// <summary>成分の接尾辞（"T.x" など）。</summary>
        public static string GetComponentSuffix(PoseComponent component)
        {
            int i = (int)component;
            if ((uint)i >= PoseComponentCount) throw new ArgumentOutOfRangeException(nameof(component));
            return s_ComponentSuffix[i];
        }

        /// <summary>接尾辞（"T.x" など）から成分を得る。</summary>
        public static bool TryParseComponentSuffix(string suffix, out PoseComponent component)
        {
            for (int i = 0; i < s_ComponentSuffix.Length; i++)
            {
                if (string.Equals(s_ComponentSuffix[i], suffix, StringComparison.Ordinal))
                {
                    component = (PoseComponent)i;
                    return true;
                }
            }
            component = default;
            return false;
        }

        /// <summary>IK ゴールの名前（"LeftFoot" など。AvatarIKGoal の順）。</summary>
        public static string GetIkGoalName(int goal)
        {
            if ((uint)goal >= IkGoalCount) throw new ArgumentOutOfRangeException(nameof(goal));
            return s_GoalNames[goal];
        }

        /// <summary>IK ゴール名からインデックスを得る。</summary>
        public static bool TryGetIkGoalIndex(string goalName, out int goal)
        {
            goal = Array.IndexOf(s_GoalNames, goalName);
            return goal >= 0;
        }

        /// <summary>RootT/Q のクリップのプロパティ名（"RootT.x" など）。</summary>
        public static string GetRootPropertyName(PoseComponent component) => "Root" + GetComponentSuffix(component);

        /// <summary>IK ゴールのクリップのプロパティ名（"LeftFootT.x" など）。</summary>
        public static string GetIkGoalPropertyName(int goal, PoseComponent component) => GetIkGoalName(goal) + GetComponentSuffix(component);

        /// <summary>
        /// Humanoid のチャンネル（Muscle / Root / IkGoal）のクリップのプロパティ名を返す。Binding や無効なチャンネルは null。
        /// </summary>
        public static string GetHumanoidPropertyName(ChannelId channel)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle: return GetMuscleClipName(channel.Index);
                case ChannelKind.Root: return GetRootPropertyName((PoseComponent)channel.Index);
                case ChannelKind.IkGoal: return GetIkGoalPropertyName(channel.IkGoalIndex, channel.Component);
                default: return null;
            }
        }

        /// <summary>
        /// クリップのプロパティ名（パスが空で型が Animator のカーブ）を Humanoid のチャンネルに変換する。
        /// Muscle のクリップ名、"RootT.x"〜"RootQ.w"、"LeftFootT.x" などを受け付ける。
        /// </summary>
        public static bool TryParseHumanoidProperty(string propertyName, out ChannelId channel)
        {
            channel = default;
            if (string.IsNullOrEmpty(propertyName)) return false;
            if (TryGetMuscleIndexByClipName(propertyName, out int muscle))
            {
                channel = ChannelId.Muscle(muscle);
                return true;
            }
            if (propertyName.Length < 3) return false;
            string suffix = propertyName.Substring(propertyName.Length - 3);
            if (!TryParseComponentSuffix(suffix, out var component)) return false;
            string head = propertyName.Substring(0, propertyName.Length - 3);
            if (head == "Root")
            {
                channel = ChannelId.Root(component);
                return true;
            }
            if (TryGetIkGoalIndex(head, out int goal))
            {
                channel = ChannelId.IkGoal(goal, component);
                return true;
            }
            return false;
        }
    }
}
