using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Reduction.UI
{
    /// <summary>
    /// キー削減のパネル（P2-RED-01〜03。WP5b。設計書の「削減ダイアログ」の代わり）:
    /// 誤差の上限、保護範囲の扱い、除外、対象（選択したトラックだけ、時間の範囲）、プレビュー（削減前後のキー数）、実行（1 件の Undo）、
    /// 保護範囲（タグ denani.protected のマーカー）の一覧・追加・削除。
    /// </summary>
    [DenAniExtension(PanelId, Order = 120)]
    public sealed class ReductionPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.reduction";
        /// <summary>プレビューで表示するトラックの最大数。</summary>
        public const int MaxPreviewRows = 40;

        /// <summary>パネルの設定（エディタのセッション中だけ保つ）。</summary>
        public static readonly ReductionSettings Settings = new ReductionSettings();
        /// <summary>選択したトラックだけを対象にするか。</summary>
        public static bool SelectedOnly;

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Refine;
        public string TitleKey => "features.panel.reduction";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 120;
        public bool IsAvailable(EditSession session) => session != null;

        /// <summary>今のパネルの設定から、実行に使う設定を作る（選択だけなら TrackFilter を付ける）。</summary>
        public static ReductionSettings BuildSettings(EditSession session, ReductionSettings source, bool selectedOnly)
        {
            var s = (source ?? new ReductionSettings()).Clone();
            if (selectedOnly && session != null)
            {
                var selected = new HashSet<TrackId>(session.Viewport.Selection.Tracks);
                s.TrackFilter = t => selected.Contains(t.Id);
            }
            else s.TrackFilter = null;
            return s;
        }

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context?.Session;
            if (session == null) return root;
            var s = Settings;
            var doc = context.Document;

            // 誤差の上限
            root.Add(FeatureUi.Header("features.reduce.tolerance"));
            root.Add(FeatureUi.Float("features.reduce.rotation", s.RotationToleranceDegrees, v => s.RotationToleranceDegrees = Math.Max(0f, v)));
            root.Add(FeatureUi.Float("features.reduce.position", s.PositionToleranceRatio * 100f, v => s.PositionToleranceRatio = Math.Max(0f, v) / 100f));
            root.Add(FeatureUi.Float("features.reduce.scale", s.ScaleToleranceRatio * 100f, v => s.ScaleToleranceRatio = Math.Max(0f, v) / 100f));
            root.Add(FeatureUi.Float("features.reduce.blendShape", s.BlendShapeTolerance, v => s.BlendShapeTolerance = Math.Max(0f, v)));
            root.Add(FeatureUi.Float("features.reduce.generic", s.GenericTolerance, v => s.GenericTolerance = Math.Max(0f, v)));

            // 保護範囲と除外
            var protectedMode = new EnumField(L10n.Get("features.reduce.protectedMode"), s.ProtectedMode) { tooltip = FeatureUi.TooltipOf("features.reduce.protectedMode") };
            protectedMode.RegisterValueChangedCallback(e => s.ProtectedMode = (ProtectedRangeMode)e.newValue);
            root.Add(protectedMode);
            root.Add(FeatureUi.Float("features.reduce.highPrecisionFactor", s.HighPrecisionFactor, v => s.HighPrecisionFactor = Math.Max(0f, v)));
            root.Add(FeatureUi.Header("features.reduce.exclude"));
            root.Add(FeatureUi.Row(
                FeatureUi.Toggle("features.reduce.excludeEyes", s.ExcludeEyes, v => s.ExcludeEyes = v),
                FeatureUi.Toggle("features.reduce.excludeJaw", s.ExcludeJaw, v => s.ExcludeJaw = v),
                FeatureUi.Toggle("features.reduce.excludeBlendShapes", s.ExcludeBlendShapes, v => s.ExcludeBlendShapes = v)));

            // 対象
            root.Add(FeatureUi.Header("features.reduce.target"));
            root.Add(FeatureUi.Toggle("features.reduce.selectedOnly", SelectedOnly, v => SelectedOnly = v));
            root.Add(FeatureUi.Toggle("features.reduce.useRange", s.UseTimeRange, v => s.UseTimeRange = v));
            root.Add(FeatureUi.Int("features.reduce.rangeStart", FeatureUi.TimeToFrame(doc, s.RangeStart),
                v => s.RangeStart = FeatureUi.FrameToTime(context.Document, Math.Max(0, v))));
            root.Add(FeatureUi.Int("features.reduce.rangeEnd", s.UseTimeRange ? FeatureUi.TimeToFrame(doc, s.RangeEnd) : doc.LengthFrames,
                v => s.RangeEnd = FeatureUi.FrameToTime(context.Document, Math.Max(0, v))));

            // プレビューと実行
            var summary = new Label();
            var details = new VisualElement();
            ReductionResult preview = null;
            long previewRevision = -1;
            ReductionResult Compute()
            {
                var current = context.Session;
                if (current == null) return null;
                var settings = BuildSettings(current, s, SelectedOnly);
                if (!settings.UseTimeRange) settings.RangeEnd = current.Document.LengthSeconds;
                preview = ReduceOperation.Preview(current.Document, settings, ReductionContext.FromAvatar(current.Avatar));
                previewRevision = current.Document.Revision;
                return preview;
            }
            void ShowPreview(ReductionResult r)
            {
                details.Clear();
                if (r == null)
                {
                    summary.text = string.Empty;
                    return;
                }
                summary.text = L10n.Format("reduce.summary", r.TotalKeysBefore, r.TotalKeysAfter, r.RemovedRatio);
                int n = 0;
                foreach (var t in r.ChangedTracks)
                {
                    if (n++ >= MaxPreviewRows)
                    {
                        details.Add(new Label("..."));
                        break;
                    }
                    details.Add(new Label($"{t.Channel}: {t.KeysBefore} -> {t.KeysAfter}"));
                }
            }
            root.Add(FeatureUi.Row(
                FeatureUi.Button("features.reduce.preview", () => ShowPreview(Compute())),
                FeatureUi.Button("features.reduce.run", () =>
                {
                    var current = context.Session;
                    if (current == null) return;
                    // プレビューの後に変更があれば計算し直す
                    var r = preview != null && previewRevision == current.Document.Revision ? preview : Compute();
                    if (r == null) return;
                    var result = ReduceOperation.BuildCommand(current.Document, r);
                    if (FeatureUi.Run(context, result)) context.Notify(L10n.Format("reduce.summary", r.TotalKeysBefore, r.TotalKeysAfter, r.RemovedRatio));
                    else if (result.Success) context.Notify(L10n.Get("features.reduce.nothing"));
                    preview = null;
                    ShowPreview(null);
                })));
            root.Add(summary);
            root.Add(details);

            // 保護範囲
            root.Add(FeatureUi.Header("features.reduce.protectedRanges"));
            var markers = new VisualElement();
            root.Add(markers);
            void RefreshMarkers()
            {
                markers.Clear();
                var d = context.Document;
                if (d == null) return;
                var list = ProtectedRanges.List(d);
                if (list.Count == 0) markers.Add(new Label(L10n.Get("features.reduce.noProtected")));
                foreach (var m in list)
                {
                    var marker = m;
                    string tracks = marker.AppliesToAllTracks ? L10n.Get("features.reduce.allTracks") : marker.TrackIds.Count.ToString();
                    var label = new Label($"{FeatureUi.TimeToFrame(d, marker.StartTime)} - {FeatureUi.TimeToFrame(d, marker.EndTime)}  ({tracks})");
                    label.style.flexGrow = 1;
                    markers.Add(FeatureUi.Row(label, FeatureUi.Button("features.reduce.removeProtected",
                        () => FeatureUi.Run(context, ProtectedRanges.Remove(context.Document, marker.Id)))));
                }
            }
            var addStart = new IntegerField(L10n.Get("features.reduce.rangeStart")) { value = 0, tooltip = FeatureUi.TooltipOf("features.reduce.addProtected.start") };
            var addEnd = new IntegerField(L10n.Get("features.reduce.rangeEnd")) { value = doc.LengthFrames, tooltip = FeatureUi.TooltipOf("features.reduce.addProtected.end") };
            var addSelected = new Toggle(L10n.Get("features.reduce.selectedOnly")) { tooltip = FeatureUi.TooltipOf("features.reduce.addProtected.selectedOnly") };
            root.Add(addStart);
            root.Add(addEnd);
            root.Add(addSelected);
            root.Add(FeatureUi.Button("features.reduce.addProtected", () =>
            {
                var current = context.Session;
                if (current == null) return;
                var d = current.Document;
                IEnumerable<TrackId> ids = addSelected.value ? new List<TrackId>(current.Viewport.Selection.Tracks) : null;
                FeatureUi.Run(context, ProtectedRanges.Add(d, FeatureUi.FrameToTime(d, addStart.value), FeatureUi.FrameToTime(d, addEnd.value), ids));
            }));
            context.Changed += change =>
            {
                if ((change & (PanelChange.Document | PanelChange.History)) != 0) RefreshMarkers();
            };
            RefreshMarkers();
            return root;
        }
    }
}
