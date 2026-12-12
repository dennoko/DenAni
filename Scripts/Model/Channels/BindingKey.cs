using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Channels
{
    /// <summary>
    /// 一般のバインディングのキー（パス、型名、プロパティ名）。EditorCurveBinding に相当するが UnityEditor に依存しない。
    /// 型名は AssemblyQualifiedName から Version / Culture / PublicKeyToken を除いた「完全名, アセンブリ名」に正規化して持つ。
    /// </summary>
    [Serializable]
    public struct BindingKey : IEquatable<BindingKey>, IComparable<BindingKey>
    {
        /// <summary>Transform の正規化済み型名。</summary>
        public static readonly string TransformTypeName = NormalizeTypeName(typeof(Transform).AssemblyQualifiedName);
        /// <summary>GameObject の正規化済み型名。</summary>
        public static readonly string GameObjectTypeName = NormalizeTypeName(typeof(GameObject).AssemblyQualifiedName);
        /// <summary>SkinnedMeshRenderer の正規化済み型名。</summary>
        public static readonly string SkinnedMeshRendererTypeName = NormalizeTypeName(typeof(SkinnedMeshRenderer).AssemblyQualifiedName);

        [SerializeField] private string m_Path;
        [SerializeField] private string m_TypeName;
        [SerializeField] private string m_PropertyName;

        /// <summary>キーを作る。typeName は正規化される。</summary>
        public BindingKey(string path, string typeName, string propertyName)
        {
            m_Path = path ?? string.Empty;
            m_TypeName = NormalizeTypeName(typeName);
            m_PropertyName = propertyName ?? string.Empty;
        }

        /// <summary>Type からキーを作る。</summary>
        public static BindingKey Create(string path, Type type, string propertyName)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            return new BindingKey(path, type.AssemblyQualifiedName, propertyName);
        }

        /// <summary>アバタールートからの相対パス（ルート自身は空文字）。</summary>
        public string Path => m_Path ?? string.Empty;
        /// <summary>正規化済みの型名（"完全名, アセンブリ名"）。</summary>
        public string TypeName => m_TypeName ?? string.Empty;
        /// <summary>プロパティ名（例: m_LocalPosition.x、blendShape.Smile）。</summary>
        public string PropertyName => m_PropertyName ?? string.Empty;

        /// <summary>アセンブリ名を除いた型の完全名（例: UnityEngine.Transform）。</summary>
        public string TypeFullName
        {
            get
            {
                var t = TypeName;
                if (t.IndexOf('[') >= 0) return t; // ジェネリック型は加工しない
                int comma = t.IndexOf(',');
                return comma < 0 ? t.Trim() : t.Substring(0, comma).Trim();
            }
        }

        /// <summary>型を解決する。見つからなければ null。</summary>
        public Type ResolveType()
        {
            if (string.IsNullOrEmpty(TypeName)) return null;
            try { return Type.GetType(TypeName, false); }
            catch (Exception) { return null; }
        }

        /// <summary>指定した型（の完全名）と一致するか。</summary>
        public bool IsType(Type type) => type != null && string.Equals(TypeFullName, type.FullName, StringComparison.Ordinal);

        /// <summary>Transform のバインディングか（RectTransform を含む）。</summary>
        public bool IsTransform => TypeFullName == "UnityEngine.Transform" || TypeFullName == "UnityEngine.RectTransform";
        /// <summary>GameObject のバインディングか。</summary>
        public bool IsGameObject => TypeFullName == "UnityEngine.GameObject";
        /// <summary>SkinnedMeshRenderer のバインディングか。</summary>
        public bool IsSkinnedMeshRenderer => TypeFullName == "UnityEngine.SkinnedMeshRenderer";
        /// <summary>BlendShape のバインディングか。</summary>
        public bool IsBlendShape => IsSkinnedMeshRenderer && PropertyName.StartsWith("blendShape.", StringComparison.Ordinal);
        /// <summary>GameObject の有効状態（m_IsActive）か。</summary>
        public bool IsActiveToggle => IsGameObject && PropertyName == "m_IsActive";

        /// <summary>
        /// AssemblyQualifiedName を「完全名, アセンブリ名」に正規化する。null は空文字にする。
        /// ジェネリック型（'[' を含む）はそのまま返す。
        /// </summary>
        public static string NormalizeTypeName(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return string.Empty;
            if (typeName.IndexOf('[') >= 0) return typeName.Trim();
            var parts = typeName.Split(',');
            if (parts.Length <= 1) return typeName.Trim();
            return parts[0].Trim() + ", " + parts[1].Trim();
        }

        public bool Equals(BindingKey other) =>
            string.Equals(Path, other.Path, StringComparison.Ordinal) &&
            string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
            string.Equals(PropertyName, other.PropertyName, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is BindingKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = StringComparer.Ordinal.GetHashCode(Path);
                h = h * 397 ^ StringComparer.Ordinal.GetHashCode(TypeName);
                h = h * 397 ^ StringComparer.Ordinal.GetHashCode(PropertyName);
                return h;
            }
        }

        public int CompareTo(BindingKey other)
        {
            int c = string.CompareOrdinal(Path, other.Path);
            if (c != 0) return c;
            c = string.CompareOrdinal(TypeName, other.TypeName);
            if (c != 0) return c;
            return string.CompareOrdinal(PropertyName, other.PropertyName);
        }

        public static bool operator ==(BindingKey a, BindingKey b) => a.Equals(b);
        public static bool operator !=(BindingKey a, BindingKey b) => !a.Equals(b);

        public override string ToString() => $"{Path}|{TypeFullName}|{PropertyName}";
    }
}
