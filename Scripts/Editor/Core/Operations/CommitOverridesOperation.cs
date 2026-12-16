using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// 上書き値（仮ポーズ）をキーにする「キー登録」（P1-POSE-02、04、P1-GEN-03、P1-TL-13）。
    /// <list type="bullet">
    /// <item>既存のトラック: 現在フレームのキーを置き換えるか追加する（既存のキーの接線モードは保つ）</item>
    /// <item>トラックが無ければ AddTrackCommand で追加する</item>
    /// <item>ロック中のトラックは、その時刻にキーが無ければ飛ばして警告する。Passthrough のトラックは飛ばす</item>
    /// </list>
    /// 全体を 1 つの CompositeCommand にまとめる（Undo 1 回で戻る）。
    /// </summary>
    public static class CommitOverridesOperation
    {
        public const string LabelKey = "cmd.commitOverrides";
        public const string LockedCode = "op.lockedTrack";
        public const string PassthroughCode = "op.passthroughTrack";

        /// <summary>
        /// values を frame のキーにするコマンドを作る。channels を指定すると、その中のチャンネルだけを対象にする。
        /// </summary>
        public static OperationResult Build(IReadOnlyClipDocument document, IReadOnlyChannelValues values, int frame,
            IEnumerable<ChannelId> channels = null, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new OperationResult();
            if (values == null || values.Count == 0) return result;
            if (frame < 0) return OperationResult.Fail("op.negativeTime");

            HashSet<ChannelId> filter = channels != null ? new HashSet<ChannelId>(channels) : null;
            float time = FrameMath.FrameToTime(frame, document.FrameRate);
            var targets = new List<KeyValuePair<ChannelId, float>>();
            foreach (var kv in values)
            {
                if (filter != null && !filter.Contains(kv.Key)) continue;
                if (!kv.Key.IsValid || float.IsNaN(kv.Value) || float.IsInfinity(kv.Value)) continue;
                targets.Add(kv);
            }
            targets.Sort((a, b) => a.Key.CompareTo(b.Key));

            var composite = new CompositeCommand(LabelKey, interactionId);
            var setKeys = new SetKeysCommand(LabelKey, interactionId);
            var committed = new List<ChannelId>();
            foreach (var kv in targets)
            {
                var ch = kv.Key;
                if (document.TryGetTrackByChannel(ch, out var track))
                {
                    if (track.Passthrough)
                    {
                        result.Warn(PassthroughCode, ch.ToString());
                        continue;
                    }
                    var curve = track.Curve.Clone();
                    int existing = curve.FindKeyIndex(time);
                    if (existing < 0 && track.Locked)
                    {
                        result.Warn(LockedCode, ch.ToString());
                        continue;
                    }
                    int index;
                    if (existing >= 0)
                    {
                        var k = curve[existing];
                        k.Value = kv.Value;
                        index = curve.SetKey(k);
                    }
                    else index = curve.SetKey(new Key(time, kv.Value));
                    curve.UpdateTangentsAround(index, includeFree: false);
                    setKeys.Add(document, track.Id, curve.Keys);
                }
                else
                {
                    var curve = new Curve(new[] { new Key(time, kv.Value) });
                    curve.UpdateAllTangents(includeFree: false);
                    composite.Add(new AddTrackCommand(ch, curve));
                }
                committed.Add(ch);
            }

            if (!setKeys.IsEmpty) composite.Add(setKeys);
            if (composite.IsEmpty) return result;
            composite.WithHints(ViewHint.MoveTo(time), ViewHint.MoveTo(time));
            result.Command = composite;
            result.CommittedChannels = committed;
            return result;
        }

        /// <summary>
        /// セッションの仮ポーズ（Pending と Interaction を重ねたもの）を現在フレームに登録し、登録したチャンネルを Pending から外す。
        /// 結果の Executed が実行したかを表す。
        /// </summary>
        public static OperationResult Run(EditSession session, IEnumerable<ChannelId> channels = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            using var record = session.Overrides.Record();
            var overrides = session.Overrides.GetEffectiveOverrides();
            var result = Build(session.Document, overrides, session.Viewport.Time.CurrentFrame, channels);
            if (OperationRunner.Run(session, result)) session.Overrides.RemovePending(result.CommittedChannels);
            return result;
        }
    }
}
