using System.Collections.Generic;

namespace Dennokoworks.DenAni.Editor.Core.Localization
{
    /// <summary>
    /// ローカライズの表（日本語、英語）。キーは「領域.名前」。書式の引数は {0} などで渡す。
    /// UI などほかのアセンブリのキーは L10n.Register で足すか、この表に追記する。
    /// </summary>
    internal static class L10nTable
    {
        public static readonly Dictionary<string, (string ja, string en)> Entries = new Dictionary<string, (string ja, string en)>
        {
            // ---- 共通のダイアログ ----
            ["dialog.ok"] = ("OK", "OK"),
            ["dialog.cancel"] = ("キャンセル", "Cancel"),
            ["dialog.save"] = ("保存", "Save"),
            ["dialog.discard"] = ("破棄", "Discard"),
            ["dialog.unsaved.title"] = ("未保存の変更", "Unsaved Changes"),
            ["dialog.unsaved.message"] = ("「{0}」に未保存の変更があります。保存しますか？", "\"{0}\" has unsaved changes. Save them?"),

            // ---- 設定 ----
            ["settings.language"] = ("言語", "Language"),
            ["settings.autoKey"] = ("オートキー", "Auto Key"),
            ["settings.autoSave"] = ("自動上書き保存", "Auto Save"),
            ["settings.showBones"] = ("ボーンを表示", "Show Bones"),
            ["settings.onlyKeyedTracks"] = ("キーのあるトラックだけを表示", "Show Only Keyed Tracks"),
            ["settings.showSeconds"] = ("時間を秒で表示", "Show Time in Seconds"),
            ["settings.pendingDiscard"] = ("フレーム移動時の仮ポーズ", "Pending Pose on Frame Change"),

            // ---- コマンド（履歴の表示名） ----
            ["cmd.setKeys"] = ("キーの変更", "Set Keys"),
            ["cmd.addTrack"] = ("トラックの追加", "Add Track"),
            ["cmd.removeTrack"] = ("トラックの削除", "Remove Track"),
            ["cmd.setTrackLock"] = ("トラックのロック", "Lock Track"),
            ["cmd.composite"] = ("複数の変更", "Multiple Changes"),
            ["cmd.setLength"] = ("長さの変更", "Set Clip Length"),
            ["cmd.setMarkers"] = ("マーカーの変更", "Set Markers"),
            ["cmd.setEvents"] = ("イベントの変更", "Set Events"),
            ["cmd.setClipSettings"] = ("クリップ設定の変更", "Set Clip Settings"),
            ["cmd.setExtension"] = ("拡張データの変更", "Set Extension Data"),
            ["cmd.commitOverrides"] = ("キー登録", "Set Key"),
            ["cmd.pastePose"] = ("ポーズの貼り付け", "Paste Pose"),
            ["cmd.moveKeys"] = ("キーの移動", "Move Keys"),
            ["cmd.scaleKeys"] = ("キーの拡大縮小", "Scale Keys"),
            ["cmd.deleteKeys"] = ("キーの削除", "Delete Keys"),
            ["cmd.duplicateKeys"] = ("キーの複製", "Duplicate Keys"),
            ["cmd.pasteKeys"] = ("キーの貼り付け", "Paste Keys"),
            ["cmd.setTangentMode"] = ("接線モードの変更", "Set Tangent Mode"),
            ["cmd.setBroken"] = ("接線の分割", "Set Broken Tangents"),
            ["cmd.snapKeys"] = ("キーをフレームへスナップ", "Snap Keys to Frames"),
            ["cmd.setKeyValue"] = ("キーの値の変更", "Set Key Value"),

            // ---- クリップの読み込み・検査 ----
            ["issue.duplicateChannel"] = ("同じチャンネルのカーブが重複しています（最初のものだけを使います）: {0}", "Duplicate curve for the same channel (only the first is used): {0}"),
            ["issue.missingPath"] = ("対象が見つかりません: {0} ({1})", "Target not found: {0} ({1})"),
            ["issue.humanoidBoneTransform"] = ("Humanoid ボーンに Transform カーブがあります（Humanoid では無効です）: {0}", "Transform curve on a humanoid bone (ignored by Humanoid): {0}"),
            ["issue.offFrameKeys"] = ("フレーム境界に乗っていないキーが {0} 個あります（「フレームへスナップ」で揃えられます）", "{0} keys are not on frame boundaries (use Snap to Frames)."),
            ["validator.failed"] = ("検査「{0}」でエラーが発生しました: {1}", "Validator \"{0}\" failed: {1}"),

            // ---- 開始 ----
            ["start.playMode"] = ("Play Mode 中は開始できません", "Cannot start in Play Mode."),
            ["start.noAvatar"] = ("アバターを指定してください", "Select an avatar."),
            ["start.noAnimator"] = ("「{0}」に Animator がありません", "\"{0}\" has no Animator."),
            ["start.noClip"] = ("クリップを指定してください", "Select a clip."),
            ["start.clipNotAsset"] = ("クリップ「{0}」はアセットとして保存されていません", "Clip \"{0}\" is not saved as an asset."),
            ["start.readOnlyClip"] = ("クリップ「{0}」は直接編集できません（{1}）。派生クリップを作って編集してください", "Clip \"{0}\" cannot be edited directly ({1}). Create a derived clip instead."),
            ["start.inactive"] = ("アバター「{0}」が非アクティブです", "Avatar \"{0}\" is inactive."),
            ["start.optimizedHierarchy"] = ("アバター「{0}」は Optimize Game Objects が有効です。無効にしてから開始してください", "Avatar \"{0}\" uses Optimize Game Objects. Disable it before starting."),
            ["start.genericAvatar"] = ("アバター「{0}」は Humanoid ではありません。Generic のトラックだけを編集します", "Avatar \"{0}\" is not Humanoid. Only generic tracks can be edited."),
            ["start.invalidAvatar"] = ("アバター「{0}」の Avatar が無効です", "The Avatar of \"{0}\" is invalid."),
            ["start.externalAnimationMode"] = ("ほかのツール（Animation ウィンドウなど）がプレビュー中です。プレビューを止めてから開始してください", "Another tool (such as the Animation window) is previewing. Stop it before starting."),
            ["start.inspectionFailed"] = ("開始前の検査でエラーがありました", "The start checks reported errors."),
            ["start.switchCancelled"] = ("切り替えをキャンセルしました", "Switching was cancelled."),
            ["start.createTargetFailed"] = ("編集対象のクリップを作れませんでした: {0}", "Failed to create the target clip: {0}"),
            ["start.readFailed"] = ("クリップを読み込めませんでした: {0}", "Failed to read the clip: {0}"),
            ["start.failed"] = ("セッションを開始できませんでした: {0}", "Failed to start the session: {0}"),

            // ---- ライフサイクル ----
            ["lifecycle.suspended"] = ("中断中", "Suspended"),
            ["lifecycle.suspended.AssemblyReload"] = ("スクリプトの再読み込み中", "Reloading scripts"),
            ["lifecycle.suspended.PlayMode"] = ("Play Mode 中", "In Play Mode"),
            ["lifecycle.suspended.PlayPreview"] = ("Play Mode プレビュー中", "Play Mode preview"),
            ["lifecycle.suspended.SceneSave"] = ("シーンを保存中", "Saving scene"),
            ["lifecycle.suspended.PrefabOperation"] = ("Prefab を操作中", "Prefab operation"),
            ["lifecycle.suspended.ExternalAnimationMode"] = ("ほかのツールがプレビュー中です。終わったら「再開」を押してください", "Another tool is previewing. Press Resume when it is done."),
            ["lifecycle.avatarLost"] = ("アバターが見つからなくなったのでセッションを終了しました", "The session was closed because the avatar was lost."),

            // ---- 保存 ----
            ["save.noTarget"] = ("保存先のクリップがありません", "There is no target clip."),
            ["save.notWritable"] = ("クリップに書き込めません", "The clip is not writable."),
            ["save.notAnAsset"] = ("クリップがアセットではありません", "The clip is not an asset."),
            ["save.readOnlySubAsset"] = ("読み取り専用のサブアセット（FBX 内のクリップなど）です", "It is a read-only sub-asset (such as a clip inside an FBX)."),
            ["save.immutablePackage"] = ("変更できないパッケージ内のアセットです", "It is inside an immutable package."),
            ["save.readOnlyFile"] = ("ファイルが読み取り専用です", "The file is read-only."),
            ["save.notOpenForEdit"] = ("バージョン管理で編集できない状態です", "The file is not open for edit in version control."),
            ["save.compileFailed"] = ("保存する内容を作れませんでした: {0}", "Failed to build the clip contents: {0}"),
            ["save.failed"] = ("保存に失敗しました。自動保存を一時停止しました: {0}", "Save failed. Auto save is paused: {0}"),
            ["save.status.saved"] = ("保存済み", "Saved"),
            ["save.status.unsaved"] = ("未保存", "Unsaved"),
            ["save.status.waiting"] = ("保存待ち", "Saving soon"),
            ["save.status.paused"] = ("自動保存を停止中", "Auto save paused"),

            // ---- バックアップ・復旧 ----
            ["backup.failed"] = ("バックアップに失敗しました: {0}", "Backup failed: {0}"),
            ["backup.gitignoreNotice"] = ("バックアップを {0} に作りました。バージョン管理の対象外にしてください（.gitignore の例: {1}）", "Backups are stored in {0}. Exclude it from version control (.gitignore example: {1})."),
            ["backup.reason.SessionStart"] = ("開始時", "Session start"),
            ["backup.reason.Periodic"] = ("定期", "Periodic"),
            ["backup.reason.BeforeRestore"] = ("復元の前", "Before restore"),
            ["backup.reason.ExportOverwrite"] = ("書き出しの上書きの前", "Before export overwrite"),
            ["backup.reason.Manual"] = ("手動", "Manual"),
            ["journal.writeFailed"] = ("復旧データを書けませんでした: {0}", "Failed to write recovery data: {0}"),
            ["recovery.prompt"] = ("前回のセッションを復元しますか？（アバター: {0}、クリップ: {1}、最終更新: {2}）", "Restore the previous session? (Avatar: {0}, Clip: {1}, Last update: {2})"),
            ["recovery.unreadable"] = ("復旧データを読めませんでした（.corrupt として残しました）。バックアップブラウザを開きますか？ {0}", "Could not read the recovery data (kept as .corrupt). Open the backup browser? {0}"),
            ["recovery.avatarNotFound"] = ("アバター「{0}」が見つかりません。アバターを指定し直してください", "Avatar \"{0}\" was not found. Select the avatar again."),
            ["recovery.clipNotFound"] = ("クリップが見つかりません: {0}", "The clip was not found: {0}"),

            // ---- 書き出し ----
            ["export.profile.action"] = ("Action レイヤー用", "For Action layer"),
            ["export.profile.gesture"] = ("Gesture レイヤー用（手指）", "For Gesture layer (fingers)"),
            ["export.profile.fx"] = ("FX レイヤー用", "For FX layer"),
            ["export.profile.split"] = ("Action と FX に分割", "Split into Action and FX"),
            ["export.foreign"] = ("「{1}」に含められないチャンネルがあります: {0}（「異物を除外」で除外できます）", "Channel not allowed in \"{1}\": {0} (enable Exclude Foreign to drop it)."),
            ["export.foreignExcluded"] = ("「{1}」では除外します: {0}", "Excluded from \"{1}\": {0}"),
            ["export.empty"] = ("「{0}」で書き出すチャンネルがありません", "Nothing to export for \"{0}\"."),
            ["export.gesture.genericIgnored"] = ("Gesture では Generic のチャンネルを書き出しません: {0}", "Generic channel is not exported for Gesture: {0}"),
            ["export.fxContainsMuscle"] = ("FX に Muscle のチャンネルがあります: {0}", "FX contains a muscle channel: {0}"),
            ["export.noProfile"] = ("書き出しのプロファイルを選んでください", "Select an export profile."),
            ["export.noContent"] = ("書き出す内容がありません", "There is nothing to export."),
            ["export.validationFailed"] = ("書き出し前の検査でエラーがありました", "The export checks reported errors."),
            ["export.wouldOverwriteTarget"] = ("編集中のクリップは書き出し先にできません", "The clip being edited cannot be an export destination."),
            ["export.pathOccupied"] = ("書き出し先に別の種類のアセットがあります", "Another kind of asset exists at the destination."),
            ["export.writeFailed"] = ("書き出しに失敗しました: {0} ({1})", "Export failed: {0} ({1})"),

            // ---- オペレーション ----
            ["op.lockedTrack"] = ("ロック中のトラックには新しいキーを作れません: {0}", "Cannot create new keys on a locked track: {0}"),
            ["op.passthroughTrack"] = ("保持トラックは編集できません: {0}", "Passthrough tracks cannot be edited: {0}"),
            ["op.negativeTime"] = ("0 より前にはキーを置けません", "Keys cannot be placed before time 0."),
            ["op.clipboardEmpty"] = ("クリップボードが空です", "The clipboard is empty."),
            ["op.duplicateZero"] = ("複製先が同じ位置です", "The duplicate offset is zero."),
            ["op.invalidLength"] = ("長さは 1 フレーム以上にしてください", "The length must be at least 1 frame."),
            ["op.invalidScale"] = ("倍率が正しくありません", "Invalid scale factor."),
            ["op.invalidValue"] = ("値が正しくありません", "Invalid value."),
            ["op.trackNotFound"] = ("トラックが見つかりません", "Track not found."),
            ["op.keyNotFound"] = ("キーが見つかりません", "Key not found."),
            ["op.keysBeyondLength"] = ("新しい長さより後ろにキーが {0} 個あります。削除しますか？", "{0} keys are beyond the new length. Delete them?"),
            ["op.pendingDiscarded"] = ("仮ポーズを破棄しました", "The pending pose was discarded."),

            // ---- IK / 変換器を使うオペレーション（WP4） ----
            ["cmd.fkRotate"] = ("ボーンの回転", "Rotate Bone"),
            ["cmd.rangePinBake"] = ("区間ピン留めベイク", "Range Pin Bake"),
            ["cmd.mirrorPose"] = ("ポーズの左右反転", "Mirror Pose"),
            ["cmd.mirrorPaste"] = ("反転ペースト", "Mirror Paste"),
            ["cmd.mirrorRange"] = ("キー範囲の左右反転", "Mirror Key Range"),
            ["op.cancelled"] = ("キャンセルしました", "Cancelled."),
            ["op.notHumanoid"] = ("Humanoid のアバターでないため使えません", "Not available because the avatar is not Humanoid."),
            ["op.ikUnavailable"] = ("このアバターでは IK を使えません（必須のボーンがありません）", "IK is not available for this avatar (required bones are missing)."),
            ["op.ikNoEffector"] = ("固定する手足を選んでください", "Select the hands or feet to pin."),
            ["op.invalidRange"] = ("フレームの範囲が正しくありません", "Invalid frame range."),
            ["op.ikNotConverged"] = ("{0} フレームで誤差が許容値を超えました（最大 {1:F2} mm）", "The error exceeded the tolerance on {0} frames (max {1:F2} mm)."),
            ["backup.restoreFailed"] = ("バックアップを復元できませんでした", "Failed to restore the backup."),

            // ---- WP5b ----
            ["op.failed"] = ("操作に失敗しました", "The operation failed."),
            ["dialog.closeWarning.title"] = ("セッションを閉じる", "Close Session"),
            ["dialog.closeWarning.message"] = ("{0}\n\n続けますか？", "{0}\n\nDo you want to continue?"),
        };
    }
}
