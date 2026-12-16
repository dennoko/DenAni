using System;
using UnityEngine;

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
}
