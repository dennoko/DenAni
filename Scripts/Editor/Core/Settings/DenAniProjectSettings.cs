using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Settings
{
    /// <summary>Generic ボーンの左右の名前の対応（P1-POSE-13）。正規表現の組。</summary>
    [Serializable]
    public sealed class MirrorNamePattern
    {
        /// <summary>左側の名前に一致する正規表現。</summary>
        public string left;
        /// <summary>右側の名前に一致する正規表現。</summary>
        public string right;

        public MirrorNamePattern() { }

        public MirrorNamePattern(string left, string right)
        {
            this.left = left;
            this.right = right;
        }
    }

    /// <summary>
    /// プロジェクト単位の設定（P1-CFG-01）。ProjectSettings/DenAniSettings.asset に保存する。
    /// 値の範囲は <see cref="Sanitize"/> で正規化する（読み込み時と保存時）。
    /// </summary>
    [FilePath("ProjectSettings/DenAniSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    public sealed class DenAniProjectSettings : ScriptableSingleton<DenAniProjectSettings>
    {
        public const string DefaultBackupFolder = "DenAniBackups";
        /// <summary>ポーズライブラリ（IM5）の既定の保存先。</summary>
        public const string DefaultPoseLibraryFolder = "Assets/DenAniPoses";
        /// <summary>ポーズのファイル名の既定の形式（{name} = 入力した名前、{date} = 保存した日時）。</summary>
        public const string DefaultPoseNamePattern = "{name}";
        public const float MinAutoSaveDelay = 0.5f;
        public const float MaxAutoSaveDelay = 30f;

        // 表示名とツールチップは L10nTable の "settings.project.*"（DenAniSettingsProvider がローカライズして出す）
        [SerializeField] private string m_BackupFolder = DefaultBackupFolder;
        [SerializeField] private int m_MaxBackupsPerGuid = 30;
        [SerializeField] private int m_KeepStartBackups = 10;
        [SerializeField] private float m_SnapshotIntervalMinutes = 10f;
        [SerializeField] private int m_SnapshotGenerationsPerSession = 5;
        [SerializeField] private float m_AutoSaveDelaySeconds = 2f;
        [SerializeField] private float m_JournalDebounceSeconds = 5f;
        [SerializeField] private int m_HistoryMaxCount = 200;
        [SerializeField] private List<MirrorNamePattern> m_MirrorNamePatterns = DefaultMirrorPatterns();
        [SerializeField] private string m_ActionSuffix = "_Action";
        [SerializeField] private string m_FxSuffix = "_FX";
        [SerializeField] private string m_GestureSuffix = "_Gesture";
        [SerializeField] private string m_DerivedSuffix = "_DenAni";
        [SerializeField] private bool m_ExportOverwriteExisting = true;
        [SerializeField] private bool m_ExportAutoExcludeForeign;
        [SerializeField] private string m_PoseLibraryFolder = DefaultPoseLibraryFolder;
        [SerializeField] private string m_PoseNamePattern = DefaultPoseNamePattern;
        [SerializeField] private int m_PoseThumbnailSize = 128;

        /// <summary>バックアップのフォルダ（プロジェクトからの相対パス）。</summary>
        public string BackupFolder { get => m_BackupFolder; set { m_BackupFolder = value; Sanitize(); } }
        /// <summary>1 GUID あたりのバックアップの上限（P1-BAK-03）。</summary>
        public int MaxBackupsPerGuid { get => m_MaxBackupsPerGuid; set { m_MaxBackupsPerGuid = value; Sanitize(); } }
        /// <summary>優先して残す開始時バックアップの数。</summary>
        public int KeepStartBackups { get => m_KeepStartBackups; set { m_KeepStartBackups = value; Sanitize(); } }
        /// <summary>スナップショットの間隔（分）（P1-BAK-02）。</summary>
        public float SnapshotIntervalMinutes { get => m_SnapshotIntervalMinutes; set { m_SnapshotIntervalMinutes = value; Sanitize(); } }
        /// <summary>1 セッションで保持するスナップショットの世代数。</summary>
        public int SnapshotGenerationsPerSession { get => m_SnapshotGenerationsPerSession; set { m_SnapshotGenerationsPerSession = value; Sanitize(); } }
        /// <summary>自動保存の待機時間（秒）（P1-BAK-06。0.5〜30）。</summary>
        public float AutoSaveDelaySeconds { get => m_AutoSaveDelaySeconds; set { m_AutoSaveDelaySeconds = value; Sanitize(); } }
        /// <summary>復旧ジャーナルのデバウンス（秒）（P1-BAK-09）。</summary>
        public float JournalDebounceSeconds { get => m_JournalDebounceSeconds; set { m_JournalDebounceSeconds = value; Sanitize(); } }
        /// <summary>履歴の上限件数（P1-UNDO-01）。</summary>
        public int HistoryMaxCount { get => m_HistoryMaxCount; set { m_HistoryMaxCount = value; Sanitize(); } }
        /// <summary>Generic ミラーの名前のパターン。</summary>
        public List<MirrorNamePattern> MirrorNamePatterns => m_MirrorNamePatterns ?? (m_MirrorNamePatterns = DefaultMirrorPatterns());
        public string ActionSuffix { get => m_ActionSuffix; set { m_ActionSuffix = value; Sanitize(); } }
        public string FxSuffix { get => m_FxSuffix; set { m_FxSuffix = value; Sanitize(); } }
        public string GestureSuffix { get => m_GestureSuffix; set { m_GestureSuffix = value; Sanitize(); } }
        /// <summary>派生クリップの既定の接尾辞（P1-SES-05）。</summary>
        public string DerivedSuffix { get => m_DerivedSuffix; set { m_DerivedSuffix = value; Sanitize(); } }
        /// <summary>書き出し先が既にあるとき、GUID を維持して上書きするか（P1-VRC-03）。</summary>
        public bool ExportOverwriteExisting { get => m_ExportOverwriteExisting; set => m_ExportOverwriteExisting = value; }
        /// <summary>書き出しの検査でエラーになったチャンネルを自動で除外して続行するか（P1-VRC-02）。</summary>
        public bool ExportAutoExcludeForeign { get => m_ExportAutoExcludeForeign; set => m_ExportAutoExcludeForeign = value; }

        /// <summary>ポーズライブラリ（.denpose）の保存先（Assets からのパス）。</summary>
        public string PoseLibraryFolder { get => m_PoseLibraryFolder; set { m_PoseLibraryFolder = value; Sanitize(); } }
        /// <summary>ポーズのファイル名の形式（{name}、{date}）。</summary>
        public string PoseNamePattern { get => m_PoseNamePattern; set { m_PoseNamePattern = value; Sanitize(); } }
        /// <summary>ポーズのサムネイルの一辺のピクセル数（32〜512）。</summary>
        public int PoseThumbnailSize { get => m_PoseThumbnailSize; set { m_PoseThumbnailSize = value; Sanitize(); } }

        /// <summary>バックアップのフォルダの絶対パス。</summary>
        public string BackupRootAbsolute => Path.GetFullPath(Path.Combine(ProjectRoot, BackupFolder));

        /// <summary>プロジェクトのフォルダ（Assets の親）。</summary>
        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        /// <summary>既定のミラーの名前パターン（_L/_R、.L/.R、Left/Right、L_/R_）。</summary>
        public static List<MirrorNamePattern> DefaultMirrorPatterns() => new List<MirrorNamePattern>
        {
            new MirrorNamePattern(@"_L$", @"_R$"),
            new MirrorNamePattern(@"\.L$", @"\.R$"),
            new MirrorNamePattern(@"_l$", @"_r$"),
            new MirrorNamePattern(@"\.l$", @"\.r$"),
            new MirrorNamePattern(@"^L_", @"^R_"),
            new MirrorNamePattern(@"Left", @"Right"),
            new MirrorNamePattern(@"left", @"right"),
        };

        /// <summary>値を有効な範囲に収める。</summary>
        public void Sanitize()
        {
            if (string.IsNullOrWhiteSpace(m_BackupFolder)) m_BackupFolder = DefaultBackupFolder;
            m_MaxBackupsPerGuid = Mathf.Clamp(m_MaxBackupsPerGuid, 1, 1000);
            m_KeepStartBackups = Mathf.Clamp(m_KeepStartBackups, 0, m_MaxBackupsPerGuid);
            m_SnapshotIntervalMinutes = Mathf.Clamp(m_SnapshotIntervalMinutes, 1f, 240f);
            m_SnapshotGenerationsPerSession = Mathf.Clamp(m_SnapshotGenerationsPerSession, 1, 100);
            if (float.IsNaN(m_AutoSaveDelaySeconds)) m_AutoSaveDelaySeconds = 2f;
            m_AutoSaveDelaySeconds = Mathf.Clamp(m_AutoSaveDelaySeconds, MinAutoSaveDelay, MaxAutoSaveDelay);
            if (float.IsNaN(m_JournalDebounceSeconds)) m_JournalDebounceSeconds = 5f;
            m_JournalDebounceSeconds = Mathf.Clamp(m_JournalDebounceSeconds, 0.5f, 120f);
            m_HistoryMaxCount = Mathf.Clamp(m_HistoryMaxCount, 1, 10000);
            if (m_MirrorNamePatterns == null) m_MirrorNamePatterns = DefaultMirrorPatterns();
            if (string.IsNullOrEmpty(m_ActionSuffix)) m_ActionSuffix = "_Action";
            if (string.IsNullOrEmpty(m_FxSuffix)) m_FxSuffix = "_FX";
            if (string.IsNullOrEmpty(m_GestureSuffix)) m_GestureSuffix = "_Gesture";
            if (string.IsNullOrEmpty(m_DerivedSuffix)) m_DerivedSuffix = "_DenAni";
            if (string.IsNullOrWhiteSpace(m_PoseLibraryFolder)) m_PoseLibraryFolder = DefaultPoseLibraryFolder;
            if (string.IsNullOrWhiteSpace(m_PoseNamePattern)) m_PoseNamePattern = DefaultPoseNamePattern;
            m_PoseThumbnailSize = Mathf.Clamp(m_PoseThumbnailSize, 32, 512);
        }

        /// <summary>ポーズの保存先を Assets 配下のパス（"/" 区切り、末尾の "/" なし）に直す（使うときに呼ぶ）。Assets の外や空なら既定。</summary>
        public static string NormalizePoseFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return DefaultPoseLibraryFolder;
            folder = folder.Trim().Replace('\\', '/').TrimEnd('/');
            if (folder == "Assets" || folder.StartsWith("Assets/", StringComparison.Ordinal)) return folder;
            return DefaultPoseLibraryFolder;
        }

        /// <summary>ファイルに保存する。</summary>
        public void SaveSettings()
        {
            Sanitize();
            Save(true);
        }

        private void OnEnable()
        {
            Sanitize();
        }
    }
}
