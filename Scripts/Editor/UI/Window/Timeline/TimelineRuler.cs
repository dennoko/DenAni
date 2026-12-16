using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    // ---------------- ルーラー ----------------

    internal sealed class TimelineRuler : VisualElement
    {
        private const float HandleHalfWidth = 4f;
        private const float HandleHeight = 9f;

        private readonly TimelineView m_Owner;
        private readonly List<Label> m_Labels = new List<Label>();
        private readonly List<Label> m_Intervals = new List<Label>();
        private readonly List<int> m_Frames = new List<int>();
        private bool m_Scrubbing;
        // 伸縮のハンドルのドラッグ（0 = なし、-1 = 始まりの端、1 = 終わりの端）
        private int m_StretchEdge;
        private int m_StretchStart, m_StretchEnd, m_StretchFrame;

        public TimelineRuler(TimelineView owner)
        {
            m_Owner = owner;
            style.flexGrow = 1;
            style.overflow = Overflow.Hidden;
            style.backgroundColor = UiColors.TimelineRulerBackground;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => UpdateLabels());
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
        }

        private bool TryGetSelectionRange(out int start, out int end)
        {
            var session = m_Owner.Context.Session;
            start = end = 0;
            if (session == null) return false;
            return TimelineCommands.TryGetSelectedKeyRange(m_Owner.Context.EditDocument, session.Viewport.Selection, out start, out end);
        }

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            var scale = m_Owner.Scale;
            float h = contentRect.height;
            if (TryGetSelectionRange(out int start, out int end) && e.localPosition.y >= h - HandleHeight - 3f)
            {
                float xs = scale.FrameToX(start), xe = scale.FrameToX(end);
                int edge = 0;
                if (Mathf.Abs(e.localPosition.x - xe) <= HandleHalfWidth + 2f) edge = 1;
                else if (Mathf.Abs(e.localPosition.x - xs) <= HandleHalfWidth + 2f) edge = -1;
                if (edge != 0)
                {
                    m_StretchEdge = edge;
                    m_StretchStart = start;
                    m_StretchEnd = end;
                    m_StretchFrame = edge > 0 ? end : start;
                    this.CapturePointer(e.pointerId);
                    e.StopPropagation();
                    return;
                }
            }
            m_Scrubbing = true;
            this.CapturePointer(e.pointerId);
            m_Owner.SetFrameFromX(e.localPosition.x);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            if (m_StretchEdge != 0)
            {
                int f = m_Owner.Scale.XToNearestFrame(e.localPosition.x);
                f = m_StretchEdge > 0 ? Mathf.Max(m_StretchStart + 1, f) : Mathf.Min(m_StretchEnd - 1, f);
                if (f != m_StretchFrame)
                {
                    m_StretchFrame = f;
                    MarkDirtyRepaint();
                }
                return;
            }
            if (m_Scrubbing) m_Owner.SetFrameFromX(e.localPosition.x);
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
            m_Scrubbing = false;
            if (m_StretchEdge == 0) return;
            bool dragEnd = m_StretchEdge > 0;
            m_StretchEdge = 0;
            float factor = TimelineCommands.ComputeStretchFactor(m_StretchStart, m_StretchEnd, dragEnd, m_StretchFrame);
            if (!Mathf.Approximately(factor, 1f))
                TimelineCommands.ScaleSelectedKeys(m_Owner.Context, dragEnd ? m_StretchStart : m_StretchEnd, factor);
            MarkDirtyRepaint();
        }

        // 直前にラベルを作った入力（時刻だけが変わったときは作り直さない。IM10）
        private bool m_LabelKeyValid;
        private float m_LabelFirst, m_LabelPpf, m_LabelWidth;
        private long m_LabelRevision;
        private int m_LabelSelHash;
        private int m_LabelLayer;

        public void UpdateLabels()
        {
            var scale = m_Owner.Scale;
            float width = contentRect.width;
            var sess = m_Owner.Context.Session;
            long rev = sess?.Document != null ? sess.Document.Revision : -1;
            int layer = LayerEditView.CacheSalt(sess);
            int selHash = 17;
            if (sess != null)
            {
                var selTracks = sess.Viewport.Selection.Tracks;
                selHash = selTracks.Count;
                for (int i = 0; i < selTracks.Count; i++) selHash = selHash * 31 + selTracks[i].GetHashCode();
            }
            if (m_LabelKeyValid && m_LabelFirst == scale.FirstFrame && m_LabelPpf == scale.PixelsPerFrame &&
                m_LabelWidth == width && m_LabelRevision == rev && m_LabelSelHash == selHash && m_LabelLayer == layer) return;
            m_LabelKeyValid = true;
            m_LabelFirst = scale.FirstFrame; m_LabelPpf = scale.PixelsPerFrame; m_LabelWidth = width;
            m_LabelRevision = rev; m_LabelSelHash = selHash; m_LabelLayer = layer;
            int step = scale.TickStep();
            int first = Mathf.Max(0, Mathf.FloorToInt(scale.FirstFrame / step) * step);
            int n = 0;
            if (!float.IsNaN(width) && width > 0f)
            {
                for (int f = first; scale.FrameToX(f) <= width && n < 64; f += step, n++)
                {
                    var label = GetLabel(m_Labels, n, 9, 0f, Color.clear);
                    label.text = f.ToString();
                    label.style.left = scale.FrameToX(f) + 2f;
                    label.style.display = DisplayStyle.Flex;
                }
            }
            for (int i = n; i < m_Labels.Count; i++) m_Labels[i].style.display = DisplayStyle.None;

            // キーの間のフレーム数（選んだトラック、無ければ全体）
            int m = 0;
            var session = m_Owner.Context.Session;
            if (session != null && !float.IsNaN(width) && width > 0f)
            {
                var sel = session.Viewport.Selection;
                KeyNavigation.CollectKeyFrames(m_Owner.Context.EditDocument, sel.Tracks.Count > 0 ? sel.Tracks : null, m_Frames);
                foreach (var (a, b) in RulerIntervals.Compute(m_Frames, scale.PixelsPerFrame))
                {
                    float x = scale.FrameToX((a + b) * 0.5f);
                    if (x < -20f || x > width + 20f) continue;
                    if (m >= 128) break;
                    var label = GetLabel(m_Intervals, m, 8, 13f, UiColors.TimelineInterval);
                    label.text = (b - a).ToString();
                    label.style.left = x - 6f;
                    label.style.display = DisplayStyle.Flex;
                    m++;
                }
            }
            for (int i = m; i < m_Intervals.Count; i++) m_Intervals[i].style.display = DisplayStyle.None;
        }

        private Label GetLabel(List<Label> pool, int index, int fontSize, float top, Color color)
        {
            while (index >= pool.Count)
            {
                var l = new Label();
                l.style.position = Position.Absolute;
                l.style.fontSize = fontSize;
                l.style.top = top;
                if (color.a > 0f) l.style.color = color;
                l.pickingMode = PickingMode.Ignore;
                pool.Add(l);
                Add(l);
            }
            return pool[index];
        }

        private void Draw(MeshGenerationContext mgc)
        {
            var rect = contentRect;
            if (rect.width <= 0f) return;
            var p = mgc.painter2D;
            var scale = m_Owner.Scale;
            int step = scale.TickStep();
            int minor = Mathf.Max(1, step / 5);
            int first = Mathf.Max(0, Mathf.FloorToInt(scale.FirstFrame / minor) * minor);
            p.strokeColor = UiColors.TimelineTick;
            p.lineWidth = 1f;
            p.BeginPath();
            for (int f = first; ; f += minor)
            {
                float x = scale.FrameToX(f);
                if (x > rect.width) break;
                float h = f % step == 0 ? rect.height * 0.5f : rect.height * 0.2f;
                p.MoveTo(new Vector2(x, rect.height));
                p.LineTo(new Vector2(x, rect.height - h));
            }
            p.Stroke();

            // 選んだキーの範囲と、伸縮のハンドル
            if (TryGetSelectionRange(out int start, out int end))
            {
                if (m_StretchEdge > 0) end = m_StretchFrame;
                else if (m_StretchEdge < 0) start = m_StretchFrame;
                float xs = scale.FrameToX(start), xe = scale.FrameToX(end);
                TimelineDrawing.FillRect(p, new Rect(xs, rect.height - 3f, xe - xs, 3f), UiColors.WithAlpha(UiColors.Accent, 0.5f));
                TimelineDrawing.FillRect(p, new Rect(xs - HandleHalfWidth, rect.height - HandleHeight, HandleHalfWidth * 2f, HandleHeight), UiColors.Accent);
                TimelineDrawing.FillRect(p, new Rect(xe - HandleHalfWidth, rect.height - HandleHeight, HandleHalfWidth * 2f, HandleHeight), UiColors.Accent);
            }

            var ctx = m_Owner.Context;
            float px = scale.FrameToX(ctx.CurrentFrame);
            if (px >= 0f && px <= rect.width)
            {
                p.strokeColor = UiColors.Playhead;
                p.lineWidth = 2f;
                p.BeginPath();
                p.MoveTo(new Vector2(px, 0f));
                p.LineTo(new Vector2(px, rect.height));
                p.Stroke();
            }
        }
    }
}
