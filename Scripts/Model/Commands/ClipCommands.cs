using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>クリップの長さ（終端フレーム）を変えるコマンド。キーは変えない（短くするときの確認と削除はオペレーション側で行う）。</summary>
    [Serializable]
    public sealed class SetLengthCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setLength";

        [SerializeField] private int m_Before;
        [SerializeField] private int m_After;

        public SetLengthCommand(int before, int after, string interactionId = null, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
            if (before < 0) throw new ArgumentOutOfRangeException(nameof(before));
            if (after < 0) throw new ArgumentOutOfRangeException(nameof(after));
            m_Before = before;
            m_After = after;
        }

        /// <summary>ドキュメントの現在の長さから after へのコマンドを作る。</summary>
        public static SetLengthCommand Create(IReadOnlyClipDocument document, int after, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new SetLengthCommand(document.LengthFrames, after, interactionId);
        }

        public int Before => m_Before;
        public int After => m_After;

        public override void Apply(IDocumentMutationContext ctx) => ctx.SetLength(m_After);
        public override void Revert(IDocumentMutationContext ctx) => ctx.SetLength(m_Before);

        protected override bool TryMergeCore(DocumentCommandBase next) => TryMergeAsChild(next);

        protected internal override bool TryMergeAsChild(DocumentCommandBase next)
        {
            if (!(next is SetLengthCommand other)) return false;
            m_After = other.m_After;
            return true;
        }

        public override long EstimatedBytes => 64;
    }

    /// <summary>範囲マーカーの一覧を置き換えるコマンド。</summary>
    [Serializable]
    public sealed class SetMarkersCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setMarkers";

        [SerializeField] private List<RangeMarker> m_Before = new List<RangeMarker>();
        [SerializeField] private List<RangeMarker> m_After = new List<RangeMarker>();

        public SetMarkersCommand(IEnumerable<RangeMarker> before, IEnumerable<RangeMarker> after, string interactionId = null, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
            if (before != null) m_Before.AddRange(before);
            if (after != null) m_After.AddRange(after);
        }

        /// <summary>ドキュメントの現在のマーカーから after へのコマンドを作る。</summary>
        public static SetMarkersCommand Create(IReadOnlyClipDocument document, IEnumerable<RangeMarker> after, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new SetMarkersCommand(document.Markers, after, interactionId);
        }

        /// <summary>マーカーを 1 つ加えるコマンドを作る。</summary>
        public static SetMarkersCommand AddMarker(IReadOnlyClipDocument document, RangeMarker marker)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            var after = new List<RangeMarker>(document.Markers) { marker };
            return new SetMarkersCommand(document.Markers, after, null, "cmd.addMarker");
        }

        /// <summary>ID のマーカーを除くコマンドを作る。</summary>
        public static SetMarkersCommand RemoveMarker(IReadOnlyClipDocument document, string markerId)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var after = new List<RangeMarker>();
            foreach (var m in document.Markers) if (m.Id != markerId) after.Add(m);
            return new SetMarkersCommand(document.Markers, after, null, "cmd.removeMarker");
        }

        public IReadOnlyList<RangeMarker> Before => m_Before;
        public IReadOnlyList<RangeMarker> After => m_After;

        public override void Apply(IDocumentMutationContext ctx) => ctx.SetMarkers(m_After);
        public override void Revert(IDocumentMutationContext ctx) => ctx.SetMarkers(m_Before);

        protected override bool TryMergeCore(DocumentCommandBase next) => TryMergeAsChild(next);

        protected internal override bool TryMergeAsChild(DocumentCommandBase next)
        {
            if (!(next is SetMarkersCommand other)) return false;
            m_After = new List<RangeMarker>(other.m_After);
            return true;
        }

        public override long EstimatedBytes => 64 + (m_Before.Count + m_After.Count) * 96L;
    }

    /// <summary>アニメーションイベントの一覧を置き換えるコマンド。</summary>
    [Serializable]
    public sealed class SetEventsCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setEvents";

        [SerializeField] private List<AnimationEventData> m_Before = new List<AnimationEventData>();
        [SerializeField] private List<AnimationEventData> m_After = new List<AnimationEventData>();

        public SetEventsCommand(IEnumerable<AnimationEventData> before, IEnumerable<AnimationEventData> after, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, null)
        {
            if (before != null) m_Before.AddRange(before);
            if (after != null) m_After.AddRange(after);
        }

        public static SetEventsCommand Create(IReadOnlyClipDocument document, IEnumerable<AnimationEventData> after)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new SetEventsCommand(document.Events, after);
        }

        public override void Apply(IDocumentMutationContext ctx) => ctx.SetEvents(m_After);
        public override void Revert(IDocumentMutationContext ctx) => ctx.SetEvents(m_Before);
        public override long EstimatedBytes => 64 + (m_Before.Count + m_After.Count) * 96L;
    }

    /// <summary>クリップの設定を置き換えるコマンド。</summary>
    [Serializable]
    public sealed class SetClipSettingsCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setClipSettings";

        [SerializeField] private ClipSettingsData m_Before;
        [SerializeField] private ClipSettingsData m_After;

        public SetClipSettingsCommand(ClipSettingsData before, ClipSettingsData after, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, null)
        {
            m_Before = before;
            m_After = after;
        }

        public static SetClipSettingsCommand Create(IReadOnlyClipDocument document, ClipSettingsData after)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new SetClipSettingsCommand(document.Settings, after);
        }

        public override void Apply(IDocumentMutationContext ctx) => ctx.SetSettings(m_After);
        public override void Revert(IDocumentMutationContext ctx) => ctx.SetSettings(m_Before);
        public override long EstimatedBytes => 160;
    }

    /// <summary>
    /// 拡張データ全体を前後の状態で置き換えるコマンド（小さな拡張向け。null は「無い」）。
    /// 大きな拡張は、拡張側で専用の差分コマンドを用意すること。
    /// </summary>
    [Serializable]
    public sealed class SetExtensionCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.setExtension";

        [SerializeField] private string m_TypeId;
        [SerializeReference] private IDocumentExtension m_Before;
        [SerializeReference] private IDocumentExtension m_After;

        /// <summary>typeId の拡張を before から after へ置き換える（どちらもコピーして保持する）。</summary>
        public SetExtensionCommand(string typeId, IDocumentExtension before, IDocumentExtension after, string interactionId = null, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
            if (string.IsNullOrEmpty(typeId)) throw new ArgumentException("typeId must not be empty.", nameof(typeId));
            m_TypeId = typeId;
            m_Before = before?.CloneDeep();
            m_After = after?.CloneDeep();
        }

        /// <summary>ドキュメントの現在の状態から after へのコマンドを作る。</summary>
        public static SetExtensionCommand Create(IReadOnlyClipDocument document, string typeId, IDocumentExtension after, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new SetExtensionCommand(typeId, document.GetExtension(typeId), after, interactionId);
        }

        public string TypeId => m_TypeId;

        public override void Apply(IDocumentMutationContext ctx) => ctx.SetExtension(m_TypeId, m_After);
        public override void Revert(IDocumentMutationContext ctx) => ctx.SetExtension(m_TypeId, m_Before);

        protected override bool TryMergeCore(DocumentCommandBase next) => TryMergeAsChild(next);

        protected internal override bool TryMergeAsChild(DocumentCommandBase next)
        {
            if (!(next is SetExtensionCommand other) || other.m_TypeId != m_TypeId) return false;
            m_After = other.m_After?.CloneDeep();
            return true;
        }

        public override long EstimatedBytes =>
            128 + 2L * ((m_Before?.ToJson()?.Length ?? 0) + (m_After?.ToJson()?.Length ?? 0));
    }
}
