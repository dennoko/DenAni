using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Serialization
{
    /// <summary>
    /// ジャーナルのスキーマの移行（From → To の JSON の書き換え）。外部の JSON ライブラリには依存しない。
    /// 移行後の JSON の schemaVersion は To にすること（しなくても読み込み側で To とみなす）。
    /// </summary>
    public interface IJournalMigrator
    {
        int From { get; }
        int To { get; }
        string Migrate(string json);
    }

    /// <summary>移行の連鎖。From から To まで、登録された移行を順にたどる。</summary>
    public sealed class JournalMigrationChain
    {
        private readonly Dictionary<int, IJournalMigrator> m_ByFrom = new Dictionary<int, IJournalMigrator>();

        /// <summary>移行を登録する。From &gt;= To や、同じ From の重複は ArgumentException。</summary>
        public JournalMigrationChain(IEnumerable<IJournalMigrator> migrators)
        {
            if (migrators == null) return;
            foreach (var m in migrators)
            {
                if (m == null) continue;
                if (m.From >= m.To) throw new ArgumentException($"Migrator {m.GetType().Name} must move forward ({m.From} -> {m.To}).");
                if (m_ByFrom.ContainsKey(m.From)) throw new ArgumentException($"Duplicate migrator from version {m.From}.");
                m_ByFrom[m.From] = m;
            }
        }

        public int Count => m_ByFrom.Count;

        /// <summary>from から to へ移行する。途中の移行が無いか、移行が失敗したら false（例外は外に出さない）。</summary>
        public bool TryMigrate(string json, int from, int to, out string result, out string error)
        {
            result = json;
            error = null;
            int version = from;
            int guard = 0;
            while (version < to)
            {
                if (!m_ByFrom.TryGetValue(version, out var m)) { error = $"No migrator from schema version {version}."; return false; }
                if (m.To > to) { error = $"Migrator {version} -> {m.To} overshoots target {to}."; return false; }
                try { result = m.Migrate(result); }
                catch (Exception e) { error = $"Migration {version} -> {m.To} failed: {e.Message}"; return false; }
                if (string.IsNullOrEmpty(result)) { error = $"Migration {version} -> {m.To} returned empty JSON."; return false; }
                version = m.To;
                if (++guard > 1000) { error = "Migration chain too long."; return false; }
            }
            return true;
        }
    }

    /// <summary>
    /// スキーマ 1 → 2。スキーマ 1 では KeyEase が評価にもコンパイルにも使われなかったので、保存されていた ease（"ek" が 0 以外）は
    /// 見た目を変えないように None（"ek": 0）に戻す。
    /// </summary>
    public sealed class EaseActivationMigrator : IJournalMigrator
    {
        private static readonly System.Text.RegularExpressions.Regex s_Ease =
            new System.Text.RegularExpressions.Regex("\"ek\"\\s*:\\s*-?\\d+");
        private static readonly System.Text.RegularExpressions.Regex s_Schema =
            new System.Text.RegularExpressions.Regex("\"schemaVersion\"\\s*:\\s*1(?!\\d)");

        public int From => 1;
        public int To => 2;

        public string Migrate(string json)
        {
            json = s_Ease.Replace(json, "\"ek\":0");
            return s_Schema.Replace(json, "\"schemaVersion\":2", 1);
        }
    }

    /// <summary>ジャーナルの読み込みの結果。</summary>
    public sealed class JournalReadResult
    {
        internal JournalReadResult() { }

        public bool Success { get; internal set; }
        public string Error { get; internal set; }
        public RecoveryJournalDto Journal { get; internal set; }
        /// <summary>ファイルに書かれていたスキーマのバージョン（読めなければ -1）。</summary>
        public int OriginalSchemaVersion { get; internal set; } = -1;
        /// <summary>移行したか。</summary>
        public bool Migrated { get; internal set; }
    }

    /// <summary>
    /// ジャーナルの JSON の読み書き。読み込みは例外を外に出さない（失敗は <see cref="JournalReadResult.Error"/> に入る）。
    /// ファイルの原子的な書き込みと .corrupt への改名は Editor.Core の RecoveryJournal が行う。
    /// </summary>
    public sealed class JournalSerializer
    {
        private static JournalSerializer s_Default;
        private readonly JournalMigrationChain m_Chain;

        /// <summary>移行を指定して作る。</summary>
        public JournalSerializer(IEnumerable<IJournalMigrator> migrators = null)
        {
            m_Chain = new JournalMigrationChain(migrators ?? BuiltInMigrators());
        }

        /// <summary>組み込みの移行を使う既定のインスタンス。</summary>
        public static JournalSerializer Default => s_Default ?? (s_Default = new JournalSerializer());

        /// <summary>組み込みの移行（1 → 2: 評価に使われていなかった ease を捨てる）。</summary>
        public static IEnumerable<IJournalMigrator> BuiltInMigrators() => new IJournalMigrator[] { new EaseActivationMigrator() };

        /// <summary>JSON にする。</summary>
        public string ToJson(RecoveryJournalDto journal, bool prettyPrint = true)
        {
            if (journal == null) throw new ArgumentNullException(nameof(journal));
            return JsonUtility.ToJson(journal, prettyPrint);
        }

        /// <summary>JSON を読む（必要なら移行する）。例外は外に出さない。</summary>
        public JournalReadResult TryRead(string json)
        {
            var result = new JournalReadResult();
            try
            {
                if (string.IsNullOrWhiteSpace(json)) { result.Error = "Journal is empty."; return result; }
                var trimmed = json.TrimStart();
                if (trimmed.Length == 0 || trimmed[0] != '{') { result.Error = "Journal is not a JSON object."; return result; }

                JournalHeaderDto header;
                try { header = JsonUtility.FromJson<JournalHeaderDto>(json); }
                catch (Exception e) { result.Error = "Journal JSON is invalid: " + e.Message; return result; }
                if (header == null || header.schemaVersion < 0) { result.Error = "Journal has no schemaVersion."; return result; }

                result.OriginalSchemaVersion = header.schemaVersion;
                int current = RecoveryJournalDto.CurrentSchemaVersion;
                if (header.schemaVersion > current)
                {
                    result.Error = $"Journal schema version {header.schemaVersion} is newer than supported ({current}).";
                    return result;
                }
                if (header.schemaVersion < current)
                {
                    if (!m_Chain.TryMigrate(json, header.schemaVersion, current, out var migrated, out var error))
                    {
                        result.Error = error;
                        return result;
                    }
                    json = migrated;
                    result.Migrated = true;
                }

                RecoveryJournalDto dto;
                try { dto = JsonUtility.FromJson<RecoveryJournalDto>(json); }
                catch (Exception e) { result.Error = "Journal JSON is invalid: " + e.Message; return result; }
                if (dto == null) { result.Error = "Journal could not be parsed."; return result; }
                if (dto.document == null) { result.Error = "Journal has no document."; return result; }
                dto.schemaVersion = current;
                result.Journal = dto;
                result.Success = true;
                return result;
            }
            catch (Exception e)
            {
                result.Success = false;
                result.Error = "Unexpected error while reading journal: " + e.Message;
                return result;
            }
        }
    }
}
