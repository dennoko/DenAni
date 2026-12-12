using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Editor.Core.Export
{
    /// <summary>
    /// 書き出しのプロファイルの共通部分。チャンネルを「含める」「異物（Foreign）」に分け、
    /// 異物は ExcludeForeign が false なら Error（書き出さない）、true なら Info（除外して書き出す）にする（P1-VRC-01〜04）。
    /// </summary>
    public abstract class ExportProfileBase : IExportProfile
    {
        public const string ForeignCode = "export.foreign";
        public const string EmptyCode = "export.empty";

        public abstract string Id { get; }
        public abstract string DisplayNameKey { get; }
        public abstract IEnumerable<ExportTarget> Plan(CompiledClip clip, ExportOptions options);

        /// <summary>このプロファイルで書き出すチャンネルか。</summary>
        protected abstract bool Includes(ChannelId channel);

        /// <summary>含めないチャンネルのうち、異物として扱うもの（false なら警告なしで除く）。</summary>
        protected virtual bool IsForeign(ChannelId channel) => true;

        public virtual IEnumerable<ValidationIssue> Validate(CompiledClip clip, ExportOptions options)
        {
            var issues = new List<ValidationIssue>();
            if (clip == null) return issues;
            bool exclude = options != null && options.ExcludeForeign;
            int included = 0;
            foreach (var ch in clip.Channels)
            {
                if (Includes(ch)) { included++; continue; }
                if (!IsForeign(ch)) continue;
                issues.Add(new ValidationIssue(exclude ? ValidationSeverity.Info : ValidationSeverity.Error, ForeignCode,
                    exclude ? "export.foreignExcluded" : "export.foreign", ch.ToString(), Id) { Channel = ch, Source = Id });
            }
            if (included == 0 && clip.ObjectReferenceTracks.Count == 0)
                issues.Add(new ValidationIssue(ValidationSeverity.Warning, EmptyCode, "export.empty", Id) { Source = Id });
            return issues;
        }

        /// <summary>clip のうち Includes のチャンネル。</summary>
        protected List<ChannelId> Collect(CompiledClip clip)
        {
            var list = new List<ChannelId>();
            if (clip == null) return list;
            foreach (var ch in clip.Channels)
                if (Includes(ch)) list.Add(ch);
            return list;
        }

        /// <summary>Humanoid のチャンネル（Muscle、Root、IK ゴール）か。</summary>
        public static bool IsHumanoid(ChannelId ch) => ch.IsHumanoid;

        /// <summary>指のMuscle か。</summary>
        public static bool IsFingerMuscle(ChannelId ch) =>
            ch.Kind == ChannelKind.Muscle && HumanChannels.TryGetPart(ch, out var part) &&
            (part == HumanPart.LeftFingers || part == HumanPart.RightFingers);
    }

    /// <summary>Action レイヤー用: Humanoid のチャンネルとイベント。Generic のチャンネルは異物。</summary>
    [DenAniExtension("vrc.action", Order = 0)]
    public sealed class ActionExportProfile : ExportProfileBase
    {
        public const string ProfileId = "vrc.action";
        public override string Id => ProfileId;
        public override string DisplayNameKey => "export.profile.action";
        protected override bool Includes(ChannelId channel) => IsHumanoid(channel);

        public override IEnumerable<ExportTarget> Plan(CompiledClip clip, ExportOptions options)
        {
            yield return new ExportTarget("action", options?.ActionSuffix ?? "_Action", Collect(clip), includeEvents: true, includeObjectReferences: false);
        }

        public override IEnumerable<ValidationIssue> Validate(CompiledClip clip, ExportOptions options)
        {
            var issues = new List<ValidationIssue>(base.Validate(clip, options));
            if (clip != null && clip.ObjectReferenceTracks.Count > 0)
            {
                bool exclude = options != null && options.ExcludeForeign;
                issues.Add(new ValidationIssue(exclude ? ValidationSeverity.Info : ValidationSeverity.Error, ForeignCode,
                    exclude ? "export.foreignExcluded" : "export.foreign", "ObjectReference", Id) { Source = Id });
            }
            return issues;
        }
    }

    /// <summary>Gesture レイヤー用: 指の Muscle だけ。ほかの Humanoid のチャンネルは異物、Generic は警告して除く。</summary>
    [DenAniExtension("vrc.gesture", Order = 10)]
    public sealed class GestureExportProfile : ExportProfileBase
    {
        public const string ProfileId = "vrc.gesture";
        public const string GenericIgnoredCode = "export.gesture.genericIgnored";
        public override string Id => ProfileId;
        public override string DisplayNameKey => "export.profile.gesture";
        protected override bool Includes(ChannelId channel) => IsFingerMuscle(channel);
        protected override bool IsForeign(ChannelId channel) => IsHumanoid(channel);

        public override IEnumerable<ExportTarget> Plan(CompiledClip clip, ExportOptions options)
        {
            yield return new ExportTarget("gesture", options?.GestureSuffix ?? "_Gesture", Collect(clip), includeEvents: false, includeObjectReferences: false);
        }

        public override IEnumerable<ValidationIssue> Validate(CompiledClip clip, ExportOptions options)
        {
            var issues = new List<ValidationIssue>(base.Validate(clip, options));
            if (clip == null) return issues;
            foreach (var ch in clip.Channels)
            {
                if (!IsHumanoid(ch))
                    issues.Add(new ValidationIssue(ValidationSeverity.Warning, GenericIgnoredCode, "export.gesture.genericIgnored", ch.ToString()) { Channel = ch, Source = Id });
            }
            return issues;
        }
    }

    /// <summary>FX レイヤー用: Generic のチャンネルと ObjectReference。Humanoid のチャンネルは異物。</summary>
    [DenAniExtension("vrc.fx", Order = 20)]
    public sealed class FxExportProfile : ExportProfileBase
    {
        public const string ProfileId = "vrc.fx";
        public override string Id => ProfileId;
        public override string DisplayNameKey => "export.profile.fx";
        protected override bool Includes(ChannelId channel) => channel.Kind == ChannelKind.Binding;

        public override IEnumerable<ExportTarget> Plan(CompiledClip clip, ExportOptions options)
        {
            yield return new ExportTarget("fx", options?.FxSuffix ?? "_FX", Collect(clip), includeEvents: true, includeObjectReferences: true);
        }
    }

    /// <summary>分割: Humanoid（とイベント）を Action に、Generic（と ObjectReference）を FX に書き出す。異物は無い。</summary>
    [DenAniExtension("vrc.split", Order = 30)]
    public sealed class SplitExportProfile : ExportProfileBase
    {
        public const string ProfileId = "vrc.split";
        public override string Id => ProfileId;
        public override string DisplayNameKey => "export.profile.split";
        protected override bool Includes(ChannelId channel) => true;

        public override IEnumerable<ExportTarget> Plan(CompiledClip clip, ExportOptions options)
        {
            var humanoid = new List<ChannelId>();
            var generic = new List<ChannelId>();
            if (clip != null)
            {
                foreach (var ch in clip.Channels)
                {
                    if (IsHumanoid(ch)) humanoid.Add(ch);
                    else generic.Add(ch);
                }
            }
            if (humanoid.Count > 0)
                yield return new ExportTarget("action", options?.ActionSuffix ?? "_Action", humanoid, includeEvents: true, includeObjectReferences: false);
            if (generic.Count > 0 || (clip != null && clip.ObjectReferenceTracks.Count > 0))
                yield return new ExportTarget("fx", options?.FxSuffix ?? "_FX", generic, includeEvents: humanoid.Count == 0, includeObjectReferences: true);
        }
    }
}
