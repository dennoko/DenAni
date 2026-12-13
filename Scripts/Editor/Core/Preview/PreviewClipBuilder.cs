using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>
    /// CompiledClip（Preview）の差分をメモリ上のプレビュー用クリップに反映する（P1-PRV-02）。
    /// 書き込みは CompiledClipApplier を使う（保存と同じ変換）。イベントはプレビューで発火させないため書かない。
    /// クリップは HideAndDontSave で、<see cref="Dispose"/> で破棄する。
    /// </summary>
    public sealed class PreviewClipBuilder : IDisposable
    {
        private AnimationClip m_Clip;
        private CompiledClip m_Last;
        private bool m_Disposed;
        private readonly HashSet<EditorCurveBinding> m_Fills = new HashSet<EditorCurveBinding>();
        private bool m_Step;
        private bool m_ForceWrite;
        // ステップ化したカーブのキャッシュ（チャンネル → 元のカーブとステップ化したカーブ）
        private Dictionary<ChannelId, (CompiledCurve source, CompiledCurve stepped)> m_StepCache =
            new Dictionary<ChannelId, (CompiledCurve source, CompiledCurve stepped)>();

        // 成分ごとにカーブを持つ Transform のプロパティ（1 成分だけにカーブがあっても、Animator は全成分を書く）
        private static readonly (string prefix, string[] axes)[] s_TransformGroups =
        {
            ("m_LocalPosition.", new[] { "x", "y", "z" }),
            ("m_LocalScale.", new[] { "x", "y", "z" }),
            ("m_LocalRotation.", new[] { "x", "y", "z", "w" }),
            ("localEulerAnglesRaw.", new[] { "x", "y", "z" }),
        };

        /// <summary>プレビュー用クリップ（必要なら作る）。</summary>
        public AnimationClip Clip
        {
            get
            {
                if (m_Disposed) throw new ObjectDisposedException(nameof(PreviewClipBuilder));
                if (m_Clip == null)
                {
                    m_Clip = new AnimationClip { name = "DenAniPreview", hideFlags = HideFlags.HideAndDontSave, legacy = false };
                    m_Last = null;
                }
                return m_Clip;
            }
        }

        /// <summary>最後に反映した CompiledClip（ステップ表示のときは階段にしたもの）。</summary>
        public CompiledClip Last => m_Last;

        /// <summary>
        /// ステップ表示（ブロッキング。UI_UX_PLAN.md §4.5）。true ならカーブを階段（Constant）にしてプレビュー用クリップに書く。
        /// 保存するカーブは変えない。切り替えると、次の <see cref="Apply"/> で全カーブを書き直す。
        /// </summary>
        public bool StepInterpolation
        {
            get => m_Step;
            set
            {
                if (m_Step == value) return;
                m_Step = value;
                m_ForceWrite = true;
            }
        }

        /// <summary>
        /// compiled を反映する。内容が変わったら true（クリップのプレイアブルを作り直す必要がある）。
        /// 最初の反映と全再構築では、クリップを空にしてから全部を書く。
        /// originalValue を渡すと、Transform の位置・回転・スケールのうちカーブの無い成分に、その値の一定のカーブを足す
        /// （Animator はカーブのある成分と同じプロパティの残りの成分を 0 などで上書きするため。Unity 上のテストで確認）。
        /// </summary>
        public bool Apply(CompiledClip compiled, Func<EditorCurveBinding, float> originalValue = null)
        {
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            var clip = Clip;
            if (m_Last != null && !m_ForceWrite && !compiled.IsFullRebuild && compiled.ChangedChannels.Count == 0 &&
                m_Last.LengthFrames == compiled.LengthFrames && m_Last.Settings.Equals(compiled.Settings) &&
                m_Last.FrameRate.Equals(compiled.FrameRate))
            {
                m_Last = m_Step ? ToStepped(compiled) : compiled;
                return false;
            }
            m_ForceWrite = false;
            if (m_Step) compiled = ToStepped(compiled);
            else m_StepCache.Clear();

            if (m_Last == null || compiled.IsFullRebuild)
            {
                clip.ClearCurves();
                CompiledClipApplier.WriteFull(clip, compiled);
            }
            else
            {
                CompiledClipApplier.WriteDiff(clip, compiled, m_Last);
            }
            if (clip.legacy) clip.legacy = false;
            AnimationUtility.SetAnimationEvents(clip, Array.Empty<AnimationEvent>());
            m_Last = compiled;
            UpdateFills(clip, compiled, originalValue);
            return true;
        }

        private CompiledClip ToStepped(CompiledClip compiled)
        {
            var next = new Dictionary<ChannelId, (CompiledCurve source, CompiledCurve stepped)>(compiled.Count);
            var result = compiled.WithStepInterpolation(c =>
            {
                if (m_StepCache.TryGetValue(c.Channel, out var e) && ReferenceEquals(e.source, c))
                {
                    next[c.Channel] = e;
                    return e.stepped;
                }
                var stepped = c.ToStepped();
                next[c.Channel] = (c, stepped);
                return stepped;
            });
            m_StepCache = next;
            return result;
        }

        /// <summary>カーブの無い成分を埋めたバインディング（テスト用）。</summary>
        public IReadOnlyCollection<EditorCurveBinding> FillBindings => m_Fills;

        private void UpdateFills(AnimationClip clip, CompiledClip compiled, Func<EditorCurveBinding, float> originalValue)
        {
            var real = new HashSet<EditorCurveBinding>();
            var groups = new HashSet<(string path, int group)>();
            foreach (var ch in compiled.Channels)
            {
                if (!BindingClassifier.TryGetEditorBinding(ch, out var b)) continue;
                real.Add(b);
                if (b.type != typeof(Transform)) continue;
                for (int g = 0; g < s_TransformGroups.Length; g++)
                    if (b.propertyName.StartsWith(s_TransformGroups[g].prefix, StringComparison.Ordinal)) groups.Add((b.path, g));
            }

            var wanted = new HashSet<EditorCurveBinding>();
            if (originalValue != null)
            {
                foreach (var (path, g) in groups)
                {
                    var (prefix, axes) = s_TransformGroups[g];
                    foreach (var axis in axes)
                    {
                        var b = EditorCurveBinding.FloatCurve(path, typeof(Transform), prefix + axis);
                        if (!real.Contains(b)) wanted.Add(b);
                    }
                }
            }

            foreach (var old in m_Fills)
                if (!wanted.Contains(old) && !real.Contains(old)) AnimationUtility.SetEditorCurve(clip, old, null);
            m_Fills.Clear();
            foreach (var b in wanted)
            {
                AnimationUtility.SetEditorCurve(clip, b, AnimationCurve.Constant(0f, Math.Max(compiled.LengthSeconds, 1f / 60f), originalValue(b)));
                m_Fills.Add(b);
            }
        }

        /// <summary>次の反映で全体を書き直す。</summary>
        public void Invalidate()
        {
            m_Last = null;
            m_Fills.Clear();
            m_StepCache.Clear();
        }

        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            if (m_Clip != null) UnityEngine.Object.DestroyImmediate(m_Clip);
            m_Clip = null;
            m_Last = null;
            m_Fills.Clear();
        }
    }
}
