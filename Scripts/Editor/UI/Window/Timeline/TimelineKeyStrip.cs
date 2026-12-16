using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    // ---------------- 行のキーの帯 ----------------

    internal sealed class TimelineKeyStrip : VisualElement
    {
        private readonly TimelineView m_Owner;
        private readonly List<float> m_Times = new List<float>();
        private readonly List<KeyRef> m_Tmp = new List<KeyRef>();
        private bool m_PointerDown;
        private float m_DownX;
        private bool m_MarqueeActive, m_MarqueeMoved;
        private int m_MarqueeMode;
        private Vector2 m_MarqueeDown;
        private List<KeyRef> m_MarqueeBase;

        public TimelineKeyStrip(TimelineView owner)
        {
            m_Owner = owner;
            style.flexGrow = 1;
            style.overflow = Overflow.Hidden;
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ =>
            {
                if (m_PointerDown) { m_PointerDown = false; m_Owner.KeyDrag.End(); }
                if (m_MarqueeActive) { m_MarqueeActive = false; m_Owner.Marquee.End(); }
            });
        }

        public TrackRow Row { get; set; }

        private void Draw(MeshGenerationContext mgc)
        {
            var ctx = m_Owner.Context;
            var doc = ctx.EditDocument;
            var rect = contentRect;
            if (doc == null || rect.width <= 0f) return;
            var p = mgc.painter2D;
            var scale = m_Owner.Scale;
            // クリップの長さの外を暗く
            float endX = scale.FrameToX(doc.LengthFrames);
            if (endX < rect.width) TimelineDrawing.FillRect(p, new Rect(Mathf.Max(0f, endX), 0f, rect.width - Mathf.Max(0f, endX), rect.height), UiColors.TimelineOutsideLength);

            if (Row != null)
            {
                TimelineRowKeys.CollectKeyTimes(doc, Row, m_Times);
                var sel = ctx.Session.Viewport.Selection;
                float fps = doc.FrameRate;
                int delta = m_Owner.KeyDrag.Delta;
                var keyColor = Row.Style?.KeyColor ?? (Row.Kind == TrackRowKind.Summary ? UiColors.TimelineSummaryKey
                    : Row.Kind == TrackRowKind.Group ? UiColors.TimelineGroupKey : UiColors.TimelineKey);
                float radius = Row.Kind == TrackRowKind.Summary ? 5.5f : 4.5f;
                foreach (float t in m_Times)
                {
                    // 表示範囲の外のキーは選択の判定もしない（ドラッグ中の移動量を含めて範囲の外なら飛ばす。IM10）
                    float baseX = scale.FrameToX((float)FrameMath.TimeToFrame(t, fps));
                    float shiftedX = baseX + delta * scale.PixelsPerFrame;
                    if ((baseX < -6f || baseX > rect.width + 6f) && (shiftedX < -6f || shiftedX > rect.width + 6f)) continue;
                    m_Tmp.Clear();
                    TimelineRowKeys.CollectKeysAt(doc, Row.Members, t, Curve.DefaultTimeTolerance, m_Tmp);
                    bool selected = m_Tmp.Count > 0;
                    foreach (var k in m_Tmp) if (!sel.IsKeySelected(k)) { selected = false; break; }
                    float frame = (float)FrameMath.TimeToFrame(t, fps) + (selected ? delta : 0);
                    float x = scale.FrameToX(frame);
                    if (x < -6f || x > rect.width + 6f) continue;
                    TimelineDrawing.DrawDiamond(p, new Vector2(x, rect.height * 0.5f), radius, selected ? UiColors.TimelineKeySelected : keyColor);
                }
            }

            float px = scale.FrameToX(ctx.CurrentFrame);
            if (px >= 0f && px <= rect.width)
            {
                p.strokeColor = UiColors.Playhead;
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
            var ctx = m_Owner.Context;
            var session = ctx.Session;
            if (session == null) return;
            m_Owner.Focus();
            var doc = ctx.EditDocument;
            float fps = doc.FrameRate;
            var scale = m_Owner.Scale;
            TimelineRowKeys.CollectKeyTimes(doc, Row, m_Times);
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
                // 空き地: クリックならフレームの移動と行の選択、ドラッグなら矩形選択（Shift で追加、Ctrl で反転）
                m_MarqueeMode = e.shiftKey ? 1 : (e.actionKey || e.ctrlKey) ? 2 : 0;
                m_MarqueeBase = new List<KeyRef>(sel.Keys);
                m_MarqueeDown = e.localPosition;
                m_MarqueeMoved = false;
                m_MarqueeActive = true;
                if (!additive)
                {
                    sel.ClearKeys();
                    m_Owner.SelectRow(Row, false);
                    m_Owner.SetFrameFromX(e.localPosition.x);
                }
                this.CapturePointer(e.pointerId);
                e.StopPropagation();
                return;
            }
            var keys = new List<KeyRef>();
            TimelineRowKeys.CollectKeysAt(doc, Row.Members, hitTime, Curve.DefaultTimeTolerance, keys);
            bool allSelected = keys.Count > 0;
            foreach (var k in keys) if (!sel.IsKeySelected(k)) { allSelected = false; break; }
            if (additive)
            {
                if (allSelected) foreach (var k in keys) sel.RemoveKey(k);
                else foreach (var k in keys) sel.AddKey(k);
            }
            else if (!allSelected) sel.SetKeys(keys);
            if (!additive && Row.Kind != TrackRowKind.Summary && !Row.Members.TrueForAll(sel.IsTrackSelected)) sel.SetTracks(Row.Members);

            m_PointerDown = true;
            m_DownX = e.localPosition.x;
            m_Owner.KeyDrag.Begin(Row, hitTime);
            this.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (m_MarqueeActive && this.HasPointerCapture(e.pointerId))
            {
                if (!m_MarqueeMoved && Vector2.Distance(e.localPosition, m_MarqueeDown) >= 4f) m_MarqueeMoved = true;
                if (m_MarqueeMoved) m_Owner.Marquee.UpdateSelection(this, m_MarqueeDown, e.localPosition, m_MarqueeBase, m_MarqueeMode);
                return;
            }
            if (!m_PointerDown || !this.HasPointerCapture(e.pointerId)) return;
            int delta = Mathf.RoundToInt((e.localPosition.x - m_DownX) / m_Owner.Scale.PixelsPerFrame);
            m_Owner.KeyDrag.Update(delta);
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (m_MarqueeActive)
            {
                m_MarqueeActive = false;
                if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                m_Owner.Marquee.End();
                if (!m_MarqueeMoved && m_MarqueeMode != 0 && Row != null)
                {
                    m_Owner.SelectRow(Row, true);
                    m_Owner.SetFrameFromX(e.localPosition.x);
                }
                m_MarqueeBase = null;
                return;
            }
            if (!m_PointerDown) return;
            m_PointerDown = false;
            if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
            m_Owner.KeyDrag.End();
        }
    }
}
