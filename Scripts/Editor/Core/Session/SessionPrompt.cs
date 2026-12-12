using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Localization;
using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>セッションがユーザーに尋ねる窓口（テストで差し替える）。</summary>
    public interface ISessionPrompt
    {
        /// <summary>未保存の変更をどうするか（保存 / 破棄 / キャンセル）。</summary>
        UnsavedChangesChoice ConfirmUnsaved(string clipName);
        /// <summary>はい / いいえで尋ねる。</summary>
        bool Confirm(string titleKey, string messageKey, params object[] args);
    }

    /// <summary>エディタのダイアログで尋ねる既定の実装。</summary>
    public sealed class DialogSessionPrompt : ISessionPrompt
    {
        public static readonly DialogSessionPrompt Instance = new DialogSessionPrompt();

        public UnsavedChangesChoice ConfirmUnsaved(string clipName)
        {
            // DisplayDialogComplex: 0 = ok, 1 = cancel, 2 = alt
            int r = EditorUtility.DisplayDialogComplex(
                L10n.Get("dialog.unsaved.title"),
                L10n.Format("dialog.unsaved.message", clipName),
                L10n.Get("dialog.save"),
                L10n.Get("dialog.cancel"),
                L10n.Get("dialog.discard"));
            switch (r)
            {
                case 0: return UnsavedChangesChoice.Save;
                case 2: return UnsavedChangesChoice.Discard;
                default: return UnsavedChangesChoice.Cancel;
            }
        }

        public bool Confirm(string titleKey, string messageKey, params object[] args) =>
            EditorUtility.DisplayDialog(L10n.Get(titleKey), L10n.Format(messageKey, args), L10n.Get("dialog.ok"), L10n.Get("dialog.cancel"));
    }

    /// <summary>決まった答えを返す実装（テスト、バッチ処理用）。</summary>
    public sealed class FixedSessionPrompt : ISessionPrompt
    {
        public FixedSessionPrompt(UnsavedChangesChoice unsaved = UnsavedChangesChoice.Discard, bool confirm = true)
        {
            Unsaved = unsaved;
            ConfirmResult = confirm;
        }

        public UnsavedChangesChoice Unsaved { get; set; }
        public bool ConfirmResult { get; set; }
        /// <summary>尋ねられた回数。</summary>
        public int AskCount { get; private set; }

        public UnsavedChangesChoice ConfirmUnsaved(string clipName)
        {
            AskCount++;
            return Unsaved;
        }

        public bool Confirm(string titleKey, string messageKey, params object[] args)
        {
            AskCount++;
            return ConfirmResult;
        }
    }
}
