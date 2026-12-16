using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Polish
{
    /// <summary>「磨く」（IM8）の文字列。<see cref="FeaturesL10n.RegisterAll"/> から呼ぶ（冪等）。</summary>
    internal static class PolishL10n
    {
        public static void Register()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);

            // コマンド名、パネル
            R("cmd.polish.overlap", "オーバーラップ", "Overlap");
            R("cmd.polish.loopFit", "ループ合わせ", "Fit Loop");
            R("cmd.polish.smooth", "滑らかに", "Smooth");
            R("cmd.polish.denoise", "ノイズの除去", "Remove Noise");
            R("features.panel.polish", "磨く", "Polish");
            R("features.panel.polish.tooltip",
                "磨く: 動きの質を上げる後処理（オーバーラップ、ドラッグ、ループ合わせ、滑らかに、ノイズの除去）。結果を確認してから確定します（1 回の Undo）",
                "Polish: post-processing for motion quality (overlap, drag, loop fit, smoothing, noise removal). Preview the result, then apply it (one Undo).");

            // 共通
            R("features.polish.nothing", "変更はありません", "Nothing to change");
            R("features.polish.noDocument", "クリップがありません", "There is no clip");
            R("features.polish.preview", "結果を確認", "Preview");
            R("features.polish.preview.tooltip", "ドキュメントは変えずに、確定した場合の変化の大きさを表示します", "Show how much would change, without touching the clip.");
            R("features.polish.apply", "確定", "Apply");
            R("features.polish.apply.tooltip", "結果を適用します（1 回の Undo で戻せます）", "Apply the result (undoable in one step).");
            R("features.polish.summary", "{0} 本のトラックが変わります（最大の変化 {1}、キー {2} → {3}）", "{0} tracks will change (largest change {1}, keys {2} -> {3})");
            R("features.polish.skipped", "{0} 本のトラックは変えませんでした", "{0} tracks were left unchanged");
            R("features.polish.selectedOnly", "選んだトラックだけ", "Selected tracks only");
            R("features.polish.selectedOnly.tooltip", "タイムラインで選んでいるトラックだけを対象にします（外すと全部）", "Only affect the tracks selected in the timeline (off = all tracks).");
            R("features.polish.useRange", "範囲を指定", "Use range");
            R("features.polish.useRange.tooltip", "処理する範囲をフレームで指定します（外すとクリップ全体）", "Limit the processing to a frame range (off = the whole clip).");
            R("features.polish.rangeStart", "開始フレーム", "Start frame");
            R("features.polish.rangeStart.tooltip", "範囲の開始フレーム", "First frame of the range.");
            R("features.polish.rangeEnd", "終了フレーム", "End frame");
            R("features.polish.rangeEnd.tooltip", "範囲の終了フレーム", "Last frame of the range.");

            // オーバーラップ、ドラッグ
            R("features.polish.overlap", "オーバーラップ・ドラッグ", "Overlap / Drag");
            R("features.polish.overlap.tooltip",
                "選んだボーン（髪、尻尾、耳、腕の先など）に、親の回転を遅らせて重ねます。ドラッグは末端ほど遅れる設定です",
                "Overlay the parent's rotation, delayed, on the selected bones (hair, tail, ears, arm tips...). Drag is the same with the lag growing toward the tip.");
            R("features.polish.overlap.help",
                "タイムラインで、動きを付けたいボーンの回転のトラックを選んでください。親の回転（選んでいない最も近い祖先）が駆動元になります。駆動元が無いボーンと Humanoid の Muscle は、自分のカーブを遅らせて混ぜます。",
                "Select the rotation tracks of the bones to animate in the timeline. The nearest unselected ancestor with rotation tracks drives them. Bones without one, and humanoid muscles, mix in a delayed copy of their own curve.");
            R("features.polish.overlap.noBones", "回転のトラック（Transform の Quaternion / Euler、または Muscle）を選んでください", "Select rotation tracks (Transform quaternion/euler, or muscles)");
            R("features.polish.overlap.noDriver", "親の回転のトラックが見つからないボーンは、自分のカーブを遅らせて混ぜました", "Bones without a parent rotation track used a delayed copy of their own curve");
            R("features.polish.overlap.missingAxis", "回転の成分がそろわないボーン（クォータニオンの x y z w）は除きました", "Bones with incomplete quaternion components (x y z w) were skipped");
            R("features.polish.overlap.presetOverlap", "オーバーラップ", "Overlap");
            R("features.polish.overlap.presetOverlap.tooltip", "遅れて付いてきて少しずつ収まる設定にします（遅れ 2、効き 0.7、減衰 0.85）", "Preset: follow with a delay and settle (lag 2, amount 0.7, falloff 0.85).");
            R("features.polish.overlap.presetDrag", "ドラッグ", "Drag");
            R("features.polish.overlap.presetDrag.tooltip", "末端ほど大きく遅れる設定にします（遅れ 3、倍率 1.4、効き 1）", "Preset: the lag grows toward the tip (lag 3, growth 1.4, amount 1).");
            R("features.polish.overlap.lag", "遅れ（フレーム）", "Lag (frames)");
            R("features.polish.overlap.lag.tooltip", "1 段目のボーンが親から遅れるフレーム数。段が進むごとに足されます", "How many frames the first bone lags behind its parent; added for each further level.");
            R("features.polish.overlap.growth", "遅れの倍率", "Lag growth");
            R("features.polish.overlap.growth.tooltip", "段ごとの遅れの倍率。1 で等間隔、1 より大きいと末端ほど遅れが開きます", "Per-level multiplier of the lag. 1 = even steps, above 1 = the tips lag more.");
            R("features.polish.overlap.amount", "効き", "Amount");
            R("features.polish.overlap.amount.tooltip", "1 段目への効き。0 で変化なし、1 で親の遅れた動きを完全に引き継ぎます", "Strength on the first level. 0 = none, 1 = fully inherit the delayed parent motion.");
            R("features.polish.overlap.falloff", "減衰", "Falloff");
            R("features.polish.overlap.falloff.tooltip", "段ごとの効きの倍率。1 未満だと末端ほど効きが弱くなります", "Per-level multiplier of the amount. Below 1 the effect weakens toward the tip.");
            R("features.polish.overlap.simplify", "キーを間引く", "Simplify keys");
            R("features.polish.overlap.simplify.tooltip", "結果はフレームごとにキーを打つので、見た目をほぼ保ったままキー削減で間引きます", "The result is keyed every frame; thin it out with key reduction while keeping the look.");

            // ループ合わせ
            R("features.polish.loop", "ループ合わせ", "Loop Fit");
            R("features.polish.loop.tooltip", "範囲の先頭と末尾の値をそろえ、継ぎ目の差を手前へ配り、速度をつなぎます", "Match the first and last values, spread the difference before the seam and join the velocity.");
            R("features.polish.loop.target", "合わせる先", "Match to");
            R("features.polish.loop.target.tooltip", "StartToEnd: 末尾を先頭に合わせる。EndToStart: 先頭を末尾に合わせる。Average: 平均に合わせる", "StartToEnd: set the end to the start. EndToStart: set the start to the end. Average: meet in the middle.");
            R("features.polish.loop.blend", "なじませるフレーム数", "Blend frames");
            R("features.polish.loop.blend.tooltip", "継ぎ目の差を、手前（と先頭の後）のキーへ徐々に配るフレーム数。0 なら両端のキーだけ変えます", "Frames over which the difference is spread before (and after) the seam. 0 changes only the end keys.");
            R("features.polish.loop.velocity", "速度をつなぐ", "Join velocity");
            R("features.polish.loop.velocity.tooltip", "先頭の傾きと末尾の傾きを同じにして、継ぎ目で動きが折れないようにします", "Give the first and last keys the same slope so the motion does not kink at the seam.");
            R("features.polish.loop.channels", "検査で指摘されたチャンネルだけ（{0}）", "Only channels flagged by the check ({0})");
            R("features.polish.loop.channels.tooltip", "VRC チェックの「ループ合わせ」から渡されたチャンネルだけを対象にします（外すと全部）", "Only the channels passed from the VRC check (off = all).");
            R("features.polish.loop.note", "ルートの水平移動と向きは合わせません（移動はあってよいため）", "Root horizontal movement and facing are not matched (movement is allowed).");

            // 平滑化、ノイズ
            R("features.polish.smooth", "滑らかに", "Smooth");
            R("features.polish.smooth.tooltip", "選んだ範囲のキーの値を、ガウスのぼかしに近づけます。接地保護の範囲は動かしません", "Move the key values toward a Gaussian blur of the curve. Protected (grounded) ranges are not touched.");
            R("features.polish.smooth.sigma", "強さ（フレーム）", "Strength (frames)");
            R("features.polish.smooth.sigma.tooltip", "ぼかしの広さ（ガウスの σ）。大きいほど強く滑らかになります", "Width of the blur (Gaussian sigma). Larger values smooth more.");
            R("features.polish.denoise", "ノイズの除去", "Remove Noise");
            R("features.polish.denoise.tooltip", "ぼかしとの差のうち、小さな揺れだけを削ります。大きな動きは残ります（キー削減とは別の処理）", "Remove only small jitter relative to the blurred curve and keep the large motion (separate from key reduction).");
            R("features.polish.denoise.sigma", "揺れの細かさ（フレーム）", "Jitter scale (frames)");
            R("features.polish.denoise.sigma.tooltip", "何フレーム程度の揺れを対象にするか。大きいほどゆっくりした揺れまで削ります", "About how many frames the jitter spans. Larger values also remove slower wobble.");
            R("features.polish.denoise.threshold", "しきい値（%）", "Threshold (%)");
            R("features.polish.denoise.threshold.tooltip", "カーブの値の幅に対する割合。これ以下の揺れを削ります", "Percentage of the curve's value range. Jitter below it is removed.");
            R("features.polish.protected", "保護範囲を動かさない", "Keep protected ranges");
            R("features.polish.protected.tooltip", "キー削減の保護範囲（接地区間など）のキーを変えません", "Do not change keys inside protected ranges (such as grounded sections).");
        }
    }
}
