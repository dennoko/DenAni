using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>タイムラインの矩形選択（IM2）の枠と、枠の中のキーの選択。</summary>
    internal sealed class TimelineMarquee : VisualElement
    {
        private readonly TimelineView m_Owner;
        private Rect m_Rect;
        private bool m_Visible;

        public TimelineMarquee(TimelineView owner)
        {
            m_Owner = owner;
            name = TimelineView.MarqueeName;
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 0;
            style.right = 0;
            style.top = 0;
            style.bottom = 0;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext mgc)
        {
            if (!m_Visible || m_Rect.width <= 0f) return;
            var p = mgc.painter2D;
            TimelineDrawing.FillRect(p, m_Rect, UiColors.WithAlpha(UiColors.Accent, 0.18f));
            p.strokeColor = UiColors.Accent;
            p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(new Vector2(m_Rect.xMin, m_Rect.yMin));
            p.LineTo(new Vector2(m_Rect.xMax, m_Rect.yMin));
            p.LineTo(new Vector2(m_Rect.xMax, m_Rect.yMax));
            p.LineTo(new Vector2(m_Rect.xMin, m_Rect.yMax));
            p.ClosePath();
            p.Stroke();
        }

        /// <summary>矩形選択を更新する。from / to は strip の座標。選択はドラッグ中も更新する。</summary>
        public void UpdateSelection(VisualElement strip, Vector2 from, Vector2 to, IReadOnlyList<KeyRef> baseSelection, int mode)
        {
            var context = m_Owner.Context;
            var session = context.Session;
            if (session == null) return;
            var content = m_Owner.List.Q<ScrollView>()?.contentContainer ?? (VisualElement)m_Owner.List;
            var c0 = strip.ChangeCoordinatesTo(content, from);
            var c1 = strip.ChangeCoordinatesTo(content, to);
            var h0 = strip.ChangeCoordinatesTo(m_Owner.ListHost, from);
            var h1 = strip.ChangeCoordinatesTo(m_Owner.ListHost, to);
            m_Rect = Rect.MinMaxRect(Mathf.Min(h0.x, h1.x), Mathf.Min(h0.y, h1.y), Mathf.Max(h0.x, h1.x), Mathf.Max(h0.y, h1.y));
            m_Visible = true;
            MarkDirtyRepaint();
            int r0 = Mathf.FloorToInt(Mathf.Min(c0.y, c1.y) / TimelineView.RowHeight);
            int r1 = Mathf.FloorToInt(Mathf.Max(c0.y, c1.y) / TimelineView.RowHeight);
            var inside = new List<KeyRef>();
            DopeSheetMath.KeysInRect(context.EditDocument, m_Owner.Items, r0, r1, m_Owner.Scale.XToFrame(Mathf.Min(from.x, to.x)), m_Owner.Scale.XToFrame(Mathf.Max(from.x, to.x)), inside);
            session.Viewport.Selection.SetKeys(DopeSheetMath.Combine(baseSelection, inside, mode));
        }

        public void End()
        {
            m_Visible = false;
            MarkDirtyRepaint();
        }
    }
}
