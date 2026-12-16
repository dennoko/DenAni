using System;
using System.Collections.Generic;
using System.Threading;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>区間ピン留めベイクの指定（P1-IK-08）。</summary>
    public sealed class RangePinBakeRequest
    {
        /// <summary>範囲の最初のフレーム。</summary>
        public int StartFrame;
        /// <summary>範囲の最後のフレーム（含む）。</summary>
        public int EndFrame;
        /// <summary>基準のフレーム（ここでのエフェクタの姿勢を範囲全体で保つ）。</summary>
        public int ReferenceFrame;
        /// <summary>ベイク間隔（N フレームごと。最後のフレームは必ず含める）。</summary>
        public int Step = 1;
        /// <summary>固定する手足（LeftHand / RightHand / LeftFoot / RightFoot）。</summary>
        public readonly List<IkEffector> Effectors = new List<IkEffector>();
        /// <summary>回転も固定するか。</summary>
        public bool PinRotation = true;
        /// <summary>任意オブジェクト基準（null ならワールドに固定）。</summary>
        public IAnchorProvider Anchor;
        /// <summary>スウィベルの決め方。</summary>
        public SwivelMode Swivel = SwivelMode.KeepCurrent;
    }

    /// <summary>
    /// 区間ピン留めベイク（ARCHITECTURE.md §10.5）。<see cref="RangePinBakeAlgorithm"/> を実行し、
    /// 各フレームの Muscle のキー（無いトラックは追加）と <c>denani.protected</c> のマーカー（<see cref="RangeMarkerTags.Protected"/>）を
    /// 1 つの <see cref="CompositeCommand"/> にまとめる（Undo 1 回で戻る）。キャンセルしたら何も実行しない（ErrorKey = op.cancelled）。
    /// <para>
    /// マーカーの対象トラックは、ベイクで書き込んだトラック。新しく追加するトラックの ID は、作ったコマンドを
    /// すぐに実行する前提で、ドキュメントの次の ID から予測する（ClipDocument でなければ全トラックを対象にする）。
    /// </para>
    /// </summary>
    public static class RangePinBakeOperation
    {
        public const string LabelKey = "cmd.rangePinBake";
        public const string CancelledKey = "op.cancelled";
        public const string NotConvergedCode = "op.ikNotConverged";

        /// <summary>
        /// コマンドを作る。sampler を省略するとドキュメントのトラックを評価する。
        /// キャンセルされたら ErrorKey が op.cancelled の結果を返す（例外は外に出さない）。
        /// </summary>
        public static OperationResult Build(IReadOnlyClipDocument document, HumanoidPoseContext pose, RangePinBakeRequest request,
            IChannelSampler sampler = null, IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (pose == null) return OperationResult.Fail("op.notHumanoid");
            if (pose.Rig == null) return OperationResult.Fail("op.ikUnavailable");
            if (request.Effectors.Count == 0) return OperationResult.Fail("op.ikNoEffector");
            foreach (var e in request.Effectors)
                if (!IkRequest.TryGetLimb(e, out _)) return OperationResult.Fail("op.ikNoEffector");
            if (request.StartFrame < 0 || request.EndFrame < request.StartFrame) return OperationResult.Fail("op.invalidRange");
            if (request.ReferenceFrame < 0) return OperationResult.Fail("op.invalidRange");

            var settings = new RangePinBakeSettings
            {
                StartFrame = request.StartFrame,
                EndFrame = request.EndFrame,
                ReferenceFrame = request.ReferenceFrame,
                Step = Math.Max(1, request.Step),
                PinRotation = request.PinRotation,
                Anchor = request.Anchor,
                SwivelMode = request.Swivel,
            };
            settings.PinnedEffectors.AddRange(request.Effectors);

            RangePinBakeResult bake;
            try
            {
                var baker = new IkBaker(pose.Converter, pose.Rig);
                var algorithm = new RangePinBakeAlgorithm(baker, new TwoBoneSolver(pose.Rig));
                var poseSampler = new ChannelPoseSampler(sampler ?? new DocumentChannelSampler(document), document.FrameRate, pose.RestPose);
                bake = algorithm.Run(settings, poseSampler, progress, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return OperationResult.Fail(CancelledKey);
            }

            var result = BuildCommand(document, bake, request.StartFrame, request.EndFrame);
            if (bake.UnconvergedFrames > 0) result.Warn(NotConvergedCode, bake.UnconvergedFrames, bake.MaxPositionError * 1000f);
            return result;
        }

        /// <summary>ベイクの結果からコマンドを作る（テスト用に公開）。</summary>
        public static OperationResult BuildCommand(IReadOnlyClipDocument document, RangePinBakeResult bake, int startFrame, int endFrame)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (bake == null) throw new ArgumentNullException(nameof(bake));
            var result = new OperationResult();
            float fps = document.FrameRate;

            // チャンネルごとの (時刻, 値)
            var perChannel = new SortedDictionary<ChannelId, List<KeyValuePair<float, float>>>();
            foreach (var frame in bake.Frames)
            {
                float time = FrameMath.FrameToTime(frame.Frame, fps);
                foreach (var kv in frame.Values)
                {
                    if (!kv.Key.IsValid || float.IsNaN(kv.Value) || float.IsInfinity(kv.Value)) continue;
                    if (!perChannel.TryGetValue(kv.Key, out var list)) perChannel[kv.Key] = list = new List<KeyValuePair<float, float>>();
                    list.Add(new KeyValuePair<float, float>(time, kv.Value));
                }
            }

            var adds = new List<AddTrackCommand>();
            var setKeys = new SetKeysCommand(LabelKey);
            var markerTracks = new List<TrackId>();
            var committed = new List<ChannelId>();
            int nextId = document is ClipDocument cd ? cd.NextTrackIdValue : -1;
            bool predictable = nextId > 0;
            foreach (var kv in perChannel)
            {
                var ch = kv.Key;
                if (document.TryGetTrackByChannel(ch, out var track))
                {
                    if (track.Passthrough)
                    {
                        result.Warn(CommitOverridesOperation.PassthroughCode, ch.ToString());
                        continue;
                    }
                    var curve = track.Curve.Clone();
                    bool skippedLocked = false;
                    bool changed = false;
                    foreach (var tv in kv.Value)
                    {
                        int existing = curve.FindKeyIndex(tv.Key);
                        if (existing >= 0)
                        {
                            var k = curve[existing];
                            k.Value = tv.Value;
                            curve.SetKey(k);
                            changed = true;
                        }
                        else if (track.Locked) skippedLocked = true;
                        else
                        {
                            curve.SetKey(new Key(tv.Key, tv.Value));
                            changed = true;
                        }
                    }
                    if (skippedLocked) result.Warn(CommitOverridesOperation.LockedCode, ch.ToString());
                    if (!changed) continue;
                    curve.UpdateAllTangents(includeFree: false);
                    setKeys.Add(document, track.Id, curve.Keys);
                    markerTracks.Add(track.Id);
                }
                else
                {
                    var curve = new Curve();
                    foreach (var tv in kv.Value) curve.SetKey(new Key(tv.Key, tv.Value));
                    curve.UpdateAllTangents(includeFree: false);
                    adds.Add(new AddTrackCommand(ch, curve, default, false, LabelKey));
                    if (predictable) markerTracks.Add(new TrackId(nextId + adds.Count - 1));
                }
                committed.Add(ch);
            }

            if (adds.Count == 0 && setKeys.IsEmpty) return result;

            var composite = new CompositeCommand(LabelKey);
            foreach (var a in adds) composite.Add(a);
            if (!setKeys.IsEmpty) composite.Add(setKeys);
            bool allTracks = adds.Count > 0 && !predictable;
            markerTracks.Sort();
            var marker = new RangeMarker(null, FrameMath.FrameToTime(startFrame, fps), FrameMath.FrameToTime(endFrame, fps),
                RangeMarkerTags.Protected, allTracks ? null : markerTracks);
            composite.Add(SetMarkersCommand.AddMarker(document, marker));
            float start = FrameMath.FrameToTime(startFrame, fps);
            composite.WithHints(ViewHint.MoveTo(start), ViewHint.MoveTo(start));
            result.Command = composite;
            result.CommittedChannels = committed;
            return result;
        }

        /// <summary>
        /// セッションで実行する（コマンドを作って実行し、ベイクしたチャンネルの仮ポーズを外す）。
        /// Humanoid でない、または IK が使えなければ失敗の結果を返す。
        /// </summary>
        public static OperationResult Run(EditSession session, RangePinBakeRequest request, IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var service = HumanoidPoseService.Get(session);
            var result = Build(session.Document, service?.Context, request, null, progress, cancellationToken);
            using var record = session.Overrides.Record();
            if (OperationRunner.Run(session, result)) session.Overrides.RemovePending(result.CommittedChannels);
            return result;
        }
    }
}
