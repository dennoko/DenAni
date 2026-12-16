using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;

namespace Dennokoworks.DenAni.Editor.Features.Polish
{
    /// <summary>「磨く」パネルの設定（エディタのセッション中だけ保つ）。</summary>
    public static class PolishState
    {
        public static OverlapSettings Overlap = OverlapSettings.Overlap();
        public static LoopFitSettings LoopFit = new LoopFitSettings();
        public static SmoothSettings Smooth = new SmoothSettings { Mode = SmoothMode.Smooth, SigmaFrames = 2f };
        public static SmoothSettings Denoise = new SmoothSettings { Mode = SmoothMode.Denoise, SigmaFrames = 1.5f, NoiseThreshold = 0.02f };

        /// <summary>選んだトラックだけを対象にするか（ループ合わせ、平滑化）。</summary>
        public static bool SelectedOnly;

        /// <summary>検査パネルから渡された、ループ合わせの対象のチャンネル（null = 指定なし）。</summary>
        public static HashSet<ChannelId> LoopFitChannels;
    }
}
