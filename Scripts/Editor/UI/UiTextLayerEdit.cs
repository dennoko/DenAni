using System;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// タイムラインのレイヤー切り替え（IM11）の文字列（ja / en）。<see cref="UiText.EnsureRegistered"/> から 1 回だけ呼ぶ。
    /// ツールチップのキーは "&lt;元のキー&gt;.tooltip"。
    /// </summary>
    internal static class UiTextLayerEdit
    {
        internal static void Register(Action<string, string, string> R)
        {
            R("ui.timeline.layer.label", "レイヤー", "Layer");
            R("ui.timeline.layer.label.tooltip", "タイムラインとカーブビューで編集するレイヤーを選びます。レイヤーの追加・削除・統合は「レイヤー」パネルで行います",
                "Choose the layer edited in the timeline and curve view. Add, remove, and merge layers in the Layers panel.");
            R("ui.timeline.layer.base", "ベース", "Base");
            R("ui.timeline.layer.base.tooltip", "ベースのトラック（クリップ本体）を表示・編集します", "Show and edit the base tracks (the clip itself).");
            R("ui.timeline.layer.chip.tooltip", "このレイヤーのトラックを表示・編集します。薄い表示は、いまの合成に寄与していないレイヤー（ミュート、ソロの外、ウェイト 0）です",
                "Show and edit this layer's tracks. A dimmed chip means the layer does not contribute to the current mix (muted, outside solo, or zero weight).");
            R("ui.timeline.layer.mute", "M", "M");
            R("ui.timeline.layer.mute.tooltip", "このレイヤーをミュートします（合成に使わない）。もう一度押すと戻します", "Mute this layer (excluded from the mix). Click again to restore.");
            R("ui.timeline.layer.solo", "S", "S");
            R("ui.timeline.layer.solo.tooltip", "このレイヤーをソロにします（ソロのレイヤーだけを合成する。ベースは常に使う）。もう一度押すと戻します",
                "Solo this layer (only soloed layers are mixed; the base is always used). Click again to restore.");
            R("ui.timeline.layer.weight", "ウェイト", "Weight");
            R("ui.timeline.layer.weight.tooltip", "編集中のレイヤーの重みです（0 で合成に寄与しない）。ドラッグの間は 1 回の Undo にまとまります。ウェイトのカーブがあるときは下のトラックで編集します",
                "Weight of the layer being edited (0 means no contribution). A drag is one undo step. When a weight curve exists, edit it in the Weight track.");
            R("ui.timeline.layer.weightKey", "◆", "◆");
            R("ui.timeline.layer.weightKey.tooltip", "現在のフレームに、ウェイトのキーを打ちます（時間で変わるウェイトにする）。ウェイトのトラックに現れます",
                "Set a weight key at the current frame (makes the weight change over time). It appears in the Weight track.");
            R("ui.timeline.layer.weightClear", "×", "×");
            R("ui.timeline.layer.weightClear.tooltip", "ウェイトのカーブを消して、固定のウェイトに戻します", "Remove the weight curve and go back to a constant weight.");
            R("ui.timeline.layer.weightGroup", "レイヤーのウェイト", "Layer weight");
            R("ui.timeline.layer.weightTrack", "ウェイト（時間）", "Weight (over time)");
            R("ui.timeline.layer.note", "レイヤー「{0}」を編集中: キーの値はレイヤー自身の値です（Additive やウェイト 1 未満では、合成後の見た目と一致しません）",
                "Editing layer \"{0}\": key values are the layer's own values (they do not match the mixed result for Additive or weight below 1).");
            R("ui.timeline.layer.nonOverrideWarning", "レイヤー自身の値で打ちました（Additive やウェイト 1 未満では、合成後の見た目と一致しません）",
                "Keyed with the layer's own values (they do not match the mixed result for Additive or weight below 1).");
        }
    }
}
