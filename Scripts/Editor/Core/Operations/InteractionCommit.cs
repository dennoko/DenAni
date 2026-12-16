using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// ドラッグ（スライダー、FK ギズモ、IK ハンドルなど）の終わりの処理（ARCHITECTURE.md §7.1）。
    /// <list type="bullet">
    /// <item>オートキー OFF: Interaction を Pending へ移す（仮ポーズ）</item>
    /// <item>オートキー ON: Interaction の値を現在フレームのキーにするコマンドを作って実行し、Interaction と、キーにしたチャンネルの Pending を消す</item>
    /// </list>
    /// ドラッグの途中はコマンドにしない（Interaction 層だけを変える）。
    /// </summary>
    public static class InteractionCommit
    {
        /// <summary>
        /// ドラッグを確定する。execute はコマンドを実行する関数（CommandBus.Execute など）。
        /// 結果の Executed はキーを作ったか、CommittedChannels は対象のチャンネル（仮ポーズにしたときも入る）。
        /// </summary>
        public static OperationResult Complete(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame, bool autoKey,
            Func<IDocumentCommand, bool> execute, string interactionId = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (overrides == null) throw new ArgumentNullException(nameof(overrides));
            var channels = new List<ChannelId>(overrides.Interaction.Channels);
            if (channels.Count == 0) return OperationResult.Empty();
            using var record = overrides.Record(null, frame);
            if (!autoKey)
            {
                overrides.CommitInteractionToPending();
                return new OperationResult { CommittedChannels = channels };
            }
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            var values = new ChannelValues(overrides.Interaction);
            var result = CommitOverridesOperation.Build(document, values, frame, null, interactionId);
            if (!result.Success)
            {
                // キーにできないときは値を失わないように仮ポーズへ移す
                overrides.CommitInteractionToPending();
                return result;
            }
            // Execute が false になるのは変更が無いとき（キーが既に同じ値）なので、その場合もキーになっているとみなす
            bool keyed = result.Command != null;
            if (keyed) result.Executed = execute(result.Command);
            using (overrides.BeginBatch())
            {
                // ロック中などでキーにできなかったチャンネルは仮ポーズとして残す
                var committed = new HashSet<ChannelId>(result.CommittedChannels);
                foreach (var ch in channels)
                {
                    if (keyed && committed.Contains(ch)) continue;
                    if (overrides.Interaction.TryGetValue(ch, out float v)) overrides.SetPending(ch, v);
                }
                overrides.ClearInteraction();
                if (keyed) overrides.RemovePending(result.CommittedChannels);
            }
            return result;
        }

        /// <summary>セッションでドラッグを確定する。</summary>
        public static OperationResult Complete(EditSession session, bool autoKey, string interactionId = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            return Complete(session.Document, session.Overrides, session.Viewport.Time.CurrentFrame, autoKey,
                cmd => session.Commands.Execute(cmd), interactionId);
        }

        /// <summary>ドラッグを取り消す（Interaction を捨てる）。</summary>
        public static void Cancel(IChannelOverrideSink sink) => sink?.ClearInteraction();
    }
}
