using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Window;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// ショートカット（ARCHITECTURE.md §11.5）。
    /// <list type="bullet">
    /// <item>DenAni ウィンドウにフォーカスがあるとき: Ctrl+Z / Ctrl+Y（Ctrl+Shift+Z）は DenAni の履歴（Unity の Undo を使わない）</item>
    /// <item>Esc: Unity はショートカットに Escape を割り当てられないので、Scene ビューと DenAni ウィンドウのキー入力を直接受ける
    ///   （<see cref="HandleSceneEscape"/> / <see cref="HandleWindowEscape"/>）</item>
    /// <item>編集の操作（K、Shift+K、Space、, / .、Alt+, / Alt+.、/、M、Tab、G / Shift+G、Ctrl+S）は <see cref="EditActions"/> に渡す。
    ///   Scene ビューと DenAni ウィンドウの両方の文脈に登録する（Ctrl+S はウィンドウだけ）。ID は <see cref="SceneIds"/> と <see cref="WindowIds"/></item>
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

        // ---------------- 編集のショートカット（UI_UX_PLAN.md §4.7） ----------------
        // Scene ビューと DenAni ウィンドウの両方の文脈に登録する（Ctrl+S だけはウィンドウの文脈だけ。Scene の Ctrl+S は Unity のシーンの保存）。
        // どれもセッションが Active でなければ何もしない（EditActions.CanRun）。

        /// <summary>Scene ビューの文脈のショートカットの ID（Shortcuts の設定画面に出る名前）。</summary>
        public static class SceneIds
        {
            public const string Key = "DenAni/Scene/Key";
            public const string KeyFullBody = "DenAni/Scene/Key Full Body";
            public const string PlayPause = "DenAni/Scene/Play or Stop";
            public const string PreviousFrame = "DenAni/Scene/Previous Frame";
            public const string NextFrame = "DenAni/Scene/Next Frame";
            public const string PreviousKey = "DenAni/Scene/Previous Key";
            public const string NextKey = "DenAni/Scene/Next Key";
            public const string MiddleFrame = "DenAni/Scene/Middle Frame";
            public const string Mirror = "DenAni/Scene/Mirror Pose";
            public const string ToggleWorkMode = "DenAni/Scene/Toggle Work Mode";
            public const string Ground = "DenAni/Scene/Ground (Selected Foot or Body)";
            public const string GroundBody = "DenAni/Scene/Ground the Body";
            public const string CopyFrame = "DenAni/Scene/Copy Keys at Frame";
            public const string PasteFrame = "DenAni/Scene/Paste Keys at Frame";
        }

        /// <summary>DenAni ウィンドウの文脈のショートカットの ID。</summary>
        public static class WindowIds
        {
            public const string Key = "DenAni/Window/Key";
            public const string KeyFullBody = "DenAni/Window/Key Full Body";
            public const string PlayPause = "DenAni/Window/Play or Stop";
            public const string PreviousFrame = "DenAni/Window/Previous Frame";
            public const string NextFrame = "DenAni/Window/Next Frame";
            public const string PreviousKey = "DenAni/Window/Previous Key";
            public const string NextKey = "DenAni/Window/Next Key";
            public const string MiddleFrame = "DenAni/Window/Middle Frame";
            public const string Mirror = "DenAni/Window/Mirror Pose";
            public const string ToggleWorkMode = "DenAni/Window/Toggle Work Mode";
            public const string Ground = "DenAni/Window/Ground (Selected Foot or Body)";
            public const string GroundBody = "DenAni/Window/Ground the Body";
            public const string CopyFrame = "DenAni/Window/Copy Keys at Frame";
            public const string PasteFrame = "DenAni/Window/Paste Keys at Frame";
            public const string Save = "DenAni/Window/Save";
        }

        private static EditSession S => EditActions.CurrentSession;
        private static SessionRuntime Rt => EditActions.CurrentRuntime;

        [Shortcut(SceneIds.Key, typeof(SceneView), KeyCode.K)]
        private static void SceneKey() => EditActions.Key(S, Rt, KeyScope.Default);
        [Shortcut(SceneIds.KeyFullBody, typeof(SceneView), KeyCode.K, ShortcutModifiers.Shift)]
        private static void SceneKeyFullBody() => EditActions.Key(S, Rt, KeyScope.FullBody);
        [Shortcut(SceneIds.PlayPause, typeof(SceneView), KeyCode.Space)]
        private static void ScenePlayPause() => EditActions.TogglePlay(S, Rt);
        [Shortcut(SceneIds.PreviousFrame, typeof(SceneView), KeyCode.Comma)]
        private static void ScenePreviousFrame() => EditActions.StepFrame(S, Rt, -1);
        [Shortcut(SceneIds.NextFrame, typeof(SceneView), KeyCode.Period)]
        private static void SceneNextFrame() => EditActions.StepFrame(S, Rt, 1);
        [Shortcut(SceneIds.PreviousKey, typeof(SceneView), KeyCode.Comma, ShortcutModifiers.Alt)]
        private static void ScenePreviousKey() => EditActions.JumpToKey(S, Rt, -1);
        [Shortcut(SceneIds.NextKey, typeof(SceneView), KeyCode.Period, ShortcutModifiers.Alt)]
        private static void SceneNextKey() => EditActions.JumpToKey(S, Rt, 1);
        [Shortcut(SceneIds.MiddleFrame, typeof(SceneView), KeyCode.Slash)]
        private static void SceneMiddleFrame() => EditActions.JumpToMiddle(S, Rt);
        [Shortcut(SceneIds.Mirror, typeof(SceneView), KeyCode.M)]
        private static void SceneMirror() => EditActions.Mirror(S, Rt);
        [Shortcut(SceneIds.ToggleWorkMode, typeof(SceneView), KeyCode.Tab)]
        private static void SceneToggleWorkMode() => EditActions.ToggleWorkMode(S, Rt);
        [Shortcut(SceneIds.Ground, typeof(SceneView), KeyCode.G)]
        private static void SceneGround() => EditActions.Ground(S, Rt);
        [Shortcut(SceneIds.GroundBody, typeof(SceneView), KeyCode.G, ShortcutModifiers.Shift)]
        private static void SceneGroundBody() => EditActions.GroundBody(S, Rt);

        [Shortcut(SceneIds.CopyFrame, typeof(SceneView), KeyCode.C, ShortcutModifiers.Alt)]
        private static void SceneCopyFrame() => EditActions.CopyFrameKeys(S, Rt);
        [Shortcut(SceneIds.PasteFrame, typeof(SceneView), KeyCode.V, ShortcutModifiers.Alt)]
        private static void ScenePasteFrame() => EditActions.PasteFrameKeys(S, Rt);
        [Shortcut(WindowIds.CopyFrame, typeof(DenAniWindow), KeyCode.C, ShortcutModifiers.Alt)]
        private static void WindowCopyFrame() => EditActions.CopyFrameKeys(S, Rt);
        [Shortcut(WindowIds.PasteFrame, typeof(DenAniWindow), KeyCode.V, ShortcutModifiers.Alt)]
        private static void WindowPasteFrame() => EditActions.PasteFrameKeys(S, Rt);

        [Shortcut(WindowIds.Key, typeof(DenAniWindow), KeyCode.K)]
        private static void WindowKey() => EditActions.Key(S, Rt, KeyScope.Default);
        [Shortcut(WindowIds.KeyFullBody, typeof(DenAniWindow), KeyCode.K, ShortcutModifiers.Shift)]
        private static void WindowKeyFullBody() => EditActions.Key(S, Rt, KeyScope.FullBody);
        [Shortcut(WindowIds.PlayPause, typeof(DenAniWindow), KeyCode.Space)]
        private static void WindowPlayPause() => EditActions.TogglePlay(S, Rt);
        [Shortcut(WindowIds.PreviousFrame, typeof(DenAniWindow), KeyCode.Comma)]
        private static void WindowPreviousFrame() => EditActions.StepFrame(S, Rt, -1);
        [Shortcut(WindowIds.NextFrame, typeof(DenAniWindow), KeyCode.Period)]
        private static void WindowNextFrame() => EditActions.StepFrame(S, Rt, 1);
        [Shortcut(WindowIds.PreviousKey, typeof(DenAniWindow), KeyCode.Comma, ShortcutModifiers.Alt)]
        private static void WindowPreviousKey() => EditActions.JumpToKey(S, Rt, -1);
        [Shortcut(WindowIds.NextKey, typeof(DenAniWindow), KeyCode.Period, ShortcutModifiers.Alt)]
        private static void WindowNextKey() => EditActions.JumpToKey(S, Rt, 1);
        [Shortcut(WindowIds.MiddleFrame, typeof(DenAniWindow), KeyCode.Slash)]
        private static void WindowMiddleFrame() => EditActions.JumpToMiddle(S, Rt);
        [Shortcut(WindowIds.Mirror, typeof(DenAniWindow), KeyCode.M)]
        private static void WindowMirror() => EditActions.Mirror(S, Rt);
        [Shortcut(WindowIds.ToggleWorkMode, typeof(DenAniWindow), KeyCode.Tab)]
        private static void WindowToggleWorkMode() => EditActions.ToggleWorkMode(S, Rt);
        [Shortcut(WindowIds.Ground, typeof(DenAniWindow), KeyCode.G)]
        private static void WindowGround() => EditActions.Ground(S, Rt);
        [Shortcut(WindowIds.GroundBody, typeof(DenAniWindow), KeyCode.G, ShortcutModifiers.Shift)]
        private static void WindowGroundBody() => EditActions.GroundBody(S, Rt);
        [Shortcut(WindowIds.Save, typeof(DenAniWindow), KeyCode.S, ShortcutModifiers.Action)]
        private static void WindowSave() => EditActions.Save(S, Rt);

        // ---------------- Esc ----------------

        [InitializeOnLoadMethod]
        private static void RegisterSceneEscape()
        {
            SceneView.duringSceneGui -= HandleSceneEscape;
            SceneView.duringSceneGui += HandleSceneEscape;
        }

        // 何もしなかった Esc は消費しない（Unity の既定の動作を残す）
        private static void HandleSceneEscape(SceneView view)
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || e.keyCode != KeyCode.Escape || e.modifiers != EventModifiers.None) return;
            if (EditorGUIUtility.editingTextField) return;
            if (EditActions.Escape(S, Rt)) e.Use();
        }

        /// <summary>DenAni ウィンドウの Esc。文字の入力中は、入力の取り消しを優先する。</summary>
        public static void HandleWindowEscape(KeyDownEvent e)
        {
            if (e.keyCode != KeyCode.Escape || e.modifiers != EventModifiers.None) return;
            for (var element = e.target as VisualElement; element != null; element = element.parent)
                if (element.ClassListContains(TextField.ussClassName) || element.ClassListContains("unity-base-text-field")) return;
            if (EditActions.Escape(S, Rt)) e.StopPropagation();
        }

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
