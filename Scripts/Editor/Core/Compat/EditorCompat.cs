using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.Core.Compat
{
    /// <summary>オブジェクトの検索（FindObjectsOfType の置き換え）。</summary>
    public static class FindCompat
    {
        /// <summary>シーン上の T をすべて返す（順序は不定）。</summary>
        public static T[] FindAll<T>(bool includeInactive = false) where T : Object
        {
            return Object.FindObjectsByType<T>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        }
    }

    /// <summary>Play Mode の設定（Enter Play Mode Options）。</summary>
    public static class PlayModeCompat
    {
        /// <summary>Play Mode に入るときのドメインリロードが省略される設定か。</summary>
        public static bool IsDomainReloadDisabled =>
            EditorSettings.enterPlayModeOptionsEnabled &&
            (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableDomainReload) != 0;

        /// <summary>Play Mode に入るときのシーンのリロードが省略される設定か。</summary>
        public static bool IsSceneReloadDisabled =>
            EditorSettings.enterPlayModeOptionsEnabled &&
            (EditorSettings.enterPlayModeOptions & EnterPlayModeOptions.DisableSceneReload) != 0;
    }

    /// <summary>レンダーパイプラインの判定。</summary>
    public static class PipelineCompat
    {
        /// <summary>現在のパイプラインのアセット（Built-in なら null）。</summary>
        public static RenderPipelineAsset Current => GraphicsSettings.currentRenderPipeline;

        /// <summary>Built-in RP か。</summary>
        public static bool IsBuiltIn => Current == null;

        /// <summary>表示用の名前。</summary>
        public static string Name => Current == null ? "Built-in" : Current.GetType().Name;
    }

    /// <summary>UI Toolkit のイベント処理の差（2022.3 と Unity 6）を吸収する。</summary>
    public static class EventCompat
    {
        /// <summary>伝播を止める。</summary>
        public static void StopPropagation(EventBase evt) => evt?.StopPropagation();

        /// <summary>伝播を止め、既定の動作も止める（Unity 6 では PreventDefault が非推奨なので伝播の停止だけ）。</summary>
        public static void StopAndPreventDefault(EventBase evt)
        {
            if (evt == null) return;
            evt.StopPropagation();
#if !UNITY_6000_0_OR_NEWER
            evt.PreventDefault();
#endif
        }
    }
}
