using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Settings;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>.denpose（JSON）の読み書き、一覧、削除。</summary>
    public static class PoseFileIO
    {
        /// <summary>JSON にする（見やすい整形）。</summary>
        public static string ToJson(DenPoseFile file)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            return JsonUtility.ToJson(file, true);
        }

        /// <summary>JSON から読む。壊れていたり新しすぎるバージョンなら false。</summary>
        public static bool TryFromJson(string json, out DenPoseFile file, out string error)
        {
            file = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json)) { error = "empty"; return false; }
            try
            {
                file = JsonUtility.FromJson<DenPoseFile>(json);
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            if (file == null || file.entries == null) { error = "invalid"; file = null; return false; }
            if (file.version > DenPoseFile.CurrentVersion) { error = "version " + file.version; file = null; return false; }
            file.tags = file.tags ?? new List<string>();
            file.name = file.name ?? string.Empty;
            file.thumbnailPng = file.thumbnailPng ?? string.Empty;
            return true;
        }

        /// <summary>ファイルから読む（Assets からのパスでも絶対パスでもよい）。</summary>
        public static OperationResult Load(string path, out DenPoseFile file)
        {
            file = null;
            try
            {
                string text = File.ReadAllText(PosePathUtil.ToAbsolute(path), Encoding.UTF8);
                if (!TryFromJson(text, out file, out string error)) return OperationResult.Error(PoseLibraryOperations.LoadFailedKey, error);
                return OperationResult.NoChange();
            }
            catch (Exception e)
            {
                return OperationResult.Error(PoseLibraryOperations.LoadFailedKey, e.Message);
            }
        }

        /// <summary>assetPath（Assets からのパス）に保存し、アセットとして取り込む。</summary>
        public static OperationResult Save(DenPoseFile file, string assetPath)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            try
            {
                string abs = PosePathUtil.ToAbsolute(assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(abs));
                File.WriteAllText(abs, ToJson(file), new UTF8Encoding(false));
                if (assetPath.StartsWith("Assets", StringComparison.Ordinal)) AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                return OperationResult.NoChange();
            }
            catch (Exception e)
            {
                return OperationResult.Error(PoseLibraryOperations.SaveFailedKey, e.Message);
            }
        }

        /// <summary>新しいポーズを設定の保存先と名前の形式に従って保存する。保存したパスを assetPath に返す。</summary>
        public static OperationResult SaveNew(DenPoseFile file, out string assetPath)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            var settings = DenAniProjectSettings.instance;
            assetPath = PosePathUtil.BuildNewPath(DenAniProjectSettings.NormalizePoseFolder(settings.PoseLibraryFolder), settings.PoseNamePattern, file.name, DateTime.Now,
                p => File.Exists(PosePathUtil.ToAbsolute(p)));
            return Save(file, assetPath);
        }

        /// <summary>フォルダの中（サブフォルダを含む）の .denpose をすべて読む。読めないファイルは飛ばす。名前順。</summary>
        public static List<PoseLibraryEntry> Scan(string folder)
        {
            var result = new List<PoseLibraryEntry>();
            if (string.IsNullOrEmpty(folder)) return result;
            string abs = PosePathUtil.ToAbsolute(folder);
            if (!Directory.Exists(abs)) return result;
            foreach (var file in Directory.GetFiles(abs, "*" + DenPoseFile.Extension, SearchOption.AllDirectories))
            {
                try
                {
                    if (!TryFromJson(File.ReadAllText(file, Encoding.UTF8), out var pose, out _)) continue;
                    result.Add(new PoseLibraryEntry(PosePathUtil.ToAssetPath(file), pose));
                }
                catch (Exception) { /* 読めないものは一覧に出さない */ }
            }
            result.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>ポーズの名前・タグ・お気に入りの変更を同じファイルに書く（サムネイルと値は保つ）。</summary>
        public static OperationResult UpdateMetadata(string assetPath, Action<DenPoseFile> edit)
        {
            var r = Load(assetPath, out var file);
            if (!r.Success) return r;
            edit?.Invoke(file);
            return Save(file, assetPath);
        }

        /// <summary>ファイルを削除する（アセットとして）。成功したら true。</summary>
        public static bool Delete(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            if (assetPath.StartsWith("Assets", StringComparison.Ordinal)) return AssetDatabase.DeleteAsset(assetPath);
            try { File.Delete(assetPath); return true; }
            catch (Exception) { return false; }
        }
    }
}
