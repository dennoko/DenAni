using System;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>タイムラインのキー（またはポーズの列）のドラッグでの移動。離したときに 1 回だけ編集する。</summary>
    internal sealed class TimelineKeyDrag
    {
        private readonly PanelContext m_Context;
        private readonly Action m_Repaint;
        private int m_DragDelta;
        private bool m_DraggingKeys;
        private TrackRow m_DragRow;
        private float m_DragTime;

        public TimelineKeyDrag(PanelContext context, Action repaint)
        {
            m_Context = context;
            m_Repaint = repaint;
        }

        public int Delta => m_DraggingKeys ? m_DragDelta : 0;

        public void Begin(TrackRow row, float time)
        {
            m_DraggingKeys = true;
            m_DragDelta = 0;
            m_DragRow = row;
            m_DragTime = time;
        }

        public void Update(int delta)
        {
            if (!m_DraggingKeys || delta == m_DragDelta) return;
            m_DragDelta = delta;
            m_Repaint();
        }

        public void End()
        {
            if (!m_DraggingKeys) return;
            int delta = m_DragDelta;
            var row = m_DragRow;
            float time = m_DragTime;
            m_DraggingKeys = false;
            m_DragDelta = 0;
            m_DragRow = null;
            var session = m_Context.Session;
            if (session == null || delta == 0)
            {
                m_Repaint();
                return;
            }
            var doc = m_Context.EditDocument;
            if (row != null && row.Kind != TrackRowKind.Track
                && TimelineCommands.IsWholeColumnSelected(doc, row.Members, time, session.Viewport.Selection))
            {
                int from = FrameMath.TimeToNearestFrame(time, doc.FrameRate);
                TimelineCommands.MovePoseColumn(m_Context, from, from + delta, row.Members);
                m_Repaint();
                return;
            }
            TimelineCommands.MoveSelectedKeys(m_Context, delta);
            m_Repaint();
        }
    }
}
