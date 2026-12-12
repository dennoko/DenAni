using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>レイヤーのコマンドの共通処理。</summary>
    internal static class LayerCommandUtil
    {
        /// <summary>拡張を変更用に取得する（無ければ作る）。</summary>
        public static LayerSetExtension GetOrCreate(IDocumentMutationContext ctx)
        {
            var ext = ctx.GetExtension<LayerSetExtension>();
            if (ext != null) return ext;
            ctx.SetExtension(LayerSetExtension.TypeIdValue, new LayerSetExtension());
            return ctx.GetExtension<LayerSetExtension>();
        }

        /// <summary>すべてのレイヤーのチャンネル（ソロやウェイトの変更は、ほかのレイヤーのチャンネルの結果も変えうる）を記録する。</summary>
        public static void MarkAll(IDocumentMutationContext ctx, LayerSetExtension ext, AnimationLayer extra = null)
        {
            var set = new HashSet<ChannelId>();
            ext?.CollectChannels(set);
            if (extra != null) foreach (var ch in extra.Channels) set.Add(ch);
            ctx.MarkChannelsChanged(set);
        }

        public static AnimationLayer Require(LayerSetExtension ext, int layerId)
        {
            var layer = ext?.Find(layerId);
            if (layer == null) throw new InvalidOperationException($"Layer {layerId} not found.");
            return layer;
        }
    }

    /// <summary>
    /// レイヤーの追加・削除・並べ替えのコマンド。from / to は位置（-1 は「無い」）。
    /// 追加（from = -1）と削除（to = -1）はレイヤーの複製を持つ。拡張が無いときの追加は拡張を作り、取り消しで消す。
    /// </summary>
    [Serializable]
    public sealed class LayerStructureCommand : DocumentCommandBase
    {
        public const string AddLabelKey = "cmd.layer.add";
        public const string RemoveLabelKey = "cmd.layer.remove";
        public const string MoveLabelKey = "cmd.layer.move";

        [SerializeField] private int m_FromIndex = -1;
        [SerializeField] private int m_ToIndex = -1;
        [SerializeField] private AnimationLayer m_Layer;
        [SerializeField] private bool m_CreatesExtension;

        private LayerStructureCommand(string labelKey, int from, int to, AnimationLayer layer, bool createsExtension)
            : base(labelKey, null)
        {
            m_FromIndex = from;
            m_ToIndex = to;
            m_Layer = layer?.Clone();
            m_CreatesExtension = createsExtension;
        }

        /// <summary>レイヤーを index（-1 なら最上段）に追加するコマンド。layer.Id は既存と重ならないこと。</summary>
        public static LayerStructureCommand Add(IReadOnlyClipDocument document, AnimationLayer layer, int index = -1)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            var ext = document.GetExtension<LayerSetExtension>();
            if (ext?.Find(layer.Id) != null) throw new ArgumentException($"Layer id {layer.Id} already exists.", nameof(layer));
            int count = ext?.Count ?? 0;
            if (index < 0 || index > count) index = count;
            return new LayerStructureCommand(AddLabelKey, -1, index, layer, ext == null);
        }

        /// <summary>レイヤーを削除するコマンド。無ければ null。</summary>
        public static LayerStructureCommand Remove(IReadOnlyClipDocument document, int layerId)
        {
            var ext = document?.GetExtension<LayerSetExtension>();
            int index = ext?.IndexOf(layerId) ?? -1;
            if (index < 0) return null;
            return new LayerStructureCommand(RemoveLabelKey, index, -1, ext.Layers[index], false);
        }

        /// <summary>レイヤーを newIndex へ移すコマンド。無い、または位置が変わらなければ null。</summary>
        public static LayerStructureCommand Move(IReadOnlyClipDocument document, int layerId, int newIndex)
        {
            var ext = document?.GetExtension<LayerSetExtension>();
            int index = ext?.IndexOf(layerId) ?? -1;
            if (index < 0) return null;
            newIndex = Math.Max(0, Math.Min(ext.Count - 1, newIndex));
            if (newIndex == index) return null;
            return new LayerStructureCommand(MoveLabelKey, index, newIndex, null, false);
        }

        public int FromIndex => m_FromIndex;
        public int ToIndex => m_ToIndex;

        public override void Apply(IDocumentMutationContext ctx) => Transfer(ctx, m_FromIndex, m_ToIndex, false);

        public override void Revert(IDocumentMutationContext ctx) => Transfer(ctx, m_ToIndex, m_FromIndex, true);

        private void Transfer(IDocumentMutationContext ctx, int from, int to, bool reverting)
        {
            var ext = LayerCommandUtil.GetOrCreate(ctx);
            var before = new HashSet<ChannelId>();
            ext.CollectChannels(before);
            AnimationLayer layer;
            if (from >= 0) layer = ext.RemoveAt(from);
            else
            {
                if (m_Layer == null) throw new InvalidOperationException("LayerStructureCommand has no layer data.");
                layer = m_Layer.Clone();
            }
            if (to >= 0) ext.Insert(to, layer);
            ext.CollectChannels(before);
            foreach (var ch in layer.Channels) before.Add(ch);
            ctx.MarkChannelsChanged(before);
            if (reverting && m_CreatesExtension && ext.Count == 0) ctx.SetExtension(LayerSetExtension.TypeIdValue, null);
        }

        public override long EstimatedBytes
        {
            get
            {
                long bytes = 128;
                if (m_Layer != null) foreach (var t in m_Layer.Tracks) bytes += 64 + (long)t.Curve.Count * Key.EstimatedSize;
                return bytes;
            }
        }
    }

    /// <summary>レイヤーの設定（名前、モード、ウェイト、ミュート、ソロ、マスク、Additive の参照時刻）を置き換えるコマンド。</summary>
    [Serializable]
    public sealed class LayerPropertiesCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.layer.properties";

        [SerializeField] private int m_LayerId;
        [SerializeField] private LayerProperties m_Before;
        [SerializeField] private LayerProperties m_After;

        public LayerPropertiesCommand(int layerId, LayerProperties before, LayerProperties after, string interactionId = null, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
            m_LayerId = layerId;
            m_Before = (before ?? throw new ArgumentNullException(nameof(before))).Clone();
            m_After = (after ?? throw new ArgumentNullException(nameof(after))).Clone();
        }

        /// <summary>ドキュメントの現在の設定から after へのコマンドを作る。レイヤーが無いか、変わらなければ null。</summary>
        public static LayerPropertiesCommand Create(IReadOnlyClipDocument document, int layerId, LayerProperties after, string interactionId = null, string labelKey = DefaultLabelKey)
        {
            var layer = document?.GetExtension<LayerSetExtension>()?.Find(layerId);
            if (layer == null || after == null || layer.Properties.ContentEquals(after)) return null;
            return new LayerPropertiesCommand(layerId, layer.Properties, after, interactionId, labelKey);
        }

        public int LayerId => m_LayerId;
        public LayerProperties Before => m_Before;
        public LayerProperties After => m_After;

        public override void Apply(IDocumentMutationContext ctx) => Set(ctx, m_After);
        public override void Revert(IDocumentMutationContext ctx) => Set(ctx, m_Before);

        private void Set(IDocumentMutationContext ctx, LayerProperties value)
        {
            var ext = ctx.GetExtension<LayerSetExtension>();
            var layer = LayerCommandUtil.Require(ext, m_LayerId);
            layer.SetProperties(value);
            LayerCommandUtil.MarkAll(ctx, ext);
        }

        protected override bool TryMergeCore(DocumentCommandBase next) => TryMergeAsChild(next);

        protected override bool TryMergeAsChild(DocumentCommandBase next)
        {
            if (!(next is LayerPropertiesCommand other) || other.m_LayerId != m_LayerId) return false;
            m_After = other.m_After.Clone();
            return true;
        }

        public override long EstimatedBytes => 256;
    }

    /// <summary>レイヤーの 1 チャンネルのキーを置き換えるコマンド（before / after が null なら「カーブが無い」）。</summary>
    [Serializable]
    public sealed class LayerTrackKeysCommand : DocumentCommandBase
    {
        public const string DefaultLabelKey = "cmd.layer.setKeys";

        [SerializeField] private int m_LayerId;
        [SerializeField] private ChannelId m_Channel;
        [SerializeField] private bool m_HasBefore;
        [SerializeField] private Curve m_Before;
        [SerializeField] private bool m_HasAfter;
        [SerializeField] private Curve m_After;

        public LayerTrackKeysCommand(int layerId, ChannelId channel, IReadOnlyCurve before, IReadOnlyCurve after, string interactionId = null, string labelKey = DefaultLabelKey)
            : base(labelKey ?? DefaultLabelKey, interactionId)
        {
            if (!channel.IsValid) throw new ArgumentException("Invalid channel.", nameof(channel));
            m_LayerId = layerId;
            m_Channel = channel;
            m_HasBefore = before != null;
            m_Before = before?.Clone() ?? new Curve();
            m_HasAfter = after != null;
            m_After = after?.Clone() ?? new Curve();
        }

        /// <summary>ドキュメントの現在のカーブから after（null なら削除）へのコマンドを作る。レイヤーが無ければ null。</summary>
        public static LayerTrackKeysCommand Create(IReadOnlyClipDocument document, int layerId, ChannelId channel, IReadOnlyCurve after, string interactionId = null)
        {
            var layer = document?.GetExtension<LayerSetExtension>()?.Find(layerId);
            if (layer == null) return null;
            layer.TryGetCurve(channel, out var before);
            if (before == null && after == null) return null;
            if (before != null && after != null && before.ContentEquals(after)) return null;
            return new LayerTrackKeysCommand(layerId, channel, before, after, interactionId);
        }

        public int LayerId => m_LayerId;
        public ChannelId Channel => m_Channel;

        public override void Apply(IDocumentMutationContext ctx) => Set(ctx, m_HasAfter ? m_After : null);
        public override void Revert(IDocumentMutationContext ctx) => Set(ctx, m_HasBefore ? m_Before : null);

        private void Set(IDocumentMutationContext ctx, Curve curve)
        {
            var ext = ctx.GetExtension<LayerSetExtension>();
            var layer = LayerCommandUtil.Require(ext, m_LayerId);
            layer.SetCurve(m_Channel, curve?.Clone());
            ctx.MarkChannelsChanged(new[] { m_Channel });
        }

        protected override bool TryMergeCore(DocumentCommandBase next) => TryMergeAsChild(next);

        protected override bool TryMergeAsChild(DocumentCommandBase next)
        {
            if (!(next is LayerTrackKeysCommand other) || other.m_LayerId != m_LayerId || other.m_Channel != m_Channel) return false;
            m_HasAfter = other.m_HasAfter;
            m_After = other.m_After.Clone();
            return true;
        }

        public override long EstimatedBytes => 128 + ((long)m_Before.Count + m_After.Count) * Key.EstimatedSize;
    }
}
