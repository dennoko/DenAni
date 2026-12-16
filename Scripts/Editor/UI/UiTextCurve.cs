using System;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// カーブビュー（IM1）とドープシートのキー編集（IM2）の文字列（ja / en）。<see cref="UiText.EnsureRegistered"/> から 1 回だけ呼ぶ。
    /// ツールチップのキーは "&lt;元のキー&gt;.tooltip"。
    /// </summary>
    internal static class UiTextCurve
    {
        internal static void Register(Action<string, string, string> R)
        {
            // カーブビューのツールバー
            R("ui.curve.fitSelection", "選んだキーにフィット（F）", "Fit selected keys (F)");
            R("ui.curve.fitSelection.short", "選択にフィット", "Fit sel.");
            R("ui.curve.fitSelection.tooltip", "選んだキーが縦に収まるように表示を合わせます。キーを選んでいなければ全体に合わせます（ショートカット: F）",
                "Fit the vertical range to the selected keys, or to all curves when no key is selected (Shortcut: F).");
            R("ui.curve.fitAll", "全体にフィット（Home）", "Fit all curves (Home)");
            R("ui.curve.fitAll.short", "全体", "Fit all");
            R("ui.curve.fitAll.tooltip", "表示中のすべてのカーブが収まるように縦の範囲を自動で合わせます（ショートカット: Home）",
                "Automatically fit the vertical range to all visible curves (Shortcut: Home).");
            R("ui.curve.normalize", "正規化", "Normalize");
            R("ui.curve.normalize.tooltip", "トラックごとに値の範囲を -1〜1 に揃えて重ねます（Muscle は元から -1〜1 なのでそのまま）。値の違うトラックの形を見比べるときに使います",
                "Scale each track's value range to -1..1 so differently scaled tracks can be compared (Muscles already are -1..1).");
            R("ui.curve.pin", "固定", "Pin");
            R("ui.curve.pin.tooltip", "今表示しているトラックを固定します。選択を変えても表示が変わりません。もう一度押すと選択に従います",
                "Keep the currently shown tracks, ignoring selection changes. Toggle off to follow the selection again.");
            R("ui.curve.key.frame", "F", "F");
            R("ui.curve.key.frame.tooltip", "選んだキー（1 つのとき）のフレーム。入力するとそのフレームへ動かします", "Frame of the selected key (when exactly one is selected). Type to move it.");
            R("ui.curve.key.value", "値", "Value");
            R("ui.curve.key.value.tooltip", "選んだキー（1 つのとき）の値。入力すると値を変えます", "Value of the selected key (when exactly one is selected). Type to change it.");
            R("ui.curve.count", "{0} 本のカーブ", "{0} curves");
            R("ui.curve.readout", "再生ヘッド: {0} F", "Playhead: {0} F");

            // 凡例
            R("ui.curve.legend.visible.tooltip", "このカーブを表示 / 非表示にします", "Show or hide this curve.");
            R("ui.curve.legend.name.tooltip", "{0}: クリックでこのカーブだけを表示（ソロ）します。もう一度クリックで戻します",
                "{0}: click to show only this curve (solo). Click again to restore.");
            R("ui.curve.legend.value.tooltip", "再生ヘッドの位置での値", "Value at the playhead.");

            // 接線
            R("ui.curve.menu.tangent", "接線", "Tangent");
            R("ui.curve.mode.clampedAuto", "Clamped Auto（行き過ぎない自動）", "Clamped Auto");
            R("ui.curve.mode.auto", "Auto（滑らかな自動）", "Auto");
            R("ui.curve.mode.linear", "Linear（直線）", "Linear");
            R("ui.curve.mode.constant", "Constant（階段）", "Constant");
            R("ui.curve.mode.free", "Free（手動）", "Free");
            R("ui.curve.broken", "接線を左右別々にする（Broken）", "Break tangents (Broken)");
            R("ui.curve.unbroken", "接線を左右で連動させる", "Unify tangents");
            R("ui.curve.side.left", "左側だけ", "Left side only");
            R("ui.curve.side.right", "右側だけ", "Right side only");

            // キーの編集（ドープシートとカーブビュー共通）
            R("ui.keys.copied", "{0} 個のキーをコピーしました", "Copied {0} keys.");
            R("ui.keys.copy", "キーをコピー（Ctrl+C）", "Copy keys (Ctrl+C)");
            R("ui.keys.paste", "再生ヘッドへ貼り付け（Ctrl+V）", "Paste at playhead (Ctrl+V)");
            R("ui.keys.duplicate", "複製…（Ctrl+D）", "Duplicate... (Ctrl+D)");
            R("ui.timeline.copyFrame", "{0}F のキーをすべてコピー（Alt+C）", "Copy all keys at {0}F (Alt+C)");
            R("ui.timeline.pasteFrame", "コピーしたキーを {0}F へ貼り付け（Alt+V）", "Paste copied keys at {0}F (Alt+V)");
            R("ui.transport.copyFrame", "このフレームのキーをすべてコピー（Alt+C）", "Copy all keys at this frame (Alt+C)");
            R("ui.transport.pasteFrame", "このフレームへキーを貼り付け（Alt+V）", "Paste keys at this frame (Alt+V)");
            R("ui.keys.frameCopied", "{0}F のキーを {1} 個コピーしました", "Copied {1} keys at {0}F.");
            R("ui.keys.frameEmpty", "{0}F にはキーがありません", "There are no keys at {0}F.");
            R("ui.keys.duplicate.prompt", "何フレーム後ろへずらして複製するか", "Frames to offset the duplicate by");
            R("ui.keys.delete", "キーを削除（Delete）", "Delete keys (Delete)");
            R("ui.keys.snap", "最も近いフレームへ整列", "Snap to nearest frame");
            R("ui.keys.reverse", "範囲を反転（逆再生）", "Reverse range");
            R("ui.keys.repeat", "範囲を繰り返して貼る…", "Repeat range...");
            R("ui.keys.repeat.prompt", "繰り返す回数（元の範囲に続けて貼ります）", "Number of repeats (pasted after the range)");
            R("ui.timeline.scalePlayhead", "再生ヘッドを支点に伸縮…", "Stretch around the playhead...");
            R("ui.timeline.scalePlayhead.prompt", "倍率（2 で 2 倍の長さ、0.5 で半分）", "Factor (2 = twice as long, 0.5 = half)");
        }
    }
}
