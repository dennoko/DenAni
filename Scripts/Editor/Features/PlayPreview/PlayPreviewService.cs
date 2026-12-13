using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Editor.Features.PlayPreview
{
    /// <summary>
    /// Play Mode でクリップを再生する（Animator のコントローラーを外し、手動更新の PlayableGraph で姿勢を決める。
    /// PhysBone などの Play Mode の処理は通常どおり動く。コントローラーの変更は Play Mode を出ると元に戻る）。
    /// </summary>
    public sealed class AnimatorPlayPreviewPlayer : IPlayPreviewPlayer
    {
        public const string OwnerTag = "DenAni.PlayPreview";
        private ManagedPlayableGraph m_Graph;
        private AnimationClipPlayable m_Playable;

        public AnimatorPlayPreviewPlayer(Animator animator, AnimationClip clip)
        {
            if (animator == null) throw new ArgumentNullException(nameof(animator));
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            if (EditorApplication.isPlaying) animator.runtimeAnimatorController = null;
            m_Graph = ManagedPlayableGraph.Create("PlayPreview", animator, DirectorUpdateMode.Manual, OwnerTag);
            m_Playable = AnimationClipPlayable.Create(m_Graph.Graph, clip);
            m_Playable.SetApplyFootIK(false);
            m_Graph.Output.SetSourcePlayable(m_Playable);
        }

        public void Sample(float time)
        {
            if (m_Graph == null || !m_Graph.IsValid) return;
            m_Playable.SetTime(time);
            m_Graph.Evaluate(0f);
        }

        public void Dispose()
        {
            m_Graph?.Dispose();
            m_Graph = null;
        }
    }

    /// <summary>エディタの実際の環境。</summary>
    public sealed class UnityPlayPreviewEnvironment : IPlayPreviewEnvironment
    {
        public bool IsPlaying => EditorApplication.isPlaying;
        public void EnterPlayMode() => EditorApplication.EnterPlaymode();
        public void ExitPlayMode() => EditorApplication.ExitPlaymode();

        public void SuspendSession() => SessionService.CurrentRuntime?.Lifecycle.Suspend(SuspendReason.PlayPreview);

        public void ResumeSession()
        {
            var runtime = SessionService.CurrentRuntime;
            if (runtime != null && runtime.Lifecycle.IsSuspendedFor(SuspendReason.PlayPreview)) runtime.Lifecycle.Resume(SuspendReason.PlayPreview);
        }

        public IReadOnlyList<IPlayPreviewHook> Hooks => ExtensionRegistry.GetAll<IPlayPreviewHook>();

        public GameObject ResolveAvatarRoot(PlayPreviewRequest request)
        {
            if (request == null) return null;
            if (ObjectIdCompat.ResolveGlobalId(request.AvatarGlobalId) is GameObject go && go != null) return go;
            return FindByHierarchyPath(request.AvatarScenePath, request.AvatarHierarchyPath);
        }

        public IPlayPreviewPlayer CreatePlayer(PlayPreviewRequest request)
        {
            var root = ResolveAvatarRoot(request);
            var animator = root != null ? root.GetComponent<Animator>() : null;
            var clip = EditorUtility.InstanceIDToObject(request.ClipInstanceId) as AnimationClip;
            if (animator == null || clip == null) return null;
            return new AnimatorPlayPreviewPlayer(animator, clip);
        }

        public void ReleaseRequest(PlayPreviewRequest request)
        {
            if (request == null) return;
            var clip = EditorUtility.InstanceIDToObject(request.ClipInstanceId) as AnimationClip;
            if (clip != null && (clip.hideFlags & HideFlags.DontSave) != 0) Object.DestroyImmediate(clip);
        }

        /// <summary>シーンのパスと階層のパス（"Root/Child"）でオブジェクトを探す。</summary>
        public static GameObject FindByHierarchyPath(string scenePath, string hierarchyPath)
        {
            if (string.IsNullOrEmpty(hierarchyPath)) return null;
            var parts = hierarchyPath.Split('/');
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || (!string.IsNullOrEmpty(scenePath) && scene.path != scenePath)) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name != parts[0]) continue;
                    var t = root.transform;
                    for (int p = 1; p < parts.Length && t != null; p++) t = t.Find(parts[p]);
                    if (t != null) return t.gameObject;
                }
            }
            return null;
        }

        /// <summary>オブジェクトの階層のパス。</summary>
        public static string GetHierarchyPath(GameObject go)
        {
            if (go == null) return string.Empty;
            var sb = new StringBuilder(go.name);
            for (var t = go.transform.parent; t != null; t = t.parent) sb.Insert(0, t.name + "/");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Play Mode プレビューの入口（P2-PLAY）。UI（プレビューパネルの「Play で確認」）は <see cref="Start"/>、<see cref="Stop"/>、
    /// <see cref="Scrub"/> / <see cref="EndScrub"/> を呼び、<see cref="Controller"/> の状態を表示する。
    /// 状態は SessionState に保存するので、Play Mode に入るときのドメインリロードの後も続く。
    /// </summary>
    [InitializeOnLoad]
    public static class PlayPreviewService
    {
        private static PlayPreviewController s_Controller;
        private static double s_LastTick;

        static PlayPreviewService()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update += OnUpdate;
        }

        public static PlayPreviewController Controller =>
            s_Controller ?? (s_Controller = new PlayPreviewController(new UnityPlayPreviewEnvironment(), new SessionStatePlayPreviewStateStore()));

        public static PlayPreviewState State => Controller.State;

        /// <summary>
        /// 今のセッションのクリップ（プレビューのコンパイル結果）を Play Mode で再生する。失敗したら false（理由は Controller.LastError）。
        /// </summary>
        public static bool Start(PlayPreviewSettings settings = null)
        {
            var runtime = SessionService.CurrentRuntime;
            var session = runtime?.Session;
            var root = session?.Avatar?.Root;
            if (session == null || root == null || root.GetComponent<Animator>() == null) return false;
            if (session.IsDirty) runtime.WriteJournal();

            var compiled = session.Compiler.Compile(CompileMode.Preview);
            var clip = new AnimationClip { name = "DenAniPlayPreview", hideFlags = HideFlags.HideAndDontSave };
            CompiledClipApplier.WriteFull(clip, compiled);
            var request = new PlayPreviewRequest
            {
                AvatarGlobalId = ObjectIdCompat.GetGlobalIdString(root),
                AvatarHierarchyPath = UnityPlayPreviewEnvironment.GetHierarchyPath(root),
                AvatarScenePath = root.scene.path,
                ClipInstanceId = clip.GetInstanceID(),
                FrameRate = session.Document.FrameRate,
                LengthFrames = session.Document.LengthFrames,
            };
            if (Controller.Start(request, settings)) return true;
            Object.DestroyImmediate(clip);
            return false;
        }

        public static void Stop() => Controller.Stop();
        public static bool Scrub(float time) => Controller.Scrub(time);
        public static void EndScrub() => Controller.EndScrub();

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            try
            {
                switch (change)
                {
                    case PlayModeStateChange.EnteredPlayMode:
                        s_LastTick = EditorApplication.timeSinceStartup;
                        Controller.OnEnteredPlayMode();
                        break;
                    case PlayModeStateChange.ExitingPlayMode:
                        Controller.OnExitingPlayMode();
                        break;
                    case PlayModeStateChange.EnteredEditMode:
                        Controller.OnEnteredEditMode();
                        break;
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private static void OnUpdate()
        {
            if (s_Controller == null || !EditorApplication.isPlaying) return;
            var s = s_Controller.State;
            if (s != PlayPreviewState.WarmingUp && s != PlayPreviewState.Playing) return;
            double now = EditorApplication.timeSinceStartup;
            float dt = (float)Math.Max(0.0, Math.Min(0.25, now - s_LastTick));
            s_LastTick = now;
            try { s_Controller.Tick(dt); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
