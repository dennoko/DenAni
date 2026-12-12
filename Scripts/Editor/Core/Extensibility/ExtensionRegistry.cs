using System;
using System.Collections.Generic;
using System.Reflection;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Extensibility
{
    /// <summary>登録された拡張の 1 項目（デバッグ用の「拡張一覧」に出す）。</summary>
    public sealed class ExtensionEntry
    {
        internal ExtensionEntry(Type contract, Type implementation, string id, int order, bool enabled, object instance, string error, bool manual)
        {
            Contract = contract;
            Implementation = implementation;
            Id = id;
            Order = order;
            Enabled = enabled;
            Instance = instance;
            Error = error;
            IsManual = manual;
        }

        public Type Contract { get; }
        public Type Implementation { get; }
        public string Id { get; }
        public int Order { get; }
        public bool Enabled { get; }
        /// <summary>作ったインスタンス（失敗・無効なら null）。</summary>
        public object Instance { get; }
        /// <summary>作れなかったときの理由。</summary>
        public string Error { get; }
        /// <summary>コードから手動で登録したものか。</summary>
        public bool IsManual { get; }

        public override string ToString() =>
            $"{Contract.Name}: {Implementation?.FullName} (id={Id}, order={Order}, enabled={Enabled}{(Error != null ? ", error=" + Error : "")})";
    }

    /// <summary>
    /// Editor 側の拡張（IValidator、IExportProfile、IAvatarRootResolver、IClipSourceProvider、IPlayPreviewHook、
    /// IAvatarServiceFactory、IBakeStage など）の登録簿。
    /// <para>
    /// 自動登録の条件: 具象型で、[DenAniExtension] が付いていて Enabled が true、引数なしのコンストラクタを持つ。
    /// 型は TypeCache で探す。属性を必須にしているのは、テスト用の型などを誤って拾わないため。
    /// </para>
    /// 並び順は Order → 型の完全名。インスタンスは契約ごとに 1 回だけ作り、キャッシュする（<see cref="Reset"/> で捨てる）。
    /// </summary>
    public static class ExtensionRegistry
    {
        private static readonly Dictionary<Type, List<ExtensionEntry>> s_Cache = new Dictionary<Type, List<ExtensionEntry>>();
        private static readonly Dictionary<Type, List<ExtensionEntry>> s_Manual = new Dictionary<Type, List<ExtensionEntry>>();
        private static readonly Dictionary<Type, List<object>> s_Overrides = new Dictionary<Type, List<object>>();

        /// <summary>契約 T の有効な実装をすべて返す（Order の順）。</summary>
        public static IReadOnlyList<T> GetAll<T>() where T : class
        {
            var type = typeof(T);
            var result = new List<T>();
            if (s_Overrides.TryGetValue(type, out var overridden))
            {
                foreach (var o in overridden) if (o is T t) result.Add(t);
                return result;
            }
            foreach (var e in GetEntries(type))
                if (e.Enabled && e.Instance is T t) result.Add(t);
            return result;
        }

        /// <summary>契約の登録の一覧（無効なもの、作れなかったものを含む）。</summary>
        public static IReadOnlyList<ExtensionEntry> GetEntries(Type contract)
        {
            if (contract == null) throw new ArgumentNullException(nameof(contract));
            if (!s_Cache.TryGetValue(contract, out var list))
            {
                list = Discover(contract);
                s_Cache[contract] = list;
            }
            if (!s_Manual.TryGetValue(contract, out var manual) || manual.Count == 0) return list;
            var merged = new List<ExtensionEntry>(list);
            merged.AddRange(manual);
            merged.Sort(CompareEntries);
            return merged;
        }

        /// <summary>インスタンスを手動で登録する（自動登録できない拡張やテスト用）。</summary>
        public static void Register<T>(T instance, int order = 0, string id = null) where T : class
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            if (!s_Manual.TryGetValue(typeof(T), out var list))
            {
                list = new List<ExtensionEntry>();
                s_Manual[typeof(T)] = list;
            }
            list.Add(new ExtensionEntry(typeof(T), instance.GetType(), id ?? instance.GetType().FullName, order, true, instance, null, true));
        }

        /// <summary>手動で登録したインスタンスを外す。</summary>
        public static bool Unregister<T>(T instance) where T : class
        {
            if (instance == null || !s_Manual.TryGetValue(typeof(T), out var list)) return false;
            return list.RemoveAll(e => ReferenceEquals(e.Instance, instance)) > 0;
        }

        /// <summary>
        /// 契約 T の実装を一時的に置き換える（テスト用）。Dispose で元に戻す。
        /// </summary>
        public static IDisposable Override<T>(params T[] instances) where T : class
        {
            var type = typeof(T);
            s_Overrides.TryGetValue(type, out var previous);
            s_Overrides[type] = new List<object>(instances ?? Array.Empty<T>());
            return new OverrideScope(type, previous);
        }

        /// <summary>キャッシュを捨てる（次の取得で探し直す）。手動の登録と置き換えは残す。</summary>
        public static void Reset()
        {
            s_Cache.Clear();
        }

        /// <summary>手動の登録と置き換えも含めてすべて捨てる。</summary>
        public static void ResetAll()
        {
            s_Cache.Clear();
            s_Manual.Clear();
            s_Overrides.Clear();
        }

        [InitializeOnEnterPlayMode]
        private static void OnEnterPlayMode()
        {
            // ドメインリロードを省略する設定でも静的なキャッシュを初期化する
            ResetAll();
        }

        private static List<ExtensionEntry> Discover(Type contract)
        {
            var list = new List<ExtensionEntry>();
            TypeCache.TypeCollection types;
            try { types = TypeCache.GetTypesDerivedFrom(contract); }
            catch (Exception e)
            {
                Debug.LogException(e);
                return list;
            }
            foreach (var t in types)
            {
                if (t.IsAbstract || t.IsInterface || t.ContainsGenericParameters) continue;
                var attr = t.GetCustomAttribute<DenAniExtensionAttribute>(false);
                if (attr == null) continue;
                string id = string.IsNullOrEmpty(attr.Id) ? t.FullName : attr.Id;
                if (!attr.Enabled)
                {
                    list.Add(new ExtensionEntry(contract, t, id, attr.Order, false, null, null, false));
                    continue;
                }
                object instance = null;
                string error = null;
                try
                {
                    var ctor = t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                    if (ctor == null) error = "No parameterless constructor.";
                    else instance = ctor.Invoke(null);
                }
                catch (Exception e)
                {
                    error = e.InnerException?.Message ?? e.Message;
                    Debug.LogWarning($"[DenAni] Failed to create extension {t.FullName}: {error}");
                }
                list.Add(new ExtensionEntry(contract, t, id, attr.Order, instance != null, instance, error, false));
            }
            list.Sort(CompareEntries);
            return list;
        }

        private static int CompareEntries(ExtensionEntry a, ExtensionEntry b)
        {
            int c = a.Order.CompareTo(b.Order);
            if (c != 0) return c;
            return string.CompareOrdinal(a.Implementation?.FullName, b.Implementation?.FullName);
        }

        private sealed class OverrideScope : IDisposable
        {
            private readonly Type m_Type;
            private readonly List<object> m_Previous;
            private bool m_Disposed;

            public OverrideScope(Type type, List<object> previous)
            {
                m_Type = type;
                m_Previous = previous;
            }

            public void Dispose()
            {
                if (m_Disposed) return;
                m_Disposed = true;
                if (m_Previous != null) s_Overrides[m_Type] = m_Previous;
                else s_Overrides.Remove(m_Type);
            }
        }
    }
}
