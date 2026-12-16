using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// ポーズブレンドのプレビュー（P2-LAY-09）。ブレンドを始めた時点のポーズ（基準）と別のポーズ（other）を持ち、ウェイトを変えるたびに
    /// 「基準 → other」を混ぜ直して仮ポーズ（Pending）に入れる。基準は固定なので、スライダーを往復しても結果が積み重ならない。
    /// 取り消すと、ブレンドが触ったチャンネルの仮ポーズを元に戻す。キーにするのは <see cref="Commit"/>（<see cref="CommitOverridesOperation"/>）。
    /// フレームが変わったらプレビューは破棄する（<see cref="Update"/> が false を返す）。
    /// </summary>
    public sealed class PoseBlendPreview
    {
        private ChannelValues m_Base;
        private ChannelValues m_Other;
        private LayerMaskData m_Mask;
        private ChannelValues m_PreviousOverrides;
        private readonly HashSet<ChannelId> m_Touched = new HashSet<ChannelId>();
        private int m_Frame;

        /// <summary>ブレンドを始めているか。</summary>
        public bool IsActive { get; private set; }

        /// <summary>ブレンドが仮ポーズに入れたチャンネル。</summary>
        public IReadOnlyCollection<ChannelId> Touched => m_Touched;

        /// <summary>ブレンドを始める（基準 = 今のポーズ）。すでに始めていれば先に取り消す。</summary>
        public void Begin(EditSession session, IReadOnlyChannelValues other, LayerMaskData mask)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            Cancel(session);
            m_Base = PoseBlend.SampleCurrent(session);
            m_Other = other != null ? new ChannelValues(other) : new ChannelValues();
            m_Mask = mask ?? LayerMaskData.All;
            m_PreviousOverrides = session.Overrides.GetEffectiveOverrides();
            m_Frame = session.Viewport.Time.CurrentFrame;
            m_Touched.Clear();
            IsActive = true;
        }

        /// <summary>ウェイトに合わせて仮ポーズを更新する。始めていない、またはフレームが変わっていたら false（フレームが変わっていたら破棄する）。</summary>
        public bool Update(EditSession session, float weight)
        {
            if (!IsActive || session == null) return false;
            if (session.Viewport.Time.CurrentFrame != m_Frame)
            {
                Reset();
                return false;
            }
            var blended = PoseBlend.Blend(m_Base, m_Other, weight, m_Mask);
            var set = new List<KeyValuePair<ChannelId, float>>();
            foreach (var kv in blended)
            {
                bool changed = !(m_Base.TryGetValue(kv.Key, out var b) && b.Equals(kv.Value));
                if (changed)
                {
                    set.Add(kv);
                    m_Touched.Add(kv.Key);
                }
                else if (m_Touched.Contains(kv.Key)) Restore(session, kv.Key);
            }
            if (set.Count > 0) session.Overrides.SetPending(set);
            return true;
        }

        /// <summary>ブレンドを取り消して、触ったチャンネルの仮ポーズを元に戻す。</summary>
        public void Cancel(EditSession session)
        {
            if (!IsActive) return;
            if (session != null) foreach (var ch in new List<ChannelId>(m_Touched)) Restore(session, ch);
            Reset();
        }

        /// <summary>ブレンドの結果を現在のフレームのキーにする。キーにしたら仮ポーズから外し、プレビューを終える。</summary>
        public OperationResult Commit(EditSession session)
        {
            if (!IsActive || session == null) return OperationResult.NoChange();
            var values = new ChannelValues();
            foreach (var ch in m_Touched) if (session.Overrides.TryGetOverride(ch, out float v)) values.Set(ch, v);
            var result = CommitOverridesOperation.Build(session.Document, values, m_Frame);
            // Undo ではプレビューを始める前の仮ポーズに戻すため、いったん戻してから記録を始める
            var previewed = new ChannelValues(session.Overrides.Pending);
            RestoreAll(session);
            using var record = session.Overrides.Record(null, m_Frame);
            session.Overrides.SetPending(previewed);
            if (OperationRunner.Run(session, result)) session.Overrides.RemovePending(result.CommittedChannels);
            Reset();
            return result;
        }

        /// <summary>キーにせず、仮ポーズのまま確定する（後で通常のキー登録でキーにする）。</summary>
        public void Keep(EditSession session = null)
        {
            if (IsActive && session != null)
            {
                var previewed = new ChannelValues(session.Overrides.Pending);
                RestoreAll(session);
                using var record = session.Overrides.Record(null, m_Frame);
                session.Overrides.SetPending(previewed);
            }
            Reset();
        }

        private void RestoreAll(EditSession session)
        {
            foreach (var ch in new List<ChannelId>(m_Touched)) Restore(session, ch);
        }

        private void Restore(EditSession session, ChannelId ch)
        {
            if (m_PreviousOverrides != null && m_PreviousOverrides.TryGetValue(ch, out float prev)) session.Overrides.SetPending(ch, prev);
            else session.Overrides.RemovePending(ch);
            m_Touched.Remove(ch);
        }

        private void Reset()
        {
            IsActive = false;
            m_Base = null;
            m_Other = null;
            m_PreviousOverrides = null;
            m_Touched.Clear();
        }
    }
}
