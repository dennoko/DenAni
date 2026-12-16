using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;

namespace Dennokoworks.DenAni.Editor.Features.PoseLibrary
{
    /// <summary>ポーズの一覧の絞り込み（検索、タグ、お気に入り。UI に依存しない）。</summary>
    public static class PoseLibraryQuery
    {
        /// <summary>
        /// entries から条件に合うものを返す（元の順）。text は空白区切りの語がすべて名前かタグに含まれること（大文字小文字を区別しない）。
        /// tag が空でなければそのタグを持つもの、favoritesOnly ならお気に入りだけ。
        /// </summary>
        public static List<PoseLibraryEntry> Filter(IEnumerable<PoseLibraryEntry> entries, string text, string tag, bool favoritesOnly)
        {
            var result = new List<PoseLibraryEntry>();
            if (entries == null) return result;
            var words = string.IsNullOrWhiteSpace(text) ? Array.Empty<string>() : text.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var e in entries)
            {
                if (e?.File == null) continue;
                if (favoritesOnly && !e.File.favorite) continue;
                if (!string.IsNullOrEmpty(tag) && !HasTag(e.File, tag)) continue;
                bool all = true;
                foreach (var w in words)
                {
                    if (Contains(e.DisplayName, w) || AnyTag(e.File, w)) continue;
                    all = false;
                    break;
                }
                if (all) result.Add(e);
            }
            return result;
        }

        /// <summary>すべてのポーズのタグ（重複なし、名前順）。</summary>
        public static List<string> CollectTags(IEnumerable<PoseLibraryEntry> entries)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            if (entries != null)
                foreach (var e in entries)
                    if (e?.File?.tags != null)
                        foreach (var t in e.File.tags) if (!string.IsNullOrWhiteSpace(t) && set.Add(t)) list.Add(t);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>お気に入りを先に、そのあと元の順にする。</summary>
        public static List<PoseLibraryEntry> FavoritesFirst(IEnumerable<PoseLibraryEntry> entries)
        {
            var fav = new List<PoseLibraryEntry>();
            var rest = new List<PoseLibraryEntry>();
            if (entries != null) foreach (var e in entries) (e.File.favorite ? fav : rest).Add(e);
            fav.AddRange(rest);
            return fav;
        }

        private static bool HasTag(DenPoseFile f, string tag)
        {
            if (f.tags == null) return false;
            foreach (var t in f.tags) if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool AnyTag(DenPoseFile f, string word)
        {
            if (f.tags == null) return false;
            foreach (var t in f.tags) if (Contains(t, word)) return true;
            return false;
        }

        private static bool Contains(string text, string word) =>
            !string.IsNullOrEmpty(text) && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
