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
    /// <item>対象は Humanoid のチャンネル（全 Muscle と RootT / RootQ）。Muscle と RootT は線形補間、RootQ は slerp（<see cref="PoseMath.Slerp"/>）。
    ///   対象トラックを限ったとき（仕上げで選択あり）は、その中の Humanoid のチャンネルだけ（無ければ全身）</item>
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

        private readonly IReadOnlyClipDocument m_Document;
        private readonly ChannelOverrideBuffer m_Overrides;
        private readonly HumanPoseData m_Previous;
        private readonly HumanPoseData m_Next;
        private readonly List<ChannelId> m_Channels;
        private readonly string m_InteractionId = Guid.NewGuid().ToString("N");
        private bool m_Finished;

        private InbetweenOperation(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame, int previousFrame, int nextFrame,
            HumanPoseData previous, HumanPoseData next, List<ChannelId> channels)
        {
            m_Document = document;
            m_Overrides = overrides;
            Frame = frame;
            PreviousFrame = previousFrame;
            NextFrame = nextFrame;
            m_Previous = previous;
            m_Next = next;
            m_Channels = channels;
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
            in HumanPoseData restPose, out InbetweenOperation operation)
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
            var previous = HumanoidPoseSampling.Sample(sampler, FrameMath.FrameToTime(prev.Value, document.FrameRate), rest);
            var nextPose = HumanoidPoseSampling.Sample(sampler, FrameMath.FrameToTime(next.Value, document.FrameRate), rest);

            var channels = new List<ChannelId>();
            if (trackList != null && trackList.Count > 0)
            {
                foreach (var id in trackList)
                {
                    if (!document.TryGetTrack(id, out var track) || track.Passthrough) continue;
                    var ch = track.Channel;
                    if ((ch.Kind == ChannelKind.Muscle || ch.Kind == ChannelKind.Root) && !channels.Contains(ch)) channels.Add(ch);
                }
            }
            if (channels.Count == 0) PoseChannelSets.AddFullBodyChannels(channels);
            channels.Sort();
            operation = new InbetweenOperation(document, overrides, frame, prev.Value, next.Value, previous, nextPose, channels);
            return OperationResult.NoChange();
        }

        /// <summary>
        /// セッションの今のフレームで中割りを始める（対象トラックは作業モードと選択で決める）。
        /// Humanoid でなければ <see cref="NotHumanoidKey"/> の失敗の結果。
        /// </summary>
        public static OperationResult TryBegin(EditSession session, out InbetweenOperation operation)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            operation = null;
            if (!PoseChannelSets.IsHumanoid(session)) return OperationResult.Fail(NotHumanoidKey);
            var service = HumanoidPoseService.Get(session);
            var rest = service != null ? service.Context.RestPose : HumanPoseData.Create();
            return TryBegin(session.Document, session.Overrides, session.Viewport.Time.CurrentFrame,
                KeyNavigation.ResolveTargetTracks(session.Viewport), rest, out operation);
        }

        /// <summary>t（0 = 前のキー、1 = 次のキー。範囲外も外挿として受け付ける）でのチャンネル値。</summary>
        public ChannelValues Compute(float t)
        {
            var values = new ChannelValues();
            Quaternion? q = null;
            foreach (var ch in m_Channels)
            {
                if (ch.Kind == ChannelKind.Muscle)
                {
                    int i = ch.Index;
                    if (i < 0 || i >= MuscleMap.MuscleCount) continue;
                    values.Set(ch, Lerp(m_Previous.Muscles[i], m_Next.Muscles[i], t));
                }
                else if (ch.Kind == ChannelKind.Root)
                {
                    int c = ch.Index;
                    if (c >= 0 && c < 3) values.Set(ch, Lerp(m_Previous.BodyPosition[c], m_Next.BodyPosition[c], t));
                    else if (c >= 3 && c < 7)
                    {
                        if (!q.HasValue) q = SlerpSameHemisphereAsPrevious(m_Previous.BodyRotation, m_Next.BodyRotation, t);
                        values.Set(ch, q.Value[c - 3]);
                    }
                }
            }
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
        public static OperationResult Apply(EditSession session, float t, bool asKey)
        {
            var begin = TryBegin(session, out var op);
            if (op == null) return begin;
            op.Update(t);
            return op.Complete(session, asKey);
        }

        // ---------------- 内部 ----------------

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static Quaternion SlerpSameHemisphereAsPrevious(Quaternion a, Quaternion b, float t)
        {
            var q = PoseMath.Slerp(a, b, t);
            // 前のキーと同じ半球にそろえる（カーブの符号の飛びを避ける）
            if (a.x * q.x + a.y * q.y + a.z * q.z + a.w * q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            return q;
        }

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
