using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>タイムラインの横方向の目盛り（ドープシートとカーブビューで共有）。</summary>
    public sealed class TimelineScale
    {
        public const float MinPixelsPerFrame = 1f;
        public const float MaxPixelsPerFrame = 60f;

        private float m_PixelsPerFrame = 8f;
        private float m_FirstFrame;

        public float LeftPadding { get; set; } = 6f;

        public float PixelsPerFrame
        {
            get => m_PixelsPerFrame;
            set
            {
                float v = Mathf.Clamp(value, MinPixelsPerFrame, MaxPixelsPerFrame);
                if (Mathf.Approximately(v, m_PixelsPerFrame)) return;
                m_PixelsPerFrame = v;
                Changed?.Invoke();
            }
        }

        /// <summary>左端のフレーム（負にはしない）。</summary>
        public float FirstFrame
        {
            get => m_FirstFrame;
            set
            {
                float v = Mathf.Max(0f, value);
                if (Mathf.Approximately(v, m_FirstFrame)) return;
                m_FirstFrame = v;
                Changed?.Invoke();
            }
        }

        public event Action Changed;

        public float FrameToX(float frame) => LeftPadding + (frame - m_FirstFrame) * m_PixelsPerFrame;
        public float XToFrame(float x) => (x - LeftPadding) / m_PixelsPerFrame + m_FirstFrame;
        public int XToNearestFrame(float x) => Mathf.Max(0, Mathf.RoundToInt(XToFrame(x)));

        /// <summary>pivotX を中心に拡大・縮小する。</summary>
        public void Zoom(float factor, float pivotX)
        {
            float pivotFrame = XToFrame(pivotX);
            float ppf = Mathf.Clamp(m_PixelsPerFrame * factor, MinPixelsPerFrame, MaxPixelsPerFrame);
            m_PixelsPerFrame = ppf;
            m_FirstFrame = Mathf.Max(0f, pivotFrame - (pivotX - LeftPadding) / ppf);
            Changed?.Invoke();
        }

        /// <summary>目盛りの間隔（フレーム）。ラベルが詰まりすぎない値。</summary>
        public int TickStep(float minPixels = 50f)
        {
            int[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1200 };
            foreach (var s in steps) if (s * m_PixelsPerFrame >= minPixels) return s;
            return steps[steps.Length - 1];
        }
    }

    /// <summary>
    /// トラックリストと簡易ドープシート（P1-UI-02、03）。
    /// 行: グループの見出しとトラック。各行の右側にキー（ひし形）を描く。
    /// 操作: キーのクリックで選択（Shift で追加）、ドラッグで移動（離したときに <see cref="KeyOperations.Move"/>）、
    /// 空いたところのクリックでフレームを移動、Delete で選択したキーの削除、K で選択したトラックにキー、
    /// Ctrl + ホイールで拡大縮小、Shift + ホイールで横スクロール。
    /// </summary>
    public sealed class TimelineView : VisualElement
    {
        public const float LabelWidth = 220f;
        public const float RowHeight = 18f;

        private static readonly Color s_KeyColor = new Color(0.85f, 0.85f, 0.85f);
        private static readonly Color s_KeySelectedColor = new Color(1f, 0.6f, 0.15f);
        private static readonly Color s_GroupKeyColor = new Color(0.6f, 0.65f, 0.75f);
        private static readonly Color s_PlayheadColor = new Color(1f, 0.25f, 0.25f);
        private static readonly Color s_RowBackground = new Color(0f, 0f, 0f, 0.08f);
        private static readonly Color s_SelectedRowBackground = new Color(0.25f, 0.45f, 0.8f, 0.25f);
        private static readonly Color s_LengthShade = new Color(0f, 0f, 0f, 0.18f);

        private readonly PanelContext m_Context;
        private readonly TimelineScale m_Scale;
        private readonly TrackListModel m_Model = new TrackListModel();
        private readonly List<TrackRow> m_Items = new List<TrackRow>();
        private readonly ListView m_List;
        private readonly RulerElement m_Ruler;
        private readonly List<KeyStrip> m_Strips = new List<KeyStrip>();

        // ドラッグ中のキーの移動（フレーム）
        private int m_DragDelta;
        private bool m_DraggingKeys;

        public TimelineView(PanelContext context, TimelineScale scale)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            m_Scale = scale ?? throw new ArgumentNullException(nameof(scale));
            focusable = true;
            style.flexGrow = 1;
            style.flexDirection = FlexDirection.Column;

            // 絞り込み
            var filterBar = new Toolbar();
            var search = new ToolbarSearchField();
            search.style.width = 160;
            var filter = context.Session?.Viewport.Filter;
            if (filter != null) search.value = filter.SearchText;
            search.RegisterValueChangedCallback(e => { if (filter != null) filter.SearchText = e.newValue; });
            filterBar.Add(search);
            if (filter != null)
            {
                filterBar.Add(FilterToggle("ui.filter.humanoid", filter.ShowHumanoid, v => filter.ShowHumanoid = v));
                filterBar.Add(FilterToggle("ui.filter.generic", filter.ShowGeneric, v => filter.ShowGeneric = v));
                filterBar.Add(FilterToggle("ui.filter.selected", filter.OnlySelected, v => filter.OnlySelected = v));
            }
            m_Model.OnlyKeyed = DenAniUserPrefs.OnlyKeyedTracks;
            filterBar.Add(FilterToggle("ui.filter.keyed", m_Model.OnlyKeyed, v =>
            {
                m_Model.OnlyKeyed = v;
                DenAniUserPrefs.OnlyKeyedTracks = v;
                Refresh();
            }));
            Add(filterBar);

            // ルーラー
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.height = 20;
            var corner = new Label(context.Document != null ? context.Document.Name : string.Empty);
            corner.style.width = LabelWidth;
            corner.style.unityTextAlign = TextAnchor.MiddleLeft;
            corner.style.overflow = Overflow.Hidden;
            header.Add(corner);
            m_Ruler = new RulerElement(this);
            header.Add(m_Ruler);
            Add(header);

            m_List = new ListView(m_Items, RowHeight, MakeRow, BindRow)
            {
                selectionType = SelectionType.None,
            };
            m_List.style.flexGrow = 1;
            Add(m_List);

            RegisterCallback<KeyDownEvent>(OnKeyDown);
            RegisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
            m_Scale.Changed += RepaintStrips;
            if (filter != null) filter.Changed += Refresh;
            context.Changed += OnChanged;
            context.RegisterCleanup(() =>
            {
                m_Scale.Changed -= RepaintStrips;
                if (filter != null) filter.Changed -= Refresh;
            });
            Refresh();
        }

        public PanelContext Context => m_Context;
        public TimelineScale Scale => m_Scale;
        public TrackListModel Model => m_Model;
        public IReadOnlyList<TrackRow> Items => m_Items;

        private Toggle FilterToggle(string key, bool value, Action<bool> set)
        {
            var t = new ToolbarToggle { text = UiText.Get(key), value = value };
            t.RegisterValueChangedCallback(e => set(e.newValue));
            return t;
        }

        private void OnChanged(PanelChange change)
        {
            if ((change & (PanelChange.Document | PanelChange.Selection)) != 0)
            {
                if ((change & PanelChange.Document) != 0 || (m_Context.Session?.Viewport.Filter.OnlySelected ?? false)) Refresh();
                else RepaintStrips();
            }
            else if ((change & PanelChange.Time) != 0) RepaintStrips();
        }

        /// <summary>行を作り直す。</summary>
        public void Refresh()
        {
            var session = m_Context.Session;
            m_Model.Rebuild(session?.Document, session?.Viewport.Filter, session?.Viewport.Selection);
            m_Items.Clear();
            m_Items.AddRange(m_Model.Rows);
            m_List.RefreshItems();
            RepaintStrips();
        }

        private void RepaintStrips()
        {
            m_Ruler.MarkDirtyRepaint();
            m_Ruler.UpdateLabels();
            foreach (var s in m_Strips) s.MarkDirtyRepaint();
        }

        private VisualElement MakeRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.height = RowHeight;
            var label = new Label();
            label.name = "label";
            label.style.width = LabelWidth;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.overflow = Overflow.Hidden;
            label.RegisterCallback<PointerDownEvent>(e => OnLabelPointerDown(label, e));
            row.Add(label);
            var strip = new KeyStrip(this);
            row.Add(strip);
            m_Strips.Add(strip);
            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            var row = index >= 0 && index < m_Items.Count ? m_Items[index] : null;
            var label = element.Q<Label>("label");
            var strip = element.Q<KeyStrip>();
            label.userData = row;
            strip.Row = row;
            if (row == null)
            {
                label.text = string.Empty;
                return;
            }
            string prefix = row.Kind == TrackRowKind.Group ? (row.Expanded ? "▾ " : "▸ ") : "    ";
            string suffix = row.Kind == TrackRowKind.Group ? $" ({row.Members.Count})" : (row.Locked ? " [L]" : string.Empty);
            label.text = prefix + row.Title + suffix;
            label.style.unityFontStyleAndWeight = row.Kind == TrackRowKind.Group ? FontStyle.Bold : FontStyle.Normal;
            label.style.color = row.Style?.LabelColor is Color c ? new StyleColor(c) : new StyleColor(StyleKeyword.Null);
            label.tooltip = row.Style?.Tooltip ?? row.Title;
            bool selected = IsRowSelected(row);
            element.style.backgroundColor = selected ? s_SelectedRowBackground : (index % 2 == 0 ? s_RowBackground : Color.clear);
            strip.MarkDirtyRepaint();
        }

        private bool IsRowSelected(TrackRow row)
        {
            var sel = m_Context.Session?.Viewport.Selection;
            if (sel == null || row == null) return false;
            foreach (var id in row.Members) if (!sel.IsTrackSelected(id)) return false;
            return row.Members.Count > 0;
        }

        private void OnLabelPointerDown(Label label, PointerDownEvent e)
        {
            if (!(label.userData is TrackRow row)) return;
            if (row.Kind == TrackRowKind.Group && e.localPosition.x < 16f + row.Depth * 10f)
            {
                m_Model.Toggle(row.GroupKey);
                Refresh();
                e.StopPropagation();
                return;
            }
            SelectRow(row, e.shiftKey || e.actionKey);
            e.StopPropagation();
        }

        /// <summary>行のトラックを選択する（additive なら追加・解除）。</summary>
        public void SelectRow(TrackRow row, bool additive)
        {
            var sel = m_Context.Session?.Viewport.Selection;
            if (sel == null || row == null) return;
            if (!additive) sel.SetTracks(row.Members);
            else if (IsRowSelected(row)) foreach (var id in row.Members) sel.RemoveTrack(id);
            else foreach (var id in row.Members) sel.AddTrack(id);
            m_List.RefreshItems();
        }

        private void OnKeyDown(KeyDownEvent e)
        {
            var session = m_Context.Session;
            if (session == null) return;
            switch (e.keyCode)
            {
                case KeyCode.Delete:
                case KeyCode.Backspace:
                    DeleteSelectedKeys();
                    e.StopPropagation();
                    break;
                case KeyCode.K:
                    TimelineCommands.KeySelectedTracks(m_Context);
                    e.StopPropagation();
                    break;
                case KeyCode.LeftArrow:
                    TimelineCommands.StepFrame(m_Context, -1);
                    e.StopPropagation();
                    break;
                case KeyCode.RightArrow:
                    TimelineCommands.StepFrame(m_Context, 1);
                    e.StopPropagation();
                    break;
            }
        }

        /// <summary>選択したキーを削除する。</summary>
        public void DeleteSelectedKeys()
        {
            var session = m_Context.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (m_Context.Run(KeyOperations.Delete(session.Document, keys))) session.Viewport.Selection.ClearKeys();
        }

        private void OnWheel(WheelEvent e)
        {
            if (e.actionKey || e.ctrlKey)
            {
                float x = this.ChangeCoordinatesTo(m_Ruler, e.localMousePosition).x;
                m_Scale.Zoom(e.delta.y > 0 ? 1f / 1.2f : 1.2f, x);
                e.StopPropagation();
            }
            else if (e.shiftKey)
            {
                m_Scale.FirstFrame += (e.delta.y > 0 ? 1f : -1f) * 40f / m_Scale.PixelsPerFrame;
                e.StopPropagation();
            }
        }

        // ---------------- キーのドラッグ ----------------

        internal int DragDelta => m_DraggingKeys ? m_DragDelta : 0;

        internal void BeginKeyDrag()
        {
            m_DraggingKeys = true;
            m_DragDelta = 0;
        }

        internal void UpdateKeyDrag(int delta)
        {
            if (!m_DraggingKeys || delta == m_DragDelta) return;
            m_DragDelta = delta;
            RepaintStrips();
        }

        internal void EndKeyDrag()
        {
            if (!m_DraggingKeys) return;
            int delta = m_DragDelta;
            m_DraggingKeys = false;
            m_DragDelta = 0;
            var session = m_Context.Session;
            if (session == null || delta == 0)
            {
                RepaintStrips();
                return;
            }
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            var result = KeyOperations.Move(session.Document, keys, delta);
            if (m_Context.Run(result))
            {
                // 移動後のキーを選択し直す
                float fps = session.Document.FrameRate;
                var moved = new List<KeyRef>();
                foreach (var k in keys)
                {
                    if (!session.Document.TryGetTrack(k.Track, out var track)) continue;
                    int i = track.Curve.FindKeyIndex(k.Time + delta / fps, 0.5f / fps);
                    if (i >= 0) moved.Add(new KeyRef(k.Track, track.Curve[i].Time));
                }
                session.Viewport.Selection.SetKeys(moved);
            }
            RepaintStrips();
        }

        internal void SetFrameFromX(float x)
        {
            var session = m_Context.Session;
            if (session == null) return;
            session.Viewport.Time.SetFrame(m_Scale.XToNearestFrame(x));
        }

        /// <summary>行の時刻ごとのキー（Group はメンバーの時刻をまとめる）。</summary>
        internal static void CollectKeyTimes(IReadOnlyClipDocument doc, TrackRow row, List<float> times)
        {
            times.Clear();
            if (doc == null || row == null) return;
            foreach (var id in row.Members)
            {
                if (!doc.TryGetTrack(id, out var track)) continue;
                foreach (var k in track.Curve.Keys) times.Add(k.Time);
            }
            if (row.Members.Count > 1)
            {
                times.Sort();
                int w = 0;
                for (int i = 0; i < times.Count; i++)
                    if (w == 0 || times[i] - times[w - 1] > Curve.DefaultTimeTolerance) times[w++] = times[i];
                times.RemoveRange(w, times.Count - w);
            }
        }

        /// <summary>行の中で time にあるキー（メンバーのトラックごと）。</summary>
        internal static void CollectKeysAt(IReadOnlyClipDocument doc, TrackRow row, float time, float tolerance, List<KeyRef> result)
        {
            foreach (var id in row.Members)
            {
                if (!doc.TryGetTrack(id, out var track)) continue;
                int i = track.Curve.FindKeyIndex(time, tolerance);
                if (i >= 0) result.Add(new KeyRef(id, track.Curve[i].Time));
            }
        }

        // ---------------- 行のキーの帯 ----------------

        private sealed class KeyStrip : VisualElement
        {
            private readonly TimelineView m_Owner;
            private readonly List<float> m_Times = new List<float>();
            private bool m_PointerDown;
            private float m_DownX;

            public KeyStrip(TimelineView owner)
            {
                m_Owner = owner;
                style.flexGrow = 1;
                style.overflow = Overflow.Hidden;
                generateVisualContent += Draw;
                RegisterCallback<PointerDownEvent>(OnPointerDown);
                RegisterCallback<PointerMoveEvent>(OnPointerMove);
                RegisterCallback<PointerUpEvent>(OnPointerUp);
                RegisterCallback<PointerCaptureOutEvent>(_ => { if (m_PointerDown) { m_PointerDown = false; m_Owner.EndKeyDrag(); } });
            }

            public TrackRow Row { get; set; }

            private void Draw(MeshGenerationContext mgc)
            {
                var ctx = m_Owner.m_Context;
                var doc = ctx.Document;
                var rect = contentRect;
                if (doc == null || rect.width <= 0f) return;
                var p = mgc.painter2D;
                var scale = m_Owner.m_Scale;
                // クリップの長さの外を暗く
                float endX = scale.FrameToX(doc.LengthFrames);
                if (endX < rect.width) FillRect(p, new Rect(Mathf.Max(0f, endX), 0f, rect.width - Mathf.Max(0f, endX), rect.height), s_LengthShade);

                if (Row != null)
                {
                    CollectKeyTimes(doc, Row, m_Times);
                    var sel = ctx.Session.Viewport.Selection;
                    float fps = doc.FrameRate;
                    int delta = m_Owner.DragDelta;
                    var keyColor = Row.Style?.KeyColor ?? (Row.Kind == TrackRowKind.Group ? s_GroupKeyColor : s_KeyColor);
                    var tmp = new List<KeyRef>();
                    foreach (float t in m_Times)
                    {
                        tmp.Clear();
                        CollectKeysAt(doc, Row, t, Curve.DefaultTimeTolerance, tmp);
                        bool selected = tmp.Count > 0;
                        foreach (var k in tmp) if (!sel.IsKeySelected(k)) { selected = false; break; }
                        float frame = (float)FrameMath.TimeToFrame(t, fps) + (selected ? delta : 0);
                        float x = scale.FrameToX(frame);
                        if (x < -6f || x > rect.width + 6f) continue;
                        DrawDiamond(p, new Vector2(x, rect.height * 0.5f), 4.5f, selected ? s_KeySelectedColor : keyColor);
                    }
                }

                float px = scale.FrameToX(ctx.CurrentFrame);
                if (px >= 0f && px <= rect.width)
                {
                    p.strokeColor = s_PlayheadColor;
                    p.lineWidth = 1f;
                    p.BeginPath();
                    p.MoveTo(new Vector2(px, 0f));
                    p.LineTo(new Vector2(px, rect.height));
                    p.Stroke();
                }
            }

            private void OnPointerDown(PointerDownEvent e)
            {
                if (e.button != 0 || Row == null) return;
                var ctx = m_Owner.m_Context;
                var session = ctx.Session;
                if (session == null) return;
                m_Owner.Focus();
                var doc = session.Document;
                float fps = doc.FrameRate;
                var scale = m_Owner.m_Scale;
                CollectKeyTimes(doc, Row, m_Times);
                float hitTime = float.NaN;
                float best = 6f;
                foreach (float t in m_Times)
                {
                    float d = Mathf.Abs(scale.FrameToX((float)FrameMath.TimeToFrame(t, fps)) - e.localPosition.x);
                    if (d <= best) { best = d; hitTime = t; }
                }
                var sel = session.Viewport.Selection;
                bool additive = e.shiftKey || e.actionKey;
                if (float.IsNaN(hitTime))
                {
                    if (!additive) sel.ClearKeys();
                    m_Owner.SelectRow(Row, additive);
                    m_Owner.SetFrameFromX(e.localPosition.x);
                    return;
                }
                var keys = new List<KeyRef>();
                CollectKeysAt(doc, Row, hitTime, Curve.DefaultTimeTolerance, keys);
                bool allSelected = keys.Count > 0;
                foreach (var k in keys) if (!sel.IsKeySelected(k)) { allSelected = false; break; }
                if (additive)
                {
                    if (allSelected) foreach (var k in keys) sel.RemoveKey(k);
                    else foreach (var k in keys) sel.AddKey(k);
                }
                else if (!allSelected) sel.SetKeys(keys);
                if (!additive && !Row.Members.TrueForAll(sel.IsTrackSelected)) sel.SetTracks(Row.Members);

                m_PointerDown = true;
                m_DownX = e.localPosition.x;
                m_Owner.BeginKeyDrag();
                this.CapturePointer(e.pointerId);
                e.StopPropagation();
            }

            private void OnPointerMove(PointerMoveEvent e)
            {
                if (!m_PointerDown || !this.HasPointerCapture(e.pointerId)) return;
                int delta = Mathf.RoundToInt((e.localPosition.x - m_DownX) / m_Owner.m_Scale.PixelsPerFrame);
                m_Owner.UpdateKeyDrag(delta);
            }

            private void OnPointerUp(PointerUpEvent e)
            {
                if (!m_PointerDown) return;
                m_PointerDown = false;
                if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                m_Owner.EndKeyDrag();
            }
        }

        // ---------------- ルーラー ----------------

        private sealed class RulerElement : VisualElement
        {
            private readonly TimelineView m_Owner;
            private readonly List<Label> m_Labels = new List<Label>();
            private bool m_Scrubbing;

            public RulerElement(TimelineView owner)
            {
                m_Owner = owner;
                style.flexGrow = 1;
                style.overflow = Overflow.Hidden;
                style.backgroundColor = new Color(0f, 0f, 0f, 0.15f);
                generateVisualContent += Draw;
                RegisterCallback<GeometryChangedEvent>(_ => UpdateLabels());
                RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    m_Scrubbing = true;
                    this.CapturePointer(e.pointerId);
                    m_Owner.SetFrameFromX(e.localPosition.x);
                    e.StopPropagation();
                });
                RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (m_Scrubbing && this.HasPointerCapture(e.pointerId)) m_Owner.SetFrameFromX(e.localPosition.x);
                });
                RegisterCallback<PointerUpEvent>(e =>
                {
                    m_Scrubbing = false;
                    if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                });
            }

            public void UpdateLabels()
            {
                var scale = m_Owner.m_Scale;
                float width = contentRect.width;
                int step = scale.TickStep();
                int first = Mathf.Max(0, Mathf.FloorToInt(scale.FirstFrame / step) * step);
                int n = 0;
                if (!float.IsNaN(width) && width > 0f)
                {
                    for (int f = first; scale.FrameToX(f) <= width && n < 64; f += step, n++)
                    {
                        if (n >= m_Labels.Count)
                        {
                            var l = new Label();
                            l.style.position = Position.Absolute;
                            l.style.fontSize = 9;
                            l.style.top = 0;
                            l.pickingMode = PickingMode.Ignore;
                            m_Labels.Add(l);
                            Add(l);
                        }
                        var label = m_Labels[n];
                        label.text = f.ToString();
                        label.style.left = scale.FrameToX(f) + 2f;
                        label.style.display = DisplayStyle.Flex;
                    }
                }
                for (int i = n; i < m_Labels.Count; i++) m_Labels[i].style.display = DisplayStyle.None;
            }

            private void Draw(MeshGenerationContext mgc)
            {
                var rect = contentRect;
                if (rect.width <= 0f) return;
                var p = mgc.painter2D;
                var scale = m_Owner.m_Scale;
                int step = scale.TickStep();
                int minor = Mathf.Max(1, step / 5);
                int first = Mathf.Max(0, Mathf.FloorToInt(scale.FirstFrame / minor) * minor);
                p.strokeColor = new Color(0.6f, 0.6f, 0.6f);
                p.lineWidth = 1f;
                p.BeginPath();
                for (int f = first; ; f += minor)
                {
                    float x = scale.FrameToX(f);
                    if (x > rect.width) break;
                    float h = f % step == 0 ? rect.height : rect.height * 0.35f;
                    p.MoveTo(new Vector2(x, rect.height));
                    p.LineTo(new Vector2(x, rect.height - h));
                }
                p.Stroke();
                var ctx = m_Owner.m_Context;
                float px = scale.FrameToX(ctx.CurrentFrame);
                if (px >= 0f && px <= rect.width)
                {
                    p.strokeColor = s_PlayheadColor;
                    p.lineWidth = 2f;
                    p.BeginPath();
                    p.MoveTo(new Vector2(px, 0f));
                    p.LineTo(new Vector2(px, rect.height));
                    p.Stroke();
                }
            }
        }

        // ---------------- 描画の補助 ----------------

        internal static void FillRect(Painter2D p, Rect r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMax));
            p.LineTo(new Vector2(r.xMin, r.yMax));
            p.ClosePath();
            p.Fill();
        }

        internal static void DrawDiamond(Painter2D p, Vector2 c, float r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(c.x, c.y - r));
            p.LineTo(new Vector2(c.x + r, c.y));
            p.LineTo(new Vector2(c.x, c.y + r));
            p.LineTo(new Vector2(c.x - r, c.y));
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>タイムラインとトランスポートの共通の操作。</summary>
    public static class TimelineCommands
    {
        /// <summary>選択したトラックの今の値（仮ポーズを含む）を現在フレームにキーとして登録する。</summary>
        public static bool KeySelectedTracks(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            var values = new ChannelValues();
            float time = context.CurrentTime;
            foreach (var id in session.Viewport.Selection.Tracks)
            {
                if (!session.Document.TryGetTrack(id, out var track) || track.Passthrough) continue;
                if (session.Overrides.TryGetOverride(track.Channel, out float v)) values.Set(track.Channel, v);
                else if (track.Curve.Count > 0) values.Set(track.Channel, track.Curve.Evaluate(time));
            }
            if (values.Count == 0) return false;
            return context.Run(CommitOverridesOperation.Build(session.Document, values, context.CurrentFrame), removePending: true);
        }

        /// <summary>仮ポーズを現在フレームにキーとして登録する。</summary>
        public static bool KeyPending(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Overrides.IsEmpty) return false;
            var result = CommitOverridesOperation.Run(session);
            context.Report(result);
            return result.Executed;
        }

        /// <summary>現在フレームを delta だけ動かす。</summary>
        public static void StepFrame(PanelContext context, int delta)
        {
            var session = context?.Session;
            if (session == null) return;
            session.Viewport.Time.SetFrame(Mathf.Max(0, session.Viewport.Time.CurrentFrame + delta));
        }
    }
}
