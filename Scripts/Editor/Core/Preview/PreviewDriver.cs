using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>
    /// 非再生時のプレビュー（ARCHITECTURE.md §6、P1-PRV-01、02、06）。
    /// <list type="bullet">
    /// <item>DenAni 専用の AnimationModeDriver で AnimationMode を始め、<see cref="Stop"/> でアバターを元に戻す</item>
    /// <item>グラフ: AnimationClipPlayable（プレビュー用クリップ）→ AnimationScriptPlayable&lt;OverrideJob&gt; → 出力</item>
    /// <item>サンプリングは BeginSampling → SamplePlayableGraph → EndSampling。対象のプロパティはその中で記録する</item>
    /// </list>
    /// 呼び出しの頻度（1 フレームに 1 回にまとめる）は呼び出し側（SessionRuntime）が決める。
    /// </summary>
    public sealed class PreviewDriver : IDisposable
    {
        private readonly GameObject m_Root;
        private readonly Animator m_Animator;
        private readonly string m_OwnerTag;
        private AnimationModeDriver m_Driver;
        private ManagedPlayableGraph m_Graph;
        private AnimationClipPlayable m_ClipPlayable;
        private AnimationScriptPlayable m_ScriptPlayable;
        private OverrideJobBinder m_Binder;
        private PreviewClipBuilder m_ClipBuilder;
        private readonly HashSet<EditorCurveBinding> m_Recorded = new HashSet<EditorCurveBinding>();
        private readonly List<EditorCurveBinding> m_ToRecord = new List<EditorCurveBinding>();
        // AnimationMode でサンプリングする前のシーンの値（カーブの無い成分を埋めるため。Stop で忘れる）
        private readonly Dictionary<EditorCurveBinding, float> m_Originals = new Dictionary<EditorCurveBinding, float>();
        private bool m_Disposed;

        public PreviewDriver(GameObject root, string ownerTag = ManagedPlayableGraph.SessionOwnerTag)
        {
            m_Root = root ? root : throw new ArgumentNullException(nameof(root));
            m_Animator = root.GetComponent<Animator>();
            if (m_Animator == null) throw new ArgumentException("The avatar root must have an Animator.", nameof(root));
            m_OwnerTag = ownerTag;
        }

        /// <summary>自分の AnimationMode が動いているか。</summary>
        public bool IsAnimationModeActive => m_Driver != null && AnimationModeCompat.IsActive(m_Driver);
        /// <summary>グラフがあるか。</summary>
        public bool HasGraph => m_Graph != null && m_Graph.IsValid;
        /// <summary>最後にサンプリングした時刻。</summary>
        public float LastSampleTime { get; private set; } = float.NaN;
        /// <summary>サンプリングの回数（テスト、計測用）。</summary>
        public int SampleCount { get; private set; }
        /// <summary>上書きできなかったチャンネル。</summary>
        public IReadOnlyList<ChannelId> UnsupportedOverrides => m_Binder != null ? m_Binder.UnsupportedChannels : (IReadOnlyList<ChannelId>)Array.Empty<ChannelId>();
        /// <summary>プレビュー用クリップ（無ければ null）。</summary>
        public AnimationClip PreviewClip => m_ClipBuilder?.Clip;

        /// <summary>
        /// ステップ表示（ブロッキング。UI_UX_PLAN.md §4.5）。true ならプレビュー用クリップのカーブを階段にする（保存するカーブは変えない）。
        /// 切り替えは、次に compiled を渡した <see cref="Sample"/> で反映する。
        /// </summary>
        public bool StepInterpolation { get; set; }

        /// <summary>AnimationMode を始める（ほかのツールの AnimationMode が動いていても自分のドライバで始める）。</summary>
        public void StartAnimationMode()
        {
            ThrowIfDisposed();
            if (m_Driver == null) m_Driver = AnimationModeCompat.CreateDriver("DenAni.Preview");
            if (!AnimationModeCompat.IsActive(m_Driver))
            {
                AnimationModeCompat.Start(m_Driver);
                m_Recorded.Clear();
            }
        }

        /// <summary>
        /// AnimationMode を止めてアバターを元に戻す（自分のドライバだけ）。グラフは残す（再開で使う）。
        /// </summary>
        public void Stop()
        {
            if (m_Driver != null && AnimationModeCompat.IsActive(m_Driver)) AnimationModeCompat.Stop(m_Driver);
            m_Recorded.Clear();
            m_Originals.Clear();
            LastSampleTime = float.NaN;
        }

        /// <summary>
        /// プレビューを更新してサンプリングする。compiled はプレビュー用の CompiledClip（Preview モード。null なら前回のまま）、
        /// overrides は上書きバッファ（null なら上書きしない）、time は秒。
        /// AnimationMode が動いていなければ始める。
        /// </summary>
        public void Sample(CompiledClip compiled, ChannelOverrideBuffer overrides, float time)
        {
            ThrowIfDisposed();
            if (m_Root == null) return;
            StartAnimationMode();
            EnsureGraph();

            if (compiled != null)
            {
                m_ClipBuilder.StepInterpolation = StepInterpolation;
                CaptureOriginals(compiled);
                if (m_ClipBuilder.Apply(compiled, GetOriginal))
                {
                    RebuildClipPlayable();
                    CollectCurveBindings(compiled);
                    foreach (var b in m_ClipBuilder.FillBindings) m_ToRecord.Add(b);
                }
            }

            UpdateOverrides(overrides);

            m_ClipPlayable.SetTime(time);
            m_ScriptPlayable.SetTime(time);
            AnimationModeCompat.SamplePlayableGraph(m_Graph.Graph, 0, time, RecordPendingBindings);
            LastSampleTime = time;
            SampleCount++;
        }

        /// <summary>グラフ、プレビュー用クリップ、上書きの配列を破棄する（AnimationMode は止めない）。</summary>
        public void DisposeGraph()
        {
            // グラフを先に破棄してから、ジョブの配列を破棄する
            m_Graph?.Dispose();
            m_Graph = null;
            m_ClipPlayable = default;
            m_ScriptPlayable = default;
            m_Binder?.Dispose();
            m_Binder = null;
            m_ClipBuilder?.Dispose();
            m_ClipBuilder = null;
        }

        /// <summary>止めて、すべてを破棄する。</summary>
        public void Dispose()
        {
            if (m_Disposed) return;
            try { Stop(); }
            catch (Exception e) { Debug.LogException(e); }
            DisposeGraph();
            AnimationModeCompat.DestroyDriver(m_Driver);
            m_Driver = null;
            m_Disposed = true;
        }

        private void EnsureGraph()
        {
            if (m_Graph != null && m_Graph.IsValid) return;
            DisposeGraph();
            m_Graph = ManagedPlayableGraph.Create("Preview", m_Animator, DirectorUpdateMode.Manual, m_OwnerTag);
            m_ClipBuilder = new PreviewClipBuilder();
            m_Binder = new OverrideJobBinder(m_Animator);
            m_ScriptPlayable = AnimationScriptPlayable.Create(m_Graph.Graph, m_Binder.Job, 1);
            m_ClipPlayable = AnimationClipPlayable.Create(m_Graph.Graph, m_ClipBuilder.Clip);
            m_ClipPlayable.SetApplyFootIK(false);
            m_Graph.Graph.Connect(m_ClipPlayable, 0, m_ScriptPlayable, 0);
            m_ScriptPlayable.SetInputWeight(0, 1f);
            m_Graph.Output.SetSourcePlayable(m_ScriptPlayable);
            m_ToRecord.Clear();
            CollectHumanoidBindings();
        }

        private void RebuildClipPlayable()
        {
            var graph = m_Graph.Graph;
            if (m_ClipPlayable.IsValid())
            {
                graph.Disconnect(m_ScriptPlayable, 0);
                m_ClipPlayable.Destroy();
            }
            m_ClipPlayable = AnimationClipPlayable.Create(graph, m_ClipBuilder.Clip);
            m_ClipPlayable.SetApplyFootIK(false);
            graph.Connect(m_ClipPlayable, 0, m_ScriptPlayable, 0);
            m_ScriptPlayable.SetInputWeight(0, 1f);
        }

        private void UpdateOverrides(ChannelOverrideBuffer overrides)
        {
            var effective = overrides != null ? overrides.GetEffectiveOverrides() : new ChannelValues();
            var channels = new List<ChannelId>();
            foreach (var kv in effective)
            {
                if (kv.Key.Kind == ChannelKind.IkGoal) continue;
                channels.Add(kv.Key);
            }
            if (m_Binder.Bind(channels))
            {
                m_ScriptPlayable.SetJobData(m_Binder.Job);
                m_Binder.ReleaseRetired();
                foreach (var ch in channels)
                {
                    if (ch.Kind == ChannelKind.Binding && BindingClassifier.TryGetEditorBinding(ch, out var b)) m_ToRecord.Add(b);
                }
            }
            m_Binder.WriteValues(effective);
        }

        /// <summary>
        /// compiled に新しく現れた Transform の位置・回転・スケールについて、全成分の今の値を覚える。
        /// 現れたばかりのプロパティはまだサンプリングしていないので、シーンの元の値である。
        /// </summary>
        private void CaptureOriginals(CompiledClip compiled)
        {
            foreach (var kv in compiled.Curves)
            {
                if (kv.Key.Kind != ChannelKind.Binding || !BindingClassifier.TryGetEditorBinding(kv.Key, out var b)) continue;
                if (b.type != typeof(Transform)) continue;
                int dot = b.propertyName.LastIndexOf('.');
                if (dot <= 0) continue;
                string prefix = b.propertyName.Substring(0, dot + 1);
                string[] axes = prefix == "m_LocalRotation." ? new[] { "x", "y", "z", "w" } : new[] { "x", "y", "z" };
                foreach (var axis in axes)
                {
                    var c = EditorCurveBinding.FloatCurve(b.path, typeof(Transform), prefix + axis);
                    if (m_Originals.ContainsKey(c)) continue;
                    m_Originals[c] = AnimationUtility.GetFloatValue(m_Root, c, out float v) ? v : 0f;
                }
            }
        }

        private float GetOriginal(EditorCurveBinding binding)
        {
            if (m_Originals.TryGetValue(binding, out float v)) return v;
            return AnimationUtility.GetFloatValue(m_Root, binding, out v) ? v : 0f;
        }

        private void CollectCurveBindings(CompiledClip compiled)
        {
            foreach (var kv in compiled.Curves)
            {
                var ch = kv.Key;
                if (ch.Kind != ChannelKind.Binding) continue;
                if (BindingClassifier.TryGetEditorBinding(ch, out var b)) m_ToRecord.Add(b);
            }
        }

        private void CollectHumanoidBindings()
        {
            var root = m_Root.transform;
            AddTransformBindings(string.Empty);
            if (m_Animator.avatar == null || !m_Animator.avatar.isHuman) return;
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform t;
                try { t = m_Animator.GetBoneTransform((HumanBodyBones)i); }
                catch (Exception) { t = null; }
                if (t == null || t == root || !t.IsChildOf(root)) continue;
                AddTransformBindings(AnimationUtility.CalculateTransformPath(t, root));
            }
        }

        private void AddTransformBindings(string path)
        {
            foreach (var p in new[] { "m_LocalPosition", "m_LocalRotation", "m_LocalScale" })
            {
                foreach (var axis in p == "m_LocalRotation" ? new[] { "x", "y", "z", "w" } : new[] { "x", "y", "z" })
                    m_ToRecord.Add(EditorCurveBinding.FloatCurve(path, typeof(Transform), p + "." + axis));
            }
        }

        private void RecordPendingBindings()
        {
            if (m_Recorded.Count == 0 && m_ToRecord.Count == 0)
            {
                // AnimationMode をやり直した後は記録し直す
                CollectHumanoidBindings();
                if (m_ClipBuilder?.Last != null) CollectCurveBindings(m_ClipBuilder.Last);
                if (m_ClipBuilder != null) foreach (var b in m_ClipBuilder.FillBindings) m_ToRecord.Add(b);
                if (m_Binder != null)
                {
                    foreach (var ch in m_Binder.BoundChannels)
                        if (ch.Kind == ChannelKind.Binding && BindingClassifier.TryGetEditorBinding(ch, out var b)) m_ToRecord.Add(b);
                }
            }
            foreach (var b in m_ToRecord)
            {
                if (!m_Recorded.Add(b)) continue;
                try { AnimationModeCompat.RecordBinding(m_Root, b); }
                catch (Exception e) { Debug.LogWarning($"[DenAni] Failed to record binding {b.path}/{b.propertyName}: {e.Message}"); }
            }
            m_ToRecord.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (m_Disposed) throw new ObjectDisposedException(nameof(PreviewDriver));
        }
    }
}
