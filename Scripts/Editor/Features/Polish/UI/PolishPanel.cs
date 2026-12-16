using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Polish.UI
{
    /// <summary>
    /// 「磨く」パネル（IM8。P2-POL-01〜05）: オーバーラップ / ドラッグ、ループ合わせ、滑らかに、ノイズの除去。
    /// 各セクションは「結果を確認」（ドキュメントを変えずに変化の大きさを表示）→「確定」（1 件の Undo）。UI_UX_PLAN の優先度では「詳細」。
    /// </summary>
    [DenAniExtension(PanelId, Order = 125)]
    public sealed class PolishPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.polish";
        public const int MaxPreviewRows = 30;

        public string Id => PanelId;
        public PanelCategory Category => PanelCategory.Refine;
        public string TitleKey => "features.panel.polish";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 125;
        public bool IsAvailable(EditSession session) => session != null;

        private static HashSet<TrackId> SelectedIds(EditSession session) =>
            new HashSet<TrackId>(session.Viewport.Selection.Tracks);

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            if (context?.Session == null) return root;
            root.Add(BuildOverlap(context));
            root.Add(BuildLoopFit(context));
            root.Add(BuildSmooth(context, PolishState.Smooth, "features.polish.smooth", "features.polish.smooth.sigma", false));
            root.Add(BuildSmooth(context, PolishState.Denoise, "features.polish.denoise", "features.polish.denoise.sigma", true));
            return root;
        }

        // ---- 共通: プレビューと確定 ----

        private static Foldout Section(string labelKey)
        {
            var f = new Foldout { text = L10n.Get(labelKey), value = false, tooltip = FeatureUi.TooltipOf(labelKey) };
            return f;
        }

        /// <summary>「結果を確認」「確定」とその表示。compute は現在のドキュメントから結果を作る。</summary>
        private static VisualElement PreviewAndApply(PanelContext context, Func<EditSession, PolishResult> compute)
        {
            var box = new VisualElement();
            var summary = new Label();
            var details = new VisualElement();
            PolishResult preview = null;
            long previewRevision = -1;

            PolishResult Compute()
            {
                var s = context.Session;
                if (s == null) return null;
                preview = compute(s);
                previewRevision = s.Document.Revision;
                return preview;
            }

            void Show(PolishResult r)
            {
                details.Clear();
                if (r == null) { summary.text = string.Empty; return; }
                if (!r.HasChanges)
                {
                    summary.text = L10n.Get(PolishCommon.NothingKey);
                }
                else
                {
                    summary.text = L10n.Format("features.polish.summary", r.Changes.Count, r.MaxDelta.ToString("0.###"), r.TotalKeysBefore, r.TotalKeysAfter);
                    int n = 0;
                    foreach (var c in r.Changes)
                    {
                        if (n++ >= MaxPreviewRows) { details.Add(new Label("...")); break; }
                        details.Add(new Label($"{c.Channel}: {c.KeysBefore} -> {c.KeysAfter}  ({c.MaxDelta:0.###})"));
                    }
                }
                foreach (var w in r.Warnings) details.Add(FeatureUi.Help(L10n.Get(w), HelpBoxMessageType.Warning));
                if (r.SkippedTracks > 0 && !r.Warnings.Contains(PolishCommon.LockedWarningKey))
                    details.Add(new Label(L10n.Format("features.polish.skipped", r.SkippedTracks)));
            }

            box.Add(FeatureUi.Row(
                FeatureUi.Button("features.polish.preview", () => Show(Compute())),
                FeatureUi.Button("features.polish.apply", () =>
                {
                    var s = context.Session;
                    if (s == null) return;
                    var r = preview != null && previewRevision == s.Document.Revision ? preview : Compute();
                    if (r == null) return;
                    var op = PolishCommon.BuildCommand(s.Document, r);
                    if (FeatureUi.Run(context, op)) context.Notify(L10n.Format("features.polish.summary", r.Changes.Count, r.MaxDelta.ToString("0.###"), r.TotalKeysBefore, r.TotalKeysAfter));
                    else context.Notify(L10n.Get(r.Warnings.Count > 0 ? r.Warnings[0] : PolishCommon.NothingKey));
                    preview = null;
                    Show(null);
                })));
            box.Add(summary);
            box.Add(details);
            return box;
        }

        private static void AddRange(VisualElement parent, PanelContext context, Func<bool> get, Action<bool> setUse, Func<int> start, Action<int> setStart, Func<int> end, Action<int> setEnd)
        {
            parent.Add(FeatureUi.Toggle("features.polish.useRange", get(), setUse));
            parent.Add(FeatureUi.Int("features.polish.rangeStart", start(), v => setStart(Math.Max(0, v))));
            parent.Add(FeatureUi.Int("features.polish.rangeEnd", end(), v => setEnd(Math.Max(0, v))));
        }

        // ---- オーバーラップ ----

        private static VisualElement BuildOverlap(PanelContext context)
        {
            var f = Section("features.polish.overlap");
            var s = PolishState.Overlap;
            if (s.EndFrame <= 0) s.EndFrame = context.Document.LengthFrames;
            f.Add(FeatureUi.Help(L10n.Get("features.polish.overlap.help")));
            var fields = new VisualElement();
            void Rebuild()
            {
                fields.Clear();
                fields.Add(FeatureUi.Float("features.polish.overlap.lag", s.LagFrames, v => s.LagFrames = Math.Max(0f, v)));
                fields.Add(FeatureUi.Float("features.polish.overlap.growth", s.LagGrowth, v => s.LagGrowth = Math.Max(0f, v)));
                fields.Add(FeatureUi.Float("features.polish.overlap.amount", s.Amount, v => s.Amount = Math.Max(0f, v)));
                fields.Add(FeatureUi.Float("features.polish.overlap.falloff", s.Falloff, v => s.Falloff = Math.Max(0f, v)));
                fields.Add(FeatureUi.Toggle("features.polish.overlap.simplify", s.Simplify, v => s.Simplify = v));
                AddRange(fields, context, () => s.UseRange, v => s.UseRange = v, () => s.StartFrame, v => s.StartFrame = v, () => s.EndFrame, v => s.EndFrame = v);
            }
            void Preset(OverlapSettings p)
            {
                s.LagFrames = p.LagFrames; s.LagGrowth = p.LagGrowth; s.Amount = p.Amount; s.Falloff = p.Falloff;
                Rebuild();
            }
            f.Add(FeatureUi.Row(
                FeatureUi.Button("features.polish.overlap.presetOverlap", () => Preset(OverlapSettings.Overlap())),
                FeatureUi.Button("features.polish.overlap.presetDrag", () => Preset(OverlapSettings.Drag()))));
            Rebuild();
            f.Add(fields);
            f.Add(PreviewAndApply(context, session =>
            {
                var c = s.Clone();
                c.TrackIds = SelectedIds(session);
                if (!c.UseRange) c.EndFrame = session.Document.LengthFrames;
                return OverlapOperation.Compute(session.Document, c, ReductionContext.FromAvatar(session.Avatar));
            }));
            return f;
        }

        // ---- ループ合わせ ----

        private static VisualElement BuildLoopFit(PanelContext context)
        {
            var f = Section("features.polish.loop");
            var s = PolishState.LoopFit;
            if (s.EndFrame <= 0) s.EndFrame = context.Document.LengthFrames;
            f.Add(FeatureUi.Help(L10n.Get("features.polish.loop.note")));
            var target = new EnumField(L10n.Get("features.polish.loop.target"), s.Target) { tooltip = FeatureUi.TooltipOf("features.polish.loop.target") };
            target.RegisterValueChangedCallback(e => s.Target = (LoopFitTarget)e.newValue);
            f.Add(target);
            f.Add(FeatureUi.Int("features.polish.loop.blend", s.BlendFrames, v => s.BlendFrames = Math.Max(0, v)));
            f.Add(FeatureUi.Toggle("features.polish.loop.velocity", s.MatchVelocity, v => s.MatchVelocity = v));
            f.Add(FeatureUi.Toggle("features.polish.selectedOnly", PolishState.SelectedOnly, v => PolishState.SelectedOnly = v));
            if (PolishState.LoopFitChannels != null && PolishState.LoopFitChannels.Count > 0)
            {
                var t = new Toggle(L10n.Format("features.polish.loop.channels", PolishState.LoopFitChannels.Count)) { value = true, tooltip = FeatureUi.TooltipOf("features.polish.loop.channels") };
                t.RegisterValueChangedCallback(e => { if (!e.newValue) PolishState.LoopFitChannels = null; });
                f.Add(t);
            }
            AddRange(f, context, () => s.UseRange, v => s.UseRange = v, () => s.StartFrame, v => s.StartFrame = v, () => s.EndFrame, v => s.EndFrame = v);
            f.Add(PreviewAndApply(context, session =>
            {
                var c = s.Clone();
                c.Channels = PolishState.LoopFitChannels;
                c.TrackIds = PolishState.SelectedOnly ? SelectedIds(session) : null;
                if (!c.UseRange) c.EndFrame = session.Document.LengthFrames;
                return LoopFitOperation.Compute(session.Document, c);
            }));
            return f;
        }

        // ---- 滑らかに、ノイズの除去 ----

        private static VisualElement BuildSmooth(PanelContext context, SmoothSettings s, string key, string sigmaKey, bool denoise)
        {
            var f = Section(key);
            if (s.RangeEndFrame <= 0) s.RangeEndFrame = context.Document.LengthFrames;
            f.Add(FeatureUi.Float(sigmaKey, s.SigmaFrames, v => s.SigmaFrames = Math.Max(0.1f, v)));
            if (denoise) f.Add(FeatureUi.Float("features.polish.denoise.threshold", s.NoiseThreshold * 100f, v => s.NoiseThreshold = Math.Max(0f, v) / 100f));
            f.Add(FeatureUi.Toggle("features.polish.protected", s.RespectProtected, v => s.RespectProtected = v));
            f.Add(FeatureUi.Toggle("features.polish.selectedOnly", PolishState.SelectedOnly, v => PolishState.SelectedOnly = v));
            AddRange(f, context, () => s.UseRange, v => s.UseRange = v, () => s.RangeStartFrame, v => s.RangeStartFrame = v, () => s.RangeEndFrame, v => s.RangeEndFrame = v);
            f.Add(PreviewAndApply(context, session =>
            {
                var c = s.Clone();
                c.TrackIds = PolishState.SelectedOnly ? SelectedIds(session) : null;
                return SmoothOperation.Compute(session.Document, c);
            }));
            return f;
        }
    }
}
