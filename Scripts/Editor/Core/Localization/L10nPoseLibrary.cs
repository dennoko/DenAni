using System.Collections.Generic;

namespace Dennokoworks.DenAni.Editor.Core.Localization
{
    /// <summary>
    /// IM5（ポーズライブラリ）と IM6（中割りの対象の拡大、クリップの取り込み）の Core 側の文字列（コマンド名、操作の結果、プロジェクト設定）。
    /// <see cref="L10n"/> の初期化で表に足される。UI の文字列は Features の PoseLibraryL10n と UI の InbetweenHudL10n にある。
    /// </summary>
    internal static class L10nPoseLibrary
    {
        public static readonly Dictionary<string, (string ja, string en)> Entries = new Dictionary<string, (string ja, string en)>
        {
            ["cmd.poseLibrary.apply"] = ("ポーズの適用", "Apply Pose"),
            ["cmd.clipImport"] = ("クリップの区間の取り込み", "Import Clip Range"),

            ["op.inbetweenNoChannels"] = ("中割りの対象になるチャンネルがありません（対象の部位を確認してください）", "There are no channels to inbetween (check the target parts)."),

            ["op.poseLib.noChannels"] = ("保存できる値がありません（キーのあるトラックか仮ポーズが必要です）", "There are no values to save (keyed tracks or unkeyed changes are required)."),
            ["op.poseLib.saveFailed"] = ("ポーズを保存できませんでした: {0}", "Could not save the pose: {0}"),
            ["op.poseLib.loadFailed"] = ("ポーズを読み込めません: {0}", "Could not load the pose: {0}"),
            ["op.poseLib.noClip"] = ("クリップを指定してください", "Specify a clip."),
            ["op.poseLib.clipNoValues"] = ("クリップの指定の時刻に取り込める値がありません", "The clip has no values to import at that time."),
            ["op.poseLib.missing"] = ("このアバターに無い {0} 個のチャンネルは飛ばしました（{1}）", "Skipped {0} channels that this avatar does not have ({1})."),
            ["op.poseLib.notHumanoid"] = ("Humanoid のポーズですが、このアバターは Humanoid ではないため、{0} 個の Humanoid のチャンネルは飛ばしました",
                "This is a Humanoid pose but the avatar is not Humanoid; skipped {0} Humanoid channels."),
            ["op.poseLib.nothingToApply"] = ("適用できる値がありません", "There is nothing to apply."),
            ["op.poseLib.mirrorGenericSkipped"] = ("Generic のボーンは左右を決められないため、反転せずに適用しました", "Generic bones could not be mirrored and were applied as they are."),

            ["op.clipImport.noClip"] = ("取り込み元のクリップを指定してください", "Specify the clip to import from."),
            ["op.clipImport.badRange"] = ("取り込む区間が正しくありません", "The range to import is not valid."),
            ["op.clipImport.nothing"] = ("今のクリップと対応するトラックが無いため、取り込めるものがありません", "No track matches the current clip, so there is nothing to import."),
            ["op.clipImport.skipped"] = ("今のクリップに無いトラック {0} 本は飛ばしました", "Skipped {0} tracks that the current clip does not have."),
            ["op.clipImport.locked"] = ("ロック中のトラック {0} 本は飛ばしました", "Skipped {0} locked tracks."),
            ["op.clipImport.noRoot"] = ("Hips の位置と向きのトラックが無いため、「そのまま」で取り込みました", "There are no Hips position/rotation tracks, so the range was imported as it is."),

            ["settings.project.PoseLibraryFolder"] = ("ポーズの保存先", "Pose Library Folder"),
            ["settings.project.PoseLibraryFolder.tooltip"] = ("ポーズライブラリ（.denpose）を保存するフォルダです（プロジェクトの Assets からのパス。例: Assets/DenAniPoses）",
                "Folder where pose library files (.denpose) are saved (a path under Assets, e.g. Assets/DenAniPoses)."),
            ["settings.project.PoseNamePattern"] = ("ポーズのファイル名", "Pose File Name"),
            ["settings.project.PoseNamePattern.tooltip"] = ("ポーズのファイル名の形式です。{name} は入力した名前、{date} は保存した日時です（例: {name}、{date}_{name}）。同じ名前があれば番号を足します",
                "File name pattern of saved poses. {name} is the entered name and {date} the save time (e.g. {name}, {date}_{name}). A number is added if the name exists."),
            ["settings.project.PoseThumbnailSize"] = ("ポーズのサムネイルの大きさ", "Pose Thumbnail Size"),
            ["settings.project.PoseThumbnailSize.tooltip"] = ("ポーズの保存時に撮るサムネイル画像の一辺のピクセル数です（32〜512）", "Side length in pixels of the thumbnail taken when saving a pose (32 to 512)."),
        };
    }
}
