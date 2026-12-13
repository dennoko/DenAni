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
