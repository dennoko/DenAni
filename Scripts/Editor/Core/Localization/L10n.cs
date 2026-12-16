using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Localization
{
    /// <summary>UI の言語。</summary>
    public enum DenAniLanguage
    {
        Japanese = 0,
        English = 1,
    }

    /// <summary>
    /// ローカライズ（P1-CFG-03）。表は C# の静的な表（<see cref="L10nTable"/>）。
    /// <see cref="Get"/> は「現在の言語 → もう一方の言語 → キーそのもの」の順にフォールバックする。
    /// 言語を変えると <see cref="Changed"/> を発行する（再起動は不要）。
    /// 機能（Features など）は <see cref="Register"/> で自分の文字列を足せる。
    /// </summary>
    public static class L10n
    {
        private static readonly Dictionary<string, (string ja, string en)> s_Table =
            new Dictionary<string, (string ja, string en)>(StringComparer.Ordinal);
        private static bool s_Initialized;
        private static DenAniLanguage s_Current;
        private static bool s_HasCurrent;

        /// <summary>言語が変わったとき。</summary>
        public static event Action Changed;

        /// <summary>現在の言語。未設定なら OS の言語から決める（日本語なら日本語、それ以外は英語）。</summary>
        public static DenAniLanguage Current
        {
            get
            {
                if (!s_HasCurrent)
                {
                    s_Current = DefaultLanguage();
                    s_HasCurrent = true;
                }
                return s_Current;
            }
            set
            {
                if (s_HasCurrent && s_Current == value) return;
                s_Current = value;
                s_HasCurrent = true;
                Changed?.Invoke();
            }
        }

        /// <summary>OS の言語から決めた既定の言語。</summary>
        public static DenAniLanguage DefaultLanguage() =>
            Application.systemLanguage == SystemLanguage.Japanese ? DenAniLanguage.Japanese : DenAniLanguage.English;

        /// <summary>キーの文字列を返す（現在の言語 → もう一方 → キー）。</summary>
        public static string Get(string key) => Get(key, Current);

        /// <summary>指定した言語でキーの文字列を返す。</summary>
        public static string Get(string key, DenAniLanguage language)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            EnsureInitialized();
            if (!s_Table.TryGetValue(key, out var entry)) return key;
            string primary = language == DenAniLanguage.Japanese ? entry.ja : entry.en;
            if (!string.IsNullOrEmpty(primary)) return primary;
            string secondary = language == DenAniLanguage.Japanese ? entry.en : entry.ja;
            return string.IsNullOrEmpty(secondary) ? key : secondary;
        }

        /// <summary>string.Format で引数を埋めた文字列を返す（書式が壊れていても例外を出さない）。</summary>
        public static string Format(string key, params object[] args)
        {
            var format = Get(key);
            if (args == null || args.Length == 0) return format;
            try { return string.Format(CultureInfo.InvariantCulture, format, args); }
            catch (FormatException) { return format + " " + string.Join(", ", args); }
        }

        /// <summary>キーが表にあるか。</summary>
        public static bool Contains(string key)
        {
            EnsureInitialized();
            return key != null && s_Table.ContainsKey(key);
        }

        /// <summary>文字列を登録する（同じキーは上書き）。</summary>
        public static void Register(string key, string ja, string en)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            EnsureInitialized();
            s_Table[key] = (ja, en);
        }

        /// <summary>表のキーをすべて返す（テストと一覧表示用）。</summary>
        public static IReadOnlyCollection<string> Keys
        {
            get
            {
                EnsureInitialized();
                return s_Table.Keys;
            }
        }

        /// <summary>
        /// 登録された値をフォールバックなしで返す（ja / en の値がそろっているかの検査用）。キーが無ければ false。
        /// </summary>
        public static bool TryGetEntry(string key, out string ja, out string en)
        {
            ja = null;
            en = null;
            if (string.IsNullOrEmpty(key)) return false;
            EnsureInitialized();
            if (!s_Table.TryGetValue(key, out var entry)) return false;
            ja = entry.ja;
            en = entry.en;
            return true;
        }

        /// <summary>用語集のキーの接頭辞（"glossary.&lt;用語&gt;"。UI_UX_PLAN.md §4.9）。</summary>
        public const string GlossaryPrefix = "glossary.";

        /// <summary>
        /// 文字列の後ろに用語集の説明を足す（ツールチップ用）。terms は用語の名前（"blocking" など。<see cref="GlossaryPrefix"/> を除いたもの）。
        /// 用語は空行で区切る。text が空なら用語の説明だけを返す。
        /// </summary>
        public static string WithTerms(string text, DenAniLanguage language, params string[] terms)
        {
            var result = text ?? string.Empty;
            if (terms == null) return result;
            foreach (var term in terms)
            {
                if (string.IsNullOrEmpty(term)) continue;
                var definition = Get(GlossaryPrefix + term, language);
                result = string.IsNullOrEmpty(result) ? definition : result + "\n\n" + definition;
            }
            return result;
        }

        /// <summary>現在の言語で <see cref="WithTerms(string, DenAniLanguage, string[])"/>（text はキー）。</summary>
        public static string GetWithTerms(string key, params string[] terms) => WithTerms(Get(key), Current, terms);

        /// <summary>現在の言語を未設定に戻す（テスト用）。</summary>
        internal static void ResetLanguageForTests()
        {
            s_HasCurrent = false;
        }

        private static void EnsureInitialized()
        {
            if (s_Initialized) return;
            s_Initialized = true;
            foreach (var kv in L10nTable.Entries) s_Table[kv.Key] = kv.Value;
            foreach (var kv in L10nPoseLibrary.Entries) s_Table[kv.Key] = kv.Value; // IM5 / IM6
        }
    }
}
