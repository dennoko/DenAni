using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Persistence
{
    /// <summary>バックアップの理由。</summary>
    public enum BackupReason
    {
        /// <summary>セッションの開始時（P1-BAK-01）。</summary>
        SessionStart = 0,
        /// <summary>セッション中の定期スナップショット（P1-BAK-02）。</summary>
        Periodic = 1,
        /// <summary>バックアップから復元する直前（P1-BAK-08）。</summary>
        BeforeRestore = 2,
        /// <summary>書き出しで既存のファイルを上書きする直前。</summary>
        ExportOverwrite = 3,
        /// <summary>ユーザーの操作。</summary>
        Manual = 4,
    }

    /// <summary>バックアップのメタ情報（.meta.json）。</summary>
    [Serializable]
    public sealed class BackupMetaDto
    {
        public const int CurrentSchemaVersion = 1;

        public int schemaVersion = CurrentSchemaVersion;
        public string appVersion;
        public string unityVersion;
        public string createdUtc;
        /// <summary>BackupReason の名前。</summary>
        public string reason;
        public string sessionId;
        /// <summary>元のアセットのパス。</summary>
        public string sourcePath;
        /// <summary>元の GUID（フォルダ名）。</summary>
        public string sourceGuid;
        /// <summary>編集対象の GUID（派生クリップの編集では元の GUID と異なる）。</summary>
        public string targetGuid;
        public string clipName;
    }

    /// <summary>1 件のバックアップ。</summary>
    public sealed class BackupEntry
    {
        internal BackupEntry(string filePath, BackupMetaDto meta, DateTime createdUtc, BackupReason reason)
        {
            FilePath = filePath;
            Meta = meta ?? new BackupMetaDto();
            CreatedUtc = createdUtc;
            Reason = reason;
        }

        /// <summary>.anim のコピーの絶対パス。</summary>
        public string FilePath { get; }
        /// <summary>メタ情報の絶対パス。</summary>
        public string MetaPath => FilePath + ".meta.json";
        public BackupMetaDto Meta { get; }
        public DateTime CreatedUtc { get; }
        public BackupReason Reason { get; }
        public string SessionId => Meta.sessionId ?? string.Empty;
        public string SourceGuid => Meta.sourceGuid ?? string.Empty;
        public string ClipName => Meta.clipName ?? string.Empty;
        public bool Exists => File.Exists(FilePath);

        public override string ToString() => $"Backup({Reason} {CreatedUtc:o} {Path.GetFileName(FilePath)})";
    }

    /// <summary>
    /// バックアップ（P1-BAK-01〜03、08、11）。保存先は <c>&lt;root&gt;/&lt;元GUID&gt;/&lt;yyyyMMdd-HHmmss&gt;_&lt;name&gt;.anim</c> と <c>.meta.json</c>。
    /// .anim はファイルをそのままコピーする。Assets/ 配下には、明示的な復元と取り出しのとき以外は書かない（NFR-SAFE-02）。
    /// 保存先のルートと時刻は差し替えられる（テスト用）。
    /// </summary>
    public sealed class BackupService
    {
        public const string RecoveryFolderName = "Recovery";
        public const string MetaExtension = ".meta.json";
        private const string TimestampFormat = "yyyyMMdd-HHmmss";

        private readonly Func<string> m_RootProvider;
        private readonly ITimeSource m_Time;

        /// <summary>保存先のルートを指定して作る（null なら設定の BackupRootAbsolute）。</summary>
        public BackupService(string root = null, ITimeSource time = null)
        {
            if (string.IsNullOrEmpty(root)) m_RootProvider = () => DenAniProjectSettings.instance.BackupRootAbsolute;
            else
            {
                var full = Path.GetFullPath(root);
                m_RootProvider = () => full;
            }
            m_Time = time ?? EditorTimeSource.Instance;
        }

        /// <summary>保存先のルートを初めて作ったとき（.gitignore の案内を出すため。P1-BAK-11）。引数はルートの絶対パス。</summary>
        public static event Action<string> RootCreated;

        /// <summary>保存先のルート（絶対パス）。</summary>
        public string Root => m_RootProvider();
        /// <summary>1 GUID あたりの総数の上限（null なら設定値）。</summary>
        public int? MaxPerGuidOverride { get; set; }
        /// <summary>優先して残す開始時バックアップの数（null なら設定値）。</summary>
        public int? KeepStartOverride { get; set; }
        /// <summary>1 セッションで残す定期スナップショットの数（null なら設定値）。</summary>
        public int? PeriodicPerSessionOverride { get; set; }

        private int MaxPerGuid => Math.Max(1, MaxPerGuidOverride ?? DenAniProjectSettings.instance.MaxBackupsPerGuid);
        private int KeepStart => Math.Max(0, KeepStartOverride ?? DenAniProjectSettings.instance.KeepStartBackups);
        private int PeriodicPerSession => Math.Max(1, PeriodicPerSessionOverride ?? DenAniProjectSettings.instance.SnapshotGenerationsPerSession);

        /// <summary>.gitignore の例（P1-BAK-11 の通知に使う）。</summary>
        public string GitIgnoreExample => "/" + Path.GetFileName(Root.TrimEnd('/', '\\')) + "/";

        /// <summary>GUID のバックアップのフォルダ。</summary>
        public string GetGuidFolder(string guid) => Path.Combine(Root, SanitizeFileName(guid));

        /// <summary>
        /// クリップのアセットのファイルをバックアップする。アセットとして保存されていないクリップは null。
        /// 失敗は例外（呼び出し側で通知する）。保存した後、保持数を整理する。
        /// </summary>
        public BackupEntry Backup(AnimationClip clip, BackupReason reason, string sessionId, string sourceGuid = null)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            var assetPath = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(assetPath)) return null;
            if (EditorUtility.IsDirty(clip) && AssetDatabase.IsMainAsset(clip)) AssetDatabase.SaveAssetIfDirty(clip);
            var targetGuid = AssetDatabase.AssetPathToGUID(assetPath);
            return BackupFile(ToAbsolutePath(assetPath), assetPath, string.IsNullOrEmpty(sourceGuid) ? targetGuid : sourceGuid,
                targetGuid, clip.name, reason, sessionId);
        }

        /// <summary>
        /// 任意のファイルをバックアップする（Backup の本体。テストからも使う）。
        /// </summary>
        public BackupEntry BackupFile(string absoluteSourcePath, string sourceAssetPath, string sourceGuid, string targetGuid,
            string clipName, BackupReason reason, string sessionId)
        {
            if (string.IsNullOrEmpty(absoluteSourcePath) || !File.Exists(absoluteSourcePath))
                throw new FileNotFoundException("Backup source not found.", absoluteSourcePath);
            if (string.IsNullOrEmpty(sourceGuid)) throw new ArgumentException("sourceGuid is required.", nameof(sourceGuid));

            EnsureRoot();
            var folder = GetGuidFolder(sourceGuid);
            Directory.CreateDirectory(folder);
            var now = m_Time.UtcNow;
            var baseName = now.ToString(TimestampFormat, CultureInfo.InvariantCulture) + "_" + SanitizeFileName(string.IsNullOrEmpty(clipName) ? "clip" : clipName);
            var extension = Path.GetExtension(absoluteSourcePath);
            if (string.IsNullOrEmpty(extension)) extension = ".anim";
            var dest = Path.Combine(folder, baseName + extension);
            for (int i = 1; File.Exists(dest); i++) dest = Path.Combine(folder, baseName + "-" + i.ToString(CultureInfo.InvariantCulture) + extension);

            File.Copy(absoluteSourcePath, dest, false);
            var meta = new BackupMetaDto
            {
                appVersion = DenAniInfo.Version,
                unityVersion = Application.unityVersion,
                createdUtc = now.ToString("o", CultureInfo.InvariantCulture),
                reason = reason.ToString(),
                sessionId = sessionId ?? string.Empty,
                sourcePath = sourceAssetPath ?? string.Empty,
                sourceGuid = sourceGuid,
                targetGuid = targetGuid ?? string.Empty,
                clipName = clipName ?? string.Empty,
            };
            AtomicFile.WriteAllText(dest + MetaExtension, JsonUtility.ToJson(meta, true));
            var entry = new BackupEntry(dest, meta, now, reason);
            Prune(sourceGuid);
            return entry;
        }

        /// <summary>GUID のバックアップを新しい順に返す（メタ情報が読めないものは、ファイルの更新時刻と Manual で返す）。</summary>
        public List<BackupEntry> List(string guid)
        {
            var result = new List<BackupEntry>();
            if (string.IsNullOrEmpty(guid)) return result;
            var folder = GetGuidFolder(guid);
            if (!Directory.Exists(folder)) return result;
            foreach (var file in Directory.GetFiles(folder))
            {
                if (file.EndsWith(MetaExtension, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(ReadEntry(file));
            }
            result.Sort((a, b) =>
            {
                int c = b.CreatedUtc.CompareTo(a.CreatedUtc);
                if (c != 0) return c;
                // 同じ秒のバックアップは "-1"、"-2" … の接尾辞が付くので、長い名前ほど新しい
                c = b.FilePath.Length.CompareTo(a.FilePath.Length);
                return c != 0 ? c : string.CompareOrdinal(b.FilePath, a.FilePath);
            });
            return result;
        }

        /// <summary>バックアップがある GUID の一覧。</summary>
        public List<string> ListGuids()
        {
            var result = new List<string>();
            if (!Directory.Exists(Root)) return result;
            foreach (var dir in Directory.GetDirectories(Root))
            {
                var name = Path.GetFileName(dir);
                if (name == RecoveryFolderName) continue;
                result.Add(name);
            }
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>このセッションの開始時バックアップがあるか（sessionId が空なら、どのセッションでもよい）。</summary>
        public bool HasStartBackup(string guid, string sessionId)
        {
            foreach (var e in List(guid))
            {
                if (e.Reason != BackupReason.SessionStart) continue;
                if (string.IsNullOrEmpty(sessionId) || e.SessionId == sessionId) return true;
            }
            return false;
        }

        /// <summary>
        /// 保持数を整理する（P1-BAK-02、03）。1 セッションの定期スナップショットは直近 N 件、総数は上限以下にし、
        /// 開始時バックアップの最新 K 件を優先して残す。削除した数を返す。
        /// </summary>
        public int Prune(string guid)
        {
            var entries = List(guid); // 新しい順
            var delete = new HashSet<BackupEntry>();

            var periodicCount = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                if (e.Reason != BackupReason.Periodic) continue;
                periodicCount.TryGetValue(e.SessionId, out int n);
                n++;
                periodicCount[e.SessionId] = n;
                if (n > PeriodicPerSession) delete.Add(e);
            }

            var protectedStart = new HashSet<BackupEntry>();
            foreach (var e in entries)
            {
                if (e.Reason == BackupReason.SessionStart && protectedStart.Count < KeepStart) protectedStart.Add(e);
            }

            int remaining = entries.Count - delete.Count;
            // 古いものから: まず保護されていないもの、次に保護された開始時バックアップ
            for (int pass = 0; pass < 2 && remaining > MaxPerGuid; pass++)
            {
                for (int i = entries.Count - 1; i >= 0 && remaining > MaxPerGuid; i--)
                {
                    var e = entries[i];
                    if (delete.Contains(e)) continue;
                    if (pass == 0 && protectedStart.Contains(e)) continue;
                    delete.Add(e);
                    remaining--;
                }
            }

            int deleted = 0;
            foreach (var e in delete)
            {
                if (Delete(e)) deleted++;
            }
            return deleted;
        }

        /// <summary>バックアップを削除する。</summary>
        public bool Delete(BackupEntry entry)
        {
            if (entry == null) return false;
            bool any = false;
            try
            {
                if (File.Exists(entry.FilePath)) { File.Delete(entry.FilePath); any = true; }
                if (File.Exists(entry.MetaPath)) { File.Delete(entry.MetaPath); any = true; }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DenAni] Failed to delete backup {entry.FilePath}: {e.Message}");
            }
            return any;
        }

        /// <summary>
        /// バックアップの内容で target を上書きする（GUID は維持。P1-BAK-08 (a)）。先に現状を BeforeRestore でバックアップする。
        /// 呼び出し側は、セッション中ならクリップを読み直して履歴を消すこと（確認付き）。
        /// </summary>
        public bool Restore(BackupEntry entry, AnimationClip target, string sessionId)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (!entry.Exists) return false;
            var assetPath = AssetDatabase.GetAssetPath(target);
            if (string.IsNullOrEmpty(assetPath) || !AssetDatabase.IsMainAsset(target)) return false;
            var guid = AssetDatabase.AssetPathToGUID(assetPath);
            Backup(target, BackupReason.BeforeRestore, sessionId, string.IsNullOrEmpty(entry.SourceGuid) ? guid : entry.SourceGuid);
            File.Copy(entry.FilePath, ToAbsolutePath(assetPath), true);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            return true;
        }

        /// <summary>
        /// バックアップを新しいアセットとして取り出す（新しい GUID。P1-BAK-08 (b)）。destAssetPath は "Assets/..." で、
        /// 既にあれば重ならない名前にする。作ったアセットのパスを返す。
        /// </summary>
        public string ExtractAsNew(BackupEntry entry, string destAssetPath)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (string.IsNullOrEmpty(destAssetPath)) throw new ArgumentException("destAssetPath is required.", nameof(destAssetPath));
            if (!entry.Exists) return null;
            destAssetPath = destAssetPath.Replace('\\', '/');
            // フォルダは AssetDatabase で作る（GenerateUniqueAssetPath は存在しないフォルダでは空を返す）
            EnsureAssetFolder(Path.GetDirectoryName(destAssetPath)?.Replace('\\', '/'));
            var path = AssetDatabase.GenerateUniqueAssetPath(destAssetPath);
            if (string.IsNullOrEmpty(path)) return null;
            var abs = ToAbsolutePath(path);
            File.Copy(entry.FilePath, abs, false);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return path;
        }

        private static void EnsureAssetFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureAssetFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        /// <summary>復旧ジャーナルのフォルダ。</summary>
        public string RecoveryFolder => Path.Combine(Root, RecoveryFolderName);

        private void EnsureRoot()
        {
            var root = Root;
            if (Directory.Exists(root)) return;
            Directory.CreateDirectory(root);
            try { RootCreated?.Invoke(root); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static BackupEntry ReadEntry(string file)
        {
            BackupMetaDto meta = null;
            var metaPath = file + MetaExtension;
            try
            {
                if (File.Exists(metaPath)) meta = JsonUtility.FromJson<BackupMetaDto>(File.ReadAllText(metaPath, Encoding.UTF8));
            }
            catch (Exception)
            {
                meta = null;
            }
            DateTime created;
            if (meta == null || !DateTime.TryParse(meta.createdUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out created))
                created = File.GetLastWriteTimeUtc(file);
            if (created.Kind != DateTimeKind.Utc) created = created.ToUniversalTime();
            var reason = BackupReason.Manual;
            if (meta != null && !string.IsNullOrEmpty(meta.reason) && Enum.TryParse(meta.reason, out BackupReason r)) reason = r;
            return new BackupEntry(file, meta, created, reason);
        }

        /// <summary>"Assets/..." の絶対パス。</summary>
        public static string ToAbsolutePath(string assetPath) =>
            Path.GetFullPath(Path.Combine(DenAniProjectSettings.ProjectRoot, assetPath));

        /// <summary>ファイル名に使えない文字を置き換える。</summary>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "_";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var c in name) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return sb.ToString();
        }
    }

    /// <summary>原子的なファイルの書き込み（一時ファイルに書いてから置き換える）。</summary>
    public static class AtomicFile
    {
        /// <summary>path に text を UTF-8（BOM なし）で原子的に書く。</summary>
        public static void WriteAllText(string path, string text)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentNullException(nameof(path));
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text ?? string.Empty, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null);
                    return;
                }
                catch (Exception)
                {
                    // File.Replace が使えないファイルシステムでは、削除してから移動する
                    File.Delete(path);
                }
            }
            File.Move(tmp, path);
        }
    }
}
