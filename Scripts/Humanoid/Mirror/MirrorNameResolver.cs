using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Mirror
{
    /// <summary>
    /// 左右の名前の規則。正規表現 <see cref="Pattern"/> は名前付きグループ <c>side</c> を持ち、
    /// その部分が <see cref="Left"/> なら <see cref="Right"/> に、<see cref="Right"/> なら <see cref="Left"/> に置き換える。
    /// </summary>
    [Serializable]
    public struct MirrorNameRule
    {
        [SerializeField] private string m_Pattern;
        [SerializeField] private string m_Left;
        [SerializeField] private string m_Right;

        public MirrorNameRule(string pattern, string left, string right)
        {
            m_Pattern = pattern;
            m_Left = left;
            m_Right = right;
        }

        /// <summary>正規表現（グループ side を含む）。</summary>
        public string Pattern => m_Pattern ?? string.Empty;
        /// <summary>左を表す文字列。</summary>
        public string Left => m_Left ?? string.Empty;
        /// <summary>右を表す文字列。</summary>
        public string Right => m_Right ?? string.Empty;

        public override string ToString() => $"{Pattern} ({Left}/{Right})";
    }

    /// <summary>
    /// Generic ボーンの左右の対応を名前の規則で決める（P1-POSE-13）。
    /// 規則は先頭から順に試し、最初に一致したものを使う。設定で規則を追加できる（<see cref="MirrorNameResolver(IEnumerable{MirrorNameRule}, bool)"/>）。
    /// </summary>
    public sealed class MirrorNameResolver
    {
        private const string Sep = @"[._\-\s]";

        /// <summary>
        /// 既定の規則: 末尾の <c>_L</c> / <c>.L</c> / <c>-L</c> / <c> L</c>（後ろに <c>.001</c> などの番号が付いてもよい）、
        /// 先頭の <c>L_</c> など、小文字の l / r、<c>Left</c> / <c>Right</c>（大文字・小文字の 3 通り）、<c>左</c> / <c>右</c>、
        /// 途中の <c>_L_</c>、番号が直に続く <c>_L01</c>、かっこの <c>(L)</c> / <c>[L]</c>、<c>HandL</c>、<c>LHand</c>、<c>Hidari</c> / <c>Migi</c>。
        /// 相手の名前のボーンが無ければ反転しない（自分自身になる）ので、一致しすぎても別のボーンには写らない。
        /// </summary>
        public static readonly IReadOnlyList<MirrorNameRule> DefaultRules = new[]
        {
            new MirrorNameRule("(?<=" + Sep + ")(?<side>[LR])(?=$|" + Sep + @"\d+$)", "L", "R"),
            new MirrorNameRule("(?<=" + Sep + ")(?<side>[lr])(?=$|" + Sep + @"\d+$)", "l", "r"),
            new MirrorNameRule("^(?<side>[LR])(?=" + Sep + ")", "L", "R"),
            new MirrorNameRule("^(?<side>[lr])(?=" + Sep + ")", "l", "r"),
            new MirrorNameRule("(?<side>Left|Right)", "Left", "Right"),
            new MirrorNameRule("(?<side>left|right)", "left", "right"),
            new MirrorNameRule("(?<side>LEFT|RIGHT)", "LEFT", "RIGHT"),
            new MirrorNameRule("(?<side>左|右)", "左", "右"),
            // ここから下は、上のどれにも当てはまらない名前向け
            new MirrorNameRule("(?<side>Hidari|Migi)", "Hidari", "Migi"),
            new MirrorNameRule("(?<side>hidari|migi)", "hidari", "migi"),
            new MirrorNameRule("(?<=" + Sep + ")(?<side>[LR])(?=" + Sep + @"|\d)", "L", "R"),
            new MirrorNameRule("(?<=" + Sep + ")(?<side>[lr])(?=" + Sep + @"|\d)", "l", "r"),
            new MirrorNameRule(@"(?<=[\(\[（])(?<side>[LR])(?=[\)\]）])", "L", "R"),
            new MirrorNameRule(@"(?<=[a-z])(?<side>[LR])(?=$|[._\-\s]?\d+$)", "L", "R"),
            new MirrorNameRule("^(?<side>[LR])(?=[A-Z][a-z])", "L", "R"),
        };

        private readonly List<(Regex regex, MirrorNameRule rule)> m_Rules = new List<(Regex, MirrorNameRule)>();
        private readonly List<string> m_Errors = new List<string>();

        /// <summary>既定の規則で作る。</summary>
        public MirrorNameResolver() : this(null, true) { }

        /// <summary>
        /// 規則を指定して作る。includeDefaults が true なら、指定した規則の後に既定の規則を足す。
        /// 不正な正規表現の規則は無視し、<see cref="Errors"/> に記録する。
        /// </summary>
        public MirrorNameResolver(IEnumerable<MirrorNameRule> rules, bool includeDefaults = true)
        {
            if (rules != null) foreach (var r in rules) AddRule(r);
            if (includeDefaults) foreach (var r in DefaultRules) AddRule(r);
        }

        /// <summary>規則の一覧（適用順）。</summary>
        public IEnumerable<MirrorNameRule> Rules
        {
            get { foreach (var r in m_Rules) yield return r.rule; }
        }

        /// <summary>無視した規則の理由。</summary>
        public IReadOnlyList<string> Errors => m_Errors;

        private void AddRule(MirrorNameRule rule)
        {
            if (string.IsNullOrEmpty(rule.Pattern) || string.IsNullOrEmpty(rule.Left) || string.IsNullOrEmpty(rule.Right) || rule.Left == rule.Right)
            {
                m_Errors.Add("Invalid rule: " + rule);
                return;
            }
            try
            {
                var regex = new Regex(rule.Pattern, RegexOptions.CultureInvariant);
                if (Array.IndexOf(regex.GetGroupNames(), "side") < 0)
                {
                    m_Errors.Add("Rule has no 'side' group: " + rule);
                    return;
                }
                m_Rules.Add((regex, rule));
            }
            catch (ArgumentException e)
            {
                m_Errors.Add($"Invalid pattern {rule}: {e.Message}");
            }
        }

        /// <summary>名前の左右の相手。対応が無ければ false（mirrored は name のまま）。</summary>
        public bool TryGetMirrorName(string name, out string mirrored, out BodySide side)
        {
            mirrored = name;
            side = BodySide.Center;
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var (regex, rule) in m_Rules)
            {
                var m = regex.Match(name);
                while (m.Success)
                {
                    var g = m.Groups["side"];
                    if (g.Success)
                    {
                        string replacement = null;
                        if (g.Value == rule.Left) { replacement = rule.Right; side = BodySide.Left; }
                        else if (g.Value == rule.Right) { replacement = rule.Left; side = BodySide.Right; }
                        if (replacement != null)
                        {
                            mirrored = name.Substring(0, g.Index) + replacement + name.Substring(g.Index + g.Length);
                            return true;
                        }
                    }
                    m = m.NextMatch();
                }
            }
            return false;
        }

        /// <summary>名前の左右の相手（無ければ name）。</summary>
        public string GetMirrorName(string name) => TryGetMirrorName(name, out var m, out _) ? m : name;

        /// <summary>名前が左右のどちらか（判定できなければ Center）。</summary>
        public BodySide GetSide(string name)
        {
            TryGetMirrorName(name, out _, out var side);
            return side;
        }

        /// <summary>パス（"/" 区切り）の各要素を反転する。</summary>
        public string GetMirrorPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path ?? string.Empty;
            var parts = path.Split('/');
            var sb = new StringBuilder(path.Length + 4);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(GetMirrorName(parts[i]));
            }
            return sb.ToString();
        }
    }
}
