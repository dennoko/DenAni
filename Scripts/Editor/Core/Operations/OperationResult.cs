using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Commands;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// オペレーションの結果（ARCHITECTURE.md §7.1）。オペレーションはドキュメントなどを読んで差分を計算し、
    /// 計算済みのコマンドを返す（実行は呼び出し側か <see cref="OperationRunner"/>）。
    /// </summary>
    public sealed class OperationResult
    {
        /// <summary>実行するコマンド（変更が無ければ null）。</summary>
        public IDocumentCommand Command { get; internal set; }
        /// <summary>失敗の理由のローカライズキー（成功なら null）。</summary>
        public string ErrorKey { get; internal set; }
        /// <summary>実行前にユーザーの確認が必要（例: 長さを縮めるとキーが範囲外に残る）。</summary>
        public bool NeedsConfirmation { get; internal set; }
        /// <summary>確認のメッセージのローカライズキー。</summary>
        public string ConfirmationKey { get; internal set; }
        public object[] ConfirmationArgs { get; internal set; }
        /// <summary>警告（ロック中のトラックを飛ばした、など）。</summary>
        public List<ValidationIssue> Warnings { get; } = new List<ValidationIssue>();

        /// <summary>キーにした（または変更した）チャンネル。</summary>
        public IReadOnlyList<ChannelId> CommittedChannels { get; internal set; } = Array.Empty<ChannelId>();
        /// <summary>OperationRunner で実行したか。</summary>
        public bool Executed { get; internal set; }

        public bool Success => ErrorKey == null;
        /// <summary>実行するものがあるか。</summary>
        public bool HasCommand => Command != null;

        /// <summary>ErrorKey の書式の引数（無ければ空）。</summary>
        public object[] ErrorArgs { get; internal set; } = Array.Empty<object>();
        /// <summary>利用者への通知（ローカライズのキー。失敗でも警告でもない。例: "layers.sessionOnlyNotice"）。</summary>
        public List<string> Notices { get; } = new List<string>();

        /// <summary>現在の言語のエラーメッセージ（成功なら null）。</summary>
        public string ErrorMessage => ErrorKey == null ? null : L10n.Format(ErrorKey, ErrorArgs);

        // ---- 公開の生成メソッド（Features などの別アセンブリのオペレーションが使う） ----

        /// <summary>コマンドを持つ成功の結果。committedChannels はキーにした（変更した）チャンネル。</summary>
        public static OperationResult Ok(IDocumentCommand command, IEnumerable<ChannelId> committedChannels = null)
        {
            var r = new OperationResult { Command = command };
            if (committedChannels != null) r.CommittedChannels = new List<ChannelId>(committedChannels);
            return r;
        }

        /// <summary>変更の無い成功の結果。</summary>
        public static OperationResult NoChange() => new OperationResult();

        /// <summary>失敗の結果（key はローカライズのキー。null なら "op.failed"）。</summary>
        public static OperationResult Error(string key, params object[] args) =>
            new OperationResult { ErrorKey = key ?? "op.failed", ErrorArgs = args ?? Array.Empty<object>() };

        /// <summary>実行前に確認が必要な結果（コマンドは確認の後に実行する）。</summary>
        public static OperationResult NeedsConfirm(IDocumentCommand command, string confirmationKey, params object[] args) =>
            new OperationResult { Command = command, NeedsConfirmation = true, ConfirmationKey = confirmationKey, ConfirmationArgs = args ?? Array.Empty<object>() };

        /// <summary>警告を足す（code はローカライズのキーを兼ねる）。自分を返す。</summary>
        public OperationResult AddWarning(string code, params object[] args)
        {
            if (!string.IsNullOrEmpty(code)) Warn(code, args);
            return this;
        }

        /// <summary>通知を足す（重複は足さない）。自分を返す。</summary>
        public OperationResult AddNotice(string key)
        {
            if (!string.IsNullOrEmpty(key) && !Notices.Contains(key)) Notices.Add(key);
            return this;
        }

        internal static OperationResult Fail(string key) => new OperationResult { ErrorKey = key };
        internal static OperationResult Empty() => new OperationResult();

        internal void Warn(string code, params object[] args) =>
            Warnings.Add(new ValidationIssue(ValidationSeverity.Warning, code, code, args));
    }

    /// <summary>オペレーションの結果をセッションで実行する。</summary>
    public static class OperationRunner
    {
        /// <summary>コマンドがあれば実行する。実行したら true。確認が必要な結果は実行しない。</summary>
        public static bool Run(EditSession session, OperationResult result, bool allowMerge = true)
        {
            if (session == null || result == null || !result.Success || result.NeedsConfirmation || result.Command == null) return false;
            result.Executed = session.Commands.Execute(result.Command, allowMerge);
            return result.Executed;
        }
    }
}
