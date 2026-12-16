using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// ドキュメントを変えず、ビューの状態（上書きバッファ、時刻）だけを変えるコマンド（UI_UX_PLAN.md P-8: 消える操作を Undo で戻す）。
    /// <list type="bullet">
    /// <item><see cref="CommandBus"/> は <see cref="IDocumentCommand.Apply"/> / <see cref="IDocumentCommand.Revert"/> の後に
    ///   <see cref="ApplyView"/> / <see cref="RevertView"/> を呼ぶ（対象は <see cref="CommandBus.Viewport"/>）</item>
    /// <item>ドキュメントは変わらないので <see cref="CommandBus.DocumentChanged"/> は発行しない。履歴（<see cref="History.Changed"/>）だけが変わる</item>
    /// <item><see cref="History.IsDirty"/> はこのコマンドだけを挟んでも Dirty にしない（保存の対象ではないため）</item>
    /// </list>
    /// 実装はドキュメント側の Apply / Revert を何もしないこと。
    /// </summary>
    public interface IViewOnlyCommand : IDocumentCommand
    {
        /// <summary>ビューに適用する。変わったら true。</summary>
        bool ApplyView(ViewportState viewport);

        /// <summary>ビューの変更を取り消す。変わったら true。</summary>
        bool RevertView(ViewportState viewport);
    }

    /// <summary>
    /// 1 回の操作で仮ポーズ（Pending）がどう変わったか。Undo / Redo で仮ポーズを操作の前後の状態に戻すために持つ。
    /// </summary>
    [Serializable]
    public sealed class PendingDelta
    {
        [SerializeField] private List<ChannelId> m_Channels = new List<ChannelId>();
        [SerializeField] private ChannelValues m_Before = new ChannelValues();
        [SerializeField] private ChannelValues m_After = new ChannelValues();
        [SerializeField] private int m_Frame;
        // 操作で動いたピン（同じ添字が同じ関節）。ピンの増減は対象にしない
        [SerializeField] private List<JointPin> m_PinsBefore = new List<JointPin>();
        [SerializeField] private List<JointPin> m_PinsAfter = new List<JointPin>();

        /// <summary>before から after への変化（frame は仮ポーズを作っていたフレーム）。変化が無ければ null。</summary>
        public static PendingDelta Between(IReadOnlyChannelValues before, IReadOnlyChannelValues after, int frame,
            IReadOnlyList<JointPin> pinsBefore = null, PinState pins = null)
        {
            if (before == null) throw new ArgumentNullException(nameof(before));
            if (after == null) throw new ArgumentNullException(nameof(after));
            var delta = new PendingDelta { m_Frame = Math.Max(0, frame) };
            foreach (var kv in before)
            {
                if (after.TryGetValue(kv.Key, out float now) && now.Equals(kv.Value)) continue;
                delta.Add(kv.Key, before, after);
            }
            foreach (var kv in after)
                if (!before.Contains(kv.Key)) delta.Add(kv.Key, before, after);
            if (pinsBefore != null && pins != null)
            {
                foreach (var old in pinsBefore)
                {
                    if (!pins.TryGet(old.Joint, out var now) || now.SameTarget(old)) continue;
                    delta.m_PinsBefore.Add(old);
                    delta.m_PinsAfter.Add(now);
                }
            }
            return delta.IsEmpty ? null : delta;
        }

        public bool IsEmpty => (m_Channels == null || m_Channels.Count == 0) && PinCount == 0;
        private int PinCount => m_PinsBefore?.Count ?? 0;
        /// <summary>仮ポーズを作っていたフレーム。</summary>
        public int Frame => m_Frame;
        public int Count => m_Channels?.Count ?? 0;

        private void Add(ChannelId channel, IReadOnlyChannelValues before, IReadOnlyChannelValues after)
        {
            m_Channels.Add(channel);
            if (before.TryGetValue(channel, out float b)) m_Before.Set(channel, b);
            if (after.TryGetValue(channel, out float a)) m_After.Set(channel, a);
        }

        /// <summary>この変化の後に next の変化が起きたものにまとめる。</summary>
        public void Append(PendingDelta next)
        {
            if (next == null || next.IsEmpty) return;
            var known = new HashSet<ChannelId>(m_Channels);
            foreach (var channel in next.m_Channels)
            {
                if (known.Add(channel))
                {
                    m_Channels.Add(channel);
                    if (next.m_Before.TryGetValue(channel, out float b)) m_Before.Set(channel, b);
                }
                if (next.m_After.TryGetValue(channel, out float a)) m_After.Set(channel, a);
                else m_After.Remove(channel);
            }
            for (int i = 0; i < next.PinCount; i++)
            {
                int known2 = m_PinsBefore.FindIndex(p => p.Joint == next.m_PinsBefore[i].Joint);
                if (known2 >= 0) m_PinsAfter[known2] = next.m_PinsAfter[i];
                else
                {
                    m_PinsBefore.Add(next.m_PinsBefore[i]);
                    m_PinsAfter.Add(next.m_PinsAfter[i]);
                }
            }
        }

        /// <summary>仮ポーズを操作の後（revert なら前）の状態にする。値を戻すときは、仮ポーズを作っていたフレームに移る。</summary>
        public bool Apply(ViewportState viewport, bool revert)
        {
            if (viewport == null || IsEmpty) return false;
            var target = revert ? m_Before : m_After;
            var set = new List<KeyValuePair<ChannelId, float>>();
            var remove = new List<ChannelId>();
            foreach (var channel in m_Channels)
            {
                if (target.TryGetValue(channel, out float v)) set.Add(new KeyValuePair<ChannelId, float>(channel, v));
                else remove.Add(channel);
            }
            if (set.Count > 0) viewport.Time.SetFrame(m_Frame);
            using (viewport.Overrides.BeginBatch())
            {
                viewport.Overrides.RemovePending(remove);
                viewport.Overrides.SetPending(set);
            }
            var pinTargets = revert ? m_PinsBefore : m_PinsAfter;
            for (int i = 0; i < PinCount; i++)
                if (viewport.Pins.IsPinned(pinTargets[i].Joint)) viewport.Pins.Set(pinTargets[i]);
            return true;
        }

        public long EstimatedBytes => Count * 48L + PinCount * 80L;
    }

    /// <summary>キー登録を伴わない仮ポーズの編集（オートキー OFF の操作など）を 1 つの Undo 単位にする。</summary>
    [Serializable]
    public sealed class EditPendingCommand : DocumentCommandBase, IViewOnlyCommand
    {
        public const string DefaultLabelKey = "cmd.editPending";

        [SerializeField] private PendingDelta m_Delta;

        public EditPendingCommand(PendingDelta delta, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, null)
        {
            m_Delta = delta ?? throw new ArgumentNullException(nameof(delta));
        }

        public PendingDelta Delta => m_Delta;

        public override void Apply(IDocumentMutationContext ctx) { }
        public override void Revert(IDocumentMutationContext ctx) { }
        public bool ApplyView(ViewportState viewport) => m_Delta != null && m_Delta.Apply(viewport, false);
        public bool RevertView(ViewportState viewport) => m_Delta != null && m_Delta.Apply(viewport, true);
        public override long EstimatedBytes => 64 + (m_Delta?.EstimatedBytes ?? 0);
    }

    /// <summary>
    /// 仮ポーズ（Pending）の破棄（P1-POSE-03、UI_UX_PLAN.md §4.4、C-15）。破棄した値と、そのときのフレームを持つ。
    /// <list type="bullet">
    /// <item>Apply: 持っているチャンネルを Pending から消す</item>
    /// <item>Revert: フレームを破棄したときのフレームに戻し（restoreFrame のとき）、Pending に値を戻す</item>
    /// </list>
    /// </summary>
    [Serializable]
    public sealed class DiscardPendingCommand : DocumentCommandBase, IViewOnlyCommand
    {
        public const string DefaultLabelKey = "cmd.discardPending";

        [SerializeField] private ChannelValues m_Values = new ChannelValues();
        [SerializeField] private int m_Frame;
        [SerializeField] private bool m_RestoreFrame = true;

        /// <summary>values を破棄するコマンド。frame は仮ポーズを作っていたフレーム（Undo で戻る先）。</summary>
        public DiscardPendingCommand(IEnumerable<KeyValuePair<ChannelId, float>> values, int frame, bool restoreFrame = true, string labelKey = DefaultLabelKey)
            : base(labelKey, null)
        {
            m_Values = values != null ? new ChannelValues(values) : new ChannelValues();
            m_Frame = Math.Max(0, frame);
            m_RestoreFrame = restoreFrame;
        }

        /// <summary>今の Pending を破棄するコマンド。frame を省略すると今のフレーム。</summary>
        public static DiscardPendingCommand Capture(ViewportState viewport, int? frame = null)
        {
            if (viewport == null) throw new ArgumentNullException(nameof(viewport));
            return new DiscardPendingCommand(viewport.Overrides.Pending, frame ?? viewport.Time.CurrentFrame);
        }

        /// <summary>破棄する（した）値。</summary>
        public IReadOnlyChannelValues Values => m_Values ?? (m_Values = new ChannelValues());
        /// <summary>仮ポーズを作っていたフレーム。</summary>
        public int Frame => m_Frame;
        /// <summary>Undo でフレームを戻すか。</summary>
        public bool RestoreFrame => m_RestoreFrame;
        public bool IsEmpty => Values.Count == 0;

        public override void Apply(IDocumentMutationContext ctx) { }
        public override void Revert(IDocumentMutationContext ctx) { }

        public bool ApplyView(ViewportState viewport)
        {
            if (viewport == null || IsEmpty) return false;
            if (m_Values == null) m_Values = new ChannelValues();
            return viewport.Overrides.RemovePending(new List<ChannelId>(m_Values.Channels)) > 0;
        }

        public bool RevertView(ViewportState viewport)
        {
            if (viewport == null || IsEmpty) return false;
            if (m_RestoreFrame) viewport.Time.SetFrame(m_Frame);
            viewport.Overrides.SetPending(Values);
            return true;
        }

        public override long EstimatedBytes => 64 + Values.Count * 24L;
    }
}
