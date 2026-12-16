using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// カーブビュー（IM1）。選んだトラックすべての値のカーブを、タイムラインと同じ横の目盛りで重ねて描く。
    /// <list type="bullet">
    /// <item>構成: 状態は <see cref="CurveViewModel"/>、入力は <see cref="CurveInputHandler"/>、座標と当たり判定は <see cref="CurveViewMath"/>。この型は要素の組み立てと描画だけ</item>
    /// <item>左: 凡例（色、名前 = ソロ、チェック = 表示、再生ヘッドの値）。上: フィット、正規化、固定、選んだキーの時刻と値の入力</item>
    /// <item>選んだキーには接線ハンドル。Muscle が可動域（-1〜1）を越えた部分は赤</item>
    /// </list>
    /// 後から足す部品（IM3 のイーズのパネルなど）の入口: <see cref="OverlayHost"/>（プロットの上に重ねる要素の置き場）、
    /// <see cref="Model"/>、<see cref="Input"/>（<see cref="CurveInputHandler.PointerDownHook"/>）、<see cref="Drawing"/>（描画の後に呼ばれる）。
    /// </summary>
    public sealed class CurveView : VisualElement
    {
        /// <summary>トラックの凡例の名前（テスト用）。</summary>
        public const string LegendName = "curve-legend";
        public const string PlotName = "curve-plot";

        private static readonly Color s_KeyColor = new Color(0.9f, 0.9f, 0.9f);
        private static readonly Color s_KeySelectedColor = UiColors.Selected;
        private static readonly Color s_ZeroColor = new Color(1f, 1f, 1f, 0.15f);
        private static readonly Color s_PlayheadColor = new Color(1f, 0.25f, 0.25f);

        private readonly PanelContext m_Context;
        private readonly TimelineScale m_Scale;
        private readonly CurveViewModel m_Model;
        private readonly CurveInputHandler m_Input;
        private readonly InlinePrompt m_Prompt;
        private readonly VisualElement m_Plot;
        private readonly VisualElement m_Overlay;
        private readonly EasePanel m_EasePanel;
        private readonly VisualElement m_Legend;
        private readonly Label m_Title;
        private readonly Label m_Readout;
        private readonly IntegerField m_FrameField;
        private readonly FloatField m_ValueField;
        private readonly Toggle m_NormalizeToggle;
        private readonly Toggle m_PinToggle;
        private readonly List<LegendEntry> m_Entries = new List<LegendEntry>();
        private readonly List<Vector2> m_Red = new List<Vector2>();
        private bool m_UpdatingFields;

        public CurveView(PanelContext context, TimelineScale scale)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            m_Scale = scale ?? throw new ArgumentNullException(nameof(scale));
            m_Model = new CurveViewModel(scale);
            focusable = true;
            style.flexGrow = 1;
            style.flexDirection = FlexDirection.Column;

            // ツールバー
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.height = 20;
            bar.style.flexShrink = 0;
            m_Title = new Label();
            m_Title.style.width = TimelineView.LabelWidth;
            m_Title.style.unityTextAlign = TextAnchor.MiddleLeft;
            m_Title.style.overflow = Overflow.Hidden;
            bar.Add(m_Title);
            bar.Add(MakeBarButton("ui.curve.fitSelection.short", "ui.curve.fitSelection.tooltip", () => m_Input.FitSelection()));
            bar.Add(MakeBarButton("ui.curve.fitAll.short", "ui.curve.fitAll.tooltip", () => m_Input.FitAll()));
            m_NormalizeToggle = MakeBarToggle("ui.curve.normalize", v => State?.SetNormalize(v));
            bar.Add(m_NormalizeToggle);
            m_PinToggle = MakeBarToggle("ui.curve.pin", OnPinToggled);
            bar.Add(m_PinToggle);
            m_Readout = new Label();
            m_Readout.style.marginLeft = 8;
            m_Readout.style.unityTextAlign = TextAnchor.MiddleLeft;
            bar.Add(m_Readout);
            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            bar.Add(spacer);
            var frameLabel = new Label(UiText.Get("ui.curve.key.frame"));
            frameLabel.style.marginLeft = 6;
            bar.Add(frameLabel);
            m_FrameField = new IntegerField { tooltip = UiText.Get("ui.curve.key.frame.tooltip") };
            m_FrameField.style.width = 50;
            m_FrameField.RegisterValueChangedCallback(e => OnKeyFieldChanged());
            bar.Add(m_FrameField);
            var valueLabel = new Label(UiText.Get("ui.curve.key.value"));
            valueLabel.style.marginLeft = 6;
            bar.Add(valueLabel);
            m_ValueField = new FloatField { tooltip = UiText.Get("ui.curve.key.value.tooltip") };
            m_ValueField.style.width = 64;
            m_ValueField.RegisterValueChangedCallback(e => OnKeyFieldChanged());
            bar.Add(m_ValueField);
            Add(bar);

            m_Prompt = new InlinePrompt();
            Add(m_Prompt);

            // 本体: 凡例 | プロット
            var body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1;
            m_Legend = new ScrollView(ScrollViewMode.Vertical) { name = LegendName };
            m_Legend.style.width = TimelineView.LabelWidth;
            m_Legend.style.flexShrink = 0;
            body.Add(m_Legend);
            m_Plot = new VisualElement { name = PlotName };
            m_Plot.style.flexGrow = 1;
            m_Plot.style.overflow = Overflow.Hidden;
            m_Plot.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
            m_Plot.tooltip = UiText.Get("ui.curve.plot.tooltip");
            m_Plot.generateVisualContent += Draw;
            m_Overlay = new VisualElement { pickingMode = PickingMode.Ignore };
            m_Overlay.style.position = Position.Absolute;
            m_Overlay.style.left = 0;
            m_Overlay.style.right = 0;
            m_Overlay.style.top = 0;
            m_Overlay.style.bottom = 0;
            body.Add(m_Plot);
            m_Plot.Add(m_Overlay);
            // 選んだキーの右の区間のイーズ（IM3）
            m_EasePanel = new EasePanel(context);
            m_Overlay.Add(m_EasePanel);
            Drawing += m_EasePanel.DrawHighlight;
            Add(body);

            m_Input = new CurveInputHandler(context, m_Model, m_Plot, m_Prompt, () => m_Plot.MarkDirtyRepaint());
            m_Plot.RegisterCallback<PointerDownEvent>(e => { Focus(); m_Input.OnPointerDown(e); });
            m_Plot.RegisterCallback<PointerMoveEvent>(m_Input.OnPointerMove);
            m_Plot.RegisterCallback<PointerUpEvent>(m_Input.OnPointerUp);
            m_Plot.RegisterCallback<PointerCaptureOutEvent>(_ => m_Input.OnCaptureOut());
            m_Plot.RegisterCallback<WheelEvent>(m_Input.OnWheel, TrickleDown.TrickleDown);
            m_Plot.AddManipulator(new ContextualMenuManipulator(m_Input.PopulateContextMenu));
            RegisterCallback<KeyDownEvent>(e =>
            {
                if (m_Input.OnKeyDown(e, ShowTangentMenu)) e.StopPropagation();
            });
            KeyEditShortcuts.Attach(this, context, m_Input.RequestDuplicate);

            context.Changed += OnChanged;
            scale.Changed += Repaint;
            context.RegisterCleanup(() =>
            {
                scale.Changed -= Repaint;
                if (m_Context.Session != null) m_Context.Session.Viewport.CurveView.Changed -= OnStateChanged;
            });
            if (context.Session != null) context.Session.Viewport.CurveView.Changed += OnStateChanged;
            Repaint();
        }

        /// <summary>カーブビューの状態（表示するトラック、縦軸、ハンドル）。</summary>
        public CurveViewModel Model => m_Model;
        /// <summary>入力の処理。</summary>
        public CurveInputHandler Input => m_Input;
        /// <summary>プロットの上に重ねる要素の置き場（IM3 のイーズのパネルなど。全面を覆うが、既定ではポインターを受けない）。</summary>
        public VisualElement OverlayHost => m_Overlay;
        /// <summary>イーズのパネル（IM3）。</summary>
        public EasePanel EasePanel => m_EasePanel;
        /// <summary>プロットの要素（テスト用）。</summary>
        public VisualElement Plot => m_Plot;
        /// <summary>数の入力欄。</summary>
        public InlinePrompt Prompt => m_Prompt;
        /// <summary>プロットの描画の最後（再生ヘッドの後）に呼ばれる。引数はペインタと、今のモデル（<see cref="CurveViewModel.Update"/> 済み）。</summary>
        public event Action<Painter2D, CurveViewModel> Drawing;

        private CurveViewState State => m_Context.Session?.Viewport.CurveView;

        /// <summary>表示している最初のトラック（無ければ無効な ID。互換のために残す）。</summary>
        public TrackId CurrentTrack => m_Model.Tracks.Count > 0 ? m_Model.Tracks[0].Id : default;

        private void OnChanged(PanelChange change)
        {
            if ((change & (PanelChange.Document | PanelChange.Selection | PanelChange.Time)) != 0) Repaint();
        }

        private void OnStateChanged() => Repaint();

        private void OnPinToggled(bool pinned)
        {
            var state = State;
            if (state == null) return;
            if (pinned) state.SetPinned(m_Model.Candidates);
            else state.SetPinned(null);
        }

        private Button MakeBarButton(string textKey, string tooltipKey, Action click)
        {
            var b = new Button(click) { text = UiText.Get(textKey), tooltip = UiText.Get(tooltipKey) };
            b.style.marginTop = 0;
            b.style.marginBottom = 0;
            b.style.height = 18;
            return b;
        }

        private Toggle MakeBarToggle(string key, Action<bool> set)
        {
            var t = new Toggle(UiText.Get(key)) { tooltip = UiText.Get(key + ".tooltip") };
            t.style.marginLeft = 6;
            t.RegisterValueChangedCallback(e => { if (!m_UpdatingFields) set(e.newValue); });
            return t;
        }

        private void ShowTangentMenu(Vector2 localPos)
        {
            var menu = new GenericDropdownMenu();
            foreach (var item in m_Input.BuildTangentMenu())
            {
                if (item.Separator) { menu.AddSeparator(string.Empty); continue; }
                var it = item;
                if (it.Enabled) menu.AddItem(it.Label, it.Checked, () => it.Invoke());
                else menu.AddDisabledItem(it.Label, false);
            }
            menu.DropDown(new Rect(localPos.x + TimelineView.LabelWidth, localPos.y, 0f, 0f), this, true);
        }

        // ---------------- 更新 ----------------

        private void Repaint()
        {
            var session = m_Context.Session;
            if (session == null) { m_Plot.MarkDirtyRepaint(); return; }
            m_Model.Update(LayerEditView.Document(session), session.Viewport, SafeSize());
            RebuildLegend();
            UpdateBar();
            m_EasePanel.Refresh();
            m_Plot.MarkDirtyRepaint();
        }

        private Vector2 SafeSize()
        {
            var s = m_Plot.contentRect.size;
            return new Vector2(float.IsNaN(s.x) ? 0f : s.x, float.IsNaN(s.y) ? 0f : s.y);
        }

        private void UpdateBar()
        {
            var session = m_Context.Session;
            if (session == null) return;
            var state = session.Viewport.CurveView;
            m_UpdatingFields = true;
            m_NormalizeToggle.SetValueWithoutNotify(state.Normalize);
            m_PinToggle.SetValueWithoutNotify(state.Pinned.Count > 0);
            m_UpdatingFields = false;
            m_Title.text = m_Model.Tracks.Count == 0 ? UiText.Get("ui.curve.none")
                : m_Model.Tracks.Count == 1 ? m_Model.Tracks[0].Title + "\n" + m_Model.Tracks[0].Track.Channel
                : UiText.Format("ui.curve.count", m_Model.Tracks.Count);
            m_Readout.text = UiText.Format("ui.curve.readout", m_Context.CurrentFrame);

            // 選んだキー（1 つのときだけ編集できる）
            var sel = session.Viewport.Selection;
            m_UpdatingFields = true;
            if (sel.Keys.Count == 1 && LayerEditView.Document(session).TryGetTrack(sel.Keys[0].Track, out var track))
            {
                int i = track.Curve.FindKeyIndex(sel.Keys[0].Time);
                if (i >= 0)
                {
                    m_FrameField.SetValueWithoutNotify(FrameMath.TimeToNearestFrame(track.Curve[i].Time, LayerEditView.Document(session).FrameRate));
                    m_ValueField.SetValueWithoutNotify(track.Curve[i].Value);
                    m_FrameField.SetEnabled(true);
                    m_ValueField.SetEnabled(true);
                }
            }
            else
            {
                m_FrameField.SetEnabled(false);
                m_ValueField.SetEnabled(false);
            }
            m_UpdatingFields = false;
        }

        private void OnKeyFieldChanged()
        {
            if (m_UpdatingFields) return;
            var session = m_Context.Session;
            if (session == null || session.Viewport.Selection.Keys.Count != 1) return;
            var key = session.Viewport.Selection.Keys[0];
            if (!LayerEditView.Document(session).TryGetTrack(key.Track, out var track)) return;
            int i = track.Curve.FindKeyIndex(key.Time);
            if (i < 0) return;
            int frame = Mathf.Max(0, m_FrameField.value);
            int oldFrame = FrameMath.TimeToNearestFrame(track.Curve[i].Time, LayerEditView.Document(session).FrameRate);
            KeyEditCommands.SetKeyValue(m_Context, key, m_ValueField.value, frame == oldFrame ? (int?)null : frame);
            UpdateBar();
        }

        // ---------------- 凡例 ----------------

        private sealed class LegendEntry
        {
            public VisualElement Root;
            public Toggle Visible;
            public VisualElement Swatch;
            public Button Name;
            public Label Value;
            public TrackId Id;
        }

        private void RebuildLegend()
        {
            var session = m_Context.Session;
            var candidates = m_Model.Candidates;
            var state = session.Viewport.CurveView;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i >= m_Entries.Count)
                {
                    var entry = MakeEntry();
                    m_Entries.Add(entry);
                    m_Legend.Add(entry.Root);
                }
                var e = m_Entries[i];
                var id = candidates[i];
                e.Id = id;
                e.Root.style.display = DisplayStyle.Flex;
                if (!LayerEditView.Document(session).TryGetTrack(id, out var track)) continue;
                bool hidden = state.IsHidden(id);
                bool dim = hidden || (state.Solo.IsValid && state.Solo != id);
                e.Visible.SetValueWithoutNotify(!hidden);
                e.Swatch.style.backgroundColor = UiColors.ForCurve(i);
                e.Name.text = TrackListModel.GetTrackTitle(track.Channel);
                e.Name.style.opacity = dim ? 0.45f : 1f;
                e.Name.style.unityFontStyleAndWeight = state.Solo == id ? FontStyle.Bold : FontStyle.Normal;
                e.Name.tooltip = UiText.Format("ui.curve.legend.name.tooltip", e.Name.text);
                float v = track.Curve.Evaluate(m_Context.CurrentTime);
                e.Value.text = float.IsNaN(v) || float.IsInfinity(v) ? string.Empty : v.ToString("0.###");
            }
            for (int i = candidates.Count; i < m_Entries.Count; i++) m_Entries[i].Root.style.display = DisplayStyle.None;
        }

        private LegendEntry MakeEntry()
        {
            var e = new LegendEntry { Root = new VisualElement() };
            e.Root.style.flexDirection = FlexDirection.Row;
            e.Root.style.alignItems = Align.Center;
            e.Root.style.height = 18;
            e.Visible = new Toggle { tooltip = UiText.Get("ui.curve.legend.visible.tooltip") };
            e.Visible.style.marginLeft = 2;
            e.Visible.style.marginRight = 0;
            e.Visible.RegisterValueChangedCallback(ev =>
            {
                if (e.Id.IsValid) State?.SetHidden(e.Id, !ev.newValue);
            });
            e.Root.Add(e.Visible);
            e.Swatch = new VisualElement();
            e.Swatch.style.width = 10;
            e.Swatch.style.height = 10;
            e.Swatch.style.marginRight = 4;
            e.Root.Add(e.Swatch);
            e.Name = new Button(() => { if (e.Id.IsValid) State?.ToggleSolo(e.Id); });
            e.Name.style.flexGrow = 1;
            e.Name.style.unityTextAlign = TextAnchor.MiddleLeft;
            e.Name.style.borderTopWidth = 0;
            e.Name.style.borderBottomWidth = 0;
            e.Name.style.borderLeftWidth = 0;
            e.Name.style.borderRightWidth = 0;
            e.Name.style.backgroundColor = Color.clear;
            e.Name.style.marginLeft = 0;
            e.Name.style.marginTop = 0;
            e.Name.style.marginBottom = 0;
            e.Name.style.overflow = Overflow.Hidden;
            e.Root.Add(e.Name);
            e.Value = new Label();
            e.Value.style.width = 44;
            e.Value.style.unityTextAlign = TextAnchor.MiddleRight;
            e.Value.tooltip = UiText.Get("ui.curve.legend.value.tooltip");
            e.Root.Add(e.Value);
            return e;
        }

        // ---------------- 描画 ----------------

        private void Draw(MeshGenerationContext mgc)
        {
            var rect = m_Plot.contentRect;
            var session = m_Context.Session;
            if (rect.width <= 0f || rect.height <= 0f || session == null) return;
            var p = mgc.painter2D;
            m_Model.Update(LayerEditView.Document(session), session.Viewport, rect.size);
            var axis = m_Model.Axis;
            float fps = m_Model.Fps;
            var sel = session.Viewport.Selection;

            // 0 の線と、Muscle の可動域の線
            DrawHLine(p, axis, 0f, rect.width, s_ZeroColor);
            bool anyMuscle = false;
            foreach (var t in m_Model.Tracks) if (t.Track.Channel.Kind == ChannelKind.Muscle) { anyMuscle = true; break; }
            if (anyMuscle)
            {
                var red = UiColors.WithAlpha(UiColors.CurveOvershoot, 0.35f);
                DrawHLine(p, axis, CurveViewMath.MuscleLimit, rect.width, red);
                DrawHLine(p, axis, -CurveViewMath.MuscleLimit, rect.width, red);
            }

            // カーブ
            float step = m_Model.EffectiveSampleStepPixels(m_Model.Tracks.Count);
            foreach (var t in m_Model.Tracks)
            {
                var curve = t.Track.Curve;
                if (curve.Count == 0) continue;
                bool muscle = t.Track.Channel.Kind == ChannelKind.Muscle;
                p.lineWidth = 1.5f;
                p.strokeColor = t.Color;
                p.BeginPath();
                bool first = true;
                m_Red.Clear();
                Vector2 prev = default;
                bool prevOver = false, hasPrev = false;
                for (float x = 0f; x <= rect.width + step; x += step)
                {
                    float v = curve.Evaluate(CurveViewMath.XToTime(m_Scale, x, fps));
                    if (float.IsNaN(v) || float.IsInfinity(v)) { first = true; hasPrev = false; continue; }
                    var pt = new Vector2(x, axis.ValueToY(t.Map.ToDisplay(v)));
                    bool over = muscle && CurveViewMath.IsOvershoot(t.Track.Channel, v);
                    if (hasPrev && (over || prevOver)) { m_Red.Add(prev); m_Red.Add(pt); }
                    prev = pt;
                    prevOver = over;
                    hasPrev = true;
                    if (first) { p.MoveTo(pt); first = false; }
                    else p.LineTo(pt);
                }
                p.Stroke();
                DrawOvershoot(p, m_Red);
            }

            // キー
            foreach (var t in m_Model.Tracks)
            {
                foreach (var k in t.Track.Curve.Keys)
                {
                    var r = new KeyRef(t.Id, k.Time);
                    bool selected = sel.IsKeySelected(r);
                    var pos = m_Model.GetKeyPosition(t, k, selected);
                    if (pos.x < -6f || pos.x > rect.width + 6f) continue;
                    TimelineView.DrawDiamond(p, pos, selected ? 5f : 4f, selected ? s_KeySelectedColor : Color.Lerp(t.Color, s_KeyColor, 0.6f));
                }
            }

            // 接線ハンドル（ドラッグでキーを動かしているときは出さない）
            if (m_Model.Drag != CurveDragKind.Keys)
            {
                p.lineWidth = 1f;
                foreach (var h in m_Model.Handles)
                {
                    p.strokeColor = UiColors.WithAlpha(UiColors.CurveHandle, 0.8f);
                    p.BeginPath();
                    p.MoveTo(h.KeyPosition);
                    p.LineTo(h.Position);
                    p.Stroke();
                    FillCircle(p, h.Position, 3.5f, UiColors.CurveHandle);
                }
            }

            // 再生ヘッドと、各カーブの現在値
            float px = m_Scale.FrameToX(m_Context.CurrentFrame);
            if (px >= 0f && px <= rect.width)
            {
                p.strokeColor = s_PlayheadColor;
                p.lineWidth = 1f;
                p.BeginPath();
                p.MoveTo(new Vector2(px, 0f));
                p.LineTo(new Vector2(px, rect.height));
                p.Stroke();
                float now = m_Context.CurrentTime;
                foreach (var t in m_Model.Tracks)
                {
                    float v = t.Track.Curve.Evaluate(now);
                    if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                    FillCircle(p, new Vector2(px, axis.ValueToY(t.Map.ToDisplay(v))), 3f, t.Color);
                }
            }

            // 矩形選択
            if (m_Model.Drag == CurveDragKind.Marquee && m_Model.Marquee.width > 0f)
            {
                TimelineView.FillRect(p, m_Model.Marquee, UiColors.WithAlpha(UiColors.Accent, 0.18f));
                p.strokeColor = UiColors.Accent;
                p.lineWidth = 1f;
                var m = m_Model.Marquee;
                p.BeginPath();
                p.MoveTo(new Vector2(m.xMin, m.yMin));
                p.LineTo(new Vector2(m.xMax, m.yMin));
                p.LineTo(new Vector2(m.xMax, m.yMax));
                p.LineTo(new Vector2(m.xMin, m.yMax));
                p.ClosePath();
                p.Stroke();
            }

            Drawing?.Invoke(p, m_Model);
        }

        private static void DrawHLine(Painter2D p, CurveAxis axis, float displayValue, float width, Color color)
        {
            if (displayValue < axis.Min || displayValue > axis.Max) return;
            float y = axis.ValueToY(displayValue);
            p.strokeColor = color;
            p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(new Vector2(0f, y));
            p.LineTo(new Vector2(width, y));
            p.Stroke();
        }

        /// <summary>可動域を越えた部分（2 点ずつの線分の列）を赤で重ねて描く。</summary>
        private static void DrawOvershoot(Painter2D p, List<Vector2> segments)
        {
            if (segments.Count < 2) return;
            p.strokeColor = UiColors.CurveOvershoot;
            p.lineWidth = 2.5f;
            p.BeginPath();
            for (int i = 0; i + 1 < segments.Count; i += 2)
            {
                p.MoveTo(segments[i]);
                p.LineTo(segments[i + 1]);
            }
            p.Stroke();
        }

        private static void FillCircle(Painter2D p, Vector2 c, float r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.Arc(c, r, 0f, 360f);
            p.ClosePath();
            p.Fill();
        }
    }
}
