using System;
using System.IO;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Settings;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>ポーズ集のファイルのパスと名前（保存先の決定、使えない文字の置き換え、Assets からのパスとの変換）。</summary>
    public static class PosePathUtil
    {
        /// <summary>
        /// 保存先のパスを作る。pattern の {name}（ファイル名に使えない文字は '_' に）と {date}（yyyyMMdd_HHmmss）を置き換え、
        /// exists が true を返すときは "_2"、"_3" … を足す。
        /// </summary>
        public static string BuildNewPath(string folder, string pattern, string name, DateTime now, Func<string, bool> exists)
        {
            if (string.IsNullOrWhiteSpace(pattern)) pattern = DenAniProjectSettings.DefaultPoseNamePattern;
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? "Pose" : name);
            string stem = SanitizeFileName(pattern.Replace("{name}", safeName).Replace("{date}", now.ToString("yyyyMMdd_HHmmss")));
            if (string.IsNullOrEmpty(stem)) stem = "Pose";
            string path = folder.TrimEnd('/') + "/" + stem + DenPoseFile.Extension;
            for (int i = 2; exists != null && exists(path) && i < 10000; i++)
                path = folder.TrimEnd('/') + "/" + stem + "_" + i + DenPoseFile.Extension;
            return path;
        }

        /// <summary>ファイル名に使えない文字を '_' に直す。</summary>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var sb = new StringBuilder(name.Length);
            var invalid = Path.GetInvalidFileNameChars();
            foreach (char c in name.Trim())
                sb.Append(Array.IndexOf(invalid, c) >= 0 || c == '/' || c == '\\' ? '_' : c);
            return sb.ToString();
        }


        internal static string ToAbsolute(string path)
        {
            if (Path.IsPathRooted(path)) return path;
            return Path.GetFullPath(Path.Combine(DenAniProjectSettings.ProjectRoot, path));
        }

        internal static string ToAssetPath(string absolute)
        {
            string root = DenAniProjectSettings.ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            string p = absolute.Replace('\\', '/');
            return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p.Substring(root.Length) : p;
        }
    }
}
