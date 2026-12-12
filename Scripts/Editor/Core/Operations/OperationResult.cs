using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Commands;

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
