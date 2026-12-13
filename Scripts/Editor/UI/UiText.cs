using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// UI の文字列（日本語と英語）。Core の <see cref="L10n"/> に登録して使う（L10nTable は Core の内部なので、UI の分はここで足す）。
    /// </summary>
    public static class UiText
    {
        private static bool s_Registered;

        /// <summary>キーの文字列（未登録なら登録してから引く）。</summary>
        public static string Get(string key)
        {
            EnsureRegistered();
            return L10n.Get(key);
        }

        /// <summary>書式付きの文字列。</summary>
        public static string Format(string key, params object[] args)
        {
            EnsureRegistered();
            return L10n.Format(key, args);
        }

        [InitializeOnLoadMethod]
        public static void EnsureRegistered()
        {
            if (s_Registered) return;
            s_Registered = true;
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);

            R("ui.window.title", "DenAni", "DenAni");
            R("ui.noSession", "編集中のセッションはありません", "No editing session.");

            // ツールバー
            R("ui.toolbar.save", "保存", "Save");
            R("ui.toolbar.saveAs", "別名で保存", "Save As");
            R("ui.toolbar.autoSave", "自動保存", "Auto Save");
            R("ui.toolbar.autoKey", "オートキー", "Auto Key");
            R("ui.toolbar.undo", "元に戻す", "Undo");
            R("ui.toolbar.redo", "やり直す", "Redo");
            R("ui.toolbar.close", "閉じる", "Close");
            R("ui.saveAs.title", "別名で保存", "Save As");
            R("ui.saveAs.message", "保存先を選んでください", "Choose where to save the clip.");
            R("ui.status.saved", "保存しました", "Saved.");

            // 絞り込み・カーブ
            R("ui.filter.humanoid", "Humanoid", "Humanoid");
            R("ui.filter.generic", "Generic", "Generic");
            R("ui.filter.selected", "選択のみ", "Selected");
            R("ui.filter.keyed", "キーありのみ", "Keyed");
            R("ui.curve.none", "トラックを選ぶとカーブを表示します", "Select a track to show its curve.");

            // トランスポート
            R("ui.transport.play", "再生", "Play");
            R("ui.transport.stop", "停止", "Stop");
            R("ui.transport.loop", "ループ", "Loop");
            R("ui.transport.key", "キー", "Key");
            R("ui.transport.key.tooltip", "選択したトラックの今の値を現在フレームにキーとして登録 (K)", "Key the selected tracks at the current frame (K).");
            R("ui.transport.keyPending", "仮ポーズをキー", "Key Pose");
            R("ui.transport.discardPending", "仮ポーズを破棄", "Discard Pose");
            R("ui.transport.length", "/ {0} f", "/ {0} f");

            // 対象の選択
            R("ui.target.title", "編集するアバターとクリップ", "Avatar and clip to edit");
            R("ui.target.avatar", "アバター", "Avatar");
            R("ui.target.clip", "クリップ", "Clip");
            R("ui.target.fromController", "コントローラーのクリップ", "Clips in controllers");
            R("ui.target.mode", "編集のしかた", "Edit mode");
            R("ui.target.mode.Direct", "直接編集（元のクリップを変更）", "Edit directly (modify the clip)");
            R("ui.target.mode.Derived", "派生クリップを作って編集", "Edit a derived copy");
            R("ui.target.mode.NewClip", "新しいクリップ", "New clip");
            R("ui.target.path", "保存先", "Path");
            R("ui.target.start", "編集を開始", "Start Editing");
            R("ui.target.issuesNone", "問題はありません", "No issues.");
            R("ui.target.recover", "復旧できるセッションがあります", "Recoverable sessions found");
            R("ui.target.recoverButton", "復旧", "Recover");

            // パネル
            R("ui.panel.pose", "ポーズ", "Pose");
            R("ui.panel.ik", "IK", "IK");
            R("ui.panel.blendShape", "BlendShape", "BlendShape");
            R("ui.panel.export", "VRC 書き出し", "VRC Export");
            R("ui.panel.validation", "検査", "Validation");
            R("ui.panel.history", "履歴", "History");
            R("ui.panel.backup", "バックアップ", "Backups");

            // ポーズ
            R("ui.pose.mirrorPose", "ポーズを左右反転", "Mirror Pose");
            R("ui.pose.copy", "ポーズをコピー", "Copy Pose");
            R("ui.pose.paste", "ポーズを貼り付け", "Paste Pose");
            R("ui.pose.resetPart", "0 に戻す", "Reset");
            R("ui.pose.mirrorFrom", "反対側から反転コピー", "Mirror from other side");
            R("ui.pose.selectTracks", "トラックを選択", "Select Tracks");
            R("ui.pose.fingers", "指の一括操作", "Fingers");
            R("ui.pose.fingers.curlLeft", "左手の握り", "Left curl");
            R("ui.pose.fingers.curlRight", "右手の握り", "Right curl");
            R("ui.pose.fingers.spreadLeft", "左手の開き", "Left spread");
            R("ui.pose.fingers.spreadRight", "右手の開き", "Right spread");
            R("ui.pose.mirrorRange", "キー範囲を左右反転", "Mirror Key Range");
            R("ui.pose.rangeStart", "開始", "Start");
            R("ui.pose.rangeEnd", "終了", "End");
            R("ui.pose.notHumanoid", "Humanoid のアバターでないため使えません", "Available only for Humanoid avatars.");

            // IK
            R("ui.ik.tool", "Scene ビューで IK ツールを使う", "Use the IK tool in the Scene view");
            R("ui.ik.useRotation", "手足の回転も合わせる", "Match hand/foot rotation");
            R("ui.ik.pinFeet", "腰の移動で両足を固定", "Pin feet when moving hips");
            R("ui.ik.pinHands", "腰の移動で両手を固定", "Pin hands when moving hips");
            R("ui.ik.lookAtEyes", "注視で目も向ける", "Look-at also turns eyes");
            R("ui.ik.swivel", "肘・膝の向き", "Swivel");
            R("ui.ik.lookAtDistance", "注視点の距離", "Look-at distance");
            R("ui.ik.unavailable", "このアバターでは IK を使えません", "IK is not available for this avatar.");
            R("ui.ik.bake", "区間ピン留めベイク", "Range Pin Bake");
            R("ui.ik.bake.start", "開始フレーム", "Start frame");
            R("ui.ik.bake.end", "終了フレーム", "End frame");
            R("ui.ik.bake.reference", "基準フレーム", "Reference frame");
            R("ui.ik.bake.step", "間隔", "Step");
            R("ui.ik.bake.pinRotation", "回転も固定", "Pin rotation");
            R("ui.ik.bake.run", "ベイク", "Bake");
            R("ui.ik.bake.progress", "区間ピン留めベイク中…", "Baking...");
            R("ui.ik.bake.done", "ベイクしました", "Baked.");
            R("ui.ik.effector.LeftHand", "左手", "Left hand");
            R("ui.ik.effector.RightHand", "右手", "Right hand");
            R("ui.ik.effector.LeftFoot", "左足", "Left foot");
            R("ui.ik.effector.RightFoot", "右足", "Right foot");

            // BlendShape
            R("ui.bs.none", "BlendShape を持つメッシュがありません", "No meshes with blend shapes.");

            // 書き出し
            R("ui.export.profile", "プロファイル", "Profile");
            R("ui.export.folder", "フォルダ", "Folder");
            R("ui.export.baseName", "ファイル名", "Base name");
            R("ui.export.excludeForeign", "対象外のチャンネルを除く", "Exclude foreign channels");
            R("ui.export.browse", "選択…", "Browse...");
            R("ui.export.run", "書き出し", "Export");
            R("ui.export.done", "{0} 個のファイルを書き出しました", "Wrote {0} file(s).");

            // 検査
            R("ui.validation.run", "検査を実行", "Run Validation");
            R("ui.validation.none", "問題はありません", "No issues.");
            R("ui.validation.fix", "修正", "Fix");
            R("ui.validation.notices", "通知", "Notices");

            // 履歴
            R("ui.history.initial", "（最初の状態）", "(Initial state)");

            // バックアップ
            R("ui.backup.refresh", "更新", "Refresh");
            R("ui.backup.restore", "復元", "Restore");
            R("ui.backup.extract", "別ファイルに取り出す", "Extract");
            R("ui.backup.delete", "削除", "Delete");
            R("ui.backup.confirmRestore", "このバックアップで編集中のクリップを置き換えます。Undo の履歴は消えます。よろしいですか？", "Replace the clip being edited with this backup? The undo history will be cleared.");
            R("ui.backup.confirmDelete", "このバックアップを削除しますか？", "Delete this backup?");
            R("ui.backup.none", "バックアップはありません", "No backups.");
            R("ui.backup.restored", "復元しました", "Restored.");

            // Scene ビュー
            R("ui.scene.overlay", "DenAni", "DenAni");
            R("ui.tool.none", "なし", "None");
            R("ui.tool.select", "選択", "Select");
            R("ui.tool.fk", "回転", "Rotate");
            R("ui.tool.ik", "IK", "IK");
        }
    }
}
