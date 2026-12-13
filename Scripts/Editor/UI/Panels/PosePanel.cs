using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// ポーズのパネル（P1-POSE-01〜04、12、13）: 部位ごとの Muscle のスライダー、指の一括操作、部位のボタン
    /// （0 に戻す、反対側から反転コピー、トラックの選択）、ポーズの左右反転・コピー・貼り付け、キー範囲の左右反転。
    /// スライダーの操作は Interaction 層 → 離したら確定（オートキーならキー、OFF なら仮ポーズ）。
    /// </summary>
    [DenAniExtension("denani.panel.pose", Order = 0)]
    public sealed class PosePanel : IPanelProvider
    {
        public const string PanelId = "denani.panel.pose";
        private static readonly HumanPart[] s_Parts =
        {
            HumanPart.Body, HumanPart.Head, HumanPart.LeftArm, HumanPart.RightArm,
            HumanPart.LeftLeg, HumanPart.RightLeg, HumanPart.LeftFingers, HumanPart.RightFingers,
        };

        public string Id => PanelId;
        public string TitleKey => "ui.panel.pose";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 0;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsHumanoid;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            if (session == null) return root;

            // ポーズ全体
            root.Add(PanelUtil.Row(
                new Button(() => context.Report(MirrorOperation.MirrorCurrentFrame(session, context.AutoKey))) { text = UiText.Get("ui.pose.mirrorPose") },
                new Button(() => PastePoseOperation.Copy(session)) { text = UiText.Get("ui.pose.copy") },
                new Button(() => context.Report(PastePoseOperation.Paste(session, context.AutoKey))) { text = UiText.Get("ui.pose.paste") }));

            // キー範囲の左右反転
            var start = new IntegerField(UiText.Get("ui.pose.rangeStart")) { value = 0 };
            var end = new IntegerField(UiText.Get("ui.pose.rangeEnd")) { value = session.Document.LengthFrames };
            start.style.width = 140;
            end.style.width = 140;
            root.Add(PanelUtil.Row(start, end,
                new Button(() => context.Report(MirrorOperation.MirrorRange(session, start.value, end.value))) { text = UiText.Get("ui.pose.mirrorRange") }));

            // 指の一括操作
            root.Add(PanelUtil.Header(UiText.Get("ui.pose.fingers")));
            root.Add(FingerSlider(context, "ui.pose.fingers.curlLeft", HumanPart.LeftFingers, "Stretched"));
            root.Add(FingerSlider(context, "ui.pose.fingers.curlRight", HumanPart.RightFingers, "Stretched"));
            root.Add(FingerSlider(context, "ui.pose.fingers.spreadLeft", HumanPart.LeftFingers, "Spread"));
            root.Add(FingerSlider(context, "ui.pose.fingers.spreadRight", HumanPart.RightFingers, "Spread"));

            // 部位ごと
            foreach (var part in s_Parts) root.Add(PartFoldout(context, part));
            return root;
        }

        /// <summary>部位の Muscle のうち、クリップ名に nameContains を含むもの。</summary>
        public static List<int> FindMuscles(HumanPart part, string nameContains)
        {
            var list = new List<int>();
            foreach (int m in MuscleMap.GetMusclesOfPart(part))
                if (MuscleMap.GetClipName(m).Contains(nameContains)) list.Add(m);
            return list;
        }

        private static VisualElement FingerSlider(PanelContext context, string key, HumanPart part, string nameContains)
        {
            var muscles = FindMuscles(part, nameContains);
            var slider = new Slider(UiText.Get(key), -1f, 1f) { showInputField = true };
            PanelUtil.BindSlider(context, slider,
                () =>
                {
                    if (muscles.Count == 0) return 0f;
                    float sum = 0f;
                    foreach (int m in muscles) sum += PanelUtil.CurrentValue(context, ChannelId.Muscle(m));
                    return sum / muscles.Count;
                },
                v =>
                {
                    var values = new List<KeyValuePair<ChannelId, float>>();
                    foreach (int m in muscles) values.Add(new KeyValuePair<ChannelId, float>(ChannelId.Muscle(m), v));
                    return values;
                });
            return slider;
        }

        private static VisualElement PartFoldout(PanelContext context, HumanPart part)
        {
            var foldout = new Foldout { text = part.ToString(), value = false };
            var session = context.Session;
            var muscles = MuscleMap.GetMusclesOfPart(part);

            var buttons = PanelUtil.Row(
                new Button(() =>
                {
                    var values = new List<KeyValuePair<ChannelId, float>>();
                    foreach (int m in muscles) values.Add(new KeyValuePair<ChannelId, float>(ChannelId.Muscle(m), 0f));
                    PanelUtil.SetAndCommit(context, values);
                }) { text = UiText.Get("ui.pose.resetPart") },
                new Button(() =>
                {
                    var tracks = new List<TrackId>();
                    foreach (int m in muscles)
                        if (session.Document.TryGetTrackByChannel(ChannelId.Muscle(m), out var t)) tracks.Add(t.Id);
                    session.Viewport.Selection.SetTracks(tracks);
                }) { text = UiText.Get("ui.pose.selectTracks") });
            var mirror = MuscleMap.GetMirrorPart(part);
            if (mirror != part)
            {
                buttons.Add(new Button(() => context.Report(MirrorOperation.MirrorPaste(session, mirror, context.AutoKey)))
                {
                    text = UiText.Get("ui.pose.mirrorFrom"),
                });
            }
            foldout.Add(buttons);

            // スライダーは開いたときに作る（95 本を一度に作らない）
            bool built = false;
            void Build()
            {
                if (built) return;
                built = true;
                foreach (int m in muscles)
                {
                    var ch = ChannelId.Muscle(m);
                    var slider = new Slider(MuscleMap.GetClipName(m), -1f, 1f) { showInputField = true };
                    slider.labelElement.style.minWidth = 150;
                    PanelUtil.BindSlider(context, slider, () => PanelUtil.CurrentValue(context, ch), v => PanelUtil.Single(ch, v));
                    foldout.Add(slider);
                }
            }
            foldout.RegisterValueChangedCallback(e =>
            {
                if (e.target == foldout && e.newValue) Build();
            });
            return foldout;
        }
    }
}
