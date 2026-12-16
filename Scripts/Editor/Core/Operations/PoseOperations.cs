using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>ポーズのクリップボード（P1-POSE-14）。エディタのセッション中だけ保持する。</summary>
    public static class PoseClipboard
    {
        private static ChannelValues s_Values;

        /// <summary>コピーしたポーズ（無ければ null）。</summary>
        public static IReadOnlyChannelValues Current => s_Values;
        public static bool HasPose => s_Values != null && s_Values.Count > 0;

        public static void Set(IReadOnlyChannelValues values) => s_Values = values != null ? new ChannelValues(values) : null;
        public static void Clear() => s_Values = null;
    }

    /// <summary>
    /// ポーズのコピー＆ペースト（P1-POSE-14）。コピーは現在フレームの値（ドキュメントの評価に仮ポーズを重ねたもの）。
    /// 貼り付けは、オートキーが OFF なら仮ポーズとして、ON（またはキーとして貼る指定）なら CommitOverridesOperation でキーにする。
    /// </summary>
    public static class PastePoseOperation
    {
        public const string LabelKey = "cmd.pastePose";

        /// <summary>
        /// frame のポーズを取り出す。channels を指定するとそのチャンネルだけ（部位の限定）。
        /// Passthrough のトラックは含めない。overrides を渡すと仮ポーズを重ねる。
        /// sampler を渡すとカーブの評価にそれを使う（作業モードのステップ評価。null なら通常の評価）。
        /// </summary>
        public static ChannelValues SamplePose(IReadOnlyClipDocument document, int frame, IEnumerable<ChannelId> channels = null,
            ChannelOverrideBuffer overrides = null, IChannelSampler sampler = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            HashSet<ChannelId> filter = channels != null ? new HashSet<ChannelId>(channels) : null;
            float time = FrameMath.FrameToTime(frame, document.FrameRate);
            var values = new ChannelValues();
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough || t.Curve.Count == 0) continue;
                if (filter != null && !filter.Contains(t.Channel)) continue;
                if (sampler != null)
                {
                    if (sampler.TryEvaluate(t.Channel, time, out float v)) values.Set(t.Channel, v);
                }
                else values.Set(t.Channel, t.Curve.Evaluate(time));
            }
            if (overrides != null)
            {
                foreach (var kv in overrides.GetEffectiveOverrides())
                {
                    if (filter != null && !filter.Contains(kv.Key)) continue;
                    values.Set(kv.Key, kv.Value);
                }
            }
            return values;
        }

        /// <summary>現在フレームのポーズをクリップボードにコピーする。コピーしたチャンネルの数を返す。</summary>
        public static int Copy(EditSession session, IEnumerable<ChannelId> channels = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var pose = SamplePose(session.Document, session.Viewport.Time.CurrentFrame, channels, session.Overrides, session.CreateSampler());
            PoseClipboard.Set(pose);
            return pose.Count;
        }

        /// <summary>pose を frame にキーとして貼り付けるコマンドを作る。</summary>
        public static OperationResult BuildAsKeys(IReadOnlyClipDocument document, IReadOnlyChannelValues pose, int frame, IEnumerable<ChannelId> channels = null)
        {
            var result = CommitOverridesOperation.Build(document, pose, frame, channels);
            if (result.Command is CompositeCommand)
            {
                // ラベルだけ差し替える
                var relabeled = new CompositeCommand(LabelKey, null, ((CompositeCommand)result.Command).Children);
                relabeled.WithHints(result.Command.AfterApply, result.Command.AfterRevert);
                result.Command = relabeled;
            }
            return result;
        }

        /// <summary>
        /// クリップボードのポーズを現在フレームに貼り付ける。asKeys が false なら仮ポーズ（Pending）にする。
        /// 実行した（または仮ポーズにした）ら結果の Executed が true。
        /// </summary>
        public static OperationResult Paste(EditSession session, bool asKeys, IEnumerable<ChannelId> channels = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var pose = PoseClipboard.Current;
            if (pose == null || pose.Count == 0) return OperationResult.Fail("op.clipboardEmpty");
            using var record = session.Overrides.Record();
            if (!asKeys)
            {
                HashSet<ChannelId> filter = channels != null ? new HashSet<ChannelId>(channels) : null;
                var list = new List<KeyValuePair<ChannelId, float>>();
                foreach (var kv in pose)
                    if (filter == null || filter.Contains(kv.Key)) list.Add(kv);
                session.Overrides.SetPending(list);
                var r = new OperationResult { Executed = list.Count > 0 };
                var committed = new List<ChannelId>();
                foreach (var kv in list) committed.Add(kv.Key);
                r.CommittedChannels = committed;
                return r;
            }
            var result = BuildAsKeys(session.Document, pose, session.Viewport.Time.CurrentFrame, channels);
            if (OperationRunner.Run(session, result)) session.Overrides.RemovePending(result.CommittedChannels);
            return result;
        }
    }

    /// <summary>
    /// クリップの長さの変更（P1-TL）。新しい長さより後ろにキーがあれば確認を求め、trimKeys なら範囲外のキーを削除する。
    /// </summary>
    public static class SetClipLengthOperation
    {
        public const string LabelKey = "cmd.setLength";
        public const string KeysBeyondKey = "op.keysBeyondLength";

        /// <summary>新しい長さより後ろにあるキーの数。</summary>
        public static int CountKeysBeyond(IReadOnlyClipDocument document, int lengthFrames)
        {
            float end = FrameMath.FrameToTime(lengthFrames, document.FrameRate) + Curve.DefaultTimeTolerance;
            int n = 0;
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough) continue;
                foreach (var k in t.Curve.Keys)
                    if (k.Time > end) n++;
            }
            return n;
        }

        /// <summary>
        /// 長さを変えるコマンドを作る。範囲外にキーがあり、confirmed が false なら NeedsConfirmation を返す。
        /// trimKeys なら範囲外のキーも削除する（同じ Undo の単位）。
        /// </summary>
        public static OperationResult Build(IReadOnlyClipDocument document, int lengthFrames, bool confirmed = false, bool trimKeys = false)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (lengthFrames < 1) return OperationResult.Fail("op.invalidLength");
            if (lengthFrames == document.LengthFrames) return OperationResult.Empty();
            int beyond = CountKeysBeyond(document, lengthFrames);
            if (beyond > 0 && !confirmed)
            {
                return new OperationResult
                {
                    NeedsConfirmation = true,
                    ConfirmationKey = KeysBeyondKey,
                    ConfirmationArgs = new object[] { beyond },
                };
            }
            var composite = new CompositeCommand(LabelKey);
            composite.Add(SetLengthCommand.Create(document, lengthFrames));
            if (trimKeys && beyond > 0)
            {
                float end = FrameMath.FrameToTime(lengthFrames, document.FrameRate) + Curve.DefaultTimeTolerance;
                var setKeys = new SetKeysCommand(LabelKey);
                foreach (var t in document.Tracks)
                {
                    if (t.Passthrough) continue;
                    var curve = t.Curve.Clone();
                    if (curve.RemoveKeys(k => k.Time > end) == 0) continue;
                    curve.UpdateAllTangents(includeFree: false);
                    setKeys.Add(document, t.Id, curve.Keys);
                }
                if (!setKeys.IsEmpty) composite.Add(setKeys);
            }
            return new OperationResult { Command = composite };
        }
    }
}
