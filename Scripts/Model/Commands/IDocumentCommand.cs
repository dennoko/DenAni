using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>
    /// ドキュメントを変更するコマンド。計算済みの差分（前後の状態）だけを持ち、適用と取り消しだけを行う。
    /// アバターや選択の状態は参照しない。履歴に [SerializeReference] で保持されるので、[Serializable] にすること。
    /// 型の名前・名前空間・アセンブリを変えるときは [MovedFrom] を付ける。
    /// </summary>
    public interface IDocumentCommand
    {
        /// <summary>表示名のローカライズキー（例: "cmd.setKeys"）。</summary>
        string LabelKey { get; }

        /// <summary>変更を適用する。Apply → Revert → Apply が同じ結果になること。</summary>
        void Apply(IDocumentMutationContext ctx);

        /// <summary>変更を取り消す。</summary>
        void Revert(IDocumentMutationContext ctx);

        /// <summary>
        /// 直後のコマンド next をこのコマンドにまとめられるなら、まとめて true を返す（同じ操作 ID の連続操作）。
        /// まとめられないときは自分を変更せずに false を返すこと。
        /// </summary>
        bool TryMerge(IDocumentCommand next);

        /// <summary>履歴の上限の判定に使うメモリの見積もり（バイト）。</summary>
        long EstimatedBytes { get; }

        /// <summary>適用後の UI へのヒント（任意。null 可）。</summary>
        ViewHint AfterApply { get; }

        /// <summary>取り消し後の UI へのヒント（任意。null 可）。</summary>
        ViewHint AfterRevert { get; }
    }

    /// <summary>削除したトラックの情報。</summary>
    public readonly struct RemovedTrack
    {
        public RemovedTrack(Track track, int index)
        {
            Track = track;
            Index = index;
        }

        /// <summary>削除したトラック（ドキュメントから切り離されている）。</summary>
        public Track Track { get; }
        /// <summary>削除前の位置。</summary>
        public int Index { get; }
    }

    /// <summary>
    /// コマンドがドキュメントを変更するための唯一の窓口。変更はすべて ChangeSet に自動で記録される。
    /// </summary>
    public interface IDocumentMutationContext
    {
        IReadOnlyClipDocument Document { get; }

        /// <summary>トラックのキーを置き換える。</summary>
        void SetKeys(TrackId id, IReadOnlyList<Key> keys);

        /// <summary>トラックのラップモードを設定する。</summary>
        void SetWrapModes(TrackId id, WrapMode preWrap, WrapMode postWrap);

        /// <summary>トラックを末尾に追加し、新しい ID を返す。group は明示的なグループ（null なら自動）。curve はコピーされる。</summary>
        TrackId AddTrack(ChannelId channel, Curve curve, TrackGroupId? group = null);

        /// <summary>ID 付きのトラックを index に挿入する（取り消しとやり直し用）。track はコピーされる。</summary>
        void InsertTrack(int index, Track track);

        /// <summary>トラックを削除する。</summary>
        RemovedTrack RemoveTrack(TrackId id);

        /// <summary>トラックのキー増加防止ロックを設定する。</summary>
        void SetTrackLocked(TrackId id, bool locked);

        /// <summary>長さ（終端フレーム）を設定する。</summary>
        void SetLength(int frames);

        void SetMarkers(IReadOnlyList<RangeMarker> markers);
        void SetEvents(IReadOnlyList<AnimationEventData> events);
        void SetSettings(ClipSettingsData settings);

        /// <summary>拡張を取得する（変更されたものとして記録する）。無ければ null。</summary>
        T GetExtension<T>() where T : class, IDocumentExtension;

        /// <summary>拡張を取得する（変更されたものとして記録する）。無ければ null。</summary>
        IDocumentExtension GetExtension(string typeId);

        /// <summary>拡張を追加・置換する（extension が null なら typeId の拡張を削除する）。</summary>
        void SetExtension(string typeId, IDocumentExtension extension);
    }

    /// <summary>
    /// UI への任意のヒント（「このフレームへ移る」「このトラックとキーを選ぶ」）。正しさには影響しない。
    /// </summary>
    [Serializable]
    public sealed class ViewHint
    {
        [SerializeField] private bool m_HasTime;
        [SerializeField] private float m_Time;
        [SerializeField] private List<TrackId> m_SelectTracks = new List<TrackId>();
        [SerializeField] private List<KeyRef> m_SelectKeys = new List<KeyRef>();

        public bool HasTime => m_HasTime;
        public float Time => m_Time;
        public IReadOnlyList<TrackId> SelectTracks => m_SelectTracks;
        public IReadOnlyList<KeyRef> SelectKeys => m_SelectKeys;

        /// <summary>時刻へ移るヒント。</summary>
        public static ViewHint MoveTo(float time) => new ViewHint { m_HasTime = true, m_Time = time };

        /// <summary>トラックとキーを選ぶヒント。</summary>
        public static ViewHint Select(IEnumerable<TrackId> tracks, IEnumerable<KeyRef> keys = null)
        {
            var h = new ViewHint();
            if (tracks != null) h.m_SelectTracks.AddRange(tracks);
            if (keys != null) h.m_SelectKeys.AddRange(keys);
            return h;
        }

        /// <summary>時刻を加えたコピー。</summary>
        public ViewHint WithTime(float time)
        {
            var h = new ViewHint { m_HasTime = true, m_Time = time };
            h.m_SelectTracks.AddRange(m_SelectTracks);
            h.m_SelectKeys.AddRange(m_SelectKeys);
            return h;
        }
    }
}
