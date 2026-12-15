using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// 簡易カーブビュー（P1-UI-04 の最小版）。選択した最初のトラックのカーブを、タイムラインと同じ横の目盛りで描く。
    /// 縦は表示範囲の値に合わせて自動で拡大する。キーをクリックで選択、縦にドラッグして離すと値を変える（<see cref="KeyOperations.SetKeyValue"/>）。
    /// </summary>
    public sealed class CurveView : VisualElement
    {
        private static readonly Color s_CurveColor = new Color(0.35f, 0.85f, 0.45f);
        private static readonly Color s_KeyColor = new Color(0.9f, 0.9f, 0.9f);
        private static readonly Color s_KeySelectedColor = new Color(1f, 0.6f, 0.15f);
        private static readonly Color s_ZeroColor = new Color(1f, 1f, 1f, 0.15f);
        private static readonly Color s_PlayheadColor = new Color(1f, 0.25f, 0.25f);

        private readonly PanelContext m_Context;
        private readonly TimelineScale m_Scale;
        private readonly Label m_Title;
        private readonly VisualElement m_Plot;
        private float m_Min = -1f, m_Max = 1f;
        private KeyRef? m_DragKey;
        private float m_DragValue;
        private float m_DownY;
        private float m_DownValue;

        public CurveView(PanelContext context, TimelineScale scale)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            m_Scale = scale ?? throw new ArgumentNullException(nameof(scale));
            style.flexGrow = 1;
            style.flexDirection = FlexDirection.Row;
            m_Title = new Label();
            m_Title.style.width = TimelineView.LabelWidth;
            m_Title.style.whiteSpace = WhiteSpace.Normal;
            m_Title.style.unityTextAlign = TextAnchor.UpperLeft;
            Add(m_Title);
            m_Plot = new VisualElement();
            m_Plot.style.flexGrow = 1;
            m_Plot.style.overflow = Overflow.Hidden;
            m_Plot.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
            m_Plot.tooltip = UiText.Get("ui.curve.plot.tooltip");
            m_Plot.generateVisualContent += Draw;
            m_Plot.RegisterCallback<PointerDownEvent>(OnPointerDown);
            m_Plot.RegisterCallback<PointerMoveEvent>(OnPointerMove);
            m_Plot.RegisterCallback<PointerUpEvent>(OnPointerUp);
            Add(m_Plot);
            context.Changed += OnChanged;
            scale.Changed += Repaint;
            context.RegisterCleanup(() => scale.Changed -= Repaint);
            Repaint();
        }

        /// <summary>表示しているトラック（無ければ無効な ID）。</summary>
        public TrackId CurrentTrack
        {
            get
            {
                var session = m_Context.Session;
                if (session == null) return default;
                var sel = session.Viewport.Selection;
                foreach (var id in sel.Tracks) if (session.Document.TryGetTrack(id, out _)) return id;
                foreach (var k in sel.Keys) if (session.Document.TryGetTrack(k.Track, out _)) return k.Track;
                return default;
            }
        }

        private void OnChanged(PanelChange change)
        {
            if ((change & (PanelChange.Document | PanelChange.Selection | PanelChange.Time)) != 0) Repaint();
        }

        private void Repaint()
        {
            var session = m_Context.Session;
            var id = CurrentTrack;
            if (session != null && session.Document.TryGetTrack(id, out var track))
                m_Title.text = TrackListModel.GetTrackTitle(track.Channel) + "\n" + track.Channel.ToString();
            else m_Title.text = UiText.Get("ui.curve.none");
            m_Plot.MarkDirtyRepaint();
        }

        private bool TryGetCurve(out IReadOnlyTrack track)
        {
            track = null;
            var session = m_Context.Session;
            return session != null && session.Document.TryGetTrack(CurrentTrack, out track);
        }

        private void UpdateRange(IReadOnlyCurve curve, float width, float fps)
        {
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var k in curve.Keys)
            {
                min = Mathf.Min(min, k.Value);
                max = Mathf.Max(max, k.Value);
            }
            for (float x = 0f; x <= width; x += 8f)
            {
                float v = curve.Evaluate(Mathf.Max(0f, m_Scale.XToFrame(x)) / fps);
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                min = Mathf.Min(min, v);
                max = Mathf.Max(max, v);
            }
            if (m_DragKey.HasValue)
            {
                min = Mathf.Min(min, m_DragValue);
                max = Mathf.Max(max, m_DragValue);
            }
            if (float.IsInfinity(min)) { min = -1f; max = 1f; }
            if (max - min < 1e-4f) { min -= 0.5f; max += 0.5f; }
            float pad = (max - min) * 0.1f;
            m_Min = min - pad;
            m_Max = max + pad;
        }

        private float ValueToY(float v, float height) => (1f - (v - m_Min) / (m_Max - m_Min)) * height;
        private float YToValue(float y, float height) => m_Min + (1f - y / Mathf.Max(1f, height)) * (m_Max - m_Min);

        private void Draw(MeshGenerationContext mgc)
        {
            var rect = m_Plot.contentRect;
            if (rect.width <= 0f || rect.height <= 0f) return;
            var p = mgc.painter2D;
            if (!TryGetCurve(out var track) || track.Curve.Count == 0) return;
            var doc = m_Context.Document;
            float fps = doc.FrameRate;
            var curve = track.Curve;
            if (!m_DragKey.HasValue) UpdateRange(curve, rect.width, fps);

            if (m_Min < 0f && m_Max > 0f)
            {
                float zy = ValueToY(0f, rect.height);
                p.strokeColor = s_ZeroColor;
                p.lineWidth = 1f;
                p.BeginPath();
                p.MoveTo(new Vector2(0f, zy));
                p.LineTo(new Vector2(rect.width, zy));
                p.Stroke();
            }

            p.strokeColor = s_CurveColor;
            p.lineWidth = 1.5f;
            p.BeginPath();
            bool first = true;
            for (float x = 0f; x <= rect.width; x += 2f)
            {
                float t = Mathf.Max(0f, m_Scale.XToFrame(x)) / fps;
                float v = curve.Evaluate(t);
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                var pt = new Vector2(x, ValueToY(v, rect.height));
                if (first) { p.MoveTo(pt); first = false; }
                else p.LineTo(pt);
            }
            p.Stroke();

            var sel = m_Context.Session.Viewport.Selection;
            foreach (var k in curve.Keys)
            {
                var r = new KeyRef(track.Id, k.Time);
                bool dragging = m_DragKey.HasValue && m_DragKey.Value.Equals(r);
                float v = dragging ? m_DragValue : k.Value;
                float x = m_Scale.FrameToX((float)FrameMath.TimeToFrame(k.Time, fps));
                if (x < -5f || x > rect.width + 5f) continue;
                TimelineView.DrawDiamond(p, new Vector2(x, ValueToY(v, rect.height)), 4f, sel.IsKeySelected(r) || dragging ? s_KeySelectedColor : s_KeyColor);
            }

            float px = m_Scale.FrameToX(m_Context.CurrentFrame);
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
            if (e.button != 0 || !TryGetCurve(out var track)) return;
            var rect = m_Plot.contentRect;
            float fps = m_Context.Document.FrameRate;
            float best = 7f;
            Key? hit = null;
            foreach (var k in track.Curve.Keys)
            {
                var pt = new Vector2(m_Scale.FrameToX((float)FrameMath.TimeToFrame(k.Time, fps)), ValueToY(k.Value, rect.height));
                float d = Vector2.Distance(pt, (Vector2)e.localPosition);
                if (d <= best) { best = d; hit = k; }
            }
            var sel = m_Context.Session.Viewport.Selection;
            if (!hit.HasValue)
            {
                m_Context.Session.Viewport.Time.SetFrame(m_Scale.XToNearestFrame(e.localPosition.x));
                return;
            }
            var r = new KeyRef(track.Id, hit.Value.Time);
            if (e.shiftKey) sel.AddKey(r);
            else sel.SetKeys(new List<KeyRef> { r });
            m_DragKey = r;
            m_DragValue = hit.Value.Value;
            m_DownValue = hit.Value.Value;
            m_DownY = e.localPosition.y;
            m_Plot.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (!m_DragKey.HasValue || !m_Plot.HasPointerCapture(e.pointerId)) return;
            float h = m_Plot.contentRect.height;
            m_DragValue = m_DownValue + (YToValue(e.localPosition.y, h) - YToValue(m_DownY, h));
            m_Plot.MarkDirtyRepaint();
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!m_DragKey.HasValue) return;
            if (m_Plot.HasPointerCapture(e.pointerId)) m_Plot.ReleasePointer(e.pointerId);
            var key = m_DragKey.Value;
            float value = m_DragValue;
            m_DragKey = null;
            if (!Mathf.Approximately(value, m_DownValue) && m_Context.Session != null)
                m_Context.Run(KeyOperations.SetKeyValue(m_Context.Session.Document, key, value));
            m_Plot.MarkDirtyRepaint();
        }
    }
}
