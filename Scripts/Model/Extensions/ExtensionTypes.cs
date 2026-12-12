using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Extensions
{
    /// <summary>
    /// 知らない typeId の拡張データ。ジャーナルの生の JSON をそのまま保持し、次のジャーナルにも書き戻す。
    /// コンパイラや UI は無視する。
    /// </summary>
    [Serializable]
    public sealed class UnknownDocumentExtension : IDocumentExtension
    {
        [SerializeField] private string m_TypeId;
        [SerializeField] private int m_SchemaVersion;
        [SerializeField] private string m_RawJson;

        private UnknownDocumentExtension() { }

        public UnknownDocumentExtension(string typeId, int schemaVersion, string rawJson)
        {
            m_TypeId = typeId ?? string.Empty;
            m_SchemaVersion = schemaVersion;
            m_RawJson = rawJson ?? string.Empty;
        }

        public string TypeId => m_TypeId;
        public int SchemaVersion => m_SchemaVersion;
        public string RawJson => m_RawJson;
        public string ToJson() => m_RawJson;
        public IDocumentExtension CloneDeep() => new UnknownDocumentExtension(m_TypeId, m_SchemaVersion, m_RawJson);
    }

    /// <summary>typeId から拡張の型を解決する。</summary>
    public interface IExtensionTypeResolver
    {
        bool TryResolve(string typeId, out Type type);
    }

    /// <summary>
    /// [DenAniTypeId] の付いた IDocumentExtension の実装をリフレクションで集めて解決する。
    /// 既定（<see cref="Default"/>）は読み込み済みの全アセンブリを走査する。
    /// </summary>
    public sealed class ReflectionExtensionTypeResolver : IExtensionTypeResolver
    {
        private static ReflectionExtensionTypeResolver s_Default;
        private readonly Dictionary<string, Type> m_Types = new Dictionary<string, Type>(StringComparer.Ordinal);
        private readonly List<string> m_Conflicts = new List<string>();

        /// <summary>読み込み済みの全アセンブリを走査する既定のリゾルバ（初回に作る）。</summary>
        public static ReflectionExtensionTypeResolver Default => s_Default ?? (s_Default = new ReflectionExtensionTypeResolver(FindAllExtensionTypes()));

        /// <summary>既定のリゾルバを作り直す（アセンブリが増えたとき）。</summary>
        public static void ResetDefault() => s_Default = null;

        /// <summary>型の一覧から作る（[DenAniTypeId] の無い型は無視する）。</summary>
        public ReflectionExtensionTypeResolver(IEnumerable<Type> types)
        {
            if (types == null) return;
            foreach (var t in types)
            {
                var id = DenAniTypeIdAttribute.GetTypeId(t);
                if (id == null) continue;
                if (m_Types.TryGetValue(id, out var existing) && existing != t)
                {
                    m_Conflicts.Add($"{id}: {existing.FullName} / {t.FullName}");
                    continue;
                }
                m_Types[id] = t;
            }
        }

        /// <summary>同じ typeId を持つ型の衝突（先に見つかった型を使う）。</summary>
        public IReadOnlyList<string> Conflicts => m_Conflicts;

        public IReadOnlyDictionary<string, Type> Types => m_Types;

        public bool TryResolve(string typeId, out Type type)
        {
            type = null;
            return typeId != null && m_Types.TryGetValue(typeId, out type);
        }

        /// <summary>読み込み済みの全アセンブリから、具象の IDocumentExtension 実装を列挙する。</summary>
        public static List<Type> FindAllExtensionTypes()
        {
            var result = new List<Type>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types; }
                catch (Exception) { continue; }
                foreach (var t in types)
                {
                    if (t == null || t.IsAbstract || t.IsInterface) continue;
                    if (!typeof(IDocumentExtension).IsAssignableFrom(t)) continue;
                    if (t == typeof(UnknownDocumentExtension)) continue;
                    result.Add(t);
                }
            }
            return result;
        }
    }

    /// <summary>拡張データの JSON からの復元。</summary>
    public static class ExtensionRestorer
    {
        /// <summary>
        /// typeId を解決して JSON から復元する。解決できない、または復元に失敗したら <see cref="UnknownDocumentExtension"/> を返し、
        /// warning に理由を入れる（例外は外に出さない）。
        /// </summary>
        public static IDocumentExtension Restore(string typeId, int schemaVersion, string json, IExtensionTypeResolver resolver, out string warning)
        {
            warning = null;
            if (resolver == null || !resolver.TryResolve(typeId, out var type))
            {
                warning = $"Unknown extension typeId '{typeId}'. Raw data is preserved.";
                return new UnknownDocumentExtension(typeId, schemaVersion, json);
            }
            try
            {
                var instance = (IDocumentExtension)Activator.CreateInstance(type, true);
                if (instance is IRestorableDocumentExtension restorable)
                    restorable.RestoreFromJson(json, schemaVersion);
                else if (!string.IsNullOrEmpty(json))
                    JsonUtility.FromJsonOverwrite(json, instance);
                return instance;
            }
            catch (Exception e)
            {
                warning = $"Failed to restore extension '{typeId}': {e.Message}. Raw data is preserved.";
                return new UnknownDocumentExtension(typeId, schemaVersion, json);
            }
        }
    }
}
