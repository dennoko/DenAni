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
