using System;
using System.Text;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Channels
{
    /// <summary>
    /// チャンネルの統一アドレス。ドキュメント、コンパイル結果、上書きバッファ、上書きジョブ、IK の出力が共通に使う。
    /// 安定した文字列表現（<see cref="ToStableString"/>）を持ち、ジャーナルではこの文字列で保存する。
    /// <list type="bullet">
    /// <item>Muscle: "muscle:&lt;クリップ名&gt;"（例: muscle:Left Arm Down-Up、muscle:LeftHand.Thumb.1 Stretched）</item>
    /// <item>Root: "root:T.x" 〜 "root:Q.w"</item>
    /// <item>IkGoal: "ikgoal:LeftFootT.x" など</item>
    /// <item>Binding: "bind:&lt;path&gt;|&lt;typeName&gt;|&lt;property&gt;"（'\' と '|' は '\' でエスケープ）</item>
    /// </list>
    /// </summary>
    /// <remarks>Unity でシリアライズできるように、readonly フィールドではなく private な [SerializeField] にしている。値は不変。</remarks>
    [Serializable]
    public struct ChannelId : IEquatable<ChannelId>, IComparable<ChannelId>
    {
        public const string MusclePrefix = "muscle:";
        public const string RootPrefix = "root:";
        public const string IkGoalPrefix = "ikgoal:";
        public const string BindingPrefix = "bind:";

        [SerializeField] private ChannelKind m_Kind;
        [SerializeField] private int m_Index;
        [SerializeField] private BindingKey m_Binding;

        private ChannelId(ChannelKind kind, int index, BindingKey binding)
        {
            m_Kind = kind;
            m_Index = index;
            m_Binding = binding;
        }

        /// <summary>無効なチャンネル。</summary>
        public static ChannelId None => default;

        /// <summary>種類。</summary>
        public ChannelKind Kind => m_Kind;
        /// <summary>Muscle: HumanTrait のインデックス / Root: 0-6 / IkGoal: goal*7+component / Binding: 0。</summary>
        public int Index => m_Index;
        /// <summary>Kind == Binding のときのキー。それ以外は default。</summary>
        public BindingKey Binding => m_Kind == ChannelKind.Binding ? m_Binding : default;
        /// <summary>有効なチャンネルか。</summary>
        public bool IsValid => m_Kind != ChannelKind.None;
        /// <summary>Humanoid のチャンネル（Muscle / Root / IkGoal）か。</summary>
        public bool IsHumanoid => m_Kind == ChannelKind.Muscle || m_Kind == ChannelKind.Root || m_Kind == ChannelKind.IkGoal;

        /// <summary>IK ゴールのインデックス（AvatarIKGoal の値）。IkGoal 以外は -1。</summary>
        public int IkGoalIndex => m_Kind == ChannelKind.IkGoal ? m_Index / HumanoidChannelNaming.PoseComponentCount : -1;

        /// <summary>Root / IkGoal の成分。それ以外は TX。</summary>
        public PoseComponent Component
        {
            get
            {
                if (m_Kind == ChannelKind.Root) return (PoseComponent)m_Index;
                if (m_Kind == ChannelKind.IkGoal) return (PoseComponent)(m_Index % HumanoidChannelNaming.PoseComponentCount);
                return PoseComponent.TX;
            }
        }

        /// <summary>Muscle のチャンネル。</summary>
        public static ChannelId Muscle(int index)
        {
            if ((uint)index >= HumanoidChannelNaming.MuscleCount) throw new ArgumentOutOfRangeException(nameof(index));
            return new ChannelId(ChannelKind.Muscle, index, default);
        }

        /// <summary>RootT/Q のチャンネル。</summary>
        public static ChannelId Root(PoseComponent component)
        {
            int i = (int)component;
            if ((uint)i >= HumanoidChannelNaming.PoseComponentCount) throw new ArgumentOutOfRangeException(nameof(component));
            return new ChannelId(ChannelKind.Root, i, default);
        }

        /// <summary>RootT/Q のチャンネル（0-6）。</summary>
        public static ChannelId Root(int component) => Root((PoseComponent)component);

        /// <summary>IK ゴールのチャンネル。goal は AvatarIKGoal の値（0..3）。</summary>
        public static ChannelId IkGoal(int goal, PoseComponent component)
        {
            if ((uint)goal >= HumanoidChannelNaming.IkGoalCount) throw new ArgumentOutOfRangeException(nameof(goal));
            int c = (int)component;
            if ((uint)c >= HumanoidChannelNaming.PoseComponentCount) throw new ArgumentOutOfRangeException(nameof(component));
            return new ChannelId(ChannelKind.IkGoal, goal * HumanoidChannelNaming.PoseComponentCount + c, default);
        }

        /// <summary>IK ゴールのチャンネル。</summary>
        public static ChannelId IkGoal(AvatarIKGoal goal, PoseComponent component) => IkGoal((int)goal, component);

        /// <summary>IK ゴールのチャンネル（index = goal*7+component）。</summary>
        public static ChannelId IkGoalFromIndex(int index)
        {
            if ((uint)index >= HumanoidChannelNaming.IkGoalChannelCount) throw new ArgumentOutOfRangeException(nameof(index));
            return new ChannelId(ChannelKind.IkGoal, index, default);
        }

        /// <summary>一般のバインディングのチャンネル。</summary>
        public static ChannelId ForBinding(BindingKey key) => new ChannelId(ChannelKind.Binding, 0, key);

        /// <summary>一般のバインディングのチャンネル。</summary>
        public static ChannelId ForBinding(string path, string typeName, string propertyName) =>
            ForBinding(new BindingKey(path, typeName, propertyName));

        /// <summary>一般のバインディングのチャンネル。</summary>
        public static ChannelId ForBinding(string path, Type type, string propertyName) =>
            ForBinding(BindingKey.Create(path, type, propertyName));

        /// <summary>安定した文字列表現。無効なチャンネルは空文字。</summary>
        public string ToStableString()
        {
            switch (m_Kind)
            {
                case ChannelKind.Muscle:
                    return MusclePrefix + HumanoidChannelNaming.GetMuscleClipName(m_Index);
                case ChannelKind.Root:
                    return RootPrefix + HumanoidChannelNaming.GetComponentSuffix((PoseComponent)m_Index);
                case ChannelKind.IkGoal:
                    return IkGoalPrefix + HumanoidChannelNaming.GetIkGoalPropertyName(IkGoalIndex, Component);
                case ChannelKind.Binding:
                    var sb = new StringBuilder(BindingPrefix);
                    AppendEscaped(sb, m_Binding.Path);
                    sb.Append('|');
                    AppendEscaped(sb, m_Binding.TypeName);
                    sb.Append('|');
                    AppendEscaped(sb, m_Binding.PropertyName);
                    return sb.ToString();
                default:
                    return string.Empty;
            }
        }

        /// <summary>安定した文字列表現を解析する。Muscle はクリップ名と HumanTrait 表記の両方を受け付ける。</summary>
        public static bool TryParse(string text, out ChannelId channel)
        {
            channel = default;
            if (string.IsNullOrEmpty(text)) return false;

            if (text.StartsWith(MusclePrefix, StringComparison.Ordinal))
            {
                if (!HumanoidChannelNaming.TryGetMuscleIndex(text.Substring(MusclePrefix.Length), out int m)) return false;
                channel = Muscle(m);
                return true;
            }
            if (text.StartsWith(RootPrefix, StringComparison.Ordinal))
            {
                if (!HumanoidChannelNaming.TryParseComponentSuffix(text.Substring(RootPrefix.Length), out var comp)) return false;
                channel = Root(comp);
                return true;
            }
            if (text.StartsWith(IkGoalPrefix, StringComparison.Ordinal))
            {
                if (!HumanoidChannelNaming.TryParseHumanoidProperty(text.Substring(IkGoalPrefix.Length), out var ik)) return false;
                if (ik.Kind != ChannelKind.IkGoal) return false;
                channel = ik;
                return true;
            }
            if (text.StartsWith(BindingPrefix, StringComparison.Ordinal))
            {
                if (!TrySplitBinding(text, BindingPrefix.Length, out var path, out var type, out var prop)) return false;
                channel = ForBinding(path, type, prop);
                return true;
            }
            return false;
        }

        /// <summary>安定した文字列表現を解析する。失敗したら FormatException。</summary>
        public static ChannelId Parse(string text)
        {
            if (!TryParse(text, out var ch)) throw new FormatException($"Invalid ChannelId string: '{text}'");
            return ch;
        }

        private static void AppendEscaped(StringBuilder sb, string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            foreach (char c in s)
            {
                if (c == '\\' || c == '|') sb.Append('\\');
                sb.Append(c);
            }
        }

        private static bool TrySplitBinding(string text, int start, out string path, out string type, out string prop)
        {
            path = type = prop = null;
            var parts = new string[3];
            int part = 0;
            var sb = new StringBuilder();
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\')
                {
                    if (i + 1 >= text.Length) return false; // 末尾の不完全なエスケープ
                    char n = text[i + 1];
                    if (n != '\\' && n != '|') return false;
                    sb.Append(n);
                    i++;
                }
                else if (c == '|')
                {
                    if (part >= 2) return false; // 区切りが多すぎる
                    parts[part++] = sb.ToString();
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }
            if (part != 2) return false;
            parts[2] = sb.ToString();
            path = parts[0];
            type = parts[1];
            prop = parts[2];
            return true;
        }

        public bool Equals(ChannelId other)
        {
            if (m_Kind != other.m_Kind) return false;
            if (m_Kind == ChannelKind.Binding) return m_Binding.Equals(other.m_Binding);
            if (m_Kind == ChannelKind.None) return true;
            return m_Index == other.m_Index;
        }

        public override bool Equals(object obj) => obj is ChannelId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                switch (m_Kind)
                {
                    case ChannelKind.None: return 0;
                    case ChannelKind.Binding: return (int)m_Kind * 486187739 ^ m_Binding.GetHashCode();
                    default: return (int)m_Kind * 486187739 + m_Index;
                }
            }
        }

        /// <summary>種類 → インデックス → バインディングの順で比較する（出力順を決定的にするため）。</summary>
        public int CompareTo(ChannelId other)
        {
            int c = m_Kind.CompareTo(other.m_Kind);
            if (c != 0) return c;
            if (m_Kind == ChannelKind.Binding) return m_Binding.CompareTo(other.m_Binding);
            if (m_Kind == ChannelKind.None) return 0;
            return m_Index.CompareTo(other.m_Index);
        }

        public static bool operator ==(ChannelId a, ChannelId b) => a.Equals(b);
        public static bool operator !=(ChannelId a, ChannelId b) => !a.Equals(b);

        public override string ToString() => IsValid ? ToStableString() : "(none)";
    }
}
