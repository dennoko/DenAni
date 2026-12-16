using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// 中割り（UI_UX_PLAN.md §4.5。今のフレームを挟む前後のキーのポーズを t で補間する。t=0 で前のキー、t=1 で次のキー）。
    /// <list type="bullet">
    /// <item>前後のキーは <see cref="KeyNavigation"/> で探す（対象トラックは <see cref="KeyNavigation.ResolveTargetTracks(ViewportState)"/>。
    ///   ブロッキングは全トラック、仕上げは選んだトラック）。今のフレームがキーの上なら、そのキーより前と後のキー</item>
    /// <item>前後のポーズはドキュメントの通常の評価（キーの時刻なのでステップ評価でも同じ値）。仮ポーズは含めない</item>
    /// <item>対象は <see cref="IInbetweenChannelSet"/> ごとに集める（IM6）: Humanoid（全 Muscle と RootT / RootQ、IK ゴール。Muscle と RootT は線形補間、
    ///   RootQ は slerp）、Generic の Transform（位置とスケールは線形、回転は slerp）、BlendShape（線形）。
    ///   対象トラックを限ったとき（仕上げで選択あり）は、その中のチャンネルだけ（Humanoid のアバターで対象が空なら全身）。
    ///   <see cref="PoseParts"/> で部位（体幹、腕、脚、指、表情、その他）を絞れる</item>
    /// <item>途中（<see cref="Update"/>）は Interaction 層に書き、<see cref="Complete(bool, Func{IDocumentCommand, bool})"/> は
    ///   <see cref="InteractionCommit"/> と同じ規則で確定する（オートキー ON ならキーのコマンド 1 件、OFF なら仮ポーズ）</item>
    /// </list>
    /// </summary>
    public sealed class InbetweenOperation
    {
        public const string LabelKey = "cmd.inbetween";
        /// <summary>前のキーが無い。</summary>
        public const string NoPreviousKey = "op.inbetweenNoPrevious";
        /// <summary>次のキーが無い。</summary>
        public const string NoNextKey = "op.inbetweenNoNext";
        /// <summary>Humanoid でない（中割りは Humanoid だけ）。</summary>
        public const string NotHumanoidKey = "op.notHumanoid";
        /// <summary>中割りの対象のチャンネルが無い（部位の絞り込みで空になった、など）。</summary>
        public const string NoChannelsKey = "op.inbetweenNoChannels";

        private readonly IReadOnlyClipDocument m_Document;
        private readonly ChannelOverrideBuffer m_Overrides;
        private readonly ChannelValues m_Previous;
        private readonly ChannelValues m_Next;
        private readonly List<ChannelId> m_Channels;
        private readonly List<KeyValuePair<IInbetweenChannelSet, List<ChannelId>>> m_Groups;
        private readonly string m_InteractionId = Guid.NewGuid().ToString("N");
        private bool m_Finished;

        private InbetweenOperation(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame, int previousFrame, int nextFrame,
            ChannelValues previous, ChannelValues next, List<ChannelId> channels, List<KeyValuePair<IInbetweenChannelSet, List<ChannelId>>> groups)
        {
            m_Document = document;
            m_Overrides = overrides;
            Frame = frame;
            PreviousFrame = previousFrame;
            NextFrame = nextFrame;
            m_Previous = previous;
            m_Next = next;
            m_Channels = channels;
            m_Groups = groups;
        }

        /// <summary>中割りを作るフレーム。</summary>
        public int Frame { get; }
        /// <summary>前のキーのフレーム。</summary>
        public int PreviousFrame { get; }
        /// <summary>次のキーのフレーム。</summary>
        public int NextFrame { get; }
        /// <summary>最後に <see cref="Update"/> した t（まだなら null）。</summary>
        public float? CurrentT { get; private set; }
        /// <summary>今のフレームの、前後のキーの間での位置（線形補間なら同じポーズになる t）。</summary>
        public float LinearT => NextFrame > PreviousFrame ? Mathf.Clamp01((Frame - PreviousFrame) / (float)(NextFrame - PreviousFrame)) : 0f;
        /// <summary>対象のチャンネル。</summary>
        public IReadOnlyList<ChannelId> Channels => m_Channels;
        /// <summary>確定か取り消しをしたか。</summary>
        public bool IsFinished => m_Finished;
        /// <summary>このドラッグの interactionId（キーのコマンドに付ける）。</summary>
        public string InteractionId => m_InteractionId;

        /// <summary>
        /// 中割りを始める。tracks は前後のキーを探すトラック（null か空なら全トラック）。restPose はカーブの無いチャンネルの値。
        /// 片側のキーが無ければ失敗の結果（<see cref="NoPreviousKey"/> / <see cref="NoNextKey"/>）を返し、operation は null。
        /// </summary>
        public static OperationResult TryBegin(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame, IEnumerable<TrackId> tracks,
            in HumanPoseData restPose, out InbetweenOperation operation) =>
            TryBegin(document, overrides, frame, tracks, restPose, PoseParts.All, out operation);

        /// <summary>
        /// 部位（parts）を絞って中割りを始める。Humanoid のアバターかは、ドキュメントに Humanoid のトラックがあるかで決める。
        /// </summary>
        public static OperationResult TryBegin(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame, IEnumerable<TrackId> tracks,
            in HumanPoseData restPose, PoseParts parts, out InbetweenOperation operation)
        {
            bool humanoid = false;
            if (document != null)
                foreach (var t in document.Tracks) if (t.Channel.IsHumanoid) { humanoid = true; break; }
            return TryBegin(document, overrides, frame, tracks, restPose, parts, humanoid, out operation);
        }

        /// <summary>部位を絞って中割りを始める。humanoidAvatar が true なら、対象トラックの指定が無いとき全身（カーブの無い Muscle を含む）を対象にする。</summary>
        public static OperationResult TryBegin(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame, IEnumerable<TrackId> tracks,
            in HumanPoseData restPose, PoseParts parts, bool humanoidAvatar, out InbetweenOperation operation)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (overrides == null) throw new ArgumentNullException(nameof(overrides));
            operation = null;
            List<TrackId> trackList = tracks != null ? new List<TrackId>(tracks) : null;
            var frames = KeyNavigation.CollectKeyFrames(document, trackList);
            var prev = KeyNavigation.FindPrevious(frames, frame);
            if (!prev.HasValue) return OperationResult.Fail(NoPreviousKey);
            var next = KeyNavigation.FindNext(frames, frame);
            if (!next.HasValue) return OperationResult.Fail(NoNextKey);

            var rest = restPose.IsValid ? restPose.Clone() : HumanPoseData.Create();
            rest.EnsureAllocated();
            var sampler = new DocumentChannelSampler(document);
            var context = new InbetweenContext(document, sampler, FrameMath.FrameToTime(prev.Value, document.FrameRate),
                FrameMath.FrameToTime(next.Value, document.FrameRate), rest, trackList, parts, humanoidAvatar);

            var channels = new List<ChannelId>();
            var groups = new List<KeyValuePair<IInbetweenChannelSet, List<ChannelId>>>();
            foreach (var set in InbetweenChannelSets.Standard) CollectFrom(set, context, channels, groups);
            if (channels.Count == 0 && humanoidAvatar)
            {
                // 対象トラックに該当するものが無いとき（例: 選んだトラックが Humanoid でも Generic でもない）は全身
                var full = new List<ChannelId>();
                HumanoidInbetweenSet.CollectFullBody(parts, full);
                if (full.Count > 0) groups.Add(new KeyValuePair<IInbetweenChannelSet, List<ChannelId>>(InbetweenChannelSets.Standard[0], full));
                channels.AddRange(full);
            }
            if (channels.Count == 0) return OperationResult.Fail(NoChannelsKey);
            channels.Sort();

            var previous = new ChannelValues();
            var nextValues = new ChannelValues();
            foreach (var g in groups) g.Key.Capture(context, g.Value, previous, nextValues);
            operation = new InbetweenOperation(document, overrides, frame, prev.Value, next.Value, previous, nextValues, channels, groups);
            return OperationResult.NoChange();
        }

        private static void CollectFrom(IInbetweenChannelSet set, InbetweenContext context, List<ChannelId> all,
            List<KeyValuePair<IInbetweenChannelSet, List<ChannelId>>> groups)
        {
            var list = new List<ChannelId>();
            set.Collect(context, list);
            if (list.Count == 0) return;
            groups.Add(new KeyValuePair<IInbetweenChannelSet, List<ChannelId>>(set, list));
            all.AddRange(list);
        }

        /// <summary>
        /// セッションの今のフレームで中割りを始める（対象トラックは作業モードと選択で決める）。
        /// Humanoid でも Generic でもない（対象のチャンネルが無い）と <see cref="NotHumanoidKey"/> か <see cref="NoChannelsKey"/> の失敗の結果。
        /// </summary>
        public static OperationResult TryBegin(EditSession session, out InbetweenOperation operation) =>
            TryBegin(session, PoseParts.All, out operation);

        /// <summary>セッションの今のフレームで、部位（parts）を絞って中割りを始める。</summary>
        public static OperationResult TryBegin(EditSession session, PoseParts parts, out InbetweenOperation operation)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            operation = null;
            bool humanoid = PoseChannelSets.IsHumanoid(session);
            var service = humanoid ? HumanoidPoseService.Get(session) : null;
            var rest = service != null ? service.Context.RestPose : HumanPoseData.Create();
            return TryBegin(session.Document, session.Overrides, session.Viewport.Time.CurrentFrame,
                KeyNavigation.ResolveTargetTracks(session.Viewport), rest, parts, humanoid, out operation);
        }

        /// <summary>t（0 = 前のキー、1 = 次のキー。範囲外も外挿として受け付ける）でのチャンネル値。</summary>
        public ChannelValues Compute(float t)
        {
            var values = new ChannelValues();
            foreach (var g in m_Groups) g.Key.Interpolate(g.Value, m_Previous, m_Next, t, values);
            return values;
        }

        /// <summary>t の値を Interaction 層に書く（ドラッグの途中。コマンドにはしない）。</summary>
        public ChannelValues Update(float t)
        {
            if (m_Finished) throw new InvalidOperationException("The inbetween has already finished.");
            var values = Compute(t);
            using (m_Overrides.BeginBatch())
            {
                m_Overrides.ClearInteraction();
                m_Overrides.SetInteraction(values);
            }
            CurrentT = t;
            return values;
        }

        /// <summary>
        /// 確定する（<see cref="InteractionCommit.Complete(IReadOnlyClipDocument, ChannelOverrideBuffer, int, bool, Func{IDocumentCommand, bool}, string)"/>）。
        /// オートキー ON ならキーのコマンド（Undo 1 件。ラベルは <see cref="LabelKey"/>）、OFF なら仮ポーズ。Update をしていなければ何もしない。
        /// </summary>
        public OperationResult Complete(bool autoKey, Func<IDocumentCommand, bool> execute)
        {
            if (m_Finished) return OperationResult.Empty();
            m_Finished = true;
            IDocumentCommand executed = null;
            Func<IDocumentCommand, bool> relabel = null;
            if (execute != null) relabel = cmd => execute(executed = Relabel(cmd));
            var result = InteractionCommit.Complete(m_Document, m_Overrides, Frame, autoKey, relabel, m_InteractionId);
            if (executed != null) result.Command = executed;
            return result;
        }

        /// <summary>セッションで確定する。</summary>
        public OperationResult Complete(EditSession session, bool autoKey)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            return Complete(autoKey, cmd => session.Commands.Execute(cmd));
        }

        /// <summary>取り消す（Interaction を捨てる）。</summary>
        public void Cancel()
        {
            if (m_Finished) return;
            m_Finished = true;
            m_Overrides.ClearInteraction();
        }

        /// <summary>
        /// 一度に行う（数値入力やボタン）: セッションの今のフレームで t の中割りを作り、確定する。
        /// asKey が true ならキー（Undo 1 件）、false なら仮ポーズ。
        /// </summary>
        public static OperationResult Apply(EditSession session, float t, bool asKey) => Apply(session, t, asKey, PoseParts.All);

        /// <summary>部位（parts）を絞って一度に行う。</summary>
        public static OperationResult Apply(EditSession session, float t, bool asKey, PoseParts parts)
        {
            var begin = TryBegin(session, parts, out var op);
            if (op == null) return begin;
            op.Update(t);
            return op.Complete(session, asKey);
        }

        // ---------------- 内部 ----------------

        private IDocumentCommand Relabel(IDocumentCommand command)
        {
            if (command is CompositeCommand c && c.LabelKey != LabelKey)
            {
                var relabeled = new CompositeCommand(LabelKey, c.InteractionId, c.Children);
                relabeled.WithHints(c.AfterApply, c.AfterRevert);
                return relabeled;
            }
            return command;
        }
    }
}
