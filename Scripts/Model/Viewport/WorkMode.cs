namespace Dennokoworks.DenAni.Model.Viewport
{
    /// <summary>
    /// 作業モード（UI_UX_PLAN.md §4.5）。モードが変えるのは表示と既定値だけで、ドキュメント（保存するカーブと接線）は変えない。
    /// </summary>
    public enum WorkMode
    {
        /// <summary>
        /// ブロッキング: プレビューと FK / IK の基準ポーズはステップ評価（キーの間は前のキーの値を保つ）。
        /// K は Humanoid の全身（全 Muscle と RootT / RootQ）と、Generic・BlendShape の変更分をキーにする。前後キーの移動は全体のキー。
        /// </summary>
        Blocking = 0,

        /// <summary>
        /// 仕上げ: 通常の補間。K は変更したチャンネルだけ（変更が無ければ選んだボーン、無ければ全身）。前後キーの移動は選んだボーンのキー。
        /// </summary>
        Refine = 1,
    }
}
