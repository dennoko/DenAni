using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Serialization;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Persistence
{
    /// <summary>ジャーナルの読み込みの結果。</summary>
    public sealed class JournalLoadResult
    {
        internal JournalLoadResult(string path) { Path = path; }

        /// <summary>ジャーナルのファイル。</summary>
        public string Path { get; }
        public bool Success { get; internal set; }
        public string Error { get; internal set; }
        /// <summary>読めなかったので .corrupt に改名した先（改名しなかったら null）。</summary>
        public string CorruptPath { get; internal set; }
        public RecoveryJournalDto Journal { get; internal set; }
        /// <summary>復元したドキュメントと仮ポーズ（Success のとき）。</summary>
        public JournalRestoreResult Restored { get; internal set; }
    }

    /// <summary>
    /// 復旧ジャーナル（P1-BAK-09、10、NFR-REL-04）。<c>&lt;root&gt;/Recovery/&lt;sessionId&gt;.json</c> に原子的に書く。
    /// 読み込みは例外を外に出さず、読めないファイルは <c>.corrupt</c> に改名して残す。
    /// </summary>
    public sealed class RecoveryJournal
    {
        public const string Extension = ".json";
        public const string CorruptExtension = ".corrupt";

        private readonly Func<string> m_FolderProvider;

        /// <summary>ジャーナルのフォルダを指定して作る（null なら設定のバックアップ先の Recovery）。</summary>
        public RecoveryJournal(string folder = null)
        {
            if (string.IsNullOrEmpty(folder))
                m_FolderProvider = () => System.IO.Path.Combine(DenAniProjectSettings.instance.BackupRootAbsolute, BackupService.RecoveryFolderName);
            else
            {
                var full = System.IO.Path.GetFullPath(folder);
                m_FolderProvider = () => full;
            }
        }

        public string Folder => m_FolderProvider();

        /// <summary>セッションのジャーナルのパス。</summary>
        public string GetPath(string sessionId) => System.IO.Path.Combine(Folder, BackupService.SanitizeFileName(sessionId) + Extension);

        /// <summary>ジャーナルを書く（原子的）。書いたパスを返す。</summary>
        public string Write(string sessionId, IReadOnlyClipDocument document, IReadOnlyChannelValues pending, AvatarRefDto avatar, DateTime? savedAtUtc = null)
        {
            if (string.IsNullOrEmpty(sessionId)) throw new ArgumentException("sessionId is required.", nameof(sessionId));
            var dto = JournalConverter.CreateJournal(document, pending, avatar, sessionId, savedAtUtc);
            var path = GetPath(sessionId);
            AtomicFile.WriteAllText(path, JournalSerializer.Default.ToJson(dto));
            return path;
        }

        /// <summary>ジャーナルを削除する。</summary>
        public bool Delete(string sessionId)
        {
            var path = GetPath(sessionId);
            try
            {
                if (!File.Exists(path)) return false;
                File.Delete(path);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DenAni] Failed to delete journal {path}: {e.Message}");
                return false;
            }
        }

        /// <summary>残っているジャーナルのパス（.corrupt を除く）。</summary>
        public List<string> ListPending()
        {
            var result = new List<string>();
            var folder = Folder;
            if (!Directory.Exists(folder)) return result;
            foreach (var f in Directory.GetFiles(folder, "*" + Extension))
            {
                if (f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(f);
            }
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>
        /// ジャーナルを読む。例外は外に出さない。読めない（JSON が壊れている、未知のスキーマ、ドキュメントを復元できない）
        /// ときは、ファイルを .corrupt に改名して残す。
        /// </summary>
        public JournalLoadResult Load(string path)
        {
            var result = new JournalLoadResult(path);
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    result.Error = "Journal file not found.";
                    return result;
                }
                var json = File.ReadAllText(path, Encoding.UTF8);
                var read = JournalSerializer.Default.TryRead(json);
                if (!read.Success)
                {
                    result.Error = read.Error;
                    result.CorruptPath = MarkCorrupt(path);
                    return result;
                }
                var restored = JournalConverter.Restore(read.Journal);
                if (!restored.Success)
                {
                    result.Error = restored.Error;
                    result.CorruptPath = MarkCorrupt(path);
                    return result;
                }
                result.Journal = read.Journal;
                result.Restored = restored;
                result.Success = true;
                return result;
            }
            catch (Exception e)
            {
                result.Error = e.Message;
                result.CorruptPath = MarkCorrupt(path);
                return result;
            }
        }

        /// <summary>ファイルを .corrupt に改名する（同名があれば番号を付ける）。改名先を返す。失敗したら null。</summary>
        public static string MarkCorrupt(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var dest = path + CorruptExtension;
                for (int i = 1; File.Exists(dest); i++) dest = path + "." + i + CorruptExtension;
                File.Move(path, dest);
                return dest;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DenAni] Failed to mark journal as corrupt {path}: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// ジャーナルの書き込みのデバウンス（既定 5 秒）。変更のたびに <see cref="MarkChanged"/> を呼び、
    /// <see cref="Tick"/> が書くべきかを返す。
    /// </summary>
    public sealed class JournalScheduler
    {
        private readonly ITimeSource m_Time;
        private double m_Deadline = double.PositiveInfinity;

        public JournalScheduler(ITimeSource time = null) { m_Time = time ?? EditorTimeSource.Instance; }

        /// <summary>デバウンスの秒数（null なら設定値）。</summary>
        public float? DebounceOverride { get; set; }
        private double Debounce => Math.Max(0.1, DebounceOverride ?? DenAniProjectSettings.instance.JournalDebounceSeconds);

        /// <summary>書き込み待ちか。</summary>
        public bool IsPending => !double.IsPositiveInfinity(m_Deadline);

        /// <summary>変更があった。最初の変更から待機を始める（変更が続いても最長で待機時間ごとに書く）。</summary>
        public void MarkChanged()
        {
            if (!IsPending) m_Deadline = m_Time.Now + Debounce;
        }

        /// <summary>書くべきなら true を返し、待ちを解除する。</summary>
        public bool Tick()
        {
            if (!IsPending || m_Time.Now < m_Deadline) return false;
            m_Deadline = double.PositiveInfinity;
            return true;
        }

        /// <summary>待ちを解除する（書いた、または削除した）。</summary>
        public void Clear() => m_Deadline = double.PositiveInfinity;
    }
}
