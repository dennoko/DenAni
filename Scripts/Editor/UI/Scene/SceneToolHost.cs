using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene ビューのツールの切り替えと描画（ARCHITECTURE.md §11.4）。
    /// SceneView.duringSceneGui から、補助描画（<see cref="ISceneOverlay"/>）と有効なツール（<see cref="ISceneTool"/>）を呼ぶ。
    /// セッションが Active でなければ何もしない（ツールは無効にする）。有効なツールの ID は SessionState に置く。
    /// セッションが始まったら、ポーズツール（<see cref="PoseTool"/>）を有効にし、Scene ビューでアバターを画面に収める（UI_UX_PLAN.md §4.8）。
    /// </summary>
    [InitializeOnLoad]
    public static class SceneToolHost
    {
        private const string ActiveToolKey = "Dennokoworks.DenAni.Scene.ActiveTool";
        private static ISceneTool s_Active;
        private static EditSession s_ActiveFor;

        static SceneToolHost()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            SessionHost.CurrentChanged += OnCurrentChanged;
        }

        /// <summary>セッションの開始時にポーズツールを有効にし、アバターを画面に収めるか（既定 true。テストで止める）。</summary>
        public static bool AutoActivateOnSessionStart = true;

        private static void OnCurrentChanged(EditSession session)
        {
            Deactivate();
            SceneDragState.Reset();
            if (session == null || !AutoActivateOnSessionStart) return;
            SetActiveTool(PoseTool.ToolId);
            // 開始の処理（プレビューの開始など）が終わってから収める
            EditorApplication.delayCall += () =>
            {
                if (SessionService.Current != session || session.Avatar == null || !session.Avatar.IsAlive) return;
                FrameAvatar(session.Avatar.Root);
            };
        }

        /// <summary>アバターを最後に使った Scene ビューの画面に収める。収めたら true。</summary>
        public static bool FrameAvatar(GameObject root)
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null || !TryGetAvatarBounds(root, out var bounds)) return false;
            view.Frame(bounds, false);
            view.Repaint();
            return true;
        }

        /// <summary>
        /// アバターの範囲（有効な Renderer の範囲の合計。Renderer が無ければ Transform の位置の範囲を少し広げたもの）。root が無ければ false。
        /// </summary>
        public static bool TryGetAvatarBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            if (root == null) return false;
            bool any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
                if (!any) bounds = r.bounds;
                else bounds.Encapsulate(r.bounds);
                any = true;
            }
            if (any) return true;
            foreach (var t in root.GetComponentsInChildren<Transform>())
            {
                if (!any) bounds = new Bounds(t.position, Vector3.zero);
                else bounds.Encapsulate(t.position);
                any = true;
            }
            if (any) bounds.Expand(0.2f);
            return any;
        }

        /// <summary>有効なツールが変わったとき。</summary>
        public static event Action ActiveToolChanged;

        /// <summary>有効なツールの ID（無ければ空）。</summary>
        public static string ActiveToolId => SessionState.GetString(ActiveToolKey, string.Empty);

        /// <summary>有効なツール（セッションが無い、またはツールを選んでいなければ null）。</summary>
        public static ISceneTool ActiveTool => s_Active;

        /// <summary>DenAni のツールが Scene ビューの操作を受け持っているか（ショートカットの振り分けに使う）。</summary>
        public static bool IsDenAniContextActive
        {
            get
            {
                var rt = SessionService.CurrentRuntime;
                return rt != null && rt.Lifecycle.IsActive && !string.IsNullOrEmpty(ActiveToolId);
            }
        }

        /// <summary>ツールを切り替える（null か空で無効にする）。</summary>
        public static void SetActiveTool(string id)
        {
            id = id ?? string.Empty;
            if (id == ActiveToolId && (s_Active != null || id.Length == 0)) return;
            Deactivate();
            SessionState.SetString(ActiveToolKey, id);
            if (id.Length > 0) Tools.current = Tool.None;
            ActiveToolChanged?.Invoke();
            SceneView.RepaintAll();
        }

        private static void Deactivate()
        {
            if (s_Active == null) return;
            var tool = s_Active;
            s_Active = null;
            s_ActiveFor = null;
            try { tool.OnDeactivate(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static void OnSceneGUI(SceneView sceneView)
        {
            var session = SessionService.Current;
            var runtime = SessionService.CurrentRuntime;
            // ウィンドウを閉じている間は、ボーンの点などを含めて Scene に何も出さない
            if (!Window.DenAniWindow.IsOpen || session == null || runtime == null || !runtime.Lifecycle.IsActive || session.Avatar == null || !session.Avatar.IsAlive)
            {
                Deactivate();
                return;
            }
            var context = new ToolContext(session, runtime, sceneView);

            // 補助描画（ボーンの表示など）
            if (Event.current.type == EventType.Repaint)
            {
                var overlayContext = new SceneOverlayContext(session, sceneView, context);
                foreach (var overlay in UiRegistry.GetSceneOverlays())
                {
                    try
                    {
                        if (overlay.Enabled) overlay.Draw(overlayContext);
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                    }
                }
            }

            string id = ActiveToolId;
            if (string.IsNullOrEmpty(id))
            {
                Deactivate();
                return;
            }
            if (s_Active == null || s_Active.Id != id || s_ActiveFor != session)
            {
                Deactivate();
                s_Active = UiRegistry.FindSceneTool(id);
                s_ActiveFor = session;
                if (s_Active == null) return;
                try { s_Active.OnActivate(context); }
                catch (Exception e) { Debug.LogException(e); }
            }
            try { s_Active.OnSceneGUI(context); }
            catch (ExitGUIException)
            {
                throw;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }
    }
}
