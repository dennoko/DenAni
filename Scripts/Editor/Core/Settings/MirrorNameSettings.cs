using System.Collections.Generic;
using System.Text.RegularExpressions;
using Dennokoworks.DenAni.Humanoid.Mirror;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Settings
{
    /// <summary>
    /// 設定の「左右の名前のパターン」（<see cref="MirrorNamePattern"/>）を <see cref="MirrorNameResolver"/> の規則にする（P1-POSE-13、P1-CFG-01）。
    /// 使える形は、文字列（記号は <c>\.</c> のようにエスケープする）と、先頭の <c>^</c>、末尾の <c>$</c>。
    /// 置き換える相手の文字列が決まらないため、それ以外の正規表現は使えない。
    /// </summary>
    public static class MirrorNameSettings
    {
        /// <summary>プロジェクトの設定の規則（先に試す）と既定の規則を持つ解決器を作る。使えない組は警告して飛ばす。</summary>
        public static MirrorNameResolver CreateResolver() => CreateResolver(DenAniProjectSettings.instance.MirrorNamePatterns);

        /// <summary>patterns の規則（先に試す）と既定の規則を持つ解決器を作る。使えない組は警告して飛ばす。</summary>
        public static MirrorNameResolver CreateResolver(IEnumerable<MirrorNamePattern> patterns)
        {
            var rules = new List<MirrorNameRule>();
            if (patterns != null)
            {
                foreach (var p in patterns)
                {
                    if (p == null || (string.IsNullOrEmpty(p.left) && string.IsNullOrEmpty(p.right))) continue;
                    if (TryCreateRule(p, out var rule)) rules.Add(rule);
                    else Debug.LogWarning($"[DenAni] 左右の名前のパターンは使えません / Unsupported mirror name pattern: \"{p.left}\" / \"{p.right}\"");
                }
            }
            return new MirrorNameResolver(rules);
        }

        /// <summary>パターンの組を規則にする。左右の ^ と $ が揃っていて、残りがただの文字列なら true。</summary>
        public static bool TryCreateRule(MirrorNamePattern pattern, out MirrorNameRule rule)
        {
            rule = default;
            if (pattern == null) return false;
            if (!TryParse(pattern.left, out var left, out bool leftStart, out bool leftEnd)) return false;
            if (!TryParse(pattern.right, out var right, out bool rightStart, out bool rightEnd)) return false;
            if (leftStart != rightStart || leftEnd != rightEnd || left == right) return false;
            string regex = (leftStart ? "^" : string.Empty)
                + "(?<side>" + Regex.Escape(left) + "|" + Regex.Escape(right) + ")"
                + (leftEnd ? "$" : string.Empty);
            rule = new MirrorNameRule(regex, left, right);
            return true;
        }

        private static bool TryParse(string source, out string literal, out bool atStart, out bool atEnd)
        {
            literal = null;
            atStart = atEnd = false;
            if (string.IsNullOrEmpty(source)) return false;
            int from = 0, to = source.Length;
            if (source[0] == '^') { atStart = true; from = 1; }
            if (to > from && source[to - 1] == '$' && !IsEscaped(source, to - 1)) { atEnd = true; to--; }
            var chars = new System.Text.StringBuilder(to - from);
            for (int i = from; i < to; i++)
            {
                char c = source[i];
                if (c == '\\')
                {
                    // エスケープできるのは記号だけ（\d などの文字の集合は置き換え先が決まらない）
                    if (i + 1 >= to || char.IsLetterOrDigit(source[i + 1])) return false;
                    chars.Append(source[++i]);
                }
                else if (".*+?()[]{}|^$".IndexOf(c) >= 0) return false;
                else chars.Append(c);
            }
            literal = chars.ToString();
            return literal.Length > 0;
        }

        private static bool IsEscaped(string s, int index)
        {
            int slashes = 0;
            for (int i = index - 1; i >= 0 && s[i] == '\\'; i--) slashes++;
            return slashes % 2 == 1;
        }
    }
}
