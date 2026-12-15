using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.FootIk.UI
{
    /// <summary>
    /// FootIk（IK ゴールの生成。P2-FIK-01〜03。WP5b）の設定パネル: 生成のモード（しない / 保存時に自動 / 手動）、手のゴール、
    /// 手動のときの「今すぐ再生成」と「古くなっている」表示。設定はドキュメントの拡張（<see cref="FootIkSettingsExtension"/>）。
    /// </summary>
    [DenAniExtension(PanelId, Order = 110)]
    public sealed class FootIkPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.footIk";

        private static FootIkStaleTracker s_Tracker;
        private static EditSession s_TrackerSession;

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Refine;
        public string TitleKey => "features.panel.footIk";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 110;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsHumanoid;

        /// <summary>セッションの「古い」の追跡（パネルを作り直しても保つ。セッションが変わったら作り直す）。</summary>
        public static FootIkStaleTracker GetTracker(EditSession session)
        {
            if (session == null) return null;
            if (s_Tracker == null || !ReferenceEquals(s_TrackerSession, session))
            {
                s_Tracker?.Dispose();
                s_Tracker = new FootIkStaleTracker(session);
                s_TrackerSession = session;
            }
            return s_Tracker;
        }

        /// <summary>今のモード（拡張が無ければ Off = 生成しない）。</summary>
        public static FootIkGenerationMode CurrentMode(Model.Document.IReadOnlyClipDocument document) =>
            FootIkOperations.GetSettings(document)?.Mode ?? FootIkGenerationMode.Off;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context?.Session;
            if (session == null) return root;
            if (session.Avatar == null || !session.Avatar.IsHumanoid)
            {
                root.Add(FeatureUi.Help(L10n.Get("op.notHumanoid"), HelpBoxMessageType.Warning));
                return root;
            }
            root.Add(FeatureUi.Help(L10n.Get("features.footIk.help")));

            var settings = FootIkOperations.GetSettings(context.Document);
            var mode = new EnumField(L10n.Get("features.footIk.mode"), settings?.Mode ?? FootIkGenerationMode.Off) { tooltip = FeatureUi.TooltipOf("features.footIk.mode") };
            var hands = new Toggle(L10n.Get("features.footIk.includeHands")) { value = settings?.IncludeHands ?? false, tooltip = FeatureUi.TooltipOf("features.footIk.includeHands") };
            void Apply() =>
                FeatureUi.Run(context, FootIkOperations.SetSettings(context.Document, new FootIkSettingsExtension((FootIkGenerationMode)mode.value, hands.value)));
            mode.RegisterValueChangedCallback(_ => Apply());
            hands.RegisterValueChangedCallback(_ => Apply());
            root.Add(mode);
            root.Add(hands);

            var manual = new VisualElement();
            var stale = FeatureUi.Help(L10n.Get("footik.stale"), HelpBoxMessageType.Warning);
            manual.Add(stale);
            var tracker = GetTracker(session);
            manual.Add(FeatureUi.Button("features.footIk.bake", () =>
            {
                var s = context.Session;
                if (s == null) return;
                var result = FootIkOperations.Bake(s);
                if (result.Success) GetTracker(s)?.MarkFresh();
                FeatureUi.Report(context, result);
                context.RequestSample();
            }));
            root.Add(manual);

            void Refresh()
            {
                var current = FootIkOperations.GetSettings(context.Document);
                mode.SetValueWithoutNotify(current?.Mode ?? FootIkGenerationMode.Off);
                hands.SetValueWithoutNotify(current?.IncludeHands ?? false);
                bool isManual = (current?.Mode ?? FootIkGenerationMode.Off) == FootIkGenerationMode.Manual;
                manual.style.display = isManual ? DisplayStyle.Flex : DisplayStyle.None;
                stale.style.display = isManual && tracker != null && tracker.IsStale ? DisplayStyle.Flex : DisplayStyle.None;
            }
            Action onStale = Refresh;
            if (tracker != null)
            {
                tracker.StaleChanged += onStale;
                context.RegisterCleanup(() => tracker.StaleChanged -= onStale);
            }
            context.Changed += change =>
            {
                if ((change & (PanelChange.Document | PanelChange.History)) != 0) Refresh();
            };
            Refresh();
            return root;
        }
    }
}
