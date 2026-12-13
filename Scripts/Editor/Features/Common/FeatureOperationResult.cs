using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;

namespace Dennokoworks.DenAni.Editor.Features.Common
{
    /// <summary>
    /// Features のオペレーションの結果。オペレーションは「コマンドを作るだけ」で、実行は <see cref="FeatureOperations.Run"/>
    /// か session.Execute(result.Command) で行う。
    /// Core の <see cref="OperationResult"/> への薄いアダプター（WP5b）: <see cref="ToOperationResult"/> で同じ内容の Core の結果を作れるので、
    /// UI の <c>PanelContext.Run</c> / <c>Report</c> にそのまま渡せる。警告と通知をキーの文字列で持つ点だけが Core と違う。
    /// </summary>
    public sealed class FeatureOperationResult
    {
        private FeatureOperationResult() { }

        /// <summary>実行するコマンド（変更が無ければ null）。</summary>
        public IDocumentCommand Command { get; private set; }
        /// <summary>失敗の理由（ローカライズのキー）。成功なら null。</summary>
        public string ErrorKey { get; private set; }
        /// <summary>ErrorKey の書式の引数。</summary>
        public object[] ErrorArgs { get; private set; } = Array.Empty<object>();
        /// <summary>警告（ローカライズのキー）。失敗ではない。</summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>利用者への通知（ローカライズのキー。例: "layers.sessionOnlyNotice"）。</summary>
        public List<string> Notices { get; } = new List<string>();
        /// <summary>変更の対象になったチャンネル（表示の更新などに使う。任意）。</summary>
        public List<ChannelId> AffectedChannels { get; } = new List<ChannelId>();
        /// <summary>実行したか（<see cref="FeatureOperations.Run"/> が設定する）。</summary>
        public bool Executed { get; internal set; }

        public bool Success => ErrorKey == null;
        public bool HasCommand => Command != null;

        /// <summary>コマンドを持つ成功の結果。</summary>
        public static FeatureOperationResult Ok(IDocumentCommand command) => new FeatureOperationResult { Command = command };

        /// <summary>変更の無い成功の結果。</summary>
        public static FeatureOperationResult NoChange() => new FeatureOperationResult();

        /// <summary>失敗の結果。</summary>
        public static FeatureOperationResult Error(string key, params object[] args) =>
            new FeatureOperationResult { ErrorKey = key ?? "op.failed", ErrorArgs = args ?? Array.Empty<object>() };

        /// <summary>
        /// 同じ内容の Core の <see cref="OperationResult"/> を作る（警告は Warning の ValidationIssue、AffectedChannels は CommittedChannels）。
        /// 呼ぶたびに新しいものを作る（実行済みかどうかも写す）。
        /// </summary>
        public OperationResult ToOperationResult()
        {
            var r = Success ? OperationResult.Ok(Command, AffectedChannels) : OperationResult.Error(ErrorKey, ErrorArgs);
            foreach (var w in Warnings) r.AddWarning(w);
            foreach (var n in Notices) r.AddNotice(n);
            return r;
        }

        /// <summary>Core の結果へ暗黙に変換する（<see cref="ToOperationResult"/>）。</summary>
        public static implicit operator OperationResult(FeatureOperationResult result) => result?.ToOperationResult();

        public override string ToString() =>
            Success ? $"FeatureOperationResult({(Command != null ? Command.LabelKey : "no change")})" : $"FeatureOperationResult(error={ErrorKey})";
    }

    /// <summary>Features のオペレーションの実行。</summary>
    public static class FeatureOperations
    {
        /// <summary>結果のコマンドをセッションで実行する。失敗・変更なしなら false。</summary>
        public static bool Run(EditSession session, FeatureOperationResult result, bool allowMerge = true)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (result == null || !result.Success || result.Command == null) return false;
            result.Executed = OperationRunner.Run(session, result.ToOperationResult(), allowMerge);
            return result.Executed;
        }
    }

    /// <summary>IDocumentMutationContext の補助。</summary>
    public static class MutationContextExtensions
    {
        /// <summary>
        /// トラックを介さずに、チャンネルのコンパイル結果が変わることを ChangeSet に記録する（拡張データがステージの入力になるとき）。
        /// コンテキストが標準の <see cref="DocumentMutationContext"/> でなければ何もしない
        /// （その場合でも、拡張の変更は ChangeSet.Extensions に記録され、ステージ側が拡張の現在のチャンネルを作り直す）。
        /// </summary>
        public static void MarkChannelsChanged(this IDocumentMutationContext ctx, IEnumerable<ChannelId> channels)
        {
            if (!(ctx is DocumentMutationContext d) || channels == null) return;
            foreach (var ch in channels) d.Changes.RecordChannelChanged(ch);
        }
    }
}
