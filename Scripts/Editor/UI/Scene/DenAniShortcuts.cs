using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Window;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// ショートカット（ARCHITECTURE.md §11.5）。
    /// <list type="bullet">
    /// <item>DenAni ウィンドウにフォーカスがあるとき: Ctrl+Z / Ctrl+Y（Ctrl+Shift+Z）は DenAni の履歴（Unity の Undo を使わない）</item>
    /// <item>Scene ビュー: Unity 2022.3 では IShortcutToolContext と ShortcutManager.RegisterContext が公開されていないため、
    ///   Scene ビューの文脈のショートカットとして登録し、DenAni のツールが有効なときだけ DenAni の履歴へ、それ以外は Unity の Undo へ渡す</item>
    /// </list>
    /// </summary>
    public static class DenAniShortcuts
    {
        [Shortcut("DenAni/Window/Undo", typeof(DenAniWindow), KeyCode.Z, ShortcutModifiers.Action)]
        private static void WindowUndo() => UndoOrForward(true);

        [Shortcut("DenAni/Window/Redo", typeof(DenAniWindow), KeyCode.Y, ShortcutModifiers.Action)]
        private static void WindowRedo() => RedoOrForward(true);

        [Shortcut("DenAni/Window/Redo (Shift)", typeof(DenAniWindow), KeyCode.Z, ShortcutModifiers.Action | ShortcutModifiers.Shift)]
        private static void WindowRedoShift() => RedoOrForward(true);

        [Shortcut("DenAni/Scene/Undo", typeof(SceneView), KeyCode.Z, ShortcutModifiers.Action)]
        private static void SceneUndo() => UndoOrForward(SceneToolHost.IsDenAniContextActive);

        [Shortcut("DenAni/Scene/Redo", typeof(SceneView), KeyCode.Y, ShortcutModifiers.Action)]
        private static void SceneRedo() => RedoOrForward(SceneToolHost.IsDenAniContextActive);

        [Shortcut("DenAni/Scene/Redo (Shift)", typeof(SceneView), KeyCode.Z, ShortcutModifiers.Action | ShortcutModifiers.Shift)]
        private static void SceneRedoShift() => RedoOrForward(SceneToolHost.IsDenAniContextActive);

        /// <summary>DenAni の履歴で元に戻す（セッションが無い、または useDenAni が false なら Unity の Undo）。</summary>
        public static bool UndoOrForward(bool useDenAni)
        {
            var session = SessionService.Current;
            if (useDenAni && session != null)
            {
                session.Overrides.ClearInteraction();
                return session.Commands.Undo();
            }
            Undo.PerformUndo();
            return false;
        }

        /// <summary>DenAni の履歴でやり直す（セッションが無い、または useDenAni が false なら Unity の Redo）。</summary>
        public static bool RedoOrForward(bool useDenAni)
        {
            var session = SessionService.Current;
            if (useDenAni && session != null)
            {
                session.Overrides.ClearInteraction();
                return session.Commands.Redo();
            }
            Undo.PerformRedo();
            return false;
        }
    }
}
