using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// 開始画面（<see cref="TargetSelectView"/>）の決まりごと（UI に依存しない。テスト用に分けた。UI_UX_PLAN.md UX6）。
    /// </summary>
    public static class StartScreenRules
    {
        /// <summary>新しいクリップの名前の後ろに付ける文字。</summary>
        public const string NewClipSuffix = "_NewClip";

        /// <summary>
        /// 新しいクリップの既定の保存先: "Assets/&lt;アバター名&gt;_NewClip.anim"（アバター名が無ければ "Assets/NewClip.anim"）。
        /// ファイル名に使えない文字は "_" にする。同じ名前があれば作るときに番号が付く（SessionService.CreateNewClip）。
        /// </summary>
        public static string NewClipPath(string avatarName)
        {
            string name = string.IsNullOrEmpty(avatarName) ? "NewClip" : avatarName.Trim() + NewClipSuffix;
            if (name.Length == 0 || name == NewClipSuffix) name = "NewClip";
            return "Assets/" + BackupService.SanitizeFileName(name) + ".anim";
        }

        /// <summary>
        /// 既存のクリップを開くときの編集のしかた。直接編集を選んでいても、クリップに書き込めない（FBX のクリップなど）なら派生にする。
        /// </summary>
        public static EditTargetMode ResolveOpenMode(EditTargetMode preferred, bool writable)
        {
            if (preferred == EditTargetMode.NewClip) preferred = EditTargetMode.Direct;
            return preferred == EditTargetMode.Direct && !writable ? EditTargetMode.Derived : preferred;
        }

        /// <summary>
        /// Hierarchy の選択をアバターの欄に入れるか。欄が空か、前に選択から自動で入れたものなら入れる（手で選んだアバターは上書きしない）。
        /// </summary>
        public static bool ShouldAdoptSelection(bool hasAvatar, bool avatarWasAutoFilled, bool hasCandidate) =>
            hasCandidate && (!hasAvatar || avatarWasAutoFilled);
    }
}
