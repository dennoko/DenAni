using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// イーズのパネルの純粋な計算（IM3）。横が区間の時間 0..1、縦が進み具合（<see cref="YMin"/>〜<see cref="YMax"/>。行き過ぎを見せるため 0..1 より広い）。
    /// </summary>
    public static class EasePanelMath
    {
        public const float Width = 130f;
        public const float Height = 190f;
        public const float Padding = 10f;
        public const float YMin = -0.7f;
        public const float YMax = 1.7f;
        public const float HandleRadius = 5f;
        public const float HitRadius = 9f;

        /// <summary>None / Hold からドラッグを始めるときの形（等速）。</summary>
        public static readonly KeyEase DefaultBezier = KeyEase.CubicBezier(1f / 3f, 1f / 3f, 2f / 3f, 2f / 3f);

        public static float UnitWidth => Width - 2f * Padding;
        public static float UnitHeight => (Height - 2f * Padding) / (YMax - YMin);

        /// <summary>ease の座標（x: 0..1、y: 進み具合）→ パネルのピクセル。</summary>
        public static Vector2 ToPixel(float x, float y) =>
            new Vector2(Padding + x * UnitWidth, Height - Padding - (y - YMin) * UnitHeight);

        /// <summary>パネルのピクセル → ease の座標。</summary>
        public static Vector2 FromPixel(Vector2 p) =>
            new Vector2((p.x - Padding) / UnitWidth, YMin + (Height - Padding - p.y) / UnitHeight);

        /// <summary>制御点のピクセル位置（0: 始点側の制御点、1: 終点側）。Hold と None は使わない。</summary>
        public static Vector2 HandlePixel(KeyEase ease, int handle) =>
            handle == 0 ? ToPixel(ease.X1, ease.Y1) : ToPixel(ease.X2, ease.Y2);

        /// <summary>ポインターの下にある制御点（無ければ -1）。None は等速の位置の灰色の丸、Hold は掴めない。</summary>
        public static int HitHandle(KeyEase ease, Vector2 pixel)
        {
            if (ease.Kind == EaseKind.Hold) return -1;
            var shown = ease.Kind == EaseKind.CubicBezier ? ease : DefaultBezier;
            float d0 = (HandlePixel(shown, 0) - pixel).sqrMagnitude;
            float d1 = (HandlePixel(shown, 1) - pixel).sqrMagnitude;
            float r2 = HitRadius * HitRadius;
            if (d0 > r2 && d1 > r2) return -1;
            return d0 <= d1 ? 0 : 1;
        }

        /// <summary>制御点 handle をポインターの位置へ動かした ease（x は 0..1、y は表示の範囲に収め、0.01 刻み）。</summary>
        public static KeyEase Dragged(KeyEase current, int handle, Vector2 pixel)
        {
            var b = current.Kind == EaseKind.CubicBezier ? current : DefaultBezier;
            var v = FromPixel(pixel);
            float x = Round(Mathf.Clamp01(v.x));
            float y = Round(Mathf.Clamp(v.y, YMin, YMax));
            return handle == 0 ? KeyEase.CubicBezier(x, y, b.X2, b.Y2) : KeyEase.CubicBezier(b.X1, b.Y1, x, y);
        }

        private static float Round(float v) => Mathf.Round(v * 100f) / 100f;

        /// <summary>
        /// 選んだキーのうち、右に区間があって編集できるもの（Passthrough のトラックと、カーブの最後のキーを除く）。
        /// </summary>
        public static List<KeyRef> CollectTargets(IReadOnlyClipDocument document, SelectionState selection)
        {
            var list = new List<KeyRef>();
            if (document == null || selection == null) return list;
            foreach (var r in selection.Keys)
            {
                if (!document.TryGetTrack(r.Track, out var track) || track.Passthrough) continue;
                int i = track.Curve.FindKeyIndex(r.Time);
                if (i < 0 || i >= track.Curve.Count - 1) continue;
                list.Add(r);
            }
            return list;
        }

        /// <summary>
        /// 対象のキーの ease を代表する値。全部同じならその値、違えば false（mixed）。対象が無ければ false を返し ease は None。
        /// </summary>
        public static bool TryGetCommonEase(IReadOnlyClipDocument document, IReadOnlyList<KeyRef> targets, out KeyEase ease, out bool mixed)
        {
            ease = KeyEase.None;
            mixed = false;
            bool first = true;
            foreach (var r in targets)
            {
                if (!document.TryGetTrack(r.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(r.Time);
                if (i < 0) continue;
                var e = track.Curve[i].Ease;
                if (first) { ease = e; first = false; }
                else if (!e.Equals(ease)) mixed = true;
            }
            return !first;
        }
    }

    /// <summary>
    /// カーブビューの上に重ねる、MMD 風のイーズのパネル（IM3）。選んだキー（右側に区間があるもの）の Ease を 4 点ベジェで見せ、2 つの制御点のドラッグで変える。
    /// 上のプリセットのボタンで名前付きの形（Ease In など）を選べる。ドラッグは同じ interactionId で実行し、Undo 1 件にまとまる。
    /// 対象は選択に従う（複数のキーを選ぶと全部に同じ ease を付ける）。選んだ区間はカーブの上で太く光る（<see cref="DrawHighlight"/>）。
    /// </summary>
    public sealed class EasePanel : VisualElement
    {
        public const string PanelName = "denani-ease-panel";
        public const string SquareName = "denani-ease-square";
        public const string PresetButtonName = "denani-ease-preset";

        private static bool s_Collapsed;

        private readonly PanelContext m_Context;
        private readonly Label m_Title;
        private readonly Button m_PresetButton;
        private readonly Button m_CollapseButton;
        private readonly EaseSquare m_Square;
        private List<KeyRef> m_Targets = new List<KeyRef>();
        private KeyEase m_Ease;
        private bool m_Mixed;

        public EasePanel(PanelContext context)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            name = PanelName;
            pickingMode = PickingMode.Position;
            style.position = Position.Absolute;
            style.right = 8;
            style.top = 8;
            style.width = EasePanelMath.Width;
            style.backgroundColor = new Color(0.12f, 0.12f, 0.12f, 0.92f);
            style.borderTopLeftRadius = 4;
            style.borderTopRightRadius = 4;
            style.borderBottomLeftRadius = 4;
            style.borderBottomRightRadius = 4;
            style.display = DisplayStyle.None;
            // パネルの上の操作はカーブビュー（矩形選択、右クリックのメニュー）に伝えない
            RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
            RegisterCallback<MouseDownEvent>(e => e.StopPropagation());
            RegisterCallback<MouseUpEvent>(e => e.StopPropagation());

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.height = 20;
            m_Title = new Label();
            m_Title.style.marginLeft = 4;
            m_Title.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.Add(m_Title);
            m_PresetButton = new Button(OpenPresetMenu) { name = PresetButtonName };
            m_PresetButton.style.flexGrow = 1;
            m_PresetButton.style.height = 16;
            m_PresetButton.style.marginTop = 0;
            m_PresetButton.style.marginBottom = 0;
            m_PresetButton.style.overflow = Overflow.Hidden;
            header.Add(m_PresetButton);
            m_CollapseButton = new Button(ToggleCollapsed);
            m_CollapseButton.style.width = 18;
            m_CollapseButton.style.height = 16;
            m_CollapseButton.style.marginTop = 0;
            m_CollapseButton.style.marginBottom = 0;
            m_CollapseButton.style.paddingLeft = 0;
            m_CollapseButton.style.paddingRight = 0;
            header.Add(m_CollapseButton);
            Add(header);

            m_Square = new EaseSquare(this) { name = SquareName };
            Add(m_Square);
            ApplyTexts();
            ApplyCollapsed();
        }

        /// <summary>今のパネルが対象にしているキー。</summary>
        public IReadOnlyList<KeyRef> Targets => m_Targets;
        /// <summary>パネルが見せている ease（対象が複数で違うときは最初のもの）。</summary>
        public KeyEase CurrentEase => m_Ease;
        /// <summary>対象の ease が揃っていないか。</summary>
        public bool Mixed => m_Mixed;
        public Button PresetButton => m_PresetButton;
        public VisualElement Square => m_Square;

        /// <summary>選択に合わせて表示を更新する（対象が無ければ隠す）。カーブビューの更新のたびに呼ぶ。</summary>
        public void Refresh()
        {
            var session = m_Context.Session;
            m_Targets = session != null ? EasePanelMath.CollectTargets(m_Context.EditDocument, session.Viewport.Selection) : new List<KeyRef>();
            if (session == null || m_Targets.Count == 0 || !EasePanelMath.TryGetCommonEase(m_Context.EditDocument, m_Targets, out m_Ease, out m_Mixed))
            {
                style.display = DisplayStyle.None;
                return;
            }
            style.display = DisplayStyle.Flex;
            ApplyTexts();
            m_Square.MarkDirtyRepaint();
        }

        private void ApplyTexts()
        {
            m_Title.text = UiText.Get("ui.ease.title");
            m_Title.tooltip = UiText.Get("ui.ease.title.tooltip");
            m_PresetButton.tooltip = UiText.Get("ui.ease.preset.tooltip");
            m_PresetButton.text = (m_Mixed ? UiText.Get("ease.preset.mixed") : DescribeEase(m_Ease)) + " ▾";
            m_CollapseButton.text = s_Collapsed ? "▸" : "▾";
            m_CollapseButton.tooltip = UiText.Get("ui.ease.collapse.tooltip");
            m_Square.tooltip = UiText.Get("ui.ease.square.tooltip");
        }

        /// <summary>ease の表示名（プリセットに一致すればその名前、違えば「カスタム」）。</summary>
        public static string DescribeEase(KeyEase ease)
        {
            string id = EasePresets.FindId(ease);
            return UiText.Get(id != null ? "ease.preset." + id : "ease.preset.custom");
        }

        private void ToggleCollapsed()
        {
            s_Collapsed = !s_Collapsed;
            ApplyCollapsed();
            ApplyTexts();
        }

        private void ApplyCollapsed() => m_Square.style.display = s_Collapsed ? DisplayStyle.None : DisplayStyle.Flex;

        private void OpenPresetMenu()
        {
            var menu = new GenericMenu();
            string current = m_Mixed ? null : EasePresets.FindId(m_Ease);
            menu.AddItem(new GUIContent(UiTextEase.PresetName(EasePresets.IdNone)), current == EasePresets.IdNone, () => Apply(KeyEase.None, null));
            foreach (var preset in EasePresets.All)
            {
                var ease = preset.Ease;
                menu.AddItem(new GUIContent(UiTextEase.PresetName(preset.Id)), current == preset.Id, () => Apply(ease, null));
            }
            menu.DropDown(m_PresetButton.worldBound);
        }

        /// <summary>対象のキーに ease を設定する（Undo 1 件。interactionId が同じ連続操作はまとまる）。</summary>
        internal void Apply(KeyEase ease, string interactionId)
        {
            var session = m_Context.Session;
            if (session == null || m_Targets.Count == 0) return;
            if (m_Context.RunEdit(KeyOperations.SetEase(m_Context.EditDocument, m_Targets, ease, interactionId))) m_Context.RequestSample();
        }

        /// <summary>
        /// 対象の区間（キー → 次のキー）をカーブの上で太く描く。<see cref="CurveView.Drawing"/> に登録する。
        /// </summary>
        public void DrawHighlight(Painter2D p, CurveViewModel model)
        {
            if (m_Targets.Count == 0 || model == null) return;
            var axis = model.Axis;
            float fps = model.Fps;
            float width = model.PlotSize.x;
            p.lineWidth = 3f;
            p.strokeColor = UiColors.WithAlpha(UiColors.Accent, 0.9f);
            foreach (var r in m_Targets)
            {
                if (!model.TryGetTrack(r.Track, out var t)) continue;
                var curve = t.Track.Curve;
                int i = curve.FindKeyIndex(r.Time);
                if (i < 0 || i >= curve.Count - 1) continue;
                float x0 = model.Scale.FrameToX(curve[i].Time * fps);
                float x1 = model.Scale.FrameToX(curve[i + 1].Time * fps);
                if (x1 < 0f || x0 > width) continue;
                p.BeginPath();
                bool first = true;
                float step = Mathf.Max(1f, model.SampleStepPixels);
                for (float x = Mathf.Max(0f, x0); ; x += step)
                {
                    float xx = Mathf.Min(x, Mathf.Min(x1, width));
                    float v = curve.Evaluate(CurveViewMath.XToTime(model.Scale, xx, fps));
                    if (!float.IsNaN(v) && !float.IsInfinity(v))
                    {
                        var pt = new Vector2(xx, axis.ValueToY(t.Map.ToDisplay(v)));
                        if (first) { p.MoveTo(pt); first = false; }
                        else p.LineTo(pt);
                    }
                    if (xx >= x1 || xx >= width) break;
                }
                p.Stroke();
            }
        }

        /// <summary>ベジェの四角（描画とドラッグ）。</summary>
        private sealed class EaseSquare : VisualElement
        {
            private readonly EasePanel m_Owner;
            private int m_Handle = -1;
            private KeyEase m_DragEase;
            private string m_InteractionId;

            public EaseSquare(EasePanel owner)
            {
                m_Owner = owner;
                pickingMode = PickingMode.Position;
                style.width = EasePanelMath.Width;
                style.height = EasePanelMath.Height;
                generateVisualContent += Draw;
                RegisterCallback<PointerDownEvent>(OnDown);
                RegisterCallback<PointerMoveEvent>(OnMove);
                RegisterCallback<PointerUpEvent>(OnUp);
                RegisterCallback<PointerCaptureOutEvent>(_ => m_Handle = -1);
            }

            private void OnDown(PointerDownEvent e)
            {
                if (e.button != 0) return;
                int h = EasePanelMath.HitHandle(m_Owner.m_Ease, e.localPosition);
                if (h < 0) return;
                m_Handle = h;
                m_DragEase = m_Owner.m_Ease;
                m_InteractionId = "ease-" + Guid.NewGuid().ToString("N");
                this.CapturePointer(e.pointerId);
                e.StopPropagation();
            }

            private void OnMove(PointerMoveEvent e)
            {
                if (m_Handle < 0 || !this.HasPointerCapture(e.pointerId)) return;
                m_DragEase = EasePanelMath.Dragged(m_DragEase, m_Handle, e.localPosition);
                m_Owner.m_Ease = m_DragEase;
                m_Owner.Apply(m_DragEase, m_InteractionId);
                m_Owner.ApplyTexts();
                MarkDirtyRepaint();
                e.StopPropagation();
            }

            private void OnUp(PointerUpEvent e)
            {
                if (m_Handle < 0) return;
                m_Handle = -1;
                if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                e.StopPropagation();
            }

            private void Draw(MeshGenerationContext mgc)
            {
                var p = mgc.painter2D;
                var ease = m_Owner.m_Ease;
                var o = EasePanelMath.ToPixel(0f, 0f);
                var tr = EasePanelMath.ToPixel(1f, 1f);

                // 0..1 の枠と、y = 0 / 1 の線
                p.lineWidth = 1f;
                p.strokeColor = new Color(1f, 1f, 1f, 0.25f);
                p.BeginPath();
                p.MoveTo(new Vector2(o.x, o.y));
                p.LineTo(new Vector2(tr.x, o.y));
                p.LineTo(new Vector2(tr.x, tr.y));
                p.LineTo(new Vector2(o.x, tr.y));
                p.ClosePath();
                p.Stroke();
                // 等速の対角線
                p.strokeColor = new Color(1f, 1f, 1f, 0.12f);
                p.BeginPath();
                p.MoveTo(o);
                p.LineTo(tr);
                p.Stroke();

                bool bezier = ease.Kind == EaseKind.CubicBezier;
                var shown = bezier ? ease : EasePanelMath.DefaultBezier;
                if (ease.Kind != EaseKind.Hold)
                {
                    // 制御線
                    p.strokeColor = new Color(1f, 1f, 1f, bezier ? 0.45f : 0.2f);
                    p.BeginPath();
                    p.MoveTo(o);
                    p.LineTo(EasePanelMath.HandlePixel(shown, 0));
                    p.MoveTo(tr);
                    p.LineTo(EasePanelMath.HandlePixel(shown, 1));
                    p.Stroke();
                }

                // 曲線
                p.lineWidth = 2f;
                p.strokeColor = ease.IsNone ? new Color(1f, 1f, 1f, 0.35f) : UiColors.Accent;
                p.BeginPath();
                const int n = 48;
                for (int i = 0; i <= n; i++)
                {
                    float t = i / (float)n;
                    float y = ease.IsNone ? t : EaseMath.Remap(ease, t);
                    var pt = EasePanelMath.ToPixel(t, y);
                    if (ease.Kind == EaseKind.Hold && i == n) { p.LineTo(EasePanelMath.ToPixel(1f, 0f)); pt = EasePanelMath.ToPixel(1f, 1f); }
                    if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
                }
                p.Stroke();

                // 制御点
                if (ease.Kind != EaseKind.Hold)
                {
                    var color = bezier ? UiColors.CurveHandle : new Color(0.7f, 0.7f, 0.7f, 0.6f);
                    for (int h = 0; h < 2; h++) Fill(p, EasePanelMath.HandlePixel(shown, h), EasePanelMath.HandleRadius, color);
                }
            }

            private static void Fill(Painter2D p, Vector2 c, float r, Color color)
            {
                p.fillColor = color;
                p.BeginPath();
                p.Arc(c, r, 0f, 360f);
                p.ClosePath();
                p.Fill();
            }
        }
    }
}
