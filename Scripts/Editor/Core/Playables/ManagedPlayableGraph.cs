using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Compat;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Dennokoworks.DenAni.Editor.Core.Playables
{
    /// <summary>
    /// PlayableGraph の共通ラッパー（ARCHITECTURE.md §6.2）。生成したグラフは静的レジストリに ownerTag 付きで登録し、
    /// SessionLifecycleController が Suspend / Close のときに一括で破棄する。ドメインリロードの前に残っていれば警告する（リークの検出）。
    /// プレビュー、FootIk、PlayPreview、リターゲット比較など、PlayableGraph を使う箇所はすべてこれを通すこと。
    /// </summary>
    public sealed class ManagedPlayableGraph : IDisposable
    {
        /// <summary>セッションのプレビューが使う既定の ownerTag。</summary>
        public const string SessionOwnerTag = "DenAni.Session";

        private static readonly List<ManagedPlayableGraph> s_Registry = new List<ManagedPlayableGraph>();

        private PlayableGraph m_Graph;
        private AnimationPlayableOutput m_Output;
        private bool m_Disposed;

        private ManagedPlayableGraph(string name, string ownerTag)
        {
            Name = name ?? "DenAniGraph";
            OwnerTag = ownerTag ?? string.Empty;
        }

        /// <summary>
        /// グラフを作り、target に出力する AnimationPlayableOutput を 1 つ作る。既定では手動更新（DirectorUpdateMode.Manual）。
        /// </summary>
        public static ManagedPlayableGraph Create(string name, Animator target, DirectorUpdateMode mode = DirectorUpdateMode.Manual, string ownerTag = SessionOwnerTag)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            var managed = new ManagedPlayableGraph(name, ownerTag);
            managed.m_Graph = PlayableGraph.Create("DenAni." + managed.Name);
            managed.m_Graph.SetTimeUpdateMode(mode);
            managed.m_Output = AnimationPlayableOutput.Create(managed.m_Graph, "Output", target);
            s_Registry.Add(managed);
            return managed;
        }

        /// <summary>グラフの名前。</summary>
        public string Name { get; }
        /// <summary>持ち主のタグ（一括破棄の単位）。</summary>
        public string OwnerTag { get; }
        public PlayableGraph Graph => m_Graph;
        public AnimationPlayableOutput Output => m_Output;
        /// <summary>破棄されておらず、グラフが有効か。</summary>
        public bool IsValid => !m_Disposed && m_Graph.IsValid();

        /// <summary>AnimationMode の中で出力 0 をサンプリングする（BeginSampling / SamplePlayableGraph / EndSampling）。</summary>
        public void SampleInAnimationMode(float time, Action beforeSample = null)
        {
            if (!IsValid) return;
            AnimationModeCompat.SamplePlayableGraph(m_Graph, 0, time, beforeSample);
        }

        /// <summary>グラフを評価する（Play Mode と、プロキシの評価用）。</summary>
        public void Evaluate(float deltaTime)
        {
            if (!IsValid) return;
            m_Graph.Evaluate(deltaTime);
        }

        /// <summary>破棄する（冪等）。</summary>
        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            if (m_Graph.IsValid()) m_Graph.Destroy();
            s_Registry.Remove(this);
        }

        // ---- レジストリ ----

        /// <summary>破棄されていないグラフの数。</summary>
        public static int LiveCount => s_Registry.Count;

        /// <summary>ownerTag のグラフの数。</summary>
        public static int LiveCountFor(string ownerTag)
        {
            int n = 0;
            foreach (var g in s_Registry) if (g.OwnerTag == ownerTag) n++;
            return n;
        }

        /// <summary>破棄されていないグラフの説明（リークの報告用）。</summary>
        public static List<string> DescribeLive()
        {
            var list = new List<string>();
            foreach (var g in s_Registry) list.Add($"{g.OwnerTag}/{g.Name}");
            return list;
        }

        /// <summary>
        /// ownerTag のグラフをすべて破棄する。破棄した数を返す。
        /// 通常は SessionLifecycleController が呼ぶ。Features が自分のタグのグラフを一括で破棄するのにも使える。
        /// </summary>
        public static int DisposeAll(string ownerTag)
        {
            var targets = s_Registry.FindAll(g => g.OwnerTag == ownerTag);
            foreach (var g in targets) g.Dispose();
            return targets.Count;
        }

        /// <summary>すべてのグラフを破棄する。破棄した数を返す。</summary>
        public static int DisposeEverything()
        {
            var targets = new List<ManagedPlayableGraph>(s_Registry);
            foreach (var g in targets) g.Dispose();
            return targets.Count;
        }

        /// <summary>
        /// リークを検出する。残っているグラフがあれば警告を出して破棄し、その数を返す。
        /// ドメインリロードの直前（ライフサイクルの Suspend の後）に呼ぶ。
        /// </summary>
        public static int DetectAndDisposeLeaks(string context)
        {
            if (s_Registry.Count == 0) return 0;
            Debug.LogWarning($"[DenAni] {s_Registry.Count} PlayableGraph(s) were not disposed before {context}: {string.Join(", ", DescribeLive())}");
            return DisposeEverything();
        }

        [InitializeOnEnterPlayMode]
        private static void OnEnterPlayMode()
        {
            // ドメインリロードを省略する設定では静的レジストリが残るので、ここで片付ける
            DisposeEverything();
        }

        public override string ToString() => $"ManagedPlayableGraph({OwnerTag}/{Name}, valid={IsValid})";
    }
}
