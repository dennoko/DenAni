using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// コマンドの基底クラス（任意）。ラベル、操作 ID（マージ用）、ビューのヒントを持つ。
    /// 拡張のコマンド（LayerEditCommand など）もこれを継承するとよい。
    /// </summary>
    [Serializable]
    public abstract class DocumentCommandBase : IDocumentCommand
    {
        [SerializeField] private string m_LabelKey;
        [SerializeField] private string m_InteractionId;
        [SerializeField] private ViewHint m_AfterApply;
        [SerializeField] private ViewHint m_AfterRevert;

        protected DocumentCommandBase(string labelKey, string interactionId)
        {
            m_LabelKey = labelKey ?? string.Empty;
            m_InteractionId = interactionId ?? string.Empty;
        }

        public string LabelKey => m_LabelKey ?? string.Empty;

        /// <summary>
        /// 連続操作（ドラッグなど）の ID。空でない同じ ID を持つ連続したコマンドは、履歴で 1 件にまとめられる。
        /// </summary>
        public string InteractionId => m_InteractionId ?? string.Empty;

        public ViewHint AfterApply => m_AfterApply;
        public ViewHint AfterRevert => m_AfterRevert;

        /// <summary>ビューのヒントを設定する（自分を返す）。</summary>
        public DocumentCommandBase WithHints(ViewHint afterApply, ViewHint afterRevert)
        {
            m_AfterApply = afterApply;
            m_AfterRevert = afterRevert;
            return this;
        }

        public abstract void Apply(IDocumentMutationContext ctx);
        public abstract void Revert(IDocumentMutationContext ctx);
        public abstract long EstimatedBytes { get; }

        /// <summary>同じ空でない操作 ID を持つときだけ <see cref="TryMergeCore"/> でまとめる。</summary>
        public bool TryMerge(IDocumentCommand next)
        {
            if (!(next is DocumentCommandBase other) || !HasSameInteraction(other)) return false;
            if (!TryMergeCore(other)) return false;
            TakeAfterApplyFrom(other);
            AttachPending(other.PendingChange);
            return true;
        }

        // このコマンドと一緒に変わった仮ポーズ（キー登録で消えた値など）。無ければ null か空
        [SerializeField] private PendingDelta m_PendingChange;

        /// <summary>このコマンドと一緒に変わった仮ポーズ（無ければ null）。Undo / Redo で一緒に戻す。</summary>
        public PendingDelta PendingChange => m_PendingChange != null && !m_PendingChange.IsEmpty ? m_PendingChange : null;

        /// <summary>このコマンドと一緒に起きた仮ポーズの変化を覚える（すでにあれば後ろにまとめる）。</summary>
        internal void AttachPending(PendingDelta delta)
        {
            if (delta == null || delta.IsEmpty) return;
            if (PendingChange == null) m_PendingChange = delta;
            else m_PendingChange.Append(delta);
        }

        /// <summary>
        /// next をこのコマンドにまとめる（操作 ID の検査は済んでいる）。まとめられないときは自分を変更せずに false を返す。
        /// 既定ではまとめない。
        /// </summary>
        protected virtual bool TryMergeCore(DocumentCommandBase next) => false;

        /// <summary>
        /// CompositeCommand の子として、操作 ID に関係なく next をまとめる（後の状態を絶対値で持つコマンドだけが実装する）。
        /// 既定ではまとめない。
        /// </summary>
        protected internal virtual bool TryMergeAsChild(DocumentCommandBase next) => false;

        /// <summary>next と同じ空でない操作 ID を持つか。</summary>
        protected bool HasSameInteraction(DocumentCommandBase next) =>
            next != null && !string.IsNullOrEmpty(InteractionId) && string.Equals(InteractionId, next.InteractionId, StringComparison.Ordinal);

        /// <summary>マージしたときに、後のコマンドの AfterApply を引き継ぐ。</summary>
        protected void TakeAfterApplyFrom(DocumentCommandBase next)
        {
            if (next?.m_AfterApply != null) m_AfterApply = next.m_AfterApply;
        }

        public override string ToString() => $"{GetType().Name}({LabelKey})";
    }
}
