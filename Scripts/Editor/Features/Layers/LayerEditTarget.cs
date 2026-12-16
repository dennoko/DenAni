using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// 編集対象のレイヤー（IM11、P2-LAY-08）。セッションごとに 1 つ。タイムラインとカーブビューは Core の <see cref="EditLayerTargets.Get"/> で取り出し、
    /// <see cref="IEditLayerTarget.ActiveLayerId"/> のトラックを読んで、編集は <see cref="IEditLayerTarget.SetCurve"/> / <see cref="IEditLayerTarget.SetKeys"/> の結果を
    /// 実行する。レイヤーの編集は <see cref="LayerOperations.SetLayerCurve"/> / <see cref="LayerOperations.SetLayerKeys"/>（1 操作 1 Undo、interactionId で連続操作をまとめる）。
    /// ベースレイヤー（ID 0）は、ドキュメントのトラックへの通常のコマンドになる。
    /// 編集対象のレイヤーが削除されたら、自動でベースに戻る。
    /// </summary>
    public sealed class LayerEditTarget : IEditLayerTarget
    {
        private readonly EditSession m_Session;
        private int m_Active;
        private string m_Signature = string.Empty;
        private List<EditLayerInfo> m_Layers = new List<EditLayerInfo>();

        public LayerEditTarget(EditSession session)
        {
            m_Session = session ?? throw new ArgumentNullException(nameof(session));
            session.DocumentChanged += _ => Refresh();
            session.DocumentReplaced += Refresh;
            m_Layers = LayerStatus.BuildInfos(session.Document);
            m_Signature = Signature(m_Layers);
        }

        public int ActiveLayerId => m_Active;
        public bool IsBase => m_Active == EditLayerTargets.BaseLayerId;
        public IReadOnlyList<EditLayerInfo> Layers => m_Layers;
        public event Action Changed;

        private IReadOnlyClipDocument Document => m_Session.Document;

        public void SetActiveLayer(int layerId)
        {
            if (layerId != EditLayerTargets.BaseLayerId && Document.GetExtension<LayerSetExtension>()?.Find(layerId) == null) layerId = EditLayerTargets.BaseLayerId;
            if (layerId == m_Active) return;
            m_Active = layerId;
            Changed?.Invoke();
        }

        public IReadOnlyList<ChannelId> GetChannels()
        {
            var result = new List<ChannelId>();
            if (IsBase)
            {
                foreach (var t in Document.Tracks) result.Add(t.Channel);
            }
            else
            {
                var layer = Document.GetExtension<LayerSetExtension>()?.Find(m_Active);
                if (layer != null) result.AddRange(layer.Channels);
                result.Add(EditLayerTargets.WeightChannel);
            }
            result.Sort();
            return result;
        }

        public bool TryGetCurve(ChannelId channel, out IReadOnlyCurve curve)
        {
            curve = null;
            if (IsBase)
            {
                if (!Document.TryGetTrackByChannel(channel, out var t)) return false;
                curve = t.Curve;
                return true;
            }
            var layer = Document.GetExtension<LayerSetExtension>()?.Find(m_Active);
            if (layer == null) return false;
            if (EditLayerTargets.IsWeightChannel(channel))
            {
                curve = layer.Properties.WeightCurve ?? new Curve();
                return true;
            }
            return layer.TryGetCurve(channel, out curve);
        }

        public OperationResult SetCurve(ChannelId channel, IReadOnlyCurve curve, string interactionId = null)
        {
            if (!IsBase)
            {
                if (EditLayerTargets.IsWeightChannel(channel))
                    return LayerOperations.SetProperties(Document, m_Active, p => p.WithWeightCurve(curve), interactionId);
                return LayerOperations.SetLayerCurve(Document, m_Active, channel, curve, interactionId);
            }
            if (curve == null) return OperationResult.NoChange();
            if (Document.TryGetTrackByChannel(channel, out var track))
            {
                if (track.Locked || track.Passthrough) return OperationResult.Error(LayerOperations.LockedTrackKey);
                var cmd = SetKeysCommand.Create(Document, track.Id, curve.Keys, interactionId);
                return cmd.IsEmpty ? OperationResult.NoChange() : OperationResult.Ok(cmd, new[] { channel });
            }
            var added = new Curve(curve.Keys) { PreWrapMode = curve.PreWrapMode, PostWrapMode = curve.PostWrapMode };
            return OperationResult.Ok(new AddTrackCommand(channel, added), new[] { channel });
        }

        public OperationResult SetMuted(int layerId, bool muted) => LayerOperations.SetMuted(Document, layerId, muted);

        public OperationResult SetSolo(int layerId, bool solo) => LayerOperations.SetSolo(Document, layerId, solo);

        public OperationResult SetWeight(int layerId, float weight, string interactionId = null) =>
            LayerOperations.SetProperties(Document, layerId, p => p.WithWeight(weight), interactionId);

        public float GetWeightAt(int layerId, float time)
        {
            var layer = Document.GetExtension<LayerSetExtension>()?.Find(layerId);
            return layer != null ? layer.Properties.WeightAt(time) : 1f;
        }

        public OperationResult SetKeys(IReadOnlyChannelValues values, float time, string interactionId = null)
        {
            if (!IsBase) return SetLayerKeysWithWeight(values, time, interactionId);
            int frame = FrameMath.TimeToNearestFrame(time, Document.FrameRate);
            return CommitOverridesOperation.Build(Document, values, frame, null, interactionId);
        }

        // ウェイトの仮想チャンネルの値は、レイヤーのウェイトのカーブのキーになる（それ以外はレイヤーのトラックのキー）
        private OperationResult SetLayerKeysWithWeight(IReadOnlyChannelValues values, float time, string interactionId)
        {
            if (values == null || !values.TryGetValue(EditLayerTargets.WeightChannel, out float weight))
                return LayerOperations.SetLayerKeys(Document, m_Active, values, time, interactionId);

            var rest = new ChannelValues();
            foreach (var kv in values) if (!EditLayerTargets.IsWeightChannel(kv.Key)) rest.Set(kv.Key, kv.Value);
            var layer = Document.GetExtension<LayerSetExtension>()?.Find(m_Active);
            if (layer == null) return OperationResult.Error(LayerOperations.NoLayerKey, m_Active);

            var curve = layer.Properties.WeightCurve != null ? layer.Properties.WeightCurve.Clone() : new Curve();
            weight = weight < 0f ? 0f : weight > 1f ? 1f : weight;
            int i = curve.FindKeyIndex(time);
            if (i >= 0) curve.SetKey(curve[i].WithValue(weight));
            else curve.AddKey(new Key(time, weight));
            i = curve.FindKeyIndex(time);
            if (i >= 0) curve.UpdateTangentsAround(i, includeFree: false);
            var weightResult = LayerOperations.SetProperties(Document, m_Active, p => p.WithWeightCurve(curve), interactionId);
            if (rest.Count == 0) return weightResult;

            var layerResult = LayerOperations.SetLayerKeys(Document, m_Active, rest, time, interactionId);
            if (!layerResult.Success) return layerResult;
            if (!weightResult.Success) return weightResult;
            var composite = new CompositeCommand("cmd.layer.setKeys", interactionId);
            if (weightResult.Command != null) composite.Add(weightResult.Command);
            if (layerResult.Command != null) composite.Add(layerResult.Command);
            if (composite.IsEmpty) return OperationResult.NoChange();
            var channels = new List<ChannelId>(layerResult.AffectedChannels) { EditLayerTargets.WeightChannel };
            return OperationResult.Ok(composite, channels);
        }

        private void Refresh()
        {
            var infos = LayerStatus.BuildInfos(Document);
            string sig = Signature(infos);
            bool activeGone = m_Active != EditLayerTargets.BaseLayerId && Document.GetExtension<LayerSetExtension>()?.Find(m_Active) == null;
            if (sig == m_Signature && !activeGone) return;
            m_Signature = sig;
            m_Layers = infos;
            if (activeGone) m_Active = EditLayerTargets.BaseLayerId;
            Changed?.Invoke();
        }

        private static string Signature(List<EditLayerInfo> infos)
        {
            var sb = new StringBuilder();
            foreach (var l in infos)
                sb.Append(l.Id).Append(':').Append(l.Name).Append(':').Append(l.Weight).Append(l.Muted ? 'm' : '-').Append(l.Solo ? 's' : '-')
                    .Append(l.Effective ? 'e' : '-').Append(l.Additive ? 'a' : '-').Append(l.HasWeightCurve ? 'c' : '-').Append(l.TrackCount).Append(';');
            return sb.ToString();
        }
    }

    /// <summary><see cref="LayerEditTarget"/> を Core の <see cref="EditLayerTargets"/> に登録する。</summary>
    [DenAniExtension("features.layerEditTarget", Order = 0)]
    public sealed class LayerEditTargetFactory : IEditLayerTargetFactory
    {
        public IEditLayerTarget Create(EditSession session) => new LayerEditTarget(session);
    }
}
