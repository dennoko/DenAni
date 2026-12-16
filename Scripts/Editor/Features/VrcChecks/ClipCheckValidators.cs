using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Editor.Features.VrcChecks
{
    /// <summary>
    /// ループと終端の検査（P2-VRC-04）。保存と書き出しで自動で実行する。VRC SDK に依存しない（<see cref="LoopChecks"/> の結果を検査結果にするだけ）。
    /// 先頭と末尾の差の検査結果のコードは <see cref="LoopChecks.MismatchCode"/>。Channel に最も差の大きいチャンネルが入るので、
    /// 「ループ合わせ」（<see cref="ILoopFitLauncher"/>）へ誘導できる。
    /// </summary>
    [DenAniExtension("clipcheck.loop", Order = 0)]
    public sealed class LoopEndValidator : IValidator
    {
        public string Id => "clipcheck.loop";
        public ValidationStage Stages => ValidationStage.Save | ValidationStage.Export | ValidationStage.Manual;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            if (context.Compiled == null) yield break;
            var report = LoopChecks.Analyze(context.Compiled);
            if (report.LoopTime && report.Mismatches.Count > 0)
            {
                var worst = report.Worst;
                yield return new ValidationIssue(ValidationSeverity.Warning, LoopChecks.MismatchCode, LoopChecks.MismatchCode,
                    report.Mismatches.Count, worst.Label, worst.Delta.ToString("0.###"))
                {
                    Channel = worst.Channel,
                    Source = Id,
                };
            }
            if (report.LoopTime && report.HasHumanoid && !report.LoopPose)
                yield return new ValidationIssue(ValidationSeverity.Info, LoopChecks.NoLoopPoseCode, LoopChecks.NoLoopPoseCode) { Source = Id };
            if (report.LooksLikeLoop)
                yield return new ValidationIssue(ValidationSeverity.Info, LoopChecks.LooksLikeLoopCode, LoopChecks.LooksLikeLoopCode) { Source = Id };
        }
    }

    /// <summary>
    /// エモート用の検査（P2-VRC-05）: Hips の移動量、足の滑り、1 フレーム目と末尾のポーズ。
    /// 使うクリップが Action レイヤーのエモートかどうかは分からないので、自動では実行しない（<see cref="ValidationStage.Manual"/>。
    /// VRC チェックのパネルの「検査を実行」で動く）。基準のポーズ（Locomotion との境）を指定する実行は <see cref="EmoteCheckIssues.Build"/>。
    /// </summary>
    [DenAniExtension("clipcheck.emote", Order = 10)]
    public sealed class EmoteValidator : IValidator
    {
        public string Id => "clipcheck.emote";
        public ValidationStage Stages => ValidationStage.Manual;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            if (context.Compiled == null) return new ValidationIssue[0];
            return EmoteCheckIssues.Build(EmoteChecks.Analyze(context.Compiled), Id);
        }
    }

    /// <summary>エモートの検査の結果（<see cref="EmoteReport"/>）を検査結果に変える。</summary>
    public static class EmoteCheckIssues
    {
        public static List<ValidationIssue> Build(EmoteReport report, string source, EmoteCheckOptions options = null)
        {
            options = options ?? new EmoteCheckOptions();
            var list = new List<ValidationIssue>();
            if (report == null) return list;
            if (report.HasRoot && (report.HipsHorizontal > options.HipsMaxHorizontal || report.HipsVertical > options.HipsMaxVertical))
                list.Add(new ValidationIssue(ValidationSeverity.Warning, EmoteChecks.HipsCode, EmoteChecks.HipsCode,
                    report.HipsHorizontal.ToString("0.##"), report.HipsVertical.ToString("0.##")) { Source = source });
            foreach (var s in report.FootSlides)
                list.Add(new ValidationIssue(ValidationSeverity.Warning, EmoteChecks.FootSlideCode, EmoteChecks.FootSlideCode,
                    s.Goal == 0 ? "L" : "R", s.StartFrame, s.EndFrame, s.Distance.ToString("0.###")) { Source = source });
            if (report.UsedReference)
            {
                if (report.StartMismatches.Count > 0)
                    list.Add(Edge(EmoteChecks.StartPoseCode, report.StartMismatches, source));
                if (report.EndMismatches.Count > 0)
                    list.Add(Edge(EmoteChecks.EndPoseCode, report.EndMismatches, source));
            }
            else if (report.StartMismatches.Count > 0)
                list.Add(Edge(EmoteChecks.EdgeMismatchCode, report.StartMismatches, source));
            return list;
        }

        private static ValidationIssue Edge(string code, List<ChannelDelta> mismatches, string source)
        {
            var worst = mismatches[0];
            return new ValidationIssue(ValidationSeverity.Warning, code, code, mismatches.Count, worst.Label, worst.Delta.ToString("0.###"))
            {
                Channel = worst.Channel,
                Source = source,
            };
        }
    }
}
