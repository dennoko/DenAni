using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// 複数のコマンドを 1 つの Undo 単位にまとめる。適用は順に、取り消しは逆順に行う。
    /// 同じ操作 ID の CompositeCommand が続いたら、子ごとにマージを試み、まとめられない子は末尾に加える
    /// （標準コマンドはすべて「後の状態」を絶対値で持つので、この合成は正しい）。
    /// </summary>
    [Serializable]
    public sealed class CompositeCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.composite";

        [SerializeReference] private List<IDocumentCommand> m_Children = new List<IDocumentCommand>();

        public CompositeCommand(string labelKey = DefaultLabelKey, string interactionId = null, IEnumerable<IDocumentCommand> children = null)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
            if (children != null) foreach (var c in children) Add(c);
        }

        public IReadOnlyList<IDocumentCommand> Children => m_Children;
        public bool IsEmpty => m_Children.Count == 0;

        /// <summary>子を加える（自分を返す）。</summary>
        public CompositeCommand Add(IDocumentCommand child)
        {
            if (child == null) throw new ArgumentNullException(nameof(child));
            if (ReferenceEquals(child, this)) throw new ArgumentException("A composite cannot contain itself.", nameof(child));
            m_Children.Add(child);
            return this;
        }

        public override void Apply(IDocumentMutationContext ctx)
        {
            foreach (var c in m_Children) c.Apply(ctx);
        }

        public override void Revert(IDocumentMutationContext ctx)
        {
            for (int i = m_Children.Count - 1; i >= 0; i--) m_Children[i].Revert(ctx);
        }

        protected override bool TryMergeCore(DocumentCommandBase next)
        {
            if (!(next is CompositeCommand other)) return false;
            foreach (var oc in other.m_Children)
            {
                bool merged = false;
                if (oc is DocumentCommandBase ob)
                {
                    for (int i = m_Children.Count - 1; i >= 0 && !merged; i--)
                        merged = m_Children[i] is DocumentCommandBase mine && mine.GetType() == ob.GetType() && mine.TryMergeAsChild(ob);
                }
                if (!merged) m_Children.Add(oc);
            }
            return true;
        }

        public override long EstimatedBytes
        {
            get
            {
                long sum = 64;
                foreach (var c in m_Children) sum += c.EstimatedBytes;
                return sum;
            }
        }
    }
}
