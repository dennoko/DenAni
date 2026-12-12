using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>トラックグループの種類。</summary>
    public enum TrackGroupKind
    {
        /// <summary>明示的に作ったグループ（規則に当てはまらない）。</summary>
        Custom = 0,
        /// <summary>RootT.xyz。</summary>
        RootT = 1,
        /// <summary>RootQ.xyzw。</summary>
        RootQ = 2,
        /// <summary>IK ゴールの T.xyz。</summary>
        IkGoalT = 3,
        /// <summary>IK ゴールの Q.xyzw。</summary>
        IkGoalQ = 4,
        /// <summary>Transform の m_LocalPosition.xyz。</summary>
        Position = 5,
        /// <summary>Transform の localEulerAngles*（Raw / Baked / 無印）.xyz。</summary>
        Euler = 6,
        /// <summary>Transform の m_LocalRotation.xyzw。</summary>
        Quaternion = 7,
        /// <summary>Transform の m_LocalScale.xyz。</summary>
        Scale = 8,
    }

    /// <summary>トラックグループの ID（安定した文字列キー）。空文字は「グループなし」。</summary>
    [Serializable]
    public struct TrackGroupId : IEquatable<TrackGroupId>, IComparable<TrackGroupId>
    {
        [SerializeField] private string m_Value;

        public TrackGroupId(string value) { m_Value = value ?? string.Empty; }

        public static TrackGroupId None => default;
        public string Value => m_Value ?? string.Empty;
        public bool IsValid => !string.IsNullOrEmpty(m_Value);

        public bool Equals(TrackGroupId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is TrackGroupId other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public int CompareTo(TrackGroupId other) => string.CompareOrdinal(Value, other.Value);
        public static bool operator ==(TrackGroupId a, TrackGroupId b) => a.Equals(b);
        public static bool operator !=(TrackGroupId a, TrackGroupId b) => !a.Equals(b);
        public override string ToString() => IsValid ? Value : "(none)";
    }

    /// <summary>
    /// 複数のトラックをまとめて扱う単位（RootT、Euler の xyz、クォータニオンの xyzw など）。
    /// ドキュメントのトラックから導出される（<see cref="ClipDocument.Groups"/>）。メンバーは成分の順（自動）またはトラックの順（Custom）。
    /// </summary>
    public sealed class TrackGroup
    {
        private readonly List<TrackId> m_Members;

        public TrackGroup(TrackGroupId id, TrackGroupKind kind, IEnumerable<TrackId> members)
        {
            Id = id;
            Kind = kind;
            m_Members = members != null ? new List<TrackId>(members) : new List<TrackId>();
        }

        public TrackGroupId Id { get; }
        public TrackGroupKind Kind { get; }
        public IReadOnlyList<TrackId> Members => m_Members;

        /// <summary>回転のグループ（連続化の対象）か。</summary>
        public bool IsRotation => TrackGroupRules.IsRotationKind(Kind);

        public override string ToString() => $"{Kind} {Id} ({m_Members.Count})";
    }

    /// <summary>ChannelId から自動のグループを決める規則。</summary>
    public static class TrackGroupRules
    {
        private const string PositionProperty = "m_LocalPosition";
        private const string RotationProperty = "m_LocalRotation";
        private const string ScaleProperty = "m_LocalScale";
        private const string EulerPropertyPrefix = "localEulerAngles";

        /// <summary>
        /// チャンネルが属する自動グループを求める。slot はグループ内の成分の位置（x=0, y=1, z=2, w=3）。
        /// </summary>
        public static bool TryClassify(ChannelId channel, out TrackGroupId group, out TrackGroupKind kind, out int slot)
        {
            group = default;
            kind = TrackGroupKind.Custom;
            slot = -1;
            switch (channel.Kind)
            {
                case ChannelKind.Root:
                {
                    int c = channel.Index;
                    if (c < 3) { kind = TrackGroupKind.RootT; slot = c; group = new TrackGroupId("rootT"); }
                    else { kind = TrackGroupKind.RootQ; slot = c - 3; group = new TrackGroupId("rootQ"); }
                    return true;
                }
                case ChannelKind.IkGoal:
                {
                    int c = (int)channel.Component;
                    string goal = HumanoidChannelNaming.GetIkGoalName(channel.IkGoalIndex);
                    if (c < 3) { kind = TrackGroupKind.IkGoalT; slot = c; group = new TrackGroupId("ik:" + goal + "T"); }
                    else { kind = TrackGroupKind.IkGoalQ; slot = c - 3; group = new TrackGroupId("ik:" + goal + "Q"); }
                    return true;
                }
                case ChannelKind.Binding:
                {
                    var b = channel.Binding;
                    if (!b.IsTransform) return false;
                    if (!TrySplitComponent(b.PropertyName, out var baseName, out slot)) return false;
                    if (baseName == PositionProperty && slot < 3) { kind = TrackGroupKind.Position; group = new TrackGroupId("pos:" + b.Path); return true; }
                    if (baseName == ScaleProperty && slot < 3) { kind = TrackGroupKind.Scale; group = new TrackGroupId("scale:" + b.Path); return true; }
                    if (baseName == RotationProperty) { kind = TrackGroupKind.Quaternion; group = new TrackGroupId("quat:" + b.Path); return true; }
                    if (baseName.StartsWith(EulerPropertyPrefix, StringComparison.Ordinal) && slot < 3)
                    {
                        kind = TrackGroupKind.Euler;
                        group = new TrackGroupId("euler:" + baseName + ":" + b.Path);
                        return true;
                    }
                    slot = -1;
                    return false;
                }
                default:
                    return false;
            }
        }

        /// <summary>同じ自動グループに属するチャンネルを成分の順にすべて列挙する（自分を含む）。グループが無ければ false。</summary>
        public static bool TryGetSiblings(ChannelId channel, List<ChannelId> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (!TryClassify(channel, out _, out var kind, out _)) return false;
            switch (kind)
            {
                case TrackGroupKind.RootT:
                    for (int i = 0; i < 3; i++) result.Add(ChannelId.Root(i));
                    return true;
                case TrackGroupKind.RootQ:
                    for (int i = 3; i < 7; i++) result.Add(ChannelId.Root(i));
                    return true;
                case TrackGroupKind.IkGoalT:
                    for (int i = 0; i < 3; i++) result.Add(ChannelId.IkGoal(channel.IkGoalIndex, (PoseComponent)i));
                    return true;
                case TrackGroupKind.IkGoalQ:
                    for (int i = 3; i < 7; i++) result.Add(ChannelId.IkGoal(channel.IkGoalIndex, (PoseComponent)i));
                    return true;
                default:
                {
                    var b = channel.Binding;
                    TrySplitComponent(b.PropertyName, out var baseName, out _);
                    int count = kind == TrackGroupKind.Quaternion ? 4 : 3;
                    for (int i = 0; i < count; i++)
                        result.Add(ChannelId.ForBinding(b.Path, b.TypeName, baseName + "." + "xyzw"[i]));
                    return true;
                }
            }
        }

        /// <summary>回転の種類か（連続化の対象）。</summary>
        public static bool IsRotationKind(TrackGroupKind kind) =>
            kind == TrackGroupKind.Euler || kind == TrackGroupKind.Quaternion || kind == TrackGroupKind.RootQ || kind == TrackGroupKind.IkGoalQ;

        /// <summary>クォータニオンの種類か。</summary>
        public static bool IsQuaternionKind(TrackGroupKind kind) =>
            kind == TrackGroupKind.Quaternion || kind == TrackGroupKind.RootQ || kind == TrackGroupKind.IkGoalQ;

        private static bool TrySplitComponent(string property, out string baseName, out int slot)
        {
            baseName = null;
            slot = -1;
            if (string.IsNullOrEmpty(property) || property.Length < 3) return false;
            if (property[property.Length - 2] != '.') return false;
            switch (property[property.Length - 1])
            {
                case 'x': slot = 0; break;
                case 'y': slot = 1; break;
                case 'z': slot = 2; break;
                case 'w': slot = 3; break;
                default: return false;
            }
            baseName = property.Substring(0, property.Length - 2);
            return true;
        }
    }
}
