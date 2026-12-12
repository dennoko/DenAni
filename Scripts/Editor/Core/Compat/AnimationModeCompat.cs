using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;

namespace Dennokoworks.DenAni.Editor.Core.Compat
{
    /// <summary>
    /// AnimationMode（専用ドライバ）の操作をまとめたラッパー。Unity のバージョン差はここに閉じ込める。
    /// 「リロードの前に必ず AnimationMode を止める」不変条件は呼び出し側（SessionLifecycleController）が守る。
    /// </summary>
    public static class AnimationModeCompat
    {
        /// <summary>DenAni 専用のドライバを作る（HideAndDontSave。破棄は <see cref="DestroyDriver"/>）。</summary>
        public static AnimationModeDriver CreateDriver(string name)
        {
            var driver = ScriptableObject.CreateInstance<AnimationModeDriver>();
            driver.name = string.IsNullOrEmpty(name) ? "DenAniAnimationModeDriver" : name;
            driver.hideFlags = HideFlags.HideAndDontSave;
            return driver;
        }

        /// <summary>ドライバを破棄する（動いていれば先に止める）。</summary>
        public static void DestroyDriver(AnimationModeDriver driver)
        {
            if (driver == null) return;
            Stop(driver);
            UnityEngine.Object.DestroyImmediate(driver);
        }

        /// <summary>どれかのドライバで AnimationMode に入っているか。</summary>
        public static bool IsAnyActive => AnimationMode.InAnimationMode();

        /// <summary>このドライバで AnimationMode に入っているか。</summary>
        public static bool IsActive(AnimationModeDriver driver) => driver != null && AnimationMode.InAnimationMode(driver);

        /// <summary>ほかのドライバ（標準 Animation ウィンドウ、Timeline など）が AnimationMode に入っているか。</summary>
        public static bool IsExternalActive(AnimationModeDriver ours) => AnimationMode.InAnimationMode() && !IsActive(ours);

        /// <summary>このドライバで AnimationMode を開始する（既に入っていれば何もしない）。</summary>
        public static void Start(AnimationModeDriver driver)
        {
            if (driver == null) throw new ArgumentNullException(nameof(driver));
            if (IsActive(driver)) return;
            AnimationMode.StartAnimationMode(driver);
        }

        /// <summary>このドライバの AnimationMode を止める（記録したプロパティは元に戻る）。ほかのドライバには触れない。</summary>
        public static void Stop(AnimationModeDriver driver)
        {
            if (driver == null) return;
            if (AnimationMode.InAnimationMode(driver)) AnimationMode.StopAnimationMode(driver);
        }

        /// <summary>
        /// BeginSampling → (beforeSample) → SamplePlayableGraph → EndSampling。
        /// beforeSample はサンプリングの区間の中で呼ばれる（プロパティの記録など）。
        /// </summary>
        public static void SamplePlayableGraph(PlayableGraph graph, int outputIndex, float time, Action beforeSample = null)
        {
            if (!graph.IsValid()) return;
            AnimationMode.BeginSampling();
            try
            {
                beforeSample?.Invoke();
                AnimationMode.SamplePlayableGraph(graph, outputIndex, time);
            }
            finally
            {
                AnimationMode.EndSampling();
            }
        }

        /// <summary>プロパティを「アニメーションされている」として記録する（停止時に元の値へ戻すため）。</summary>
        public static void RecordBinding(GameObject root, EditorCurveBinding binding)
        {
            if (root == null) return;
            if (AnimationUtility.GetAnimatedObject(root, binding) == null) return;
            AnimationMode.AddEditorCurveBinding(root, binding);
        }
    }
}
