using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// HUD のスクラブバー: キーの位置の ◆ と再生ヘッドを描き、クリックかドラッグでフレームを動かす。◆ を押すとそのキーへ移動する。
    /// 座標の計算は <see cref="SceneHudMath"/>。
    /// </summary>
    public sealed class SceneHudScrubBar : VisualElement
    {
        private static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.18f);
        private static readonly Color RangeColor = new Color(1f, 1f, 1f, 0.08f);

        private readonly Action<int, bool> m_OnScrub;
        private int m_Length = 1;
        private int m_Frame;
        private IReadOnlyList<int> m_Keys = Array.Empty<int>();

        /// <summary>onScrub(フレーム, 押した瞬間か)。</summary>
        public SceneHudScrubBar(Action<int, bool> onScrub)
        {
            m_OnScrub = onScrub;
            style.height = 20;
            style.minHeight = 20;
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
        }

        /// <summary>長さ（フレーム）。</summary>
        public int LengthFrames => m_Length;
        /// <summary>再生ヘッドのフレーム。</summary>
        public int CurrentFrame => m_Frame;

        /// <summary>表示の状態を変える（変わったら描き直す）。</summary>
        public void SetState(int lengthFrames, int frame, IReadOnlyList<int> keyFrames)
        {
            m_Length = lengthFrames;
            m_Frame = frame;
            m_Keys = keyFrames ?? Array.Empty<int>();
            MarkDirtyRepaint();
        }

        private float Width => float.IsNaN(contentRect.width) ? 0f : contentRect.width;

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            float x = e.localPosition.x;
            var hit = SceneHudMath.HitDiamond(m_Keys, x, m_Length, Width);
            int frame = hit ?? SceneHudMath.XToFrame(x, m_Length, Width);
            this.CapturePointer(e.pointerId);
            m_OnScrub?.Invoke(frame, true);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            m_OnScrub?.Invoke(SceneHudMath.XToFrame(e.localPosition.x, m_Length, Width), false);
            e.StopPropagation();
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            this.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        private void Draw(MeshGenerationContext mgc)
        {
            var rect = contentRect;
            float w = rect.width, h = rect.height;
            if (float.IsNaN(w) || w <= 0f || h <= 0f) return;
            var p = mgc.painter2D;
            float mid = h * 0.5f;
            float left = SceneHudMath.FrameToX(0, m_Length, w);
            float right = SceneHudMath.FrameToX(m_Length, m_Length, w);

            // 範囲の帯と線
            p.fillColor = RangeColor;
            p.BeginPath();
            p.MoveTo(new Vector2(left, 2f));
            p.LineTo(new Vector2(right, 2f));
            p.LineTo(new Vector2(right, h - 2f));
            p.LineTo(new Vector2(left, h - 2f));
            p.ClosePath();
            p.Fill();
            p.strokeColor = TrackColor;
            p.lineWidth = 2f;
            p.BeginPath();
            p.MoveTo(new Vector2(left, mid));
            p.LineTo(new Vector2(right, mid));
            p.Stroke();

            // ◆
            int length = SceneHudMath.EffectiveLength(m_Length);
            float r = 4.5f;
            for (int i = 0; i < m_Keys.Count; i++)
            {
                int f = m_Keys[i];
                if (f < 0 || f > length) continue;
                float x = SceneHudMath.FrameToX(f, m_Length, w);
                p.fillColor = f == m_Frame ? UiColors.Selected : UiColors.Keyed;
                p.BeginPath();
                p.MoveTo(new Vector2(x, mid - r));
                p.LineTo(new Vector2(x + r, mid));
                p.LineTo(new Vector2(x, mid + r));
                p.LineTo(new Vector2(x - r, mid));
                p.ClosePath();
                p.Fill();
            }

            // 再生ヘッド
            float hx = SceneHudMath.FrameToX(m_Frame, m_Length, w);
            p.strokeColor = UiColors.Accent;
            p.lineWidth = 2f;
            p.BeginPath();
            p.MoveTo(new Vector2(hx, 0f));
            p.LineTo(new Vector2(hx, h));
            p.Stroke();
            p.fillColor = UiColors.Accent;
            p.BeginPath();
            p.MoveTo(new Vector2(hx - 4f, 0f));
            p.LineTo(new Vector2(hx + 4f, 0f));
            p.LineTo(new Vector2(hx, 5f));
            p.ClosePath();
            p.Fill();
        }
    }
}
