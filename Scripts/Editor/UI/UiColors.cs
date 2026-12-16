using Dennokoworks.DenAni.Editor.Core.Session;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// DenAni の UI の状態色（UI_UX_PLAN.md §4.2。Scene のボーン、HUD、タイムラインで同じ意味の色を使う）。
    /// 優先順位は <see cref="ForBone"/> を参照（未登録 &gt; 選択 &gt; キーあり &gt; ロック &gt; 通常）。
    /// </summary>
    public static class UiColors
    {
        /// <summary>未登録の変更がある（赤系）。</summary>
        public static readonly Color Pending = new Color(0.95f, 0.30f, 0.28f, 1f);
        /// <summary>今のフレームにキーがある（黄）。</summary>
        public static readonly Color Keyed = new Color(1.00f, 0.84f, 0.20f, 1f);
        /// <summary>選択中（橙）。</summary>
        public static readonly Color Selected = new Color(1.00f, 0.55f, 0.10f, 1f);
        /// <summary>通常（水色の半透明）。</summary>
        public static readonly Color Normal = new Color(0.40f, 0.80f, 1.00f, 0.55f);
        /// <summary>ロック中・保護中（灰）。</summary>
        public static readonly Color Locked = new Color(0.55f, 0.55f, 0.55f, 0.75f);
        /// <summary>アクセント（作業モードの表示、強調）。</summary>
        public static readonly Color Accent = new Color(0.30f, 0.65f, 1.00f, 1f);

        /// <summary>
        /// ボーンの状態の色。優先順位: 未登録の変更 &gt; 選択 &gt; 今のフレームのキー &gt; ロック &gt; 通常。
        /// </summary>
        public static Color ForBone(BoneStatus state, bool selected)
        {
            if ((state & BoneStatus.Pending) != 0) return Pending;
            if (selected) return Selected;
            if ((state & BoneStatus.KeyedAtCurrentFrame) != 0) return Keyed;
            if ((state & BoneStatus.Locked) != 0) return Locked;
            return Normal;
        }

        // ---- タイムラインとカーブビュー ----

        /// <summary>再生ヘッド。</summary>
        public static readonly Color Playhead = new Color(1f, 0.25f, 0.25f, 1f);
        /// <summary>ドープシートのキー（トラック / 選択中 / グループ / まとめ行）。</summary>
        public static readonly Color TimelineKey = new Color(0.85f, 0.85f, 0.85f, 1f);
        public static readonly Color TimelineKeySelected = new Color(1f, 0.6f, 0.15f, 1f);
        public static readonly Color TimelineGroupKey = new Color(0.6f, 0.65f, 0.75f, 1f);
        public static readonly Color TimelineSummaryKey = new Color(0.95f, 0.85f, 0.45f, 1f);
        /// <summary>行の背景（交互 / まとめ行 / 選択中）。</summary>
        public static readonly Color TimelineRow = new Color(0f, 0f, 0f, 0.08f);
        public static readonly Color TimelineSummaryRow = new Color(1f, 1f, 1f, 0.06f);
        public static readonly Color TimelineSelectedRow = new Color(0.25f, 0.45f, 0.8f, 0.25f);
        /// <summary>クリップの長さの外。</summary>
        public static readonly Color TimelineOutsideLength = new Color(0f, 0f, 0f, 0.18f);
        public static readonly Color TimelineRulerBackground = new Color(0f, 0f, 0f, 0.15f);
        public static readonly Color TimelineTick = new Color(0.6f, 0.6f, 0.6f, 1f);
        /// <summary>ルーラーのキーの間のフレーム数。</summary>
        public static readonly Color TimelineInterval = new Color(1f, 0.85f, 0.4f, 0.9f);

        // ---- 共通の部品 ----

        /// <summary>選ばれている切り替え（編集中のレイヤー） / 有効な切り替え（ミュート、ソロ）。</summary>
        public static readonly Color ChipActive = new Color(0.25f, 0.45f, 0.8f, 0.55f);
        public static readonly Color ChipOn = new Color(0.85f, 0.55f, 0.15f, 0.7f);
        /// <summary>一時的な入力欄の背景。</summary>
        public static readonly Color PromptBackground = new Color(0.3f, 0.5f, 0.85f, 0.25f);
        /// <summary>カーブビューの見出しの背景。</summary>
        public static readonly Color CurveHeader = new Color(0f, 0f, 0f, 0.12f);
        /// <summary>無効な項目（やり直せる履歴など）の文字。</summary>
        public static readonly Color DimText = new Color(0.55f, 0.55f, 0.55f, 1f);
        /// <summary>Scene 上に重ねる文字の背景。</summary>
        public static readonly Color SceneLabelBackground = new Color(0f, 0f, 0f, 0.72f);
        /// <summary>IK のハンドル（注視点 / 腰 / 肘と膝の向き / 手足の先）。</summary>
        public static readonly Color IkLookAt = new Color(1f, 0.85f, 0.2f, 1f);
        public static readonly Color IkHips = new Color(0.8f, 0.4f, 1f, 1f);
        public static readonly Color IkPole = new Color(0.4f, 1f, 0.6f, 1f);
        public static readonly Color IkEffectorColor = new Color(1f, 0.45f, 0.3f, 1f);
        /// <summary>緩急のパネルの背景と、ベジェでないときのハンドル。</summary>
        public static readonly Color EaseBackground = new Color(0.12f, 0.12f, 0.12f, 0.92f);
        public static readonly Color EaseHandleIdle = new Color(0.7f, 0.7f, 0.7f, 0.6f);
        /// <summary>区切り線。</summary>
        public static readonly Color Separator = new Color(0f, 0f, 0f, 0.3f);

        // ---- カーブビュー（IM1） ----

        /// <summary>カーブビューで重ねて描くカーブの色（トラックの並び順に割り当てる。色覚に配慮して明度と色相を散らしてある）。</summary>
        public static readonly Color[] CurveSeries =
        {
            new Color(0.35f, 0.85f, 0.45f, 1f),
            new Color(0.35f, 0.70f, 1.00f, 1f),
            new Color(1.00f, 0.75f, 0.25f, 1f),
            new Color(0.85f, 0.45f, 0.95f, 1f),
            new Color(0.30f, 0.90f, 0.90f, 1f),
            new Color(0.95f, 0.55f, 0.55f, 1f),
            new Color(0.75f, 0.85f, 0.30f, 1f),
            new Color(0.60f, 0.60f, 1.00f, 1f),
        };

        /// <summary>カーブが Muscle の可動域（-1〜1）を越えた部分と、その限界線（赤）。</summary>
        public static readonly Color CurveOvershoot = new Color(1.00f, 0.25f, 0.25f, 1f);
        /// <summary>接線ハンドル（線とつまみ）。</summary>
        public static readonly Color CurveHandle = new Color(0.95f, 0.95f, 0.60f, 1f);

        /// <summary>カーブビューのカーブの色（index 番目のトラック）。</summary>
        public static Color ForCurve(int index) => CurveSeries[((index % CurveSeries.Length) + CurveSeries.Length) % CurveSeries.Length];

        /// <summary>色の不透明度だけを変えたもの。</summary>
        public static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);
    }
}
