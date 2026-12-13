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
            R("features.layers.keyOverrides", "仮ポーズをキー", "Key Pending Pose");
            R("features.layers.noOverrides", "仮ポーズがありません", "There is no pending pose");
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
    }
}
