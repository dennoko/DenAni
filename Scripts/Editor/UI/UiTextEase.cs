using System;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// イーズ（緩急。IM3）の文字列（ja / en）: プリセットの名前、カーブビューのパネル、ドープシートのメニュー、HUD のドロップダウン。
    /// <see cref="UiText.EnsureRegistered"/> から 1 回だけ呼ぶ。ツールチップのキーは "&lt;元のキー&gt;.tooltip"。
    /// </summary>
    internal static class UiTextEase
    {
        /// <summary>プリセットの表示名（今の言語）。none は「なし」、未知の id はそのまま返す。</summary>
        internal static string PresetName(string id) => UiText.Get("ease.preset." + id);

        internal static void Register(Action<string, string, string> R)
        {
            // プリセット（キーは EasePresets の id）
            R("ease.preset.none", "なし（滑らか）", "None (smooth)");
            R("ease.preset.custom", "カスタム", "Custom");
            R("ease.preset.mixed", "（複数）", "(mixed)");
            R("ease.preset.linear", "リニア（等速）", "Linear");
            R("ease.preset.inSine", "イン（Sine）", "Ease In (Sine)");
            R("ease.preset.outSine", "アウト（Sine）", "Ease Out (Sine)");
            R("ease.preset.inOutSine", "イン・アウト（Sine）", "Ease In-Out (Sine)");
            R("ease.preset.inQuad", "イン（Quad）", "Ease In (Quad)");
            R("ease.preset.outQuad", "アウト（Quad）", "Ease Out (Quad)");
            R("ease.preset.inOutQuad", "イン・アウト（Quad）", "Ease In-Out (Quad)");
            R("ease.preset.inCubic", "イン（Cubic）", "Ease In (Cubic)");
            R("ease.preset.outCubic", "アウト（Cubic）", "Ease Out (Cubic)");
            R("ease.preset.inOutCubic", "イン・アウト（Cubic）", "Ease In-Out (Cubic)");
            R("ease.preset.inBack", "イン（Back: 一度戻る）", "Ease In (Back)");
            R("ease.preset.outBack", "アウト（Back: 行き過ぎて戻る）", "Ease Out (Back)");
            R("ease.preset.inOutBack", "イン・アウト（Back）", "Ease In-Out (Back)");
            R("ease.preset.inBounce", "イン（Bounce 近似）", "Ease In (Bounce, approx.)");
            R("ease.preset.outBounce", "アウト（Bounce 近似）", "Ease Out (Bounce, approx.)");
            R("ease.preset.hold", "ホールド（階段）", "Hold (step)");

            // カーブビューのパネル
            R("ui.ease.title", "緩急", "Ease");
            R("ui.ease.title.tooltip", "選んだキーの右側の区間の時間の進み方（緩急）を、4 点ベジェで編集します。2 つの丸をドラッグして形を変えます",
                "Edit how time progresses over the segment to the right of the selected key, as a 4-point Bézier. Drag the two handles.");
            R("ui.ease.preset", "プリセット", "Preset");
            R("ui.ease.preset.tooltip", "緩急のプリセットを選びます。「なし」は緩急を付けず、接線だけで滑らかにつなぎます",
                "Choose an ease preset. \"None\" adds no ease and uses the tangents only.");
            R("ui.ease.square.tooltip", "横が区間の時間、縦が進み具合です。左下の丸と右上の丸をドラッグして形を変えます。「ホールド」は階段状（次のキーで跳ぶ）です",
                "Horizontal is the time within the segment, vertical is the progress. Drag the two handles. \"Hold\" jumps at the next key.");
            R("ui.ease.collapse.tooltip", "パネルを畳む / 開く", "Collapse or expand the panel.");

            // ドープシートの右クリック
            R("ui.ease.menu", "緩急", "Ease");
            R("ui.ease.menu.tooltip", "選んだキーの右側の区間に緩急を付けます", "Apply an ease to the segment right of the selected keys.");

            // HUD の中割り
            R("ui.scene.hud.inbetween.ease", "緩急", "Ease");
            R("ui.scene.hud.inbetween.ease.tooltip",
                "中割りの進み方に緩急を付けます。「なし」は等速です。例えばイン・アウトなら、スライダーの両端付近の変化がゆっくりになります（キーの Ease には影響しません）",
                "Shape how the in-between progresses. \"None\" is linear. For example Ease In-Out slows the change near both ends of the slider (the keys' own ease is not affected).");
        }
    }
}
