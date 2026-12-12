using System;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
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

        /// <summary>最後に反映した CompiledClip。</summary>
        public CompiledClip Last => m_Last;

        /// <summary>
        /// compiled を反映する。内容が変わったら true（クリップのプレイアブルを作り直す必要がある）。
        /// 最初の反映と全再構築では、クリップを空にしてから全部を書く。
        /// </summary>
        public bool Apply(CompiledClip compiled)
        {
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            var clip = Clip;
            if (m_Last != null && !compiled.IsFullRebuild && compiled.ChangedChannels.Count == 0 &&
                m_Last.LengthFrames == compiled.LengthFrames && m_Last.Settings.Equals(compiled.Settings) &&
                m_Last.FrameRate.Equals(compiled.FrameRate))
            {
                m_Last = compiled;
                return false;
            }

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
            return true;
        }

        /// <summary>次の反映で全体を書き直す。</summary>
        public void Invalidate() => m_Last = null;

        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            if (m_Clip != null) UnityEngine.Object.DestroyImmediate(m_Clip);
            m_Clip = null;
            m_Last = null;
        }
    }
}
