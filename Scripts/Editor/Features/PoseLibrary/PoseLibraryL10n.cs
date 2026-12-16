using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.PoseLibrary
{
    /// <summary>ポーズライブラリと、クリップの区間の取り込み（IM5、IM6）のパネルの文字列。<see cref="FeaturesL10n.RegisterAll"/> から呼ぶ。</summary>
    internal static class PoseLibraryL10n
    {
        public static void Register()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);

            // ポーズブレンド（IM11）の入力元としてのポーズ集
            R("features.poseBlend.source.poseLibrary", "ポーズ集", "Pose Library");
            R("features.poseBlend.source.poseLibrary.tooltip", "ポーズ集に保存したポーズ（.denpose）を、混ぜる相手にします", "Use a pose saved in the Pose Library (.denpose) as the pose to blend in.");
            R("features.poseBlend.poseLibrary.pose", "ポーズ", "Pose");
            R("features.poseBlend.poseLibrary.pose.tooltip", "混ぜるポーズを選びます（ポーズ集のフォルダの中の一覧）", "Choose the pose to blend in (from the Pose Library folder).");
            R("features.poseBlend.poseLibrary.refresh", "再読み込み", "Refresh");
            R("features.poseBlend.poseLibrary.refresh.tooltip", "ポーズ集のフォルダを読み直します", "Reload the Pose Library folder.");
            R("features.poseBlend.poseLibrary.mirror", "左右反転", "Mirror");
            R("features.poseBlend.poseLibrary.mirror.tooltip", "ポーズを左右反転して混ぜます", "Blend in the mirrored pose.");
            R("features.poseBlend.poseLibrary.none", "ポーズを選んでください（ポーズ集が空のときは、先にポーズ集で保存します）", "Choose a pose (if the library is empty, save one in the Pose Library first).");

            R("features.panel.poseLibrary", "ポーズ集", "Pose Library");
            R("features.panel.poseLibrary.tooltip",
                "ポーズ集: 今のポーズを保存して一覧から呼び出します。ほかのクリップの区間を今のクリップに貼ることもできます",
                "Pose Library: save the current pose and recall it from a list. You can also paste a range of another clip into this clip.");

            // 共通
            R("features.poseLib.parts", "部位", "Parts");
            R("features.poseLib.parts.tooltip", "保存と適用の対象にする部位です。チェックした部位のチャンネルだけを扱います", "Parts used for saving and applying. Only the channels of the checked parts are used.");
            R("features.poseLib.parts.all", "全身", "Full Body");
            R("features.poseLib.parts.all.tooltip", "すべての部位を対象にします", "Use all parts.");
            R("features.poseLib.parts.upper", "上半身", "Upper Body");
            R("features.poseLib.parts.upper.tooltip", "体幹、腕、手指を対象にします（脚と Hips の位置は含みません）", "Use torso, arms and fingers (not the legs or the Hips position).");
            R("features.poseLib.parts.fingers", "手指", "Fingers");
            R("features.poseLib.parts.fingers.tooltip", "両手の指だけを対象にします", "Use only the fingers of both hands.");
            R("features.poseLib.parts.expression", "表情", "Expression");
            R("features.poseLib.parts.expression.tooltip", "BlendShape（表情）だけを対象にします", "Use only BlendShapes (facial expression).");

            // 保存
            R("features.poseLib.save", "今のフレームを保存", "Save Current Frame");
            R("features.poseLib.save.name", "名前", "Name");
            R("features.poseLib.save.name.tooltip", "ポーズの名前です。空なら「Pose」になります", "Name of the pose. Empty becomes \"Pose\".");
            R("features.poseLib.save.tags", "タグ", "Tags");
            R("features.poseLib.save.tags.tooltip", "検索や絞り込みに使うタグです（カンマか空白で区切ります）", "Tags for searching and filtering (separate with commas or spaces).");
            R("features.poseLib.save.thumbnail", "サムネイルを付ける", "Add Thumbnail");
            R("features.poseLib.save.thumbnail.tooltip", "保存時にアバターを撮影して一覧の画像にします。撮れなくても保存はできます", "Takes a picture of the avatar as the list image. The pose is saved even if the picture fails.");
            R("features.poseLib.save.button", "保存", "Save");
            R("features.poseLib.save.button.tooltip", "今のフレームのポーズ（仮ポーズを含む）を、選んだ部位だけ .denpose として保存します", "Saves the pose at the current frame (including unkeyed changes), only the selected parts, as a .denpose file.");
            R("features.poseLib.saved", "ポーズを保存しました: {0}", "Saved the pose: {0}");

            // 一覧
            R("features.poseLib.library", "ポーズの一覧", "Poses");
            R("features.poseLib.search", "検索", "Search");
            R("features.poseLib.search.tooltip", "名前かタグに含まれる語で絞り込みます（空白区切りですべてに一致）", "Filter by words in the name or tags (all space-separated words must match).");
            R("features.poseLib.tag", "タグで絞る", "Tag");
            R("features.poseLib.tag.tooltip", "選んだタグのポーズだけを表示します", "Show only poses with the selected tag.");
            R("features.poseLib.tag.any", "(すべて)", "(All)");
            R("features.poseLib.favorites", "お気に入りのみ", "Favorites Only");
            R("features.poseLib.favorites.tooltip", "お気に入り（★）のポーズだけを表示します", "Show only favorite (star) poses.");
            R("features.poseLib.refresh", "再読み込み", "Refresh");
            R("features.poseLib.refresh.tooltip", "保存先のフォルダを読み直します", "Reloads the folder.");
            R("features.poseLib.folder", "保存先: {0}", "Folder: {0}");
            R("features.poseLib.empty", "ポーズがありません。上で保存するか、.anim から取り込んでください", "No poses. Save one above or import from a .anim.");
            R("features.poseLib.noMatch", "条件に合うポーズがありません", "No pose matches.");
            R("features.poseLib.card.tooltip", "{0}: クリックで今のフレームに適用します（右クリックでメニュー）", "{0}: click to apply to the current frame (right-click for the menu).");
            R("features.poseLib.noThumb", "(画像なし)", "(no image)");

            // 適用
            R("features.poseLib.strength", "強さ (%)", "Strength (%)");
            R("features.poseLib.strength.tooltip", "適用の強さです。100 でポーズそのもの、0 で今のまま、その間は今のポーズとブレンドします（次の適用から効きます）", "Strength of applying. 100 is the pose itself, 0 keeps the current pose, and values between blend with it (takes effect on the next apply).");
            R("features.poseLib.mirror", "左右反転して適用", "Apply Mirrored");
            R("features.poseLib.mirror.tooltip", "ポーズを左右反転してから適用します", "Mirrors the pose before applying.");
            R("features.poseLib.applied", "適用しました: {0}", "Applied: {0}");

            // 右クリックと詳細
            R("features.poseLib.menu.apply", "適用", "Apply");
            R("features.poseLib.menu.applyKey", "キーにして適用", "Apply as Keys");
            R("features.poseLib.menu.applyMirror", "左右反転して適用", "Apply Mirrored");
            R("features.poseLib.menu.favorite", "お気に入りを切り替え", "Toggle Favorite");
            R("features.poseLib.menu.ping", "ファイルを表示", "Show File");
            R("features.poseLib.menu.delete", "削除", "Delete");
            R("features.poseLib.detail", "選択中のポーズ", "Selected Pose");
            R("features.poseLib.detail.name", "名前", "Name");
            R("features.poseLib.detail.name.tooltip", "ポーズの名前です（ファイル名は変わりません）", "Name of the pose (the file name does not change).");
            R("features.poseLib.detail.tags", "タグ", "Tags");
            R("features.poseLib.detail.tags.tooltip", "ポーズのタグです（カンマか空白で区切ります）", "Tags of the pose (separate with commas or spaces).");
            R("features.poseLib.detail.update", "名前とタグを更新", "Update Name and Tags");
            R("features.poseLib.detail.update.tooltip", "名前とタグをファイルに書きます", "Writes the name and tags to the file.");
            R("features.poseLib.detail.delete", "削除", "Delete");
            R("features.poseLib.detail.delete.tooltip", "このポーズのファイルを削除します（元に戻せません）", "Deletes the file of this pose (cannot be undone).");
            R("features.poseLib.delete.confirm", "ポーズ「{0}」を削除しますか？", "Delete the pose \"{0}\"?");

            // .anim からの取り込み
            R("features.poseLib.import", "クリップからポーズを取り込む", "Import a Pose from a Clip");
            R("features.poseLib.import.clip", "クリップ", "Clip");
            R("features.poseLib.import.clip.tooltip", "ポーズを取り出す .anim です", "The .anim to take a pose from.");
            R("features.poseLib.import.time", "時刻（秒）", "Time (s)");
            R("features.poseLib.import.time.tooltip", "クリップのこの時刻のポーズを取り込みます", "Imports the pose at this time of the clip.");
            R("features.poseLib.import.button", "取り込んで保存", "Import and Save");
            R("features.poseLib.import.button.tooltip", "クリップの指定の時刻のポーズを、選んだ部位だけ .denpose として保存します（サムネイルは付きません）", "Saves the pose of the clip at that time, only the selected parts, as a .denpose (without a thumbnail).");

            // .anim の一括取り込み
            R("features.poseLib.batch", "複数のクリップをまとめて取り込む", "Import Poses from Multiple Clips");
            R("features.poseLib.batch.count", "Project ウィンドウで .anim かフォルダを選びます。選択中のクリップ: {0}", "Select .anim files or folders in the Project window. Selected clips: {0}");
            R("features.poseLib.batch.button", "選択中のクリップを取り込む", "Import Selected Clips");
            R("features.poseLib.batch.button.tooltip", "選択中の .anim（フォルダの中も含む）を、1 つずつ .denpose として保存します。名前はクリップ名です。上の「部位」と保存欄の「タグ」、取り込みの「時刻」を使います（サムネイルは付きません）", "Saves each selected .anim (including those in folders) as a .denpose named after the clip. Uses Parts above, the Tags of the save section and the import Time (without thumbnails).");
            R("features.poseLib.batch.done", "取り込み: {0} 件（値が無く飛ばした {1} 件、失敗 {2} 件）", "Imported {0} (skipped {1} without values, {2} failed).");

            // クリップの区間の取り込み（IM6）
            R("features.clipImport", "クリップの区間を貼る", "Paste a Clip Range");
            R("features.clipImport.clip", "取り込み元", "Source Clip");
            R("features.clipImport.clip.tooltip", "区間を取り出す .anim です", "The .anim to take a range from.");
            R("features.clipImport.start", "開始フレーム", "Start Frame");
            R("features.clipImport.start.tooltip", "取り込む区間の最初のフレームです（取り込み元のフレームで数えます）", "First frame of the range (counted in the source clip's frames).");
            R("features.clipImport.end", "終了フレーム", "End Frame");
            R("features.clipImport.end.tooltip", "取り込む区間の最後のフレームです（取り込み元のフレームで数えます）", "Last frame of the range (counted in the source clip's frames).");
            R("features.clipImport.whole", "クリップ全体", "Whole Clip");
            R("features.clipImport.whole.tooltip", "区間をクリップの最初から最後までにします", "Sets the range to the whole source clip.");
            R("features.clipImport.align", "位置の合わせ方", "Alignment");
            R("features.clipImport.align.tooltip", "そのまま: 取り込み元の値をそのまま貼ります。Hips を合わせる: 区間の最初の Hips の位置（XZ）と向きを、再生ヘッドの位置のものに揃えます", "As is: pastes the source values as they are. Match Hips: aligns the Hips position (XZ) and heading at the start of the range with those at the playhead.");
            R("features.clipImport.align.asIs", "そのまま", "As Is");
            R("features.clipImport.align.matchHips", "Hips を合わせる", "Match Hips");
            R("features.clipImport.blend", "なじませるフレーム数", "Blend Frames");
            R("features.clipImport.blend.tooltip", "貼った区間の最初と最後のこのフレーム数で、元のクリップの動きとブレンドして継ぎ目をなじませます（0 でなし）", "Blends with the original motion over this many frames at the start and end of the pasted range to smooth the seams (0 for none).");
            R("features.clipImport.button", "再生ヘッドに貼る", "Paste at Playhead");
            R("features.clipImport.button.tooltip", "区間を今の再生ヘッドの位置から貼ります。範囲の今のキーは置き換わります（部位は上の「部位」で絞れます）", "Pastes the range starting at the playhead, replacing existing keys in that range (limit it with Parts above).");
            R("features.clipImport.done", "貼りました（フレーム {0} から）", "Pasted (from frame {0}).");
        }
    }
}
