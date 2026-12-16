using Dennokoworks.DenAni.Editor.Core.Localization;
using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features
{
    /// <summary>Features の文字列の登録（エディタの読み込み時）。</summary>
    [InitializeOnLoad]
    public static class FeaturesL10n
    {
        static FeaturesL10n() => RegisterAll();

        /// <summary>すべて登録する（冪等。テストからも呼べる）。</summary>
        public static void RegisterAll()
        {
            // コマンド（履歴の表示名）
            L10n.Register("cmd.layer.add", "レイヤーの追加", "Add Layer");
            L10n.Register("cmd.layer.remove", "レイヤーの削除", "Remove Layer");
            L10n.Register("cmd.layer.move", "レイヤーの並べ替え", "Reorder Layer");
            L10n.Register("cmd.layer.properties", "レイヤーの設定の変更", "Change Layer Settings");
            L10n.Register("cmd.layer.setKeys", "レイヤーのキーの変更", "Set Layer Keys");
            L10n.Register("cmd.layer.merge", "レイヤーの統合", "Merge Layers");
            L10n.Register("cmd.footik.bake", "IK ゴールの再生成", "Regenerate IK Goals");
            L10n.Register("cmd.reduce", "キーの削減", "Reduce Keys");

            // レイヤー
            L10n.Register("layers.notFound", "レイヤーが見つかりません: {0}", "Layer not found: {0}");
            L10n.Register("layers.none", "レイヤーがありません", "There are no layers");
            L10n.Register("layers.noClip", "クリップを指定してください", "Specify a clip");
            L10n.Register("layers.sessionOnlyNotice",
                "レイヤーはこのセッションの中だけのものです。保存すると合成した結果だけがクリップに書かれ、セッションを閉じるとレイヤーの構造は失われます。",
                "Layers exist only in this session. Saving writes the combined result to the clip, and the layer structure is lost when the session closes.");
            L10n.Register("layers.mode.override", "上書き", "Override");
            L10n.Register("layers.mode.additive", "加算", "Additive");
            L10n.Register("layers.commitNonOverrideWarning",
                "加算のレイヤーやウェイトが 1 未満のレイヤーでは、キーの値と合成後の見た目が一致しません。",
                "On additive layers or layers with weight below 1, key values differ from the combined result.");
            L10n.Register("features.lockedTrackSkipped", "ロック中のトラックは変更しませんでした", "Locked tracks were not changed");

            // FootIk
            L10n.Register("footik.noSolver", "Humanoid の姿勢変換器が無いため IK ゴールを生成できません", "IK goals cannot be generated: no humanoid pose converter is available");
            L10n.Register("footik.failed", "IK ゴールの生成に失敗しました", "Failed to generate IK goals");
            L10n.Register("footik.stale", "IK ゴールが古くなっています（再生成してください）", "IK goals are out of date (regenerate them)");
            L10n.Register("footik.mode.off", "生成しない", "Off");
            L10n.Register("footik.mode.auto", "保存時に自動生成", "Generate on Save");
            L10n.Register("footik.mode.manual", "手動で再生成", "Manual");

            // 削減
            L10n.Register("reduce.summary", "キー {0} → {1}（{2:P0} 削減）", "Keys {0} -> {1} ({2:P0} removed)");
            L10n.Register("reduce.protected.skip", "保護範囲はそのまま", "Keep protected ranges");
            L10n.Register("reduce.protected.highPrecision", "保護範囲は高精度で削減", "Reduce protected ranges with high precision");

            // Play Mode プレビュー
            L10n.Register("playPreview.busy", "Play Mode プレビューはすでに動いています", "Play Mode preview is already running");
            L10n.Register("playPreview.alreadyPlaying", "Play Mode 中は開始できません", "Cannot start while in Play Mode");
            L10n.Register("playPreview.noPlayer", "Play Mode でアバターかクリップが見つかりませんでした", "The avatar or clip could not be found in Play Mode");
            L10n.Register("playPreview.state.entering", "Play Mode に入っています…", "Entering Play Mode...");
            L10n.Register("playPreview.state.warmingUp", "揺れものを落ち着かせています…", "Settling physics...");
            L10n.Register("playPreview.state.playing", "再生中", "Playing");
            L10n.Register("playPreview.state.stopping", "終了しています…", "Stopping...");

            RegisterUi();
            RegisterTooltips();
            VrcLink.VrcLinkL10n.RegisterAll(); // IM9、IM11
            PoseLibrary.PoseLibraryL10n.Register(); // IM5 / IM6
            Trail.TrailL10n.Register(); // IM4
            CameraWork.CameraL10n.Register(); // IM12
            Polish.PolishL10n.Register(); // IM8
        }

        /// <summary>WP5b の UI（パネル、ツール、ツールバー）の文字列。</summary>
        private static void RegisterUi()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);

            // 閉じるときの確認の文言（レイヤー）。保存していない場合もあるので「保存した合成結果」とする
            R("layers.closeWarning", "レイヤーはこのセッションの中だけのものです。閉じるとレイヤーの構造は失われます（保存した合成結果はクリップに残ります）。",
                "Layers exist only in this session. Closing discards the layer structure (the saved combined result stays in the clip).");
            R("cmd.addMarker", "マーカーの追加", "Add Marker");
            R("reduce.protected.notFound", "保護範囲が見つかりません: {0}", "Protected range not found: {0}");

            // パネルとツールの名前
            R("features.panel.layers", "レイヤー", "Layers");
            R("features.panel.footIk", "Foot IK", "Foot IK");
            R("features.panel.reduction", "キー削減", "Key Reduction");
            R("features.panel.onionSkin", "オニオンスキン", "Onion Skin");
            R("features.panel.fbik", "全身 IK・接触", "Full-Body IK");
            R("features.panel.playPreview", "Play プレビュー", "Play Preview");
            R("features.panel.vrcChecks", "VRC チェック", "VRC Checks");
            R("features.tool.fbik", "全身 IK", "Full-Body IK");

            // レイヤー
            R("features.layers.add", "レイヤーの追加", "Add Layer");
            R("features.layers.name", "名前", "Name");
            R("features.layers.defaultName", "レイヤー", "Layer");
            R("features.layers.mode", "合成", "Blend");
            R("features.layers.addEmpty", "空のレイヤーを追加", "Add Empty Layer");
            R("features.layers.clip", "クリップ", "Clip");
            R("features.layers.addFromClip", "クリップから追加", "Add From Clip");
            R("features.layers.list", "レイヤー（上から合成順の逆）", "Layers (top first)");
            R("features.layers.mergeAll", "すべて統合", "Merge All");
            R("features.layers.weight", "ウェイト", "Weight");
            R("features.layers.mute", "ミュート", "Mute");
            R("features.layers.solo", "ソロ", "Solo");
            R("features.layers.additiveReference", "加算の基準フレーム", "Additive Reference Frame");
            R("features.layers.up", "上へ", "Up");
            R("features.layers.down", "下へ", "Down");
            R("features.layers.remove", "削除", "Remove");
            R("features.layers.mergeDown", "ここまで統合", "Merge Down To Here");
            R("features.layers.keyOverrides", "未登録の変更をキー登録", "Key Unkeyed Changes");
            R("features.layers.noOverrides", "未登録の変更がありません", "There are no unkeyed changes");
            R("features.layers.mask", "マスク", "Mask");
            R("features.layers.mask.nonHumanoid", "Humanoid 以外を含める", "Include Non-Humanoid");
            R("features.layers.mask.excludedPaths", "除外するパス（改行区切り）", "Excluded Paths (one per line)");
            R("features.layers.tracks", "トラック", "tracks");

            // FootIk
            R("features.footIk.help", "保存・書き出しのときに、Humanoid の IK ゴール（足・手）のカーブを生成します。",
                "Generates humanoid IK goal curves (feet, hands) when saving or exporting.");
            R("features.footIk.mode", "生成", "Generation");
            R("features.footIk.includeHands", "手のゴールも生成する", "Include Hands");
            R("features.footIk.bake", "今すぐ再生成", "Regenerate Now");

            // 削減
            R("features.reduce.tolerance", "誤差の上限", "Error Limits");
            R("features.reduce.rotation", "回転（度）", "Rotation (deg)");
            R("features.reduce.position", "位置（身長比 %）", "Position (% of height)");
            R("features.reduce.scale", "スケール（%）", "Scale (%)");
            R("features.reduce.blendShape", "BlendShape", "BlendShape");
            R("features.reduce.generic", "その他", "Other");
            R("features.reduce.protectedMode", "保護範囲", "Protected Ranges");
            R("features.reduce.highPrecisionFactor", "高精度の倍率", "High Precision Factor");
            R("features.reduce.exclude", "除外", "Exclude");
            R("features.reduce.excludeEyes", "目", "Eyes");
            R("features.reduce.excludeJaw", "顎", "Jaw");
            R("features.reduce.excludeBlendShapes", "BlendShape", "BlendShapes");
            R("features.reduce.target", "対象", "Target");
            R("features.reduce.selectedOnly", "選択したトラックだけ", "Selected Tracks Only");
            R("features.reduce.useRange", "範囲を指定", "Limit Range");
            R("features.reduce.rangeStart", "開始フレーム", "Start Frame");
            R("features.reduce.rangeEnd", "終了フレーム", "End Frame");
            R("features.reduce.preview", "プレビュー", "Preview");
            R("features.reduce.run", "削減を実行", "Reduce");
            R("features.reduce.nothing", "削減できるキーはありませんでした", "No keys could be removed");
            R("features.reduce.protectedRanges", "保護範囲の一覧", "Protected Ranges");
            R("features.reduce.noProtected", "保護範囲はありません", "No protected ranges");
            R("features.reduce.allTracks", "全トラック", "all tracks");
            R("features.reduce.removeProtected", "削除", "Remove");
            R("features.reduce.addProtected", "保護範囲を追加", "Add Protected Range");

            // オニオンスキン
            R("features.onionSkin.toggle", "オニオン", "Onion");
            R("features.onionSkin.enabled", "オニオンスキンを表示", "Show Onion Skin");
            R("features.onionSkin.past", "前の数", "Past Count");
            R("features.onionSkin.future", "後の数", "Future Count");
            R("features.onionSkin.stepMode", "間隔の単位", "Step Mode");
            R("features.onionSkin.step", "間隔", "Step");
            R("features.onionSkin.pastColor", "前の色", "Past Color");
            R("features.onionSkin.futureColor", "後の色", "Future Color");
            R("features.onionSkin.alpha", "不透明度", "Opacity");
            R("features.onionSkin.falloff", "減衰", "Falloff");
            R("features.onionSkin.budget", "1 回の時間の予算（ms）", "Time Budget (ms)");
            R("features.onionSkin.noShader", "シェーダー Hidden/DenAni/OnionSkin が見つからないため描画できません", "Cannot draw: shader Hidden/DenAni/OnionSkin was not found");

            // 全身 IK と接触
            R("features.fbik.useTool", "全身 IK ツールを使う", "Use Full-Body IK Tool");
            R("features.fbik.showCom", "重心を表示", "Show Center of Mass");
            R("features.fbik.effector", "動かす部位", "Effector");
            R("features.fbik.settings", "全身 IK の設定", "Full-Body IK Settings");
            R("features.fbik.iterations", "反復回数", "Iterations");
            R("features.fbik.rootLead", "腰の追従（0〜1）", "Root Lead (0-1)");
            R("features.fbik.stiffness", "硬さ", "Stiffness");
            R("features.fbik.twoBoneSnap", "手足の先を合わせる", "Two-Bone Snap");
            R("features.fbik.pinFeet", "足を固定", "Pin Feet");
            R("features.fbik.pinHands", "手を固定", "Pin Hands");
            R("features.fbik.budget", "ドラッグ中の時間の予算（ms）", "Drag Budget (ms)");
            R("features.contacts.settings", "接触", "Contacts");
            R("features.contacts.useFloor", "床", "Floor");
            R("features.contacts.floorHeight", "床の高さ（ルートから）", "Floor Height (from root)");
            R("features.contacts.useSceneColliders", "シーンの Collider", "Scene Colliders");
            R("features.contacts.layerMask", "レイヤー", "Layers");
            R("features.contacts.useBodyCapsules", "体のカプセル（自己貫通の防止）", "Body Capsules");
            R("features.contacts.margin", "余白（m）", "Margin (m)");

            // Play プレビュー
            R("features.playPreview.help", "Play Mode に入って、揺れもの（PhysBone）込みで再生します。終わるとセッションに戻ります。",
                "Enters Play Mode and plays the clip with physics (PhysBones). The session resumes when it ends.");
            R("features.playPreview.warmup", "ウォームアップ（フレーム）", "Warm-up Frames");
            R("features.playPreview.loop", "ループ", "Loop");
            R("features.playPreview.rangeStart", "開始フレーム", "Start Frame");
            R("features.playPreview.rangeEnd", "終了フレーム（-1 で最後）", "End Frame (-1 = end)");
            R("features.playPreview.speed", "速度", "Speed");
            R("features.playPreview.start", "開始", "Start");
            R("features.playPreview.stop", "停止", "Stop");
            R("features.playPreview.scrub", "スクラブ（秒）", "Scrub (s)");
            R("features.playPreview.idle", "停止中", "Idle");

            // VRC
            R("features.vrc.noModule", "VRC SDK が無いため、VRC の検査は使えません", "VRC checks are unavailable because the VRC SDK is not installed");
            R("features.vrc.checks", "検査（PhysBone、Write Defaults、エミュレーター）", "Checks (PhysBone, Write Defaults, Emulators)");
            R("features.vrc.run", "検査を実行", "Run Checks");
            R("features.vrc.noIssues", "問題は見つかりませんでした", "No issues found");
            R("features.vrc.fix", "修正", "Fix");
            R("features.vrc.fixed", "修正しました（Unity の Undo で戻せます）", "Fixed (Unity Undo can revert it)");
            R("features.vrc.wd", "Write Defaults（アバターの Animator）", "Write Defaults (avatar Animator)");
            R("features.vrc.wdScan", "調べる", "Scan");
            R("features.vrc.wdNoController", "Animator に AnimatorController がありません", "The Animator has no AnimatorController");
            R("features.vrc.wdSummary", "On: {0}、Off: {1}", "On: {0}, Off: {1}");
            R("features.vrc.emulators", "エミュレーター", "Emulators");
            R("features.vrc.noEmulators", "有効なエミュレーターはありません", "No active emulators");
            R("features.vrc.suppressed", "Play プレビューのために止めているもの: {0}", "Suppressed for Play preview: {0}");
            R("features.vrc.restoreEmulators", "止めたものを戻す", "Restore Suppressed");
            R("features.vrc.refresh", "更新", "Refresh");
        }

        /// <summary>
        /// R3（UI_UX_PLAN.md §4.9）: パネルの入力欄とボタンのツールチップ（キーは "&lt;ラベルのキー&gt;.tooltip"。<see cref="Common.UI.FeatureUi.TooltipOf"/> が自動で付ける）。
        /// 書式は「何をするか。補足（ショートカット: X）」。用語の説明は Core の用語集（"glossary.*"）を後ろに足す。
        /// </summary>
        private static void RegisterTooltips()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);
            void T(string k, string ja, string en, params string[] terms) =>
                L10n.Register(k, L10n.WithTerms(ja, DenAniLanguage.Japanese, terms), L10n.WithTerms(en, DenAniLanguage.English, terms));

            // タブ
            R("features.panel.layers.tooltip", "レイヤー: 動きを別の層に重ねて足し引きします（このセッションの中だけ。保存すると合成結果がクリップに入ります）",
                "Layers: stack motion on separate layers (session only; saving writes the combined result to the clip).");
            R("features.panel.footIk.tooltip", "Foot IK: 保存・書き出しのときに足と手の IK ゴールのカーブを作ります", "Foot IK: generate foot and hand IK goal curves when saving or exporting.");
            T("features.panel.reduction.tooltip", "キー削減: 見た目を保ったまま余分なキーを減らします", "Key Reduction: remove redundant keys while keeping the motion.", "protectedRange");
            R("features.panel.onionSkin.tooltip", "オニオンスキン: 前後のフレームのポーズを半透明で重ねて表示する設定", "Onion Skin: settings for overlaying nearby poses.");
            R("features.panel.fbik.tooltip", "全身 IK・接触: 体全体を引っぱって動かすツールと、床や体との接触の設定", "Full-Body IK: a tool that pulls the whole body, and contact settings (floor, body).");
            R("features.panel.playPreview.tooltip", "再生確認: Play Mode で揺れもの（PhysBone）込みで再生して確かめます", "Play Preview: play the clip in Play Mode with physics (PhysBones).");
            T("features.panel.vrcChecks.tooltip", "VRC チェック: PhysBone、Write Defaults、エミュレーターの検査", "VRC Checks: PhysBone, Write Defaults and emulator checks.", "writeDefaults");

            // レイヤー
            R("features.layers.add.tooltip", "新しいレイヤーを追加します。いちばん上に重なります", "Add a new layer on top.");
            R("features.layers.name.tooltip", "レイヤーの名前", "Name of the layer.");
            R("features.layers.mode.tooltip", "重ね方。Override: 下の結果をこのレイヤーの値に置き換える（ウェイトで混ぜる）。Additive: 基準フレームからの差を足す",
                "How the layer is combined. Override: replaces the result below (blended by weight). Additive: adds the difference from the reference frame.");
            R("features.layers.addEmpty.tooltip", "キーの無いレイヤーを追加します", "Add a layer with no keys.");
            R("features.layers.clip.tooltip", "レイヤーとして読み込むクリップ", "Clip to load as a layer.");
            R("features.layers.addFromClip.tooltip", "選んだクリップの動きをレイヤーとして追加します", "Add the chosen clip's motion as a layer.");
            R("features.layers.mergeAll.tooltip", "すべてのレイヤーを合成して本体のトラックに書き込み、レイヤーを無くします（Undo 1 件）",
                "Combine all layers into the main tracks and remove the layers (one undo step).");
            R("features.layers.weight.tooltip", "このレイヤーの効き具合（0〜1）", "How strongly this layer applies (0 to 1).");
            R("features.layers.mute.tooltip", "このレイヤーを一時的に無効にします", "Temporarily disable this layer.");
            R("features.layers.solo.tooltip", "このレイヤーだけを効かせます（ほかのレイヤーを無視）", "Apply only this layer (ignore the others).");
            R("features.layers.additiveReference.tooltip", "Additive のとき、差の基準にするフレーム", "For Additive, the frame used as the reference for the difference.");
            R("features.layers.up.tooltip", "このレイヤーを 1 つ上へ（後から重ねる側へ）動かします", "Move this layer up (applied later).");
            R("features.layers.down.tooltip", "このレイヤーを 1 つ下へ動かします", "Move this layer down.");
            R("features.layers.remove.tooltip", "このレイヤーを削除します（Ctrl+Z で戻せます）", "Delete this layer (Ctrl+Z restores it).");
            R("features.layers.mergeDown.tooltip", "このレイヤーとその下のレイヤーを、本体のトラックへ合成します", "Merge this layer and the layers below it into the main tracks.");
            T("features.layers.keyOverrides.tooltip", "今の未登録の変更を、本体ではなくこのレイヤーにキー登録します", "Key the current unkeyed changes onto this layer instead of the main tracks.", "pending");
            R("features.layers.mask.tooltip", "このレイヤーが効く部位とパスを選びます", "Choose which body parts and paths this layer affects.");
            R("features.layers.mask.part.tooltip", "{0}にこのレイヤーを効かせます", "Apply this layer to {0}.");
            R("features.layers.mask.nonHumanoid.tooltip", "Humanoid 以外のトラック（Transform、BlendShape など）にも効かせます", "Also apply to non-Humanoid tracks (Transform, blend shapes, ...).");
            R("features.layers.mask.excludedPaths.tooltip", "効かせないオブジェクトのパス（1 行に 1 つ。カンマでも区切れます）", "Paths of objects to exclude (one per line, or comma separated).");

            // Foot IK
            R("features.footIk.mode.tooltip", "IK ゴールのカーブの作り方。Off: 作らない。AutoOnSave: 保存・書き出しのたびに作る。Manual: 「今すぐ再生成」で作る",
                "How IK goal curves are made. Off: never. AutoOnSave: on every save and export. Manual: with Regenerate Now.");
            R("features.footIk.includeHands.tooltip", "足に加えて手の IK ゴールも作ります", "Also generate hand IK goals, not only feet.");
            R("features.footIk.bake.tooltip", "今のポーズから IK ゴールのカーブを作り直します（Undo 1 件）", "Rebuild the IK goal curves from the current motion (one undo step).");

            // キー削減
            R("features.reduce.tolerance.tooltip", "削減しても許す見た目の誤差です。大きいほどキーが減ります", "How much visual error is allowed. Larger values remove more keys.");
            R("features.reduce.rotation.tooltip", "回転の誤差の上限（度）", "Maximum rotation error (degrees).");
            R("features.reduce.position.tooltip", "位置の誤差の上限（アバターの身長に対する %）", "Maximum position error (% of the avatar height).");
            R("features.reduce.scale.tooltip", "スケールの誤差の上限（%）", "Maximum scale error (%).");
            R("features.reduce.blendShape.tooltip", "BlendShape の誤差の上限（0〜100 の値で）", "Maximum blend shape error (in 0 to 100 units).");
            R("features.reduce.generic.tooltip", "その他のプロパティの誤差の上限", "Maximum error for other properties.");
            T("features.reduce.protectedMode.tooltip", "保護区間の扱い。Skip: 区間の中は削減しない。HighPrecision: 区間の中は誤差の上限を小さくして削減する",
                "How protected ranges are handled. Skip: no reduction inside them. HighPrecision: reduce inside them with smaller error limits.", "protectedRange");
            R("features.reduce.highPrecisionFactor.tooltip", "HighPrecision のとき、保護区間の中で誤差の上限に掛ける倍率（小さいほど厳しい）",
                "For HighPrecision, the factor applied to the error limits inside protected ranges (smaller is stricter).");
            R("features.reduce.exclude.tooltip", "削減しないもの", "What to leave untouched.");
            R("features.reduce.excludeEyes.tooltip", "目の Muscle は削減しません", "Do not reduce eye muscles.");
            R("features.reduce.excludeJaw.tooltip", "顎の Muscle は削減しません", "Do not reduce jaw muscles.");
            R("features.reduce.excludeBlendShapes.tooltip", "BlendShape は削減しません", "Do not reduce blend shapes.");
            R("features.reduce.selectedOnly.tooltip", "タイムラインで選んだトラックだけを削減します", "Reduce only the tracks selected in the timeline.");
            R("features.reduce.useRange.tooltip", "下の開始・終了フレームの範囲だけを削減します", "Reduce only between the start and end frames below.");
            R("features.reduce.rangeStart.tooltip", "削減する範囲の最初のフレーム", "First frame of the range to reduce.");
            R("features.reduce.rangeEnd.tooltip", "削減する範囲の最後のフレーム", "Last frame of the range to reduce.");
            R("features.reduce.preview.tooltip", "削減した場合のキーの数を計算して表示します（クリップは変えません）", "Show how many keys would remain (does not change the clip).");
            R("features.reduce.run.tooltip", "キーを削減します（Undo 1 件）", "Reduce the keys (one undo step).");
            T("features.reduce.protectedRanges.tooltip", "保護区間の一覧", "List of protected ranges.", "protectedRange");
            R("features.reduce.removeProtected.tooltip", "この保護区間を削除します（キーは変わりません）", "Remove this protected range (keys are not changed).");
            T("features.reduce.addProtected.tooltip", "下の範囲を保護区間にします", "Make the range below a protected range.", "protectedRange");
            R("features.reduce.addProtected.start.tooltip", "保護区間にする範囲の最初のフレーム", "First frame of the range to protect.");
            R("features.reduce.addProtected.end.tooltip", "保護区間にする範囲の最後のフレーム", "Last frame of the range to protect.");
            R("features.reduce.addProtected.selectedOnly.tooltip", "選んだトラックだけを保護します（OFF なら全トラック）", "Protect only the selected tracks (all tracks when off).");

            // オニオンスキン
            R("features.onionSkin.enabled.tooltip", "前後のフレームのポーズを Scene に半透明で重ねて表示します（ツールバーの「オニオン」と同じ）",
                "Overlay the poses of nearby frames in the Scene view (same as Onion on the toolbar).");
            R("features.onionSkin.past.tooltip", "前のフレームを何枚出すか（0〜10）", "How many earlier poses to show (0 to 10).");
            R("features.onionSkin.future.tooltip", "後のフレームを何枚出すか（0〜10）", "How many later poses to show (0 to 10).");
            R("features.onionSkin.stepMode.tooltip", "何を表示するか。Frames: 下の間隔ごとのフレーム。Keys: 前後のキーのフレーム", "What to show. Frames: every Step frames. Keys: the neighbouring keys.");
            R("features.onionSkin.step.tooltip", "Frames のとき、表示するフレームの間隔", "For Frames, the spacing between shown frames.");
            R("features.onionSkin.pastColor.tooltip", "前のポーズの色", "Color of earlier poses.");
            R("features.onionSkin.futureColor.tooltip", "後のポーズの色", "Color of later poses.");
            R("features.onionSkin.alpha.tooltip", "いちばん近いポーズの不透明度（0〜1）", "Opacity of the nearest pose (0 to 1).");
            R("features.onionSkin.falloff.tooltip", "遠いポーズほど薄くする度合い（0〜1）", "How much farther poses fade (0 to 1).");
            R("features.onionSkin.budget.tooltip", "1 回の更新で計算に使う時間の上限。大きいほど早く全部出ますが、操作が重くなります",
                "Time spent per update. Larger shows everything sooner but makes the editor slower.");

            // 全身 IK と接触
            R("features.fbik.useTool.tooltip", "Scene で全身 IK のツールを使います。手足などを引っぱると体全体がついてきます。もう一度押すとポーズツールに戻ります",
                "Use the full-body IK tool in the Scene view: pulling a hand or foot moves the whole body. Turn off to return to the Pose tool.");
            R("features.fbik.showCom.tooltip", "Scene に重心の位置を表示します", "Show the center of mass in the Scene view.");
            R("features.fbik.effector.tooltip", "全身 IK で動かす部位", "The body part moved by full-body IK.");
            R("features.fbik.settings.tooltip", "全身 IK の計算の設定（クリップに保存されます）", "Full-body IK solver settings (saved with the clip).");
            R("features.fbik.iterations.tooltip", "計算の反復回数。多いほど正確ですが重くなります", "Solver iterations. More is more accurate but slower.");
            R("features.fbik.rootLead.tooltip", "腰がどれだけ手足についていくか（0〜1）", "How much the hips follow the moved limb (0 to 1).");
            R("features.fbik.stiffness.tooltip", "体の硬さ。Soft: 体幹がよく曲がる。Stiff: 元の姿勢を保とうとする", "Body stiffness. Soft: the torso bends easily. Stiff: keeps the original pose.");
            R("features.fbik.twoBoneSnap.tooltip", "最後に手足の先を目標の位置にぴったり合わせます", "Finally snap the hand or foot exactly onto the target.");
            R("features.fbik.pinFeet.tooltip", "全身 IK で動かすとき、足の位置を固定します", "Keep the feet in place during full-body IK.");
            R("features.fbik.pinHands.tooltip", "全身 IK で動かすとき、手の位置を固定します", "Keep the hands in place during full-body IK.");
            R("features.fbik.budget.tooltip", "ドラッグ中の 1 回の計算に使う時間の上限（ms）", "Time per solve while dragging (ms).");
            R("features.contacts.settings.tooltip", "全身 IK で体が床や体自身にめり込まないようにする設定", "Settings that keep the body out of the floor and itself during full-body IK.");
            R("features.contacts.useFloor.tooltip", "床を貫通しないようにします", "Keep the body above the floor.");
            R("features.contacts.floorHeight.tooltip", "床の高さ（アバターのルートからの m）", "Floor height (m from the avatar root).");
            R("features.contacts.useSceneColliders.tooltip", "シーンの Collider に当たるようにします", "Collide with Colliders in the scene.");
            R("features.contacts.layerMask.tooltip", "当たり判定に使う Collider のレイヤー", "Layers of the Colliders to collide with.");
            R("features.contacts.useBodyCapsules.tooltip", "腕や脚が体にめり込まないようにします", "Keep arms and legs out of the body.");
            R("features.contacts.margin.tooltip", "接触のときに空ける隙間（m）", "Gap kept at contacts (m).");

            // 再生確認
            R("features.playPreview.warmup.tooltip", "再生を始める前に揺れものを落ち着かせるフレーム数", "Frames used to settle physics before playback.");
            R("features.playPreview.loop.tooltip", "繰り返し再生します", "Play repeatedly.");
            R("features.playPreview.rangeStart.tooltip", "再生を始めるフレーム", "Frame to start playing from.");
            R("features.playPreview.rangeEnd.tooltip", "再生を終えるフレーム（-1 で最後まで）", "Frame to stop at (-1 = the end).");
            R("features.playPreview.speed.tooltip", "再生の速さ（1 で等速）", "Playback speed (1 = normal).");
            R("features.playPreview.start.tooltip", "Play Mode に入って再生します。終わると編集に戻ります", "Enter Play Mode and play. Editing resumes when it ends.");
            R("features.playPreview.stop.tooltip", "再生をやめて Play Mode を出ます", "Stop and leave Play Mode.");
            R("features.playPreview.scrub.tooltip", "再生中に、表示する時刻を動かします（秒）", "Move the shown time during playback (seconds).");

            // VRC チェック
            R("features.vrc.checks.tooltip", "VRChat で問題になりやすい設定を調べます", "Look for settings that often cause problems in VRChat.");
            R("features.vrc.run.tooltip", "検査を実行します", "Run the checks.");
            R("features.vrc.fix.tooltip", "この問題を自動で直します（Unity の Undo で戻せます）", "Fix this issue automatically (Unity Undo can revert it).");
            T("features.vrc.wd.tooltip", "アバターの Animator のコントローラーで、Write Defaults の ON と OFF が混ざっていないかを調べます",
                "Checks whether the avatar's Animator controller mixes Write Defaults on and off.", "writeDefaults");
            T("features.vrc.wdScan.tooltip", "Write Defaults の ON / OFF のステートを数えます", "Count the states with Write Defaults on and off.", "writeDefaults");
            R("features.vrc.emulators.tooltip", "シーンの中の VRChat のエミュレーター（Av3Emulator など）。再生確認の間は一時的に止めます",
                "VRChat emulators in the scene (such as Av3Emulator). They are paused during Play Preview.");
            R("features.vrc.restoreEmulators.tooltip", "再生確認のために止めたエミュレーターを元に戻します", "Re-enable the emulators paused for Play Preview.");
            R("features.vrc.refresh.tooltip", "エミュレーターの一覧を調べ直します", "Look for emulators again.");
        }
    }
}
