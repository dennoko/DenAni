using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    // IM11: 「どのレイヤーを編集しているか」の状態と、そのレイヤーのトラックの読み書き。
    // レイヤーの実体（LayerSetExtension）は Features にあるので、UI（タイムライン、カーブビュー）が使えるように、ここに小さな契約を置く。
    // Features が IEditLayerTargetFactory を実装し、UI は EditLayerTargets.Get(session) で取り出す。

    /// <summary>レイヤー 1 つの表示用の情報。</summary>
    public sealed class EditLayerInfo
    {
        public EditLayerInfo(int id, string name, float weight, bool muted, bool solo, bool effective, bool additive, int trackCount, bool hasWeightCurve = false)
        {
            Id = id;
            Name = name ?? string.Empty;
            Weight = weight;
            Muted = muted;
            Solo = solo;
            Effective = effective;
            Additive = additive;
            TrackCount = trackCount;
            HasWeightCurve = hasWeightCurve;
        }

        /// <summary>レイヤーの ID（1 以上）。</summary>
        public int Id { get; }
        public string Name { get; }
        public float Weight { get; }
        public bool Muted { get; }
        public bool Solo { get; }
        /// <summary>今の合成に寄与しているか（ミュート、ウェイト 0、ソロの外では false）。</summary>
        public bool Effective { get; }
        public bool Additive { get; }
        public int TrackCount { get; }
        /// <summary>時間で変わるウェイトのカーブを持つか（<see cref="Weight"/> は固定値のときの値）。</summary>
        public bool HasWeightCurve { get; }
    }

    /// <summary>
    /// 編集対象のレイヤー。<see cref="BaseLayerId"/>（0）はベースレイヤー（ドキュメントのトラックそのもの）。
    /// タイムラインとカーブビューは、<see cref="ActiveLayerId"/> のトラックを <see cref="GetChannels"/> / <see cref="TryGetCurve"/> で読み、
    /// 編集は <see cref="SetCurve"/> / <see cref="SetKeys"/> の結果の <see cref="OperationResult"/> を OperationRunner で実行する（1 操作 1 Undo）。
    /// </summary>
    public interface IEditLayerTarget
    {
        /// <summary>ベースレイヤーの ID。</summary>
        int ActiveLayerId { get; }
        /// <summary>ベースレイヤーを編集しているか。</summary>
        bool IsBase { get; }
        /// <summary>レイヤーの一覧（下の段から。ベースは含まない）。</summary>
        IReadOnlyList<EditLayerInfo> Layers { get; }
        /// <summary>編集対象のレイヤーか、レイヤーの一覧が変わったとき。</summary>
        event Action Changed;
        /// <summary>編集対象を切り替える（0 でベース。存在しない ID もベース）。</summary>
        void SetActiveLayer(int layerId);
        /// <summary>編集対象のレイヤーのチャンネル（チャンネルの順）。</summary>
        IReadOnlyList<ChannelId> GetChannels();
        /// <summary>編集対象のレイヤーのカーブ。</summary>
        bool TryGetCurve(ChannelId channel, out IReadOnlyCurve curve);
        /// <summary>編集対象のレイヤーの 1 チャンネルのカーブを置き換える。interactionId が同じ連続操作は 1 つの Undo にまとまる。</summary>
        OperationResult SetCurve(ChannelId channel, IReadOnlyCurve curve, string interactionId = null);
        /// <summary>レイヤーのミュートを切り替える（結果を OperationRunner で実行する。1 回の Undo）。</summary>
        OperationResult SetMuted(int layerId, bool muted);
        /// <summary>レイヤーのソロを切り替える。</summary>
        OperationResult SetSolo(int layerId, bool solo);
        /// <summary>レイヤーの固定のウェイトを設定する（0..1）。interactionId が同じ連続操作（スライダー）は 1 つの Undo にまとまる。</summary>
        OperationResult SetWeight(int layerId, float weight, string interactionId = null);
        /// <summary>現在のウェイト（ウェイトのカーブがあれば time での値）。レイヤーが無ければ 1。</summary>
        float GetWeightAt(int layerId, float time);
        /// <summary>編集対象のレイヤーの time に values のキーを打つ（同じ時刻のキーは値を置き換える）。</summary>
        OperationResult SetKeys(IReadOnlyChannelValues values, float time, string interactionId = null);
    }

    /// <summary><see cref="IEditLayerTarget"/> を作る（拡張ポイント。Features が実装する）。</summary>
    public interface IEditLayerTargetFactory
    {
        IEditLayerTarget Create(EditSession session);
    }

    /// <summary>セッションごとの <see cref="IEditLayerTarget"/> の入口。</summary>
    public static class EditLayerTargets
    {
        public const int BaseLayerId = 0;

        /// <summary>
        /// ウェイトのカーブを表す仮想のチャンネル。ベース以外のレイヤーを編集しているとき、<see cref="IEditLayerTarget.GetChannels"/> と
        /// <see cref="IEditLayerTarget.TryGetCurve"/> に出て、<see cref="IEditLayerTarget.SetCurve"/> で置き換えるとレイヤーのウェイトのカーブになる
        /// （キーを全部消すと固定のウェイトに戻る）。値は 0..1。
        /// </summary>
        public static readonly ChannelId WeightChannel = ChannelId.ForBinding(string.Empty, "DenAni.LayerWeight", "weight");

        /// <summary>ウェイトのカーブのチャンネルか。</summary>
        public static bool IsWeightChannel(ChannelId channel) => channel == WeightChannel;

        private static readonly ConditionalWeakTable<EditSession, IEditLayerTarget> s_Targets = new ConditionalWeakTable<EditSession, IEditLayerTarget>();

        /// <summary>セッションの編集対象のレイヤー（実装が無ければ null）。同じセッションには同じインスタンスを返す。</summary>
        public static IEditLayerTarget Get(EditSession session)
        {
            if (session == null) return null;
            if (s_Targets.TryGetValue(session, out var existing)) return existing;
            foreach (var factory in ExtensionRegistry.GetAll<IEditLayerTargetFactory>())
            {
                var target = factory.Create(session);
                if (target == null) continue;
                s_Targets.Add(session, target);
                return target;
            }
            return null;
        }
    }
}
