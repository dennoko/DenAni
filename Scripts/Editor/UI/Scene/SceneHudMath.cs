using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene のタイムライン HUD の計算（UI_UX_PLAN.md §4.2）。表示に依存しない純粋な関数で、EditMode テストで確かめる。
    /// <list type="bullet">
    /// <item>スクラブバーの座標 ⇔ フレーム（<see cref="FrameToX"/> / <see cref="XToFrame"/>）。範囲は 0〜長さ（長さが 0 なら 1）、両端に余白</item>
    /// <item>◆ の当たり判定（<see cref="HitDiamond"/>）と ◆ の対象（<see cref="CollectDiamonds"/>。<see cref="KeyNavigation.ResolveTargetTracks(ViewportState)"/>）</item>
    /// <item>中割りスライダーを出すか（<see cref="ShouldShowInbetween"/>）</item>
    /// </list>
    /// </summary>
    public static class SceneHudMath
    {
        /// <summary>スクラブバーの両端の余白（ピクセル。◆ が端で切れないように）。</summary>
        public const float ScrubPadding = 8f;
        /// <summary>◆ の当たりの半径（ピクセル）。</summary>
        public const float DiamondHitRadius = 6f;
        /// <summary>HUD の最小の幅（ピクセル）。</summary>
        public const float MinHudWidth = 240f;
        /// <summary>HUD の最大の幅（ピクセル）。</summary>
        public const float MaxHudWidth = 1800f;
        /// <summary>Scene ビューの幅から引く余白（ピクセル）。</summary>
        public const float HudSideMargin = 32f;

        /// <summary>スクラブバーの範囲の長さ（フレーム。0 以下なら 1）。</summary>
        public static int EffectiveLength(int lengthFrames) => Math.Max(1, lengthFrames);

        /// <summary>フレーム → スクラブバーの x（範囲外のフレームは端に寄せる）。</summary>
        public static float FrameToX(float frame, int lengthFrames, float width, float padding = ScrubPadding)
        {
            int length = EffectiveLength(lengthFrames);
            float usable = Mathf.Max(0f, width - 2f * padding);
            float f = Mathf.Clamp(frame, 0f, length);
            return padding + f / length * usable;
        }

        /// <summary>スクラブバーの x → フレーム（最も近いフレームに丸め、0〜長さに収める）。</summary>
        public static int XToFrame(float x, int lengthFrames, float width, float padding = ScrubPadding)
        {
            int length = EffectiveLength(lengthFrames);
            float usable = width - 2f * padding;
            if (!(usable > 0f)) return 0;
            float t = (x - padding) / usable;
            int frame = Mathf.RoundToInt(t * length);
            return Mathf.Clamp(frame, 0, length);
        }

        /// <summary>
        /// x に当たる ◆ のフレーム（無ければ null）。◆ の中心から radius 以内で、最も近いもの（同じ距離なら前のフレーム）。
        /// 範囲（0〜長さ）の外のキーは表示しないので当たらない。
        /// </summary>
        public static int? HitDiamond(IReadOnlyList<int> keyFrames, float x, int lengthFrames, float width,
            float radius = DiamondHitRadius, float padding = ScrubPadding)
        {
            if (keyFrames == null) return null;
            int length = EffectiveLength(lengthFrames);
            int? best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < keyFrames.Count; i++)
            {
                int f = keyFrames[i];
                if (f < 0 || f > length) continue;
                float d = Mathf.Abs(FrameToX(f, lengthFrames, width, padding) - x);
                if (d > radius || d >= bestDistance) continue;
                best = f;
                bestDistance = d;
            }
            return best;
        }

        /// <summary>◆ の対象のトラック（作業モードと選択から。null は全体）。</summary>
        public static IReadOnlyList<TrackId> ResolveDiamondTracks(ViewportState viewport) => KeyNavigation.ResolveTargetTracks(viewport);

        /// <summary>
        /// ◆ を置くキーのフレーム（昇順、重複なし）。対象は <see cref="ResolveDiamondTracks"/>: ブロッキングは全体、
        /// 仕上げは選んだボーン（のトラック）のキー、選んでいなければ全体。
        /// </summary>
        public static List<int> CollectDiamonds(IReadOnlyClipDocument document, ViewportState viewport)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return KeyNavigation.CollectKeyFrames(document, ResolveDiamondTracks(viewport));
        }

        /// <summary>
        /// 中割りスライダーを出すか: 仕上げモードで、Humanoid で、今のフレームがキーの上ではなく、前後にキーがある（キーとキーの間）。
        /// </summary>
        public static bool ShouldShowInbetween(WorkMode mode, bool humanoid, IReadOnlyList<int> keyFrames, int frame)
        {
            if (mode != WorkMode.Refine || !humanoid) return false;
            if (KeyNavigation.ContainsFrame(keyFrames, frame)) return false;
            return KeyNavigation.TryGetSurroundingKeys(keyFrames, frame, out _, out _);
        }

        /// <summary>前後のキーの間での今のフレームの線形の位置（0〜1。スライダーの初期値）。</summary>
        public static float LinearT(int previous, int next, int frame)
        {
            if (next <= previous) return 0f;
            return Mathf.Clamp01((frame - previous) / (float)(next - previous));
        }

        /// <summary>「未登録 N」の N: 未登録の変更のあるボーンの数（ボーンでない変更だけならチャンネルの数）。</summary>
        public static int DisplayPendingCount(int pendingBones, int pendingChannels) => pendingBones > 0 ? pendingBones : Math.Max(0, pendingChannels);

        /// <summary>HUD の幅（Scene ビューの幅に合わせて伸縮する。スクラブバーが残りを埋める）。</summary>
        public static float ComputeHudWidth(float sceneViewWidth)
        {
            if (!(sceneViewWidth > 0f)) return MinHudWidth;
            return Mathf.Clamp(sceneViewWidth - HudSideMargin, MinHudWidth, MaxHudWidth);
        }
    }
}
