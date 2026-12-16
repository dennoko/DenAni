using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEditor.Animations;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.VrcChecks
{
    /// <summary>
    /// VRC 向けの検査をパネルからまとめて実行する（WP5b）。VRC モジュール（DENANI_VRCSDK のときだけコンパイルされる）の検査器
    /// （ID が "vrc." で始まる <see cref="IValidator"/>: PhysBone の Is Animated、Write Defaults の混在、エミュレーター）を、
    /// 各検査器の対象の時点（Save → Export → Start の順に最初に当てはまるもの）で、今のセッションの内容に対して実行する。
    /// Features は VRC SDK を参照しないので、検査器は ExtensionRegistry 経由でだけ使う。
    /// </summary>
    public static class VrcCheckRunner
    {
        public const string ValidatorPrefix = "vrc.";
        /// <summary>SDK に依存しないクリップの検査（ループと終端、エモート。Features の ClipCheckValidators）の ID の接頭辞。</summary>
        public const string ClipCheckPrefix = "clipcheck.";

        /// <summary>VRC モジュールの検査器と、クリップの検査器（VRC SDK が無ければ後者だけ）。</summary>
        public static List<IValidator> GetValidators()
        {
            var result = new List<IValidator>();
            foreach (var v in ExtensionRegistry.GetAll<IValidator>())
            {
                if (v == null || v.Id == null) continue;
                if (v.Id.StartsWith(ValidatorPrefix, StringComparison.Ordinal) || v.Id.StartsWith(ClipCheckPrefix, StringComparison.Ordinal)) result.Add(v);
            }
            return result;
        }

        /// <summary>VRC モジュールが読み込まれているか（ID が "vrc." で始まる検査器が 1 つ以上あるか）。</summary>
        public static bool HasVrcModule
        {
            get
            {
                foreach (var v in GetValidators()) if (v.Id.StartsWith(ValidatorPrefix, StringComparison.Ordinal)) return true;
                return false;
            }
        }

        /// <summary>実行できる検査器があるか（VRC SDK が無くても、クリップの検査器があれば true）。</summary>
        public static bool HasChecks => GetValidators().Count > 0;

        /// <summary>検査器を実行する時点（Save → Export → Start の順に、対象に含まれる最初のもの）。</summary>
        public static ValidationStage ChooseStage(ValidationStage stages)
        {
            if ((stages & ValidationStage.Save) != 0) return ValidationStage.Save;
            if ((stages & ValidationStage.Export) != 0) return ValidationStage.Export;
            if ((stages & ValidationStage.Start) != 0) return ValidationStage.Start;
            if ((stages & ValidationStage.Manual) != 0) return ValidationStage.Manual;
            return ValidationStage.None;
        }

        /// <summary>検査器を今のセッションの内容で実行する（validators を省略すると VRC の検査器）。</summary>
        public static List<ValidationIssue> Run(EditSession session, IEnumerable<IValidator> validators = null)
        {
            var result = new List<ValidationIssue>();
            if (session == null) return result;
            CompiledClip save = null, export = null;
            foreach (var v in validators ?? GetValidators())
            {
                if (v == null) continue;
                var stage = ChooseStage(v.Stages);
                if (stage == ValidationStage.None) continue;
                CompiledClip compiled = null;
                if (stage == ValidationStage.Save || stage == ValidationStage.Manual) compiled = save ?? (save = session.Compiler.Compile(CompileMode.Save));
                else if (stage == ValidationStage.Export) compiled = export ?? (export = session.Compiler.Compile(CompileMode.Export));
                var ctx = new ValidationContext(stage)
                {
                    AvatarRoot = session.Avatar?.Root,
                    Avatar = session.Avatar,
                    Clip = session.TargetClip,
                    Compiled = compiled,
                    OwnAnimationModeActive = true,
                };
                result.AddRange(ValidationRunner.Run(new[] { v }, ctx));
            }
            return result;
        }

        /// <summary>
        /// アバターの Animator のコントローラーの Write Defaults を集計する（VRC SDK に依存しない。空のステートは数えない）。
        /// AnimatorController でなければ null。
        /// </summary>
        public static WriteDefaultsReport ScanAvatarAnimator(GameObject avatarRoot)
        {
            var animator = avatarRoot != null ? avatarRoot.GetComponent<Animator>() : null;
            var controller = animator != null ? animator.runtimeAnimatorController as AnimatorController : null;
            return controller != null ? WriteDefaultsScanner.Scan(controller, ignoreEmptyStates: true) : null;
        }
    }
}
