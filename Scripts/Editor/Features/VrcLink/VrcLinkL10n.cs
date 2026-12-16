using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Editor.Features.Layers;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.VrcLink
{
    /// <summary>
    /// IM9（VRC 連携の拡張）と IM11（レイヤーの UI 補完）の文字列。<see cref="FeaturesL10n.RegisterAll"/> から呼ぶ（冪等）。
    /// ボタン・トグル・主な入力欄には "&lt;ラベルのキー&gt;.tooltip" を付ける。
    /// </summary>
    public static class VrcLinkL10n
    {
        public static void RegisterAll()
        {
            VrcLinkCoreL10n.RegisterAll();
            RegisterChecks();
            RegisterVrcLinkPanel();
            RegisterExpressionPanel();
            RegisterLayers();
        }

        private static void R(string k, string ja, string en) => L10n.Register(k, ja, en);

        private static void RegisterChecks()
        {
            // 検査結果のメッセージ
            R(LoopChecks.MismatchCode, "ループ再生ですが、先頭と末尾が合っていません（{0} チャンネル。最大: {1}、差 {2}）。つなぎ目で動きが跳ねます",
                "The clip loops, but its first and last frames differ ({0} channels; worst: {1}, difference {2}). The motion will pop at the loop point");
            R(LoopChecks.NoLoopPoseCode, "Loop Time が有効ですが Loop Pose が無効です。Humanoid のループではつなぎ目の姿勢を合わせる Loop Pose を勧めます",
                "Loop Time is on but Loop Pose is off. Loop Pose is recommended for looping humanoid clips");
            R(LoopChecks.LooksLikeLoopCode, "先頭と末尾が一致していますが、Loop Time が無効です。ループさせるなら有効にしてください",
                "The first and last frames match but Loop Time is off. Turn it on if this clip should loop");
            R(EmoteChecks.HipsCode, "Hips が最初のフレームから大きく動いています（水平 {0}、垂直 {1}）。Action レイヤーのエモートでは、アバターがその場から離れて見えることがあります",
                "The hips move far from the first frame (horizontal {0}, vertical {1}). In an Action layer emote the avatar may drift from its spot");
            R(EmoteChecks.FootSlideCode, "足が滑っています（{0} 足、フレーム {1}〜{2}、接地中の移動 {3}）",
                "A foot slides on the ground ({0} foot, frames {1}-{2}, travelled {3} while grounded)");
            R(EmoteChecks.StartPoseCode, "最初のフレームのポーズが基準のポーズと違います（{0} チャンネル。最大: {1}、差 {2}）。Locomotion との境で跳ねます",
                "The first frame differs from the reference pose ({0} channels; worst: {1}, difference {2}). It will pop at the Locomotion boundary");
            R(EmoteChecks.EndPoseCode, "最後のフレームのポーズが基準のポーズと違います（{0} チャンネル。最大: {1}、差 {2}）。Locomotion へ戻るとき跳ねます",
                "The last frame differs from the reference pose ({0} channels; worst: {1}, difference {2}). It will pop when returning to Locomotion");
            R(EmoteChecks.EdgeMismatchCode, "最初と最後のフレームのポーズが違います（{0} チャンネル。最大: {1}、差 {2}）。基準のポーズを指定すると Locomotion との境を調べられます",
                "The first and last frames differ ({0} channels; worst: {1}, difference {2}). Specify a reference pose to check the Locomotion boundary");

            // VRC チェックのパネルの「ループとエモート」
            R("features.vrc.clipChecks", "ループとエモートの検査", "Loop and Emote Checks");
            R("features.vrc.clipChecks.tooltip", "Loop Time の設定と先頭・末尾の差、エモート（Action レイヤー）向けの Hips の移動量・足の滑り・先頭と末尾のポーズを調べます",
                "Check Loop Time settings and first/last differences, plus hips travel, foot sliding and first/last poses for Action-layer emotes.");
            R("features.vrc.emoteReference", "基準のクリップ", "Reference clip");
            R("features.vrc.emoteReference.tooltip", "Locomotion の待機ポーズなど、エモートの前後につながるクリップ。先頭と末尾をこのポーズと比べます（空なら先頭と末尾を比べます）",
                "A clip such as the Locomotion idle that the emote blends from and to. The first and last frames are compared with its pose (empty compares first with last).");
            R("features.vrc.emoteReferenceTime", "基準の時刻（秒）", "Reference time (s)");
            R("features.vrc.emoteReferenceTime.tooltip", "基準のクリップのどの時刻のポーズと比べるか", "Which time of the reference clip to compare with.");
            R("features.vrc.clipChecksRun", "ループとエモートを検査", "Check Loop and Emote");
            R("features.vrc.clipChecksRun.tooltip", "今の編集内容でループとエモートの検査を実行します（保存はしません）", "Run the loop and emote checks on the current edit (does not save).");
            R("features.vrc.loopFit.tooltip", "先頭と末尾の差があるチャンネルを渡して、ループ合わせを始めます", "Start loop fitting with the channels whose first and last values differ.");
            R("features.vrc.loopFit", "ループ合わせ", "Fit Loop");
        }

        private static void RegisterVrcLinkPanel()
        {
            R("features.panel.vrcLink", "VRC 連携", "VRC Link");
            R("features.panel.vrcLink.tooltip", "VRC 連携: クリップを AnimatorController のステートに配置し、クリップが使うパラメータ名を調べます",
                "VRC Link: assign the clip to an AnimatorController state and look up the parameters it uses.");
            R("features.vrcLink.assign", "コントローラーへ配置", "Assign to Controller");
            R("features.vrcLink.clip", "クリップ", "Clip");
            R("features.vrcLink.clip.tooltip", "配置するクリップ（既定は編集中のクリップ。アセットとして保存されている必要があります）", "The clip to assign (defaults to the clip being edited; it must be saved as an asset).");
            R("features.vrcLink.controller", "コントローラー", "Controller");
            R("features.vrcLink.controller.tooltip", "配置先。VRC SDK があれば Playable Layers のコントローラーが出ます（無くてもアバターの Animator のコントローラーは使えます）",
                "Destination. With the VRC SDK, Playable Layers controllers are listed (the avatar's Animator controller works without it).");
            R("features.vrcLink.controllerManual", "コントローラー（直接指定）", "Controller (manual)");
            R("features.vrcLink.controllerManual.tooltip", "候補に無いコントローラーを直接指定します（指定するとこちらが優先されます）", "Pick a controller that is not in the list (takes priority when set).");
            R("features.vrcLink.layer", "レイヤー", "Layer");
            R("features.vrcLink.layer.tooltip", "配置先の AnimatorController のレイヤー", "The layer of the AnimatorController to assign to.");
            R("features.vrcLink.state", "ステート", "State");
            R("features.vrcLink.state.tooltip", "「新規ステートを追加」か、クリップを差し替える既存のステート", "Add a new state, or pick an existing state whose clip is replaced.");
            R("features.vrcLink.newState", "（新規ステートを追加）", "(Add a new state)");
            R("features.vrcLink.stateName", "新しいステートの名前", "New state name");
            R("features.vrcLink.stateName.tooltip", "空ならクリップの名前を使います。Write Defaults は既存のステートの多数派に合わせます", "Uses the clip name when empty. Write Defaults follows the majority of the existing states.");
            R("features.vrcLink.refresh", "候補を更新", "Refresh");
            R("features.vrcLink.refresh.tooltip", "コントローラーとステートの一覧を読み直します", "Reload the controller and state lists.");
            R("features.vrcLink.assignButton", "配置する", "Assign");
            R("features.vrcLink.assignButton.tooltip", "ステートを追加するかクリップを差し替えます。コントローラーのバックアップを取り、Unity の Undo（Ctrl+Z）で戻せます",
                "Add a state or replace its clip. The controller is backed up first and the change can be undone with Unity's Undo (Ctrl+Z).");
            R("features.vrcLink.added", "ステート「{0}」を「{1}」に追加しました", "Added state \"{0}\" to \"{1}\"");
            R("features.vrcLink.replaced", "ステート「{0}」のクリップを差し替えました（{1}）", "Replaced the clip of state \"{0}\" ({1})");
            R("features.vrcLink.backup", "バックアップ: {0}", "Backup: {0}");
            R("features.vrcLink.assignNote", "遷移や条件は自動では作りません。ステートの追加か、クリップの差し替えだけを行います。",
                "Transitions and conditions are not created. Only adding a state or replacing a clip is done.");
            R("features.vrcLink.params", "使うパラメータ", "Parameters Used");
            R("features.vrcLink.paramsMemo", "パラメータのメモ", "Parameter notes");
            R("features.vrcLink.paramsMemo.tooltip", "このクリップを使うステートの遷移条件、速度、BlendTree などが参照するパラメータ名（コピーして使えます）",
                "Parameter names referenced by transitions, speed, blend trees, etc. of states that use this clip (copyable).");
            R("features.vrcLink.paramsRun", "パラメータを調べる", "Look Up Parameters");
            R("features.vrcLink.paramsRun.tooltip", "選んだコントローラーの中で、このクリップを使うステートが参照するパラメータを一覧にします（検査ではなく補助情報です）",
                "List the parameters referenced by states that use this clip in the selected controller (information, not a check).");
            R("features.vrcLink.paramsNeed", "コントローラーとクリップを指定してください", "Specify a controller and a clip");
            R("features.vrcLink.paramsNone", "このクリップを使うステートが見つからないか、パラメータを使っていません", "No state uses this clip, or no parameters are referenced");
        }

        private static void RegisterExpressionPanel()
        {
            R("features.panel.vrcExpression", "VRC 表情・手の形", "VRC Expression & Gestures");
            R("features.panel.vrcExpression.tooltip", "VRC 表情・手の形: BlendShape を選んで表情クリップを始め、Gesture の手の形（指の Muscle）を作ります",
                "VRC Expression & Gestures: start an expression clip from BlendShapes and set Gesture hand shapes (finger muscles).");
            R("features.vrcExpression.start", "表情クリップの開始（FX 用）", "Start an Expression Clip (FX)");
            R("features.vrcExpression.none", "BlendShape を持つメッシュが見つかりません", "No mesh with BlendShapes was found");
            R("features.vrcExpression.renderer", "メッシュ", "Mesh");
            R("features.vrcExpression.renderer.tooltip", "BlendShape を持つ SkinnedMeshRenderer", "A SkinnedMeshRenderer that has BlendShapes.");
            R("features.vrcExpression.search", "絞り込み", "Filter");
            R("features.vrcExpression.search.tooltip", "名前に含まれる文字で BlendShape を絞り込みます", "Filter BlendShapes by a part of the name.");
            R("features.vrcExpression.item.tooltip", "この BlendShape を表情クリップに入れます", "Include this BlendShape in the expression clip.");
            R("features.vrcExpression.selectShown", "表示中をすべて選択", "Select Shown");
            R("features.vrcExpression.selectShown.tooltip", "絞り込みで表示されている BlendShape をすべて選びます", "Select every BlendShape currently shown.");
            R("features.vrcExpression.clear", "選択を解除", "Clear");
            R("features.vrcExpression.clear.tooltip", "選択をすべて外します", "Clear the selection.");
            R("features.vrcExpression.addKeys", "現在のフレームにキーを打つ", "Key at Current Frame");
            R("features.vrcExpression.addKeys.tooltip", "選んだ BlendShape のトラックを作り、現在のフレームの値をキーにします（今の見た目の値）",
                "Create tracks for the selected BlendShapes and key their current values at this frame.");
            R(ExpressionStart.NothingSelectedKey, "BlendShape を選んでください", "Select at least one BlendShape");
            R("features.vrcExpression.gesture", "Gesture の手の形", "Gesture Hand Shapes");
            R("features.vrcExpression.left", "左手", "Left hand");
            R("features.vrcExpression.left.tooltip", "左手の指に手の形を入れます", "Apply the hand shape to the left hand.");
            R("features.vrcExpression.right", "右手", "Right hand");
            R("features.vrcExpression.right.tooltip", "右手の指に手の形を入れます", "Apply the hand shape to the right hand.");
            R("features.vrcExpression.gesture.tooltip", "VRChat の Gesture（GestureLeft / GestureRight）に対応する手の形を、指の Muscle に入れます（オートキーならキー、そうでなければ仮ポーズ）",
                "Set the finger muscles to the hand shape for this VRChat Gesture (a key with Auto Key, otherwise a pending pose).");
            R("features.vrcExpression.gesture.Neutral", "Neutral", "Neutral");
            R("features.vrcExpression.gesture.Fist", "Fist", "Fist");
            R("features.vrcExpression.gesture.HandOpen", "HandOpen", "HandOpen");
            R("features.vrcExpression.gesture.Fingerpoint", "Fingerpoint", "Fingerpoint");
            R("features.vrcExpression.gesture.Victory", "Victory", "Victory");
            R("features.vrcExpression.gesture.RockNRoll", "RockNRoll", "RockNRoll");
            R("features.vrcExpression.gesture.HandGun", "HandGun", "HandGun");
            R("features.vrcExpression.gesture.ThumbsUp", "ThumbsUp", "ThumbsUp");
        }

        private static void RegisterLayers()
        {
            // 合成の表示
            R("layers.status.active", "合成に寄与", "Contributing");
            R("layers.status.muted", "ミュート中", "Muted");
            R("layers.status.soloElsewhere", "ソロの外（寄与しない）", "Not soloed (not contributing)");
            R("layers.status.zeroWeight", "ウェイト 0（寄与しない）", "Weight 0 (not contributing)");
            R("features.layers.status.tooltip", "このレイヤーが今の合成に寄与しているか。ミュート、他のレイヤーのソロ、ウェイト 0 のときは寄与しません",
                "Whether this layer contributes to the current result. It does not when muted, when another layer is soloed, or at weight 0.");
            R("features.layers.weightBar.tooltip", "ウェイト（0〜1）", "Weight (0-1)");
            R("features.layers.summary", "合成: 寄与 {0} / 全 {1}、ソロ {2}", "Mix: {0} of {1} contributing, {2} soloed");
            R("features.layers.summary.tooltip", "寄与しているレイヤーの数と、ソロのレイヤーの数", "Number of contributing layers and soloed layers.");
            R("features.layers.clearSolo", "ソロをすべて解除", "Clear All Solo");
            R("features.layers.clearSolo.tooltip", "ソロのレイヤーをすべて通常に戻します（1 回の Undo で戻せます）", "Turn every soloed layer back to normal (one Undo step).");

            // ポーズブレンド
            R("features.poseBlend", "ポーズブレンド", "Pose Blend");
            R("features.poseBlend.tooltip", "別のポーズ（別のフレーム、別のクリップのフレーム、コピーしたポーズ）を、ウェイトと部位を指定して今のポーズに混ぜます",
                "Blend another pose (another frame, a frame of another clip, the copied pose) into the current pose with a weight and body parts.");
            R("features.poseBlend.source", "混ぜるポーズ", "Pose source");
            R("features.poseBlend.source.tooltip", "混ぜる相手のポーズの取り方", "Where the pose to blend in comes from.");
            R("features.poseBlend.source.frame", "別のフレーム", "Another frame");
            R("features.poseBlend.source.frame.tooltip", "このクリップの別のフレームのポーズ", "The pose at another frame of this clip.");
            R("features.poseBlend.source.clip", "別のクリップ", "Another clip");
            R("features.poseBlend.source.clip.tooltip", "別のクリップアセットの、指定したフレームのポーズ", "The pose at a frame of another clip asset.");
            R("features.poseBlend.source.clipboard", "コピーしたポーズ", "Copied pose");
            R("features.poseBlend.source.clipboard.tooltip", "ポーズのパネルの「コピー」で控えたポーズ", "The pose copied with Copy in the Pose panel.");
            R("features.poseBlend.frame", "フレーム", "Frame");
            R("features.poseBlend.frame.tooltip", "混ぜるポーズのフレーム番号", "Frame number of the pose to blend in.");
            R("features.poseBlend.clip", "クリップ", "Clip");
            R("features.poseBlend.clip.tooltip", "混ぜるポーズを持つクリップ", "The clip that has the pose to blend in.");
            R("features.poseBlend.clipFrame", "クリップのフレーム", "Clip frame");
            R("features.poseBlend.clipFrame.tooltip", "クリップの中のフレーム番号（クリップ自身のフレームレート）", "Frame number inside the clip (at the clip's own frame rate).");
            R("features.poseBlend.weight", "ウェイト", "Weight");
            R("features.poseBlend.weight.tooltip", "0 で今のポーズのまま、1 で混ぜる相手のポーズになります。動かすと仮ポーズが更新されます（積み重なりません）",
                "0 keeps the current pose, 1 becomes the other pose. Moving it updates the pending pose (it does not accumulate).");
            R("features.poseBlend.mask", "部位", "Parts");
            R("features.poseBlend.mask.tooltip", "混ぜる部位を選びます（外した部位は今のポーズのまま）", "Choose the parts to blend (excluded parts keep the current pose).");
            R("features.poseBlend.start", "プレビュー", "Preview");
            R("features.poseBlend.start.tooltip", "混ぜる相手のポーズを読み込み、今のポーズを基準にプレビューを始めます", "Load the other pose and start previewing from the current pose.");
            R("features.poseBlend.key", "キーにする", "Key It");
            R("features.poseBlend.key.tooltip", "プレビューの結果を現在のフレームのキーにします", "Key the previewed result at the current frame.");
            R("features.poseBlend.keep", "仮ポーズのまま確定", "Keep as Pending");
            R("features.poseBlend.keep.tooltip", "キーにせず、仮ポーズとして残してプレビューを終えます（後でキー登録できます）", "End the preview and leave the result as a pending pose (key it later).");
            R("features.poseBlend.cancel", "取り消す", "Cancel");
            R("features.poseBlend.cancel.tooltip", "プレビューを取り消して、仮ポーズを元に戻します", "Cancel the preview and restore the pending pose.");
            R("features.poseBlend.failed", "ポーズを読み込めませんでした", "The pose could not be loaded");
            R("features.poseBlend.frameChanged", "フレームが変わったので、ポーズブレンドのプレビューをやめました", "The frame changed, so the pose blend preview was discarded");
            R("features.poseBlend.notStarted", "先に「プレビュー」を押してください", "Press Preview first");
            R("layers.poseBlend.noSession", "セッションがありません", "There is no session");

            // 平坦化の事前確認
            R("features.layers.flatten", "平坦化の事前確認", "Flatten Preview");
            R("features.layers.flatten.tooltip", "保存や統合でレイヤーが 1 本のカーブになったとき、キーがどれだけ増えるかを実行前に確認します",
                "Check how many keys saving or merging will add when layers are flattened into single curves.");
            R("features.layers.flattenCheck", "キー数を確認", "Check Key Count");
            R("features.layers.flattenCheck.tooltip", "レイヤーが絡むチャンネルの、今のキー数と合成後のキー数、キー削減の見込みを計算します（ドキュメントは変えません）",
                "Compute current and flattened key counts for channels touched by layers, plus the expected reduction (the document is not changed).");
            R("features.layers.flattenNone", "レイヤーが絡むチャンネルがありません", "No channels are touched by layers");
            R("features.layers.flattenSummary", "キー数: {0} → {1}（{2:+0;-0;0}）", "Keys: {0} -> {1} ({2:+0;-0;0})");
            R("features.layers.flattenSuggest", "統合のあとにキー削減をかけると約 {0} まで減らせます（{1} 減）。「キー削減」のパネルで実行できます",
                "Running Key Reduction after merging brings it to about {0} ({1} fewer). Use the Key Reduction panel.");
        }
    }
}
