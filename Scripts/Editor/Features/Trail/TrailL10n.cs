using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Trail
{
    /// <summary>軌跡（IM4）の文字列。<see cref="FeaturesL10n.RegisterAll"/> から呼ぶ。</summary>
    internal static class TrailL10n
    {
        public static void Register()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);

            R("features.trail.toggle", "軌跡", "Trail");
            R("features.trail.toggle.tooltip",
                "選んだ手首・足首・頭・Hips の通り道を Scene に線で表示します。キーの点をドラッグして動きの弧を直せます",
                "Show the path of the selected wrist, ankle, head or Hips in the Scene. Drag a key point to fix the arc of the motion.");
            R("features.trail.section", "軌跡", "Motion Trail");
            R("features.trail.section.tooltip", "軌跡: 選んだ部位の通り道の表示と、キーの点のドラッグ編集の設定", "Motion Trail: settings for the path display and key-point dragging.");
            R("features.trail.enabled", "軌跡を表示", "Show Trail");
            R("features.trail.enabled.tooltip", "選んだ部位の通り道を Scene に線で表示します（ツールバーの「軌跡」と同じ）", "Draws the path of the selected part in the Scene (same as the Trail toggle in the toolbar).");
            R("features.trail.targets", "対象", "Targets");
            R("features.trail.targets.tooltip",
                "どの部位の軌跡を出すか。Selected: 選んでいる手首・足首・頭・Hips（Generic は選んだボーン）。AllLimbs: 手首・足首・頭・Hips をすべて（Humanoid）",
                "Which parts to show. Selected: the selected wrist, ankle, head or Hips (the selected bone for Generic). AllLimbs: all wrists, ankles, head and Hips (Humanoid).");
            R("features.trail.range", "範囲", "Range");
            R("features.trail.range.tooltip", "Around: 今のフレームの前後だけ。All: クリップ全体", "Around: only near the current frame. All: the whole clip.");
            R("features.trail.past", "前のフレーム数", "Past Frames");
            R("features.trail.past.tooltip", "範囲が Around のとき、今のフレームより前を何フレーム出すか", "For Around, how many frames before the current frame to show.");
            R("features.trail.future", "後のフレーム数", "Future Frames");
            R("features.trail.future.tooltip", "範囲が Around のとき、今のフレームより後を何フレーム出すか", "For Around, how many frames after the current frame to show.");
            R("features.trail.dots", "フレームの点", "Frame Dots");
            R("features.trail.dots.tooltip", "フレームごとに小さな点を打ちます。点の間隔が広いほど速く動いています", "Puts a small dot on every frame. The wider the spacing, the faster the motion.");
            R("features.trail.labels", "フレーム番号", "Frame Labels");
            R("features.trail.labels.tooltip", "キーのフレームと今のフレームに番号を出します", "Shows the frame number at key frames and the current frame.");
            R("features.trail.speedColor", "速度で色分け", "Color by Speed");
            R("features.trail.speedColor.tooltip", "線を速さで色分けします（遅い = 下の「遅い色」、速い = 「速い色」）", "Colors the line by speed (slow = Slow Color, fast = Fast Color).");
            R("features.trail.lineColor", "線の色", "Line Color");
            R("features.trail.lineColor.tooltip", "速度で色分けしないときの線と点の色", "Color of the line and dots when not coloring by speed.");
            R("features.trail.slowColor", "遅い色", "Slow Color");
            R("features.trail.slowColor.tooltip", "遅いところの色（既定は青）", "Color of slow parts (blue by default).");
            R("features.trail.fastColor", "速い色", "Fast Color");
            R("features.trail.fastColor.tooltip", "速いところの色（既定は赤）", "Color of fast parts (red by default).");
            R("features.trail.editable", "キーの点をドラッグで編集", "Edit by Dragging Key Points");
            R("features.trail.editable.tooltip",
                "キーの点をドラッグすると、そのフレームへ移動して IK で動かし、キーを更新します（手首・足首・Hips）。クリックだけならそのフレームへ移動します",
                "Dragging a key point jumps to that frame and moves the part with IK, updating the key (wrists, ankles, Hips). A plain click jumps to the frame.");
            R("features.trail.budget", "1 回の時間の予算（ms）", "Time Budget (ms)");
            R("features.trail.budget.tooltip", "1 回の更新で軌跡の計算に使う時間の上限。大きいほど早く全部出ますが、操作が重くなります", "Upper limit of time spent per update. Larger finishes sooner but may make editing heavier.");
        }
    }
}
