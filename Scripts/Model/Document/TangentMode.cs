namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>
    /// キーの片側の接線モード。値は UnityEditor.AnimationUtility.TangentMode と同じ。
    /// 「Broken」はモードではなく <see cref="Key.Broken"/> フラグで表す（Unity と同じ）。
    /// </summary>
    public enum TangentMode
    {
        /// <summary>自由（ユーザーが接線を指定する）。Broken でなければ左右の接線を揃える。</summary>
        Free = 0,
        /// <summary>旧来の自動（隣接する傾きの平均。オーバーシュートする）。</summary>
        Auto = 1,
        /// <summary>隣のキーへ直線。</summary>
        Linear = 2,
        /// <summary>階段（接線は +∞）。</summary>
        Constant = 3,
        /// <summary>オーバーシュートしない自動（Unity 5.5 以降の既定）。</summary>
        ClampedAuto = 4,
    }

    /// <summary>TangentMode の補助。</summary>
    public static class TangentModeExtensions
    {
        /// <summary>接線が隣のキーから自動で決まるモードか（Auto / ClampedAuto / Linear / Constant）。</summary>
        public static bool IsComputed(this TangentMode mode) => mode != TangentMode.Free;

        /// <summary>Auto または ClampedAuto か。</summary>
        public static bool IsAuto(this TangentMode mode) => mode == TangentMode.Auto || mode == TangentMode.ClampedAuto;
    }
}
