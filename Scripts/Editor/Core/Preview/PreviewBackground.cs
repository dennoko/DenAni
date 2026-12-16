using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>撮影・録画・サムネイルのカメラの背景色。</summary>
    public static class PreviewBackground
    {
        /// <summary>透過しないときの既定の背景色（暗い灰色）。</summary>
        public static readonly Color DefaultColor = new Color(0.2f, 0.2f, 0.2f, 1f);

        /// <summary>カメラの背景色。transparent なら透明な黒、そうでなければ <see cref="DefaultColor"/>。</summary>
        public static Color For(bool transparent) => For(transparent, DefaultColor);

        /// <summary>カメラの背景色。transparent なら透明な黒、そうでなければ opaque。</summary>
        public static Color For(bool transparent, Color opaque) => transparent ? Color.clear : opaque;
    }
}
