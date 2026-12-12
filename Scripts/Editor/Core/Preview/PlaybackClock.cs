using System;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>
    /// 実時間に同期した再生の時計（P1-PRV-03、P1-PRV-05）。開始時刻からの経過時間でフレームを決めるので、
    /// 処理が遅れたときはフレームを飛ばす。時刻は外から与える（テストできるように）。
    /// </summary>
    public sealed class PlaybackClock
    {
        private double m_StartTime;
        private int m_StartFrame;
        private bool m_Running;

        /// <summary>再生中か。</summary>
        public bool IsRunning => m_Running;

        /// <summary>現在の時刻 now、フレーム currentFrame から再生を始める。</summary>
        public void Start(double now, int currentFrame)
        {
            m_StartTime = now;
            m_StartFrame = currentFrame;
            m_Running = true;
        }

        /// <summary>止める。</summary>
        public void Stop() => m_Running = false;

        /// <summary>
        /// now の時点のフレームを返す。範囲は [rangeStart, rangeEnd]（両端を含む）。
        /// ループなら範囲の中で繰り返し、ループでなければ末尾で止めて reachedEnd を true にする（呼び出し側が再生を止める）。
        /// 速度や範囲を変えたときは <see cref="Start"/> で基準を取り直すこと。
        /// </summary>
        public int Advance(double now, float frameRate, float speed, int rangeStart, int rangeEnd, bool loop, out bool reachedEnd)
        {
            reachedEnd = false;
            if (rangeEnd < rangeStart) rangeEnd = rangeStart;
            if (!m_Running) return Clamp(m_StartFrame, rangeStart, rangeEnd);
            if (!(frameRate > 0f)) frameRate = 60f;
            if (!(speed > 0f)) speed = 1f;

            double elapsed = Math.Max(0.0, now - m_StartTime);
            long advanced = (long)Math.Floor(elapsed * frameRate * speed + 1e-6);
            int start = Clamp(m_StartFrame, rangeStart, rangeEnd);
            long frame = start + advanced;
            if (frame <= rangeEnd) return (int)frame;
            if (loop)
            {
                long period = rangeEnd - rangeStart + 1;
                return (int)(rangeStart + (frame - rangeStart) % period);
            }
            reachedEnd = true;
            return rangeEnd;
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
    }
}
