using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// タイムラインとカーブビューが「いま編集しているレイヤー」のトラックを、ベースのトラックと同じように扱うための橋渡し（IM11）。
    /// <list type="bullet">
    /// <item><see cref="Document"/>: ベースレイヤー（ID 0）ならセッションのドキュメント、それ以外ならそのレイヤーのカーブを
    ///   通常のトラックとして並べた「見せるだけのドキュメント」（影のドキュメント）。TrackId はチャンネルごとに固定なので、
    ///   キーの選択はレイヤーの編集をまたいで保たれる。ウェイトのカーブは仮想チャンネル <see cref="EditLayerTargets.WeightChannel"/> の 1 本として並ぶ。</item>
    /// <item><see cref="Run"/>: 影のドキュメントに対して作った <see cref="KeyOperations"/> などの結果を、レイヤーへのコマンド（1 つの Undo）に変換して実行する。
    ///   影のドキュメントの複製にコマンドを適用して差分を取り、変わったチャンネルごとに <see cref="IEditLayerTarget.SetCurve"/> を呼ぶ。
    ///   だから既存のキー操作（移動、削除、貼り付け、接線、イーズなど）が、ベースと同じ操作でレイヤーにも効く。</item>
    /// </list>
    /// 影のドキュメントは実際のドキュメントの世代（<see cref="IReadOnlyClipDocument.Revision"/>）と編集対象のレイヤーが同じ間は同じインスタンスを返す。
    /// </summary>
    public static class LayerEditView
    {
        private sealed class State
        {
            public ClipDocument Shadow;
            public int LayerId = -1;
            public long Revision = -1;
            public IReadOnlyClipDocument Source;
            public readonly Dictionary<ChannelId, int> Ids = new Dictionary<ChannelId, int>();
            public int NextId = 1;
        }

        private static readonly ConditionalWeakTable<EditSession, State> s_States = new ConditionalWeakTable<EditSession, State>();

        /// <summary>セッションの編集対象のレイヤー（実装が無ければ null）。</summary>
        public static IEditLayerTarget TargetOf(EditSession session) => EditLayerTargets.Get(session);

        /// <summary>ベース以外のレイヤーを編集しているか。</summary>
        public static bool IsLayerActive(EditSession session)
        {
            var t = TargetOf(session);
            return t != null && !t.IsBase;
        }

        /// <summary>編集しているレイヤーの ID（ベースは 0）。</summary>
        public static int ActiveLayerId(EditSession session) => TargetOf(session)?.ActiveLayerId ?? EditLayerTargets.BaseLayerId;

        /// <summary>編集しているレイヤーの表示名（ベースは null）。</summary>
        public static string ActiveLayerName(EditSession session)
        {
            var t = TargetOf(session);
            if (t == null || t.IsBase) return null;
            foreach (var l in t.Layers) if (l.Id == t.ActiveLayerId) return l.Name;
            return null;
        }

        /// <summary>
        /// 表示と編集の対象のドキュメント。ベースならセッションのドキュメント、レイヤーなら影のドキュメント。
        /// 影のドキュメントのコマンドは <see cref="Run"/> を通すこと（セッションに直接は実行できない）。
        /// </summary>
        public static IReadOnlyClipDocument Document(EditSession session)
        {
            if (session == null) return null;
            var t = TargetOf(session);
            if (t == null || t.IsBase) return session.Document;
            return Shadow(session, t);
        }

        /// <summary>表示のキャッシュの鍵に足す値（編集対象のレイヤーが変わると変わる）。</summary>
        public static int CacheSalt(EditSession session) => ActiveLayerId(session);

        /// <summary>オペレーションの結果を、編集対象のレイヤーに対して実行する（ベースなら <see cref="PanelContext.Run"/> と同じ）。</summary>
        public static bool Run(PanelContext context, OperationResult result, bool removePending = false)
        {
            var session = context?.Session;
            if (session == null || result == null) return false;
            var target = TargetOf(session);
            if (target == null || target.IsBase) return context.Run(result, removePending);
            return context.Run(Translate(session, target, result), false);
        }

        /// <summary>
        /// 影のドキュメントに対するオペレーションの結果を、レイヤーへのコマンドの結果に変換する。
        /// 失敗の結果はそのまま返す。確認が必要な結果は未対応（失敗にする）。
        /// </summary>
        public static OperationResult Translate(EditSession session, IEditLayerTarget target, OperationResult source)
        {
            if (source == null || !source.Success || source.Command == null) return source;
            if (source.NeedsConfirmation) return OperationResult.Error("op.failed");
            var shadow = Shadow(session, target);
            var work = shadow.Clone();
            try
            {
                var mutation = new DocumentMutationContext(work);
                source.Command.Apply(mutation);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
                return OperationResult.Error("op.failed");
            }

            string interaction = (source.Command as DocumentCommandBase)?.InteractionId;
            var composite = new CompositeCommand(source.Command.LabelKey, interaction);
            var committed = new List<ChannelId>();
            var channels = new SortedSet<ChannelId>();
            foreach (var t in work.Tracks) channels.Add(t.Channel);
            foreach (var ch in target.GetChannels()) channels.Add(ch);

            foreach (var ch in channels)
            {
                IReadOnlyCurve after = null;
                if (work.TryGetTrackByChannel(ch, out var wt)) after = wt.Curve;
                bool hadBefore = target.TryGetCurve(ch, out var before);
                if (EditLayerTargets.IsWeightChannel(ch) && after == null) after = new Curve();
                if (after == null && !hadBefore) continue;
                if (hadBefore && after != null && before.ContentEquals(after)) continue;
                if (!hadBefore && after != null && after.Count == 0) continue;
                var r = target.SetCurve(ch, after, interaction);
                if (!r.Success) return r;
                if (r.Command == null) continue;
                composite.Add(r.Command);
                committed.Add(ch);
            }

            if (composite.IsEmpty) return OperationResult.NoChange();
            var result = OperationResult.Ok(composite, committed);
            foreach (var w in source.Warnings) result.Warnings.Add(w);
            foreach (var n in source.Notices) result.AddNotice(n);
            return result;
        }

        private static ClipDocument Shadow(EditSession session, IEditLayerTarget target)
        {
            var state = s_States.GetOrCreateValue(session);
            var doc = session.Document;
            if (state.Shadow != null && state.LayerId == target.ActiveLayerId && state.Revision == doc.Revision && ReferenceEquals(state.Source, doc))
                return state.Shadow;

            var shadow = new ClipDocument(doc.FrameRate, doc.LengthFrames) { Name = doc.Name };
            int index = 0;
            foreach (var ch in target.GetChannels())
            {
                if (!target.TryGetCurve(ch, out var curve)) continue;
                if (!state.Ids.TryGetValue(ch, out int id))
                {
                    id = state.NextId++;
                    state.Ids[ch] = id;
                }
                shadow.InsertTrack(index++, new Track(new TrackId(id), ch, curve.Clone()));
            }
            state.Shadow = shadow;
            state.LayerId = target.ActiveLayerId;
            state.Revision = doc.Revision;
            state.Source = doc;
            return shadow;
        }
    }
}
