using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.PlayPreview.UI
{
    /// <summary>
    /// Play Mode プレビューのパネル（P2-PLAY。WP5b）: 設定（ウォームアップ、ループ、範囲、速度）、開始・停止、状態、スクラブ。
    /// 状態は <see cref="PlayPreviewService"/>（ドメインリロードを越える）から 0.2 秒ごとに読む。
    /// </summary>
    [DenAniExtension(PanelId, Order = 150)]
    public sealed class PlayPreviewPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.playPreview";

        /// <summary>パネルの設定（エディタのセッション中だけ保つ）。</summary>
        public static readonly PlayPreviewSettings Settings = new PlayPreviewSettings();

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Output;
        public string TitleKey => "features.panel.playPreview";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 150;
        public bool IsAvailable(EditSession session) => session != null;

        /// <summary>状態の表示名のキー（Idle は "features.playPreview.idle"）。</summary>
        public static string StateKey(PlayPreviewState state)
        {
            switch (state)
            {
                case PlayPreviewState.EnteringPlayMode: return "playPreview.state.entering";
                case PlayPreviewState.WarmingUp: return "playPreview.state.warmingUp";
                case PlayPreviewState.Playing: return "playPreview.state.playing";
                case PlayPreviewState.Stopping: return "playPreview.state.stopping";
                default: return "features.playPreview.idle";
            }
        }

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var s = Settings;
            root.Add(FeatureUi.Help(L10n.Get("features.playPreview.help")));
            root.Add(FeatureUi.Int("features.playPreview.warmup", s.WarmupFrames, v => s.WarmupFrames = Math.Max(0, v)));
            root.Add(FeatureUi.Toggle("features.playPreview.loop", s.Loop, v => s.Loop = v));
            root.Add(FeatureUi.Int("features.playPreview.rangeStart", s.RangeStart, v => s.RangeStart = Math.Max(0, v)));
            root.Add(FeatureUi.Int("features.playPreview.rangeEnd", s.RangeEnd, v => s.RangeEnd = v < 0 ? -1 : v));
            root.Add(FeatureUi.Float("features.playPreview.speed", s.Speed, v => s.Speed = Mathf.Clamp(v, 0.05f, 10f)));

            var state = new Label();
            var error = FeatureUi.Help(string.Empty, HelpBoxMessageType.Warning);
            var start = FeatureUi.Button("features.playPreview.start", () =>
            {
                if (!PlayPreviewService.Start(s.Clone()))
                {
                    var key = PlayPreviewService.Controller.LastError;
                    context?.Notify(L10n.Get(string.IsNullOrEmpty(key) ? "playPreview.noPlayer" : key));
                }
            });
            var stop = FeatureUi.Button("features.playPreview.stop", PlayPreviewService.Stop);
            root.Add(FeatureUi.Row(start, stop));
            root.Add(state);
            root.Add(error);

            var scrub = new Slider(L10n.Get("features.playPreview.scrub"), 0f, 1f) { tooltip = FeatureUi.TooltipOf("features.playPreview.scrub") };
            bool updating = false;
            scrub.RegisterValueChangedCallback(e =>
            {
                if (!updating) PlayPreviewService.Scrub(e.newValue);
            });
            scrub.RegisterCallback<PointerUpEvent>(_ => PlayPreviewService.EndScrub(), TrickleDown.TrickleDown);
            scrub.RegisterCallback<PointerCaptureOutEvent>(_ => PlayPreviewService.EndScrub(), TrickleDown.TrickleDown);
            root.Add(scrub);

            void Refresh()
            {
                var c = PlayPreviewService.Controller;
                var st = c.State;
                state.text = L10n.Get(StateKey(st)) + (st == PlayPreviewState.Playing ? $"  {c.CurrentTime:F2}s" : string.Empty);
                start.SetEnabled(st == PlayPreviewState.Idle);
                stop.SetEnabled(st != PlayPreviewState.Idle);
                bool hasError = !string.IsNullOrEmpty(c.LastError);
                error.text = hasError ? L10n.Get(c.LastError) : string.Empty;
                error.style.display = hasError ? DisplayStyle.Flex : DisplayStyle.None;
                bool playing = st == PlayPreviewState.Playing;
                scrub.SetEnabled(playing);
                if (playing)
                {
                    updating = true;
                    try
                    {
                        scrub.lowValue = c.RangeStartSeconds;
                        scrub.highValue = Math.Max(c.RangeStartSeconds + 0.001f, c.RangeEndSeconds);
                        if (!c.IsScrubbing) scrub.SetValueWithoutNotify(c.CurrentTime);
                    }
                    finally { updating = false; }
                }
            }
            root.schedule.Execute(Refresh).Every(200);
            Refresh();
            return root;
        }
    }
}
