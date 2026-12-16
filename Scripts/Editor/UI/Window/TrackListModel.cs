using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>トラックリストの行の種類。</summary>
    public enum TrackRowKind
    {
        /// <summary>グループの見出し（畳むとメンバーのキーをまとめて表示）。</summary>
        Group = 0,
        /// <summary>1 つのトラック。</summary>
        Track = 1,
        /// <summary>まとめ行（先頭。表示しているすべてのトラックのキーをまとめる。列ごとのドラッグでポーズの列を動かす）。</summary>
        Summary = 2,
    }

    /// <summary>トラックリストの行。</summary>
    public sealed class TrackRow
    {
        public TrackRowKind Kind;
        /// <summary>表示名。</summary>
        public string Title;
        /// <summary>グループの鍵（Group の行と、そのメンバーの Track の行）。</summary>
        public string GroupKey;
        /// <summary>Track の行のトラック。</summary>
        public TrackId Track;
        /// <summary>この行が表すトラック（Summary は表示しているトラック全部、Group ならメンバー全部、Track なら自分だけ）。</summary>
        public readonly List<TrackId> Members = new List<TrackId>();
        /// <summary>Group の行が展開されているか。</summary>
        public bool Expanded;
        /// <summary>字下げ（0 = グループ、1 = メンバー）。</summary>
        public int Depth;
        /// <summary>拡張の表示（無ければ null）。</summary>
        public TrackRowStyle Style;
        public bool Locked;
        public bool Passthrough;

        public override string ToString() => $"{Kind} {Title} ({Members.Count})";
    }

    /// <summary>
    /// トラックリストの行を作る（P1-UI-02）。グループ分け:
    /// Humanoid の Muscle は部位ごと、Root と IK ゴールはそれぞれ 1 つ、Transform と BlendShape などはパスごと。
    /// <see cref="ITrackPresenter"/> が GroupName を返すと、そのグループにまとめる。
    /// 絞り込みは <see cref="ViewFilter"/>（検索文字列、Humanoid / Generic、選択中のみ）と「キーのあるトラックのみ」。
    /// </summary>
    public sealed class TrackListModel
    {
        private readonly HashSet<string> m_Collapsed = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> m_KnownGroups = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<TrackRow> m_Rows = new List<TrackRow>();

        /// <summary>新しいグループを畳んだ状態で出すか。</summary>
        public bool CollapseNewGroups { get; set; } = true;
        /// <summary>キーのあるトラックだけを出すか。</summary>
        public bool OnlyKeyed { get; set; }
        /// <summary>先頭にまとめ行（<see cref="TrackRowKind.Summary"/>）を出すか（タイムラインは true にする）。</summary>
        public bool ShowSummary { get; set; }

        /// <summary>まとめ行の鍵。</summary>
        public const string SummaryKey = "summary";

        public IReadOnlyList<TrackRow> Rows => m_Rows;

        /// <summary>グループを開閉する。</summary>
        public void Toggle(string groupKey)
        {
            if (string.IsNullOrEmpty(groupKey)) return;
            if (!m_Collapsed.Remove(groupKey)) m_Collapsed.Add(groupKey);
        }

        public bool IsExpanded(string groupKey) => !m_Collapsed.Contains(groupKey);

        /// <summary>
        /// すべてのグループ（これから出てくるものも）を開くか畳む（作業モードの既定。ブロッキングは畳む、仕上げは開く）。
        /// </summary>
        public void SetAllExpanded(bool expanded)
        {
            CollapseNewGroups = !expanded;
            m_Collapsed.Clear();
            if (!expanded) foreach (var g in m_KnownGroups) m_Collapsed.Add(g);
        }

        public void SetExpanded(string groupKey, bool expanded)
        {
            m_KnownGroups.Add(groupKey);
            if (expanded) m_Collapsed.Remove(groupKey);
            else m_Collapsed.Add(groupKey);
        }

        /// <summary>行を作り直す。</summary>
        public void Rebuild(IReadOnlyClipDocument document, ViewFilter filter = null, SelectionState selection = null)
        {
            m_Rows.Clear();
            if (document == null) return;
            var groups = new List<(string key, string title, int order, List<IReadOnlyTrack> tracks, TrackGroup group)>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var track in document.Tracks)
            {
                if (filter != null && !filter.Matches(track, selection)) continue;
                if (OnlyKeyed && track.Curve.Count == 0) continue;
                var docGroup = document.GetGroupOf(track.Id);
                var presenter = UiRegistry.FindTrackPresenter(track, docGroup);
                TrackRowStyle style = null;
                if (presenter != null)
                {
                    try { style = presenter.GetStyle(track, docGroup); }
                    catch (Exception e) { Debug.LogException(e); }
                }
                string key, title;
                int order;
                if (style != null && !string.IsNullOrEmpty(style.GroupName))
                {
                    key = "ext:" + style.GroupName;
                    title = style.GroupName;
                    order = 50;
                }
                else Classify(track.Channel, out key, out title, out order);
                if (!index.TryGetValue(key, out int gi))
                {
                    gi = groups.Count;
                    index[key] = gi;
                    groups.Add((key, title, order, new List<IReadOnlyTrack>(), docGroup));
                }
                groups[gi].tracks.Add(track);
            }
            groups.Sort((a, b) =>
            {
                int c = a.order.CompareTo(b.order);
                return c != 0 ? c : string.CompareOrdinal(a.title, b.title);
            });

            if (ShowSummary && groups.Count > 0)
            {
                var summary = new TrackRow
                {
                    Kind = TrackRowKind.Summary,
                    Title = SummaryTitle,
                    GroupKey = SummaryKey,
                    Expanded = true,
                    Depth = 0,
                };
                foreach (var g in groups)
                    foreach (var t in g.tracks)
                        if (!t.Passthrough) summary.Members.Add(t.Id);
                if (summary.Members.Count > 0) m_Rows.Add(summary);
            }

            foreach (var g in groups)
            {
                if (m_KnownGroups.Add(g.key) && CollapseNewGroups) m_Collapsed.Add(g.key);
                var header = new TrackRow
                {
                    Kind = TrackRowKind.Group,
                    Title = g.title,
                    GroupKey = g.key,
                    Expanded = IsExpanded(g.key),
                    Depth = 0,
                };
                foreach (var t in g.tracks) header.Members.Add(t.Id);
                m_Rows.Add(header);
                if (!header.Expanded) continue;
                foreach (var t in g.tracks)
                {
                    var row = new TrackRow
                    {
                        Kind = TrackRowKind.Track,
                        Title = GetTrackTitle(t.Channel),
                        GroupKey = g.key,
                        Track = t.Id,
                        Depth = 1,
                        Locked = t.Locked,
                        Passthrough = t.Passthrough,
                    };
                    row.Members.Add(t.Id);
                    var presenter = UiRegistry.FindTrackPresenter(t, document.GetGroupOf(t.Id));
                    if (presenter != null)
                    {
                        try { row.Style = presenter.GetStyle(t, document.GetGroupOf(t.Id)); }
                        catch (Exception e) { Debug.LogException(e); }
                        if (row.Style != null && !string.IsNullOrEmpty(row.Style.DisplayName)) row.Title = row.Style.DisplayName;
                    }
                    m_Rows.Add(row);
                }
            }
        }

        /// <summary>まとめ行の表示名。</summary>
        public static string SummaryTitle => UiText.Get("ui.timeline.summary");

        /// <summary>チャンネルの表示名。</summary>
        public static string GetTrackTitle(ChannelId channel)
        {
            if (EditLayerTargets.IsWeightChannel(channel)) return UiText.Get("ui.timeline.layer.weightTrack");
            switch (channel.Kind)
            {
                case ChannelKind.Muscle: return HumanoidChannelNaming.GetMuscleClipName(channel.Index);
                case ChannelKind.Root: return HumanoidChannelNaming.GetRootPropertyName(channel.Component);
                case ChannelKind.IkGoal: return HumanoidChannelNaming.GetIkGoalPropertyName(channel.IkGoalIndex, channel.Component);
                case ChannelKind.Binding:
                {
                    var b = channel.Binding;
                    if (b.IsBlendShape) return b.PropertyName.Substring("blendShape.".Length);
                    return b.PropertyName;
                }
                default: return channel.ToString();
            }
        }

        /// <summary>チャンネルの既定のグループ（鍵、表示名、並び順）。</summary>
        public static void Classify(ChannelId channel, out string key, out string title, out int order)
        {
            if (EditLayerTargets.IsWeightChannel(channel))
            {
                key = "layer:weight"; title = UiText.Get("ui.timeline.layer.weightGroup"); order = -1;
                return;
            }
            switch (channel.Kind)
            {
                case ChannelKind.Root:
                    key = "h:root"; title = "Root"; order = 0;
                    return;
                case ChannelKind.Muscle:
                {
                    var part = MuscleMap.GetPart(channel.Index);
                    key = "h:" + part; title = part.ToString(); order = 1 + (int)part;
                    return;
                }
                case ChannelKind.IkGoal:
                    key = "h:ik"; title = "IK Goals"; order = 15;
                    return;
                case ChannelKind.Binding:
                {
                    var b = channel.Binding;
                    string path = string.IsNullOrEmpty(b.Path) ? "(root)" : b.Path;
                    if (b.IsBlendShape) { key = "bs:" + b.Path; title = "BlendShape: " + path; order = 30; return; }
                    if (b.IsTransform) { key = "tr:" + b.Path; title = path; order = 20; return; }
                    key = "o:" + b.Path + "|" + b.TypeFullName;
                    title = path + " (" + ShortType(b.TypeFullName) + ")";
                    order = 40;
                    return;
                }
                default:
                    key = "other"; title = "Other"; order = 90;
                    return;
            }
        }

        private static string ShortType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return "?";
            int dot = fullName.LastIndexOf('.');
            return dot >= 0 ? fullName.Substring(dot + 1) : fullName;
        }
    }
}
