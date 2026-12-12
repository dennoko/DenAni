using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>
    /// ClipDocument の読み取り専用ビュー。UI、ツール、オペレーション、コンパイラはこのビューだけを使う。
    /// 変更はコマンド（IDocumentMutationContext）経由で行う。
    /// </summary>
    public interface IReadOnlyClipDocument
    {
        /// <summary>編集対象のアセットの GUID（新規で未保存なら空）。</summary>
        string TargetGuid { get; }
        /// <summary>派生元のアセットの GUID（直接編集なら TargetGuid と同じか空）。</summary>
        string OriginGuid { get; }
        /// <summary>クリップ名。</summary>
        string Name { get; }
        float FrameRate { get; }
        /// <summary>長さ（終端フレーム）。</summary>
        int LengthFrames { get; }
        /// <summary>長さ（秒）= LengthFrames / FrameRate。</summary>
        float LengthSeconds { get; }
        ClipSettingsData Settings { get; }
        IReadOnlyList<AnimationEventData> Events { get; }
        IReadOnlyList<IReadOnlyTrack> Tracks { get; }
        /// <summary>トラックから導出したグループ（ID の順）。</summary>
        IReadOnlyList<TrackGroup> Groups { get; }
        IReadOnlyList<RangeMarker> Markers { get; }
        IReadOnlyList<IDocumentExtension> Extensions { get; }
        /// <summary>ObjectReference カーブ（Passthrough）。</summary>
        IReadOnlyList<ObjectReferenceTrack> ObjectReferenceTracks { get; }
        /// <summary>変更のたびに増える世代番号（キャッシュの無効化に使う。シリアライズしない）。</summary>
        long Revision { get; }

        bool TryGetTrack(TrackId id, out IReadOnlyTrack track);
        bool TryGetTrackByChannel(ChannelId channel, out IReadOnlyTrack track);
        bool ContainsChannel(ChannelId channel);
        /// <summary>トラックの位置。無ければ -1。</summary>
        int IndexOfTrack(TrackId id);
        bool TryGetGroup(TrackGroupId id, out TrackGroup group);
        /// <summary>トラックが属するグループ。無ければ null。</summary>
        TrackGroup GetGroupOf(TrackId id);
        IDocumentExtension GetExtension(string typeId);
        T GetExtension<T>() where T : class, IDocumentExtension;
        /// <summary>深いコピー（拡張は CloneDeep）。</summary>
        ClipDocument Clone();
    }
}
