using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Localization;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Extensibility
{
    /// <summary>検査を行う時点。</summary>
    [Flags]
    public enum ValidationStage
    {
        None = 0,
        /// <summary>セッションの開始前（P1-SES-07）。</summary>
        Start = 1,
        /// <summary>保存の前。</summary>
        Save = 2,
        /// <summary>VRC 向け書き出しの前（P1-VRC-02）。</summary>
        Export = 4,
        /// <summary>パネルから明示的に実行したときだけ（保存・書き出し・開始では自動で実行しない。例: エモート用の検査）。</summary>
        Manual = 8,
        All = Start | Save | Export,
    }

    /// <summary>検査結果の重さ。Error は開始や書き出しを止める。</summary>
    public enum ValidationSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    /// <summary>
    /// 検査結果の 1 項目。メッセージはローカライズのキー（<see cref="MessageKey"/>）と引数で持ち、表示時に解決する。
    /// </summary>
    public sealed class ValidationIssue
    {
        public ValidationIssue(ValidationSeverity severity, string code, string messageKey, params object[] args)
        {
            Severity = severity;
            Code = code ?? string.Empty;
            MessageKey = messageKey ?? Code;
            Args = args ?? Array.Empty<object>();
        }

        public ValidationSeverity Severity { get; }
        /// <summary>機械可読なコード（例: "export.fxContainsMuscle"）。</summary>
        public string Code { get; }
        /// <summary>ローカライズのキー。</summary>
        public string MessageKey { get; }
        public object[] Args { get; }
        /// <summary>対象のチャンネル（任意）。</summary>
        public ChannelId Channel { get; set; }
        /// <summary>対象のオブジェクト（任意。クリックで選択するなど）。</summary>
        public UnityEngine.Object Context { get; set; }
        /// <summary>検査器の ID（<see cref="IValidator.Id"/>）。</summary>
        public string Source { get; set; }
        /// <summary>
        /// 自動修正（任意）。実行するとアバターなどを変更する。ユーザーが明示的に実行したときだけ呼ぶこと（P1-SES-11 の例外）。
        /// </summary>
        public Action Fix { get; set; }

        /// <summary>現在の言語のメッセージ。</summary>
        public string Message => L10n.Format(MessageKey, Args);

        public bool IsError => Severity == ValidationSeverity.Error;

        public override string ToString() => $"[{Severity}] {Code}: {Message}" + (Channel.IsValid ? $" ({Channel})" : "");
    }

    /// <summary>検査の入力。項目は時点によって null がありうる。</summary>
    public sealed class ValidationContext
    {
        public ValidationContext(ValidationStage stage)
        {
            Stage = stage;
        }

        public ValidationStage Stage { get; }
        /// <summary>アバターのルート（開始前の検査では指定されたもの）。</summary>
        public GameObject AvatarRoot { get; set; }
        /// <summary>セッションのアバター情報（セッション中だけ）。</summary>
        public AvatarContext Avatar { get; set; }
        /// <summary>編集対象のクリップ（開始前の検査、保存）。</summary>
        public AnimationClip Clip { get; set; }
        /// <summary>検査の対象のコンパイル結果（保存・書き出し）。</summary>
        public CompiledClip Compiled { get; set; }
        /// <summary>書き出しのプロファイルの ID（書き出しだけ）。</summary>
        public string ExportProfileId { get; set; }
        /// <summary>DenAni 自身の AnimationMode のドライバが動いているか（外部の AnimationMode の判定に使う）。</summary>
        public bool OwnAnimationModeActive { get; set; }
    }

    /// <summary>
    /// 検査器（拡張ポイント）。開始時、保存時、書き出し時に呼ばれる。結果は標準の「検査」パネルに出る。
    /// 実装は [DenAniExtension] を付けると ExtensionRegistry が自動で登録する（引数なしのコンストラクタが必要）。
    /// </summary>
    public interface IValidator
    {
        string Id { get; }
        /// <summary>対象の時点。</summary>
        ValidationStage Stages { get; }
        IEnumerable<ValidationIssue> Validate(ValidationContext context);
    }

    /// <summary>検査器をまとめて実行する。例外は捕まえて Error の項目にする。</summary>
    public static class ValidationRunner
    {
        public const string ValidatorFailedCode = "validator.failed";

        /// <summary>stage に該当する検査器をすべて実行する。</summary>
        public static List<ValidationIssue> Run(IEnumerable<IValidator> validators, ValidationContext context)
        {
            var result = new List<ValidationIssue>();
            if (validators == null || context == null) return result;
            foreach (var v in validators)
            {
                if (v == null || (v.Stages & context.Stage) == 0) continue;
                try
                {
                    var issues = v.Validate(context);
                    if (issues == null) continue;
                    foreach (var issue in issues)
                    {
                        if (issue == null) continue;
                        if (string.IsNullOrEmpty(issue.Source)) issue.Source = v.Id;
                        result.Add(issue);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    result.Add(new ValidationIssue(ValidationSeverity.Warning, ValidatorFailedCode, "validator.failed", v.Id, e.Message) { Source = v.Id });
                }
            }
            return result;
        }

        /// <summary>Error が含まれるか。</summary>
        public static bool HasErrors(IEnumerable<ValidationIssue> issues)
        {
            if (issues == null) return false;
            foreach (var i in issues) if (i != null && i.IsError) return true;
            return false;
        }
    }
}
