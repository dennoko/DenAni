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
            SessionHost.CurrentChanged += _ => Deactivate();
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
            if (session == null || runtime == null || !runtime.Lifecycle.IsActive || session.Avatar == null || !session.Avatar.IsAlive)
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
