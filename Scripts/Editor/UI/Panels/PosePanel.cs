using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// ポーズのパネル（P1-POSE-01〜04、09〜13。UI_UX_PLAN.md §4.7）。上から:
    /// <list type="number">
    /// <item>全身図（<see cref="BodyMapView"/>）: 点のクリックでボーンを選ぶ（Scene とタイムラインに連動）</item>
    /// <item>選んだボーン: そのボーンの Muscle のスライダーを自動で出す（Hips は「Scene で」の案内）</item>
    /// <item>よく使う操作: 左右反転、コピー、ペースト、部位をリセット、反対側へ反転コピー。その下に中割りのスライダー</item>
    /// <item>指: 左右の握りと開き、プリセット（<see cref="FingerPresets"/>）</item>
    /// <item>詳細（折りたたみ、既定で閉じる）: 部位ごとの全 Muscle、キー範囲の左右反転</item>
    /// </list>
    /// スライダーの操作は Interaction 層 → 離したら確定（オートキーならキー、OFF なら仮ポーズ）。
    /// </summary>
    [DenAniExtension("denani.panel.pose", Order = 0)]
    public sealed class PosePanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.pose";
        /// <summary>選んだボーンのスライダーの入れ物の名前（テスト用）。</summary>
        public const string SelectedBoneContainerName = "pose-selected-bone";
        /// <summary>中割りのスライダーの名前（テスト用）。</summary>
        public const string InbetweenSliderName = "pose-inbetween";
        /// <summary>接地のボタンの行と各ボタンの名前。</summary>
        public const string GroundRowName = "pose-ground";
        public const string PlantLeftButtonName = "pose-plant-left";
        public const string PlantRightButtonName = "pose-plant-right";
        public const string GroundBodyButtonName = "pose-ground-body";
        /// <summary>選んだボーンのスライダーを出すボーンの数の上限。</summary>
        public const int MaxSelectedBones = 4;

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Create;
        public string TitleKey => "ui.panel.pose";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 0;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsHumanoid;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            if (session == null) return root;

            // 1. 全身図
            root.Add(new BodyMapView(context));

            // 2. 選んだボーン
            root.Add(PanelUtil.Header(UiText.Get("ui.pose.selected")));
            var selected = new VisualElement { name = SelectedBoneContainerName };
            root.Add(selected);
            string builtFor = null;
            void RebuildSelected()
            {
                string key = string.Join(",", BodyMapSelection.GetSelected(session));
                if (key == builtFor) return;
                builtFor = key;
                BuildSelectedBone(context, selected);
            }
            RebuildSelected();

            // 3. よく使う操作
            root.Add(PanelUtil.Header(UiText.Get("ui.pose.common")));
            var resetPart = PanelUtil.MakeButton(UiText.Get("ui.pose.resetSelectedPart"), UiText.Get("ui.pose.resetSelectedPart.tooltip"), () => ResetSelectedParts(context));
            var mirrorTo = PanelUtil.MakeButton(UiText.Get("ui.pose.mirrorToOther"), UiText.Get("ui.pose.mirrorToOther.tooltip"), () => MirrorSelectedPartsToOtherSide(context));
            root.Add(PanelUtil.Row(
                PanelUtil.MakeButton(UiText.Get("ui.pose.mirrorPose"), UiText.Get("ui.pose.mirrorPose.tooltip"),
                    () => { context.Report(MirrorOperation.MirrorCurrentFrame(session, context.AutoKey)); context.RequestSample(); }),
                PanelUtil.MakeButton(UiText.Get("ui.pose.copy"), UiText.Get("ui.pose.copy.tooltip"), () => PastePoseOperation.Copy(session)),
                PanelUtil.MakeButton(UiText.Get("ui.pose.paste"), UiText.Get("ui.pose.paste.tooltip"),
                    () => { context.Report(PastePoseOperation.Paste(session, context.AutoKey)); context.RequestSample(); }),
                resetPart,
                mirrorTo));

            // 接地（Humanoid だけ。地面はアバターのルートの高さ）
            var plantLeft = PanelUtil.MakeButton(UiText.Get("ui.pose.plantLeft"), UiText.Get("ui.pose.plantLeft.tooltip"),
                () => EditActions.PlantFoot(session, context.Runtime, GroundFoot.Left));
            plantLeft.name = PlantLeftButtonName;
            var plantRight = PanelUtil.MakeButton(UiText.Get("ui.pose.plantRight"), UiText.Get("ui.pose.plantRight.tooltip"),
                () => EditActions.PlantFoot(session, context.Runtime, GroundFoot.Right));
            plantRight.name = PlantRightButtonName;
            var groundBody = PanelUtil.MakeButton(UiText.Get("ui.pose.groundBody"), UiText.Get("ui.pose.groundBody.tooltip"),
                () => EditActions.GroundBody(session, context.Runtime));
            groundBody.name = GroundBodyButtonName;
            var groundRow = PanelUtil.Row(plantLeft, plantRight, groundBody);
            groundRow.name = GroundRowName;
            groundRow.style.display = PoseChannelSets.IsHumanoid(session) ? DisplayStyle.Flex : DisplayStyle.None;
            root.Add(groundRow);
            void UpdateCommon()
            {
                var parts = BodyMapSelection.GetSelectedParts(session);
                resetPart.SetEnabled(parts.Count > 0);
                bool sided = false;
                foreach (var p in parts) if (MuscleMap.GetMirrorPart(p) != p) sided = true;
                mirrorTo.SetEnabled(sided);
            }
            UpdateCommon();

            var inbetween = InbetweenSection(context, out var refreshInbetween);
            root.Add(inbetween);

            context.Changed += change =>
            {
                if ((change & (PanelChange.Selection | PanelChange.Document)) != 0)
                {
                    RebuildSelected();
                    UpdateCommon();
                }
                if ((change & (PanelChange.Selection | PanelChange.Document | PanelChange.Time | PanelChange.WorkMode)) != 0) refreshInbetween();
            };

            // 4. 指
            root.Add(PanelUtil.Header(UiText.Get("ui.pose.fingers")));
            root.Add(FingerSlider(context, "ui.pose.fingers.curlLeft", HumanPart.LeftFingers, "Stretched"));
            root.Add(FingerSlider(context, "ui.pose.fingers.curlRight", HumanPart.RightFingers, "Stretched"));
            root.Add(FingerSlider(context, "ui.pose.fingers.spreadLeft", HumanPart.LeftFingers, "Spread"));
            root.Add(FingerSlider(context, "ui.pose.fingers.spreadRight", HumanPart.RightFingers, "Spread"));
            root.Add(PresetRow(context, left: true));
            root.Add(PresetRow(context, left: false));

            // 5. 詳細
            var details = new Foldout { text = UiText.Get("ui.pose.details"), value = false, name = "pose-details" };
            foreach (var part in BodyMapLayout.Parts) details.Add(PartFoldout(context, part));
            var start = new IntegerField(UiText.Get("ui.pose.rangeStart")) { value = 0, tooltip = UiText.Get("ui.pose.rangeStart.tooltip") };
            var end = new IntegerField(UiText.Get("ui.pose.rangeEnd")) { value = session.Document.LengthFrames, tooltip = UiText.Get("ui.pose.rangeEnd.tooltip") };
            start.style.width = 140;
            end.style.width = 140;
            details.Add(PanelUtil.Header(UiText.Get("ui.pose.mirrorRange")));
            details.Add(PanelUtil.Row(start, end,
                PanelUtil.MakeButton(UiText.Get("ui.pose.mirrorRange"), UiText.Get("ui.pose.mirrorRange.tooltip"),
                    () => context.Report(MirrorOperation.MirrorRange(session, start.value, end.value)))));
            root.Add(details);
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

        // ---------------- 選んだボーン ----------------

        /// <summary>選んだボーンの Muscle のスライダーを container に作り直す。</summary>
        public static void BuildSelectedBone(PanelContext context, VisualElement container)
        {
            container.Clear();
            var session = context.Session;
            if (session == null) return;
            var bones = BodyMapSelection.GetSelected(session);
            if (bones.Count == 0)
            {
                container.Add(Hint(UiText.Get("ui.pose.selected.none")));
                return;
            }
            int shown = 0;
            foreach (var bone in bones)
            {
                if (shown >= MaxSelectedBones)
                {
                    container.Add(Hint(UiText.Format("ui.pose.selected.more", bones.Count - shown)));
                    break;
                }
                shown++;
                var title = new Label(UiText.GetBoneName(bone));
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.marginTop = 2;
                container.Add(title);
                if (bone == HumanBodyBones.Hips)
                {
                    container.Add(Hint(UiText.Get("ui.pose.selected.hips")));
                    continue;
                }
                var muscles = MuscleMap.GetMusclesOfBone(bone);
                if (muscles.Count == 0)
                {
                    container.Add(Hint(UiText.Get("ui.pose.selected.noMuscles")));
                    continue;
                }
                foreach (int m in muscles) container.Add(MuscleSlider(context, m));
            }
        }

        private static Slider MuscleSlider(PanelContext context, int muscle)
        {
            var ch = ChannelId.Muscle(muscle);
            var slider = new Slider(MuscleMap.GetClipName(muscle), -1f, 1f) { showInputField = true };
            slider.labelElement.style.minWidth = 150;
            slider.tooltip = UiText.Get("ui.pose.muscle.tooltip");
            PanelUtil.BindSlider(context, slider, () => PanelUtil.CurrentValue(context, ch), v => PanelUtil.Single(ch, v));
            return slider;
        }

        private static Label Hint(string text)
        {
            var l = new Label(text);
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.opacity = 0.7f;
            l.style.marginLeft = 4;
            return l;
        }

        // ---------------- よく使う操作 ----------------

        /// <summary>選んだボーンの部位の Muscle を 0 に戻す（確定はオートキーに従う）。</summary>
        public static OperationResult ResetSelectedParts(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return null;
            var values = new List<KeyValuePair<ChannelId, float>>();
            foreach (var part in BodyMapSelection.GetSelectedParts(session))
                foreach (int m in MuscleMap.GetMusclesOfPart(part)) values.Add(new KeyValuePair<ChannelId, float>(ChannelId.Muscle(m), 0f));
            if (values.Count == 0) return null;
            var result = PanelUtil.SetAndCommit(context, values);
            context.RequestSample();
            return result;
        }

        /// <summary>選んだボーンの部位（左右のあるもの）を反対側へ反転コピーする。</summary>
        public static void MirrorSelectedPartsToOtherSide(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return;
            foreach (var part in BodyMapSelection.GetSelectedParts(session))
            {
                if (MuscleMap.GetMirrorPart(part) == part) continue;
                context.Report(MirrorOperation.MirrorPaste(session, part, context.AutoKey));
            }
            context.RequestSample();
        }

        // ---------------- 中割り ----------------

        /// <summary>中割りが使えるか（仕上げモードで、Humanoid で、今のフレームの前後にキーがある）。linearT は今のフレームの線形の位置。</summary>
        public static bool CanInbetween(EditSession session, out float linearT)
        {
            linearT = 0.5f;
            if (session == null || session.Viewport.WorkMode != WorkMode.Refine) return false;
            if (!PoseChannelSets.IsHumanoid(session)) return false;
            int frame = session.Viewport.Time.CurrentFrame;
            if (!KeyNavigation.TryGetSurroundingKeys(session.Document, frame, KeyNavigation.ResolveTargetTracks(session.Viewport), out int prev, out int next)) return false;
            if (next <= prev) return false;
            linearT = Mathf.Clamp01((frame - prev) / (float)(next - prev));
            return true;
        }

        private static VisualElement InbetweenSection(PanelContext context, out Action refresh)
        {
            var session = context.Session;
            var box = new VisualElement();
            var slider = new Slider(UiText.Get("ui.pose.inbetween"), 0f, 1f) { showInputField = true, name = InbetweenSliderName };
            slider.labelElement.style.minWidth = 90;
            slider.tooltip = UiText.Get("ui.pose.inbetween.tooltip");
            var hint = Hint(UiText.Get("ui.pose.inbetween.unavailable"));
            box.Add(slider);
            box.Add(hint);

            InbetweenOperation op = null;
            bool pointerDown = false;

            void Begin()
            {
                if (op != null && !op.IsFinished) return;
                var r = InbetweenOperation.TryBegin(session, out op);
                if (op == null) context.Report(r);
            }

            void Finish()
            {
                if (!pointerDown) return;
                pointerDown = false;
                if (op != null && !op.IsFinished)
                {
                    if (op.CurrentT.HasValue) context.Report(op.Complete(session, context.AutoKey));
                    else op.Cancel();
                }
                op = null;
                context.RequestSample();
            }

            slider.RegisterCallback<PointerDownEvent>(_ =>
            {
                if (!slider.enabledSelf) return;
                pointerDown = true;
                Begin();
            }, TrickleDown.TrickleDown);
            slider.RegisterCallback<PointerUpEvent>(_ => Finish(), TrickleDown.TrickleDown);
            slider.RegisterCallback<PointerCaptureOutEvent>(_ => Finish(), TrickleDown.TrickleDown);
            slider.RegisterValueChangedCallback(e =>
            {
                if (pointerDown)
                {
                    if (op == null || op.IsFinished) Begin();
                    if (op != null && !op.IsFinished) op.Update(e.newValue);
                }
                else context.Report(InbetweenOperation.Apply(session, e.newValue, context.AutoKey));
                context.RequestSample();
            });

            refresh = () =>
            {
                if (pointerDown) return;
                bool can = CanInbetween(session, out float t);
                slider.SetEnabled(can);
                slider.SetValueWithoutNotify(can ? t : 0.5f);
                hint.style.display = can ? DisplayStyle.None : DisplayStyle.Flex;
            };
            refresh();
            return box;
        }

        // ---------------- 指 ----------------

        private static VisualElement FingerSlider(PanelContext context, string key, HumanPart part, string nameContains)
        {
            var muscles = FindMuscles(part, nameContains);
            var slider = new Slider(UiText.Get(key), -1f, 1f) { showInputField = true };
            slider.tooltip = UiText.Get(key + ".tooltip");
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

        private static VisualElement PresetRow(PanelContext context, bool left)
        {
            var row = PanelUtil.Row();
            row.style.alignItems = Align.Center;
            var label = new Label(UiText.Get(left ? "ui.pose.presets.left" : "ui.pose.presets.right"));
            label.style.minWidth = 40;
            row.Add(label);
            foreach (var preset in FingerPresets.All)
            {
                var p = preset;
                string name = UiText.Get("ui.pose.preset." + p);
                row.Add(PanelUtil.MakeButton(name, UiText.Format("ui.pose.preset.tooltip", name, UiText.Get(left ? "ui.pose.presets.left" : "ui.pose.presets.right")),
                    () => ApplyFingerPreset(context, p, left)));
            }
            return row;
        }

        /// <summary>指のプリセットを片手に適用する（確定はオートキーに従う）。</summary>
        public static OperationResult ApplyFingerPreset(PanelContext context, FingerPreset preset, bool left)
        {
            if (context?.Session == null) return null;
            var result = PanelUtil.SetAndCommit(context, FingerPresets.GetValues(preset, left));
            context.RequestSample();
            return result;
        }

        // ---------------- 詳細 ----------------

        private static VisualElement PartFoldout(PanelContext context, HumanPart part)
        {
            var foldout = new Foldout { text = UiText.Get("ui.part." + part), value = false };
            var session = context.Session;
            var muscles = MuscleMap.GetMusclesOfPart(part);

            var buttons = PanelUtil.Row(
                PanelUtil.MakeButton(UiText.Get("ui.pose.resetPart"), UiText.Get("ui.pose.resetPart.tooltip"), () =>
                {
                    var values = new List<KeyValuePair<ChannelId, float>>();
                    foreach (int m in muscles) values.Add(new KeyValuePair<ChannelId, float>(ChannelId.Muscle(m), 0f));
                    PanelUtil.SetAndCommit(context, values);
                }),
                PanelUtil.MakeButton(UiText.Get("ui.pose.selectTracks"), UiText.Get("ui.pose.selectTracks.tooltip"), () =>
                {
                    var tracks = new List<TrackId>();
                    foreach (int m in muscles)
                        if (session.Document.TryGetTrackByChannel(ChannelId.Muscle(m), out var t)) tracks.Add(t.Id);
                    session.Viewport.Selection.SetTracks(tracks);
                }));
            var mirror = MuscleMap.GetMirrorPart(part);
            if (mirror != part)
            {
                buttons.Add(PanelUtil.MakeButton(UiText.Get("ui.pose.mirrorFrom"), UiText.Get("ui.pose.mirrorFrom.tooltip"),
                    () => context.Report(MirrorOperation.MirrorPaste(session, mirror, context.AutoKey))));
            }
            foldout.Add(buttons);

            // スライダーは開いたときに作る（95 本を一度に作らない）
            bool built = false;
            void Build()
            {
                if (built) return;
                built = true;
                foreach (int m in muscles) foldout.Add(MuscleSlider(context, m));
            }
            foldout.RegisterValueChangedCallback(e =>
            {
                if (e.target == foldout && e.newValue) Build();
            });
            return foldout;
        }
    }
}
