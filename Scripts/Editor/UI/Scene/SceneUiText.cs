using System.Collections.Generic;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene のポーズツール、オーバーレイ、タイムライン HUD の文字列（キーは "ui.scene." で始まる）。
    /// R3 で文字列の登録は <see cref="UiText"/> に統合した（キー名は同じ）。このクラスは互換のための入口で、<see cref="UiText"/> に渡すだけ。
    /// </summary>
    public static class SceneUiText
    {
        /// <summary>キーの文字列。</summary>
        public static string Get(string key) => UiText.Get(key);

        /// <summary>書式付きの文字列。</summary>
        public static string Format(string key, params object[] args) => UiText.Format(key, args);

        /// <summary>Scene の文字列（"ui.scene.*"）の全キー（テスト用）。</summary>
        public static IReadOnlyList<string> Keys => UiText.SceneKeys;

        /// <summary>文字列を登録する（<see cref="UiText.EnsureRegistered"/>）。</summary>
        public static void EnsureRegistered() => UiText.EnsureRegistered();
    }
}
