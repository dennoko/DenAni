using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// 未登録の変更（仮ポーズの Pending）の破棄を Undo できる形で行う（UI_UX_PLAN.md P-8、§4.4。Esc とフレーム移動の自動破棄の共通の入口）。
    /// <list type="bullet">
    /// <item>コマンドは <see cref="DiscardPendingCommand"/>（<see cref="IViewOnlyCommand"/>）。ドキュメントは変えず、Dirty にもしない</item>
    /// <item>Undo: 破棄したときのフレームに戻り、Pending を元に戻す。Redo: もう一度破棄する</item>
    /// <item>操作中の値（Interaction）は対象外（ドラッグの取り消しは各ツールの Cancel が行う）</item>
    /// </list>
    /// </summary>
    public static class DiscardPendingOperation
    {
        /// <summary>破棄したときの通知（「未登録の変更を破棄しました（Ctrl+Z で戻せます）」）。</summary>
        public const string NoticeKey = "op.pendingDiscardedUndoable";

        /// <summary>
        /// 今の Pending を破棄するコマンドを作る。frame は仮ポーズを作っていたフレーム（省略すると今のフレーム。Undo で戻る先）。
        /// Pending が無ければコマンドの無い成功の結果。
        /// </summary>
        public static OperationResult Build(ViewportState viewport, int? frame = null)
        {
            if (viewport == null) throw new ArgumentNullException(nameof(viewport));
            if (!viewport.Overrides.HasPending) return OperationResult.Empty();
            var command = DiscardPendingCommand.Capture(viewport, frame);
            var result = OperationResult.Ok(command, command.Values.Channels);
            result.AddNotice(NoticeKey);
            return result;
        }

        /// <summary>セッションで破棄を実行する（履歴に 1 件積む）。結果の Executed が実行したかを表す。通知は呼び出し側が出す。</summary>
        public static OperationResult Run(EditSession session, int? frame = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var result = Build(session.Viewport, frame);
            OperationRunner.Run(session, result, allowMerge: false);
            return result;
        }
    }
}
