using System;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Session;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Dennokoworks.DenAni.Editor.Core.Lifecycle
{
    /// <summary>
    /// Unity のイベントを SessionLifecycleController への Suspend / Resume / Close に変換する（ARCHITECTURE.md §5.2）。
    /// ハンドラは理由を渡すだけで、処理の中身はポリシー表にある。
    /// <list type="bullet">
    /// <item>beforeAssemblyReload → Suspend(AssemblyReload)、リークの検出 / afterAssemblyReload → Resume(AssemblyReload)</item>
    /// <item>ExitingEditMode → Suspend(PlayMode) / EnteredEditMode → Resume(PlayMode)</item>
    /// <item>sceneSaving → Suspend(SceneSave) / sceneSaved → Resume(SceneSave)</item>
    /// <item>PrefabStage の保存 → Suspend(PrefabOperation) / 保存後 → Resume。それ以外の Prefab 操作は <see cref="PrefabOperationScope"/></item>
    /// <item>アバターの削除・非アクティブ化・シーンを閉じる → Close(AvatarLost)、エディタの終了 → Close(EditorQuit)</item>
    /// <item>ほかのツールの AnimationMode → Suspend(ExternalAnimationMode)（再開はユーザーの操作）</item>
    /// </list>
    /// </summary>
    [InitializeOnLoad]
    public static class LifecycleEventHub
    {
        private static bool s_HierarchyCheckQueued;

        static LifecycleEventHub()
        {
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            AssemblyReloadEvents.afterAssemblyReload += OnAfterAssemblyReload;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            PrefabStage.prefabSaving += OnPrefabSaving;
            PrefabStage.prefabSaved += OnPrefabSaved;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            EditorApplication.quitting += OnQuitting;
            EditorApplication.update += OnUpdate;
        }

        /// <summary>イベントのハンドラを有効にするか（テストで Unity のイベントからの干渉を止める）。</summary>
        public static bool Enabled { get; set; } = true;

        private static SessionLifecycleController Controller
        {
            get
            {
                if (!Enabled) return null;
                var host = SessionHost.Instance;
                if (host == null || host.Session == null) return null;
                var phase = host.Session.Phase;
                if (phase == SessionPhase.Idle || phase == SessionPhase.Closed) return null;
                return host.Runtime?.Lifecycle;
            }
        }

        /// <summary>
        /// Prefab の Apply / Revert などをコードから行うときに囲む（その間 AnimationMode を止める）。
        /// Inspector からの Apply / Revert は捕まえられない（制限）。
        /// </summary>
        public static IDisposable PrefabOperationScope() => new SuspendScope(SuspendReason.PrefabOperation);

        /// <summary>任意の理由で中断し、Dispose で再開するスコープ。</summary>
        public static IDisposable Suspend(SuspendReason reason) => new SuspendScope(reason);

        /// <summary>ほかのツールの AnimationMode による中断を解除する（ユーザーの「再開」）。</summary>
        public static bool ResumeFromExternalAnimationMode()
        {
            var c = Controller;
            if (c == null) return false;
            if (AnimationModeCompat.IsAnyActive && !(SessionHost.CurrentRuntime?.Preview?.IsAnimationModeActive ?? false)) return false;
            return c.Resume(SuspendReason.ExternalAnimationMode);
        }

        private static void OnBeforeAssemblyReload()
        {
            Controller?.Suspend(SuspendReason.AssemblyReload);
            ManagedPlayableGraph.DetectAndDisposeLeaks("beforeAssemblyReload");
        }

        private static void OnAfterAssemblyReload() => Controller?.Resume(SuspendReason.AssemblyReload);

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingEditMode:
                    Controller?.Suspend(SuspendReason.PlayMode);
                    // ドメインリロードを無効にしている場合に備えて、ここでもリークを検出する
                    if (PlayModeCompat.IsDomainReloadDisabled) ManagedPlayableGraph.DetectAndDisposeLeaks("ExitingEditMode");
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    Controller?.Resume(SuspendReason.PlayMode);
                    break;
            }
        }

        private static void OnSceneSaving(Scene scene, string path) => Controller?.Suspend(SuspendReason.SceneSave);

        private static void OnSceneSaved(Scene scene)
        {
            // 複数のシーンを保存するときは、最後の sceneSaved の後に再開する
            EditorApplication.delayCall -= ResumeSceneSave;
            EditorApplication.delayCall += ResumeSceneSave;
        }

        private static void ResumeSceneSave() => Controller?.Resume(SuspendReason.SceneSave);

        private static void OnSceneClosing(Scene scene, bool removingScene)
        {
            var c = Controller;
            if (c == null) return;
            var avatar = SessionHost.CurrentSession?.Avatar;
            var root = avatar?.Root;
            if (root == null || root.scene == scene) c.Close(CloseReason.AvatarLost);
        }

        private static void OnPrefabSaving(GameObject prefab) => Controller?.Suspend(SuspendReason.PrefabOperation);

        private static void OnPrefabSaved(GameObject prefab) => Controller?.Resume(SuspendReason.PrefabOperation);

        private static void OnHierarchyChanged()
        {
            if (s_HierarchyCheckQueued) return;
            s_HierarchyCheckQueued = true;
            EditorApplication.delayCall += CheckAvatar;
        }

        private static void CheckAvatar()
        {
            s_HierarchyCheckQueued = false;
            var c = Controller;
            if (c == null || !c.IsActive) return;
            var avatar = SessionHost.CurrentSession?.Avatar;
            if (avatar == null || !avatar.IsAlive || !avatar.IsActiveInHierarchy) c.Close(CloseReason.AvatarLost);
        }

        private static void OnQuitting() => Controller?.Close(CloseReason.EditorQuit);

        private static void OnUpdate()
        {
            var c = Controller;
            if (c == null || !c.IsActive) return;
            var preview = SessionHost.CurrentRuntime?.Preview;
            // 自分の AnimationMode が動いていないのに AnimationMode に入っていれば、ほかのツールが使っている
            if (preview != null && preview.HasGraph && !preview.IsAnimationModeActive && AnimationModeCompat.IsAnyActive)
                c.Suspend(SuspendReason.ExternalAnimationMode);
        }

        private sealed class SuspendScope : IDisposable
        {
            private readonly SuspendReason m_Reason;
            private readonly bool m_Added;
            private bool m_Disposed;

            public SuspendScope(SuspendReason reason)
            {
                m_Reason = reason;
                m_Added = Controller?.Suspend(reason) ?? false;
            }

            public void Dispose()
            {
                if (m_Disposed) return;
                m_Disposed = true;
                if (m_Added) Controller?.Resume(m_Reason);
            }
        }
    }
}
