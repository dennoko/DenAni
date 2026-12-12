using System;
using Dennokoworks.DenAni.Model.Channels;

namespace Dennokoworks.DenAni.Humanoid.Mirror
{
    /// <summary>Transform のカーブのプロパティの種類。</summary>
    public enum TransformPropertyKind
    {
        None = 0,
        /// <summary>m_LocalPosition.xyz</summary>
        Position = 1,
        /// <summary>m_LocalRotation.xyzw</summary>
        Quaternion = 2,
        /// <summary>localEulerAnglesRaw / localEulerAngles / localEulerAnglesBaked の xyz（度）</summary>
        Euler = 3,
        /// <summary>m_LocalScale.xyz</summary>
        Scale = 4,
    }

    /// <summary>Transform のバインディングのプロパティ名の解析と生成。</summary>
    public static class TransformProperty
    {
        public const string PositionPrefix = "m_LocalPosition";
        public const string QuaternionPrefix = "m_LocalRotation";
        public const string EulerRawPrefix = "localEulerAnglesRaw";
        public const string ScalePrefix = "m_LocalScale";

        private static readonly string[] s_EulerPrefixes = { EulerRawPrefix, "localEulerAngles", "localEulerAnglesBaked" };

        /// <summary>
        /// プロパティ名を解析する（例: "m_LocalRotation.w" → Quaternion, 3）。prefix は元の接頭辞（Euler の 3 種類を区別するため）。
        /// </summary>
        public static bool TryParse(string propertyName, out TransformPropertyKind kind, out int component, out string prefix)
        {
            kind = TransformPropertyKind.None;
            component = -1;
            prefix = null;
            if (string.IsNullOrEmpty(propertyName)) return false;
            int dot = propertyName.LastIndexOf('.');
            if (dot <= 0 || dot != propertyName.Length - 2) return false;
            char c = propertyName[dot + 1];
            int comp = c == 'x' ? 0 : c == 'y' ? 1 : c == 'z' ? 2 : c == 'w' ? 3 : -1;
            if (comp < 0) return false;
            string head = propertyName.Substring(0, dot);
            if (head == PositionPrefix) kind = TransformPropertyKind.Position;
            else if (head == QuaternionPrefix) kind = TransformPropertyKind.Quaternion;
            else if (head == ScalePrefix) kind = TransformPropertyKind.Scale;
            else if (Array.IndexOf(s_EulerPrefixes, head) >= 0) kind = TransformPropertyKind.Euler;
            else return false;
            if (comp == 3 && kind != TransformPropertyKind.Quaternion) { kind = TransformPropertyKind.None; return false; }
            component = comp;
            prefix = head;
            return true;
        }

        /// <summary>チャンネルが Transform のプロパティなら解析する。</summary>
        public static bool TryParse(ChannelId channel, out TransformPropertyKind kind, out int component, out string prefix)
        {
            kind = TransformPropertyKind.None;
            component = -1;
            prefix = null;
            if (channel.Kind != ChannelKind.Binding || !channel.Binding.IsTransform) return false;
            return TryParse(channel.Binding.PropertyName, out kind, out component, out prefix);
        }

        /// <summary>種類ごとの成分の数。</summary>
        public static int ComponentCount(TransformPropertyKind kind) => kind == TransformPropertyKind.Quaternion ? 4 : kind == TransformPropertyKind.None ? 0 : 3;

        /// <summary>プロパティ名を作る。</summary>
        public static string GetPropertyName(string prefix, int component) => prefix + "." + "xyzw"[component];

        /// <summary>Transform のバインディングのチャンネルを作る。</summary>
        public static ChannelId Channel(string path, string prefix, int component) =>
            ChannelId.ForBinding(path, BindingKey.TransformTypeName, GetPropertyName(prefix, component));
    }
}
