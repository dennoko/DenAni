using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// Humanoid の全身図（P1-POSE-10、11。UI_UX_PLAN.md §4.7）。正面図で、アバターの左は画面の右（向かい合わせ）。
    /// <list type="bullet">
    /// <item>各ボーンを点（ボタン）で置く。割り当ての無い任意のボーンは出さない</item>
    /// <item>点の色は <see cref="UiColors.ForBone"/>（未登録の変更 &gt; 選択 &gt; キーあり &gt; ロック &gt; 通常）</item>
    /// <item>クリックで選択、Shift で追加（選んでいれば外す）。部位の見出しのクリックで部位ごと選ぶ</item>
    /// <item>手指は全身図の手の横の小さな拡大図</item>
    /// <item>右パネルが狭いときは、3 つの図を幅に合わせて縮める（座標は正規化座標なので、図の大きさを変えて点を置き直す。<see cref="BodyMapLayout.ComputeScale"/>）</item>
    /// </list>
    /// </summary>
    public sealed class BodyMapView : VisualElement
    {
        /// <summary>点のボタンの名前の接頭辞（テスト用。後ろに HumanBodyBones の名前）。</summary>
        public const string DotNamePrefix = "bodymap-dot-";

        private static readonly (HumanBodyBones a, HumanBodyBones b)[] s_BodyLines =
        {
            (HumanBodyBones.Hips, HumanBodyBones.Spine), (HumanBodyBones.Spine, HumanBodyBones.Chest),
            (HumanBodyBones.Chest, HumanBodyBones.UpperChest), (HumanBodyBones.UpperChest, HumanBodyBones.Neck),
            (HumanBodyBones.Neck, HumanBodyBones.Jaw), (HumanBodyBones.Jaw, HumanBodyBones.Head),
            (HumanBodyBones.UpperChest, HumanBodyBones.LeftShoulder), (HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm), (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            (HumanBodyBones.UpperChest, HumanBodyBones.RightShoulder), (HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm), (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            (HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg), (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot), (HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
            (HumanBodyBones.Hips, HumanBodyBones.RightUpperLeg), (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot), (HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
        };

        private static readonly Color s_LineColor = new Color(1f, 1f, 1f, 0.18f);
        private static readonly Color s_CanvasColor = new Color(0f, 0f, 0f, 0.12f);
        private static readonly Color s_DotBorder = new Color(0f, 0f, 0f, 0.6f);
        private static readonly Color s_SelectedBorder = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color s_PinnedBorder = new Color(0.2f, 0.9f, 1f, 1f);

        private readonly PanelContext m_Context;
        private readonly Dictionary<HumanBodyBones, Button> m_Dots = new Dictionary<HumanBodyBones, Button>();
        private readonly Dictionary<BodyMapRegion, VisualElement> m_Canvases = new Dictionary<BodyMapRegion, VisualElement>();
        private float m_Scale = 1f;

        public BodyMapView(PanelContext context)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            name = "pose-bodymap";
            style.flexDirection = FlexDirection.Column;

            // 部位の見出し
            var parts = new VisualElement();
            parts.style.flexDirection = FlexDirection.Row;
            parts.style.flexWrap = Wrap.Wrap;
            foreach (var part in BodyMapLayout.Parts)
            {
                var p = part;
                var b = new Button { text = UiText.Get("ui.part." + p) };
                b.tooltip = UiText.Format("ui.bodymap.part.tooltip", UiText.Get("ui.part." + p));
                b.clickable = new Clickable(e => ClickPart(p, IsShift(e)));
                b.style.marginLeft = 1;
                b.style.marginRight = 1;
                b.style.paddingLeft = 3;
                b.style.paddingRight = 3;
                parts.Add(b);
            }
            Add(parts);

            // 図: [右手][全身][左手]（向かい合わせなので、アバターの右手が画面の左）
            var maps = new VisualElement();
            maps.style.flexDirection = FlexDirection.Row;
            maps.style.flexWrap = Wrap.Wrap;
            maps.style.justifyContent = Justify.Center;
            maps.style.alignItems = Align.Center;
            maps.style.marginTop = 2;
            maps.Add(MakeCanvas(BodyMapRegion.RightHand));
            maps.Add(MakeCanvas(BodyMapRegion.Body));
            maps.Add(MakeCanvas(BodyMapRegion.LeftHand));
            maps.RegisterCallback<GeometryChangedEvent>(e => SetScale(BodyMapLayout.ComputeScale(e.newRect.width)));
            Add(maps);

            context.Changed += OnChanged;
            var pins = context.Session?.Viewport.Pins;
            if (pins != null)
            {
                pins.Changed += Refresh;
                RegisterCallback<DetachFromPanelEvent>(_ => pins.Changed -= Refresh);
                RegisterCallback<AttachToPanelEvent>(_ =>
                {
                    pins.Changed -= Refresh;
                    pins.Changed += Refresh;
                    Refresh();
                });
            }
            Refresh();
        }

        /// <summary>出しているボーンの点（テスト用）。</summary>
        public IReadOnlyDictionary<HumanBodyBones, Button> Dots => m_Dots;

        /// <summary>今の図の倍率（1 が等倍。テスト用）。</summary>
        public float Scale => m_Scale;

        /// <summary>図の倍率を変えて、図の大きさと点の位置・大きさを置き直す。</summary>
        public void SetScale(float scale)
        {
            scale = Mathf.Clamp(scale, BodyMapLayout.MinScale, 1f);
            if (Mathf.Abs(scale - m_Scale) < 0.005f) return;
            m_Scale = scale;
            foreach (var kv in m_Canvases) LayoutCanvas(kv.Key, kv.Value);
            Refresh();
        }

        /// <summary>点のクリック（shift なら追加・解除）。</summary>
        public void ClickBone(HumanBodyBones bone, bool shift)
        {
            var session = m_Context.Session;
            if (session == null) return;
            BodyMapSelection.Select(session, bone, shift);
        }

        /// <summary>部位の見出しのクリック（shift なら追加）。</summary>
        public void ClickPart(HumanPart part, bool shift)
        {
            var session = m_Context.Session;
            if (session == null) return;
            BodyMapSelection.SelectPart(session, part, shift);
        }

        /// <summary>点の右クリックのメニュー（ピン止め）。</summary>
        public void BuildPinMenu(DropdownMenu menu, HumanBodyBones bone)
        {
            var session = m_Context.Session;
            if (!PinActions.IsAvailable(session)) return;
            if (JointPinOperation.TryGetJoint(bone, out var joint))
            {
                menu.AppendAction(PinActions.MenuLabel(joint), _ => PinActions.Toggle(session, joint),
                    _ => PinActions.IsPinned(session, joint) ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            }
            else menu.AppendAction(UiText.Get("ui.pin.unsupported"), _ => { }, _ => DropdownMenuAction.Status.Disabled);
            menu.AppendAction(UiText.Get("ui.pin.clearAll"), _ => PinActions.ClearAll(session),
                _ => session.Viewport.Pins.Count > 0 ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
        }

        /// <summary>点の色を状態に合わせる。</summary>
        public void Refresh()
        {
            var session = m_Context.Session;
            if (session == null) return;
            var query = BoneStateQuery.For(session);
            var selected = BodyMapSelection.GetSelected(session);
            foreach (var kv in m_Dots)
            {
                bool isSelected = selected.Contains(kv.Key);
                var color = UiColors.ForBone(query.GetHumanBoneState(kv.Key), isSelected);
                var dot = kv.Value;
                dot.style.backgroundColor = UiColors.WithAlpha(color, Mathf.Max(color.a, 0.85f));
                // ピン止めした関節は、水色の太い枠の四角にする
                bool pinned = JointPinOperation.TryGetJoint(kv.Key, out var joint) && session.Viewport.Pins.IsPinned(joint);
                var border = pinned ? s_PinnedBorder : isSelected ? s_SelectedBorder : s_DotBorder;
                float width = pinned ? 2f : 1f;
                dot.style.borderTopWidth = width;
                dot.style.borderBottomWidth = width;
                dot.style.borderLeftWidth = width;
                dot.style.borderRightWidth = width;
                float radius = pinned ? 1f : dot.style.width.value.value * 0.5f;
                dot.style.borderTopLeftRadius = radius;
                dot.style.borderTopRightRadius = radius;
                dot.style.borderBottomLeftRadius = radius;
                dot.style.borderBottomRightRadius = radius;
                dot.style.borderTopColor = border;
                dot.style.borderBottomColor = border;
                dot.style.borderLeftColor = border;
                dot.style.borderRightColor = border;
            }
        }

        private void OnChanged(PanelChange change)
        {
            if ((change & (PanelChange.Selection | PanelChange.Overrides | PanelChange.Document | PanelChange.Time)) != 0) Refresh();
        }

        private VisualElement MakeCanvas(BodyMapRegion region)
        {
            var canvas = new VisualElement { name = "bodymap-" + region };
            canvas.style.flexShrink = 0;
            canvas.style.marginLeft = BodyMapLayout.CanvasMargin;
            canvas.style.marginRight = BodyMapLayout.CanvasMargin;
            canvas.style.backgroundColor = s_CanvasColor;
            canvas.style.borderTopLeftRadius = 4;
            canvas.style.borderTopRightRadius = 4;
            canvas.style.borderBottomLeftRadius = 4;
            canvas.style.borderBottomRightRadius = 4;
            canvas.generateVisualContent += mgc => DrawLines(mgc, region, CanvasSize(region));

            var session = m_Context.Session;
            foreach (var bone in BodyMapLayout.Bones)
            {
                if (!BodyMapLayout.TryGet(bone, out var r, out var p) || r != region) continue;
                if (!BodyMapSelection.IsMapped(session, bone)) continue;
                var b = bone;
                var button = new Button { name = DotNamePrefix + bone, text = string.Empty };
                button.tooltip = UiText.Format("ui.bodymap.bone.tooltip", UiText.GetBoneName(bone));
                button.clickable = new Clickable(e => ClickBone(b, IsShift(e)));
                var s = button.style;
                s.position = Position.Absolute;
                s.marginLeft = 0; s.marginRight = 0; s.marginTop = 0; s.marginBottom = 0;
                s.paddingLeft = 0; s.paddingRight = 0; s.paddingTop = 0; s.paddingBottom = 0;
                s.borderTopWidth = 1; s.borderBottomWidth = 1; s.borderLeftWidth = 1; s.borderRightWidth = 1;
                button.AddManipulator(new ContextualMenuManipulator(e => BuildPinMenu(e.menu, b)));
                canvas.Add(button);
                m_Dots[bone] = button;
            }
            m_Canvases[region] = canvas;
            LayoutCanvas(region, canvas);
            return canvas;
        }

        private Vector2 CanvasSize(BodyMapRegion region) => BodyMapLayout.GetCanvasSize(region) * m_Scale;

        /// <summary>今の倍率で、図の大きさと、その図の点の位置・大きさを決める。</summary>
        private void LayoutCanvas(BodyMapRegion region, VisualElement canvas)
        {
            var size = CanvasSize(region);
            float dot = BodyMapLayout.ScaleDot(BodyMapLayout.GetDotSize(region), m_Scale);
            canvas.style.width = size.x;
            canvas.style.height = size.y;
            foreach (var kv in m_Dots)
            {
                if (!BodyMapLayout.TryGet(kv.Key, out var r, out var p) || r != region) continue;
                var s = kv.Value.style;
                s.left = p.x * size.x - dot * 0.5f;
                s.top = p.y * size.y - dot * 0.5f;
                s.width = dot;
                s.height = dot;
                s.minWidth = dot;
                s.minHeight = dot;
                s.borderTopLeftRadius = dot * 0.5f; s.borderTopRightRadius = dot * 0.5f;
                s.borderBottomLeftRadius = dot * 0.5f; s.borderBottomRightRadius = dot * 0.5f;
            }
            canvas.MarkDirtyRepaint();
        }

        private static void DrawLines(MeshGenerationContext mgc, BodyMapRegion region, Vector2 size)
        {
            var p = mgc.painter2D;
            p.strokeColor = s_LineColor;
            p.lineWidth = 2f;
            p.BeginPath();
            if (region == BodyMapRegion.Body)
            {
                foreach (var (a, b) in s_BodyLines)
                {
                    if (!BodyMapLayout.TryGet(a, out _, out var pa) || !BodyMapLayout.TryGet(b, out _, out var pb)) continue;
                    p.MoveTo(Vector2.Scale(pa, size));
                    p.LineTo(Vector2.Scale(pb, size));
                }
            }
            else
            {
                string side = region == BodyMapRegion.LeftHand ? "Left" : "Right";
                var wrist = new Vector2(size.x * 0.5f, size.y - 2f);
                foreach (var finger in FingerPresets.Fingers)
                {
                    var prev = wrist;
                    foreach (var seg in new[] { "Proximal", "Intermediate", "Distal" })
                    {
                        var bone = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), side + finger + seg);
                        if (!BodyMapLayout.TryGet(bone, out _, out var pos)) continue;
                        var pt = Vector2.Scale(pos, size);
                        p.MoveTo(prev);
                        p.LineTo(pt);
                        prev = pt;
                    }
                }
            }
            p.Stroke();
        }

        private static bool IsShift(EventBase e)
        {
            if (e is IPointerEvent pe) return pe.shiftKey;
            if (e is IMouseEvent me) return me.shiftKey;
            return false;
        }
    }
}
