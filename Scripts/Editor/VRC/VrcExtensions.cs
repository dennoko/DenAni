using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.PhysBone.Components;

namespace Dennokoworks.DenAni.Editor.Vrc
{
    /// <summary>VRCAvatarDescriptor を持つ最も近い祖先をアバターのルートにする（既定の Animator による解決より優先）。</summary>
    [DenAniExtension("vrc.avatarRoot", Order = 0)]
    public sealed class VrcAvatarRootResolver : IAvatarRootResolver
    {
        public int Priority => 100;

        public bool TryResolve(GameObject candidate, out GameObject root)
        {
            root = null;
            if (candidate == null) return false;
            var d = candidate.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (d == null) return false;
            root = d.gameObject;
            return true;
        }

        public IEnumerable<GameObject> EnumerateCandidates()
        {
            foreach (var d in FindCompat.FindAll<VRCAvatarDescriptor>())
            {
                if (d == null || EditorUtility.IsPersistent(d)) continue;
                yield return d.gameObject;
            }
        }
    }

    /// <summary>VRCAvatarDescriptor の Playable Layers（Base と Special）のコントローラーのクリップを候補にする。</summary>
    [DenAniExtension("vrc.playableLayerClips", Order = 0)]
    public sealed class VrcClipSourceProvider : IClipSourceProvider
    {
        public int Priority => 100;

        public IEnumerable<ClipSource> GetClips(GameObject avatarRoot)
        {
            var d = avatarRoot != null ? avatarRoot.GetComponent<VRCAvatarDescriptor>() : null;
            if (d == null) yield break;
            var seen = new HashSet<AnimationClip>();
            foreach (var layer in EnumerateLayers(d))
            {
                var controller = layer.animatorController;
                if (layer.isDefault || controller == null) continue;
                foreach (var c in controller.animationClips)
                    if (c != null && seen.Add(c)) yield return new ClipSource(c, c.name, layer.type.ToString());
            }
        }

        /// <summary>Base と Special の Playable Layers（カスタマイズしていなければ空）。</summary>
        public static IEnumerable<VRCAvatarDescriptor.CustomAnimLayer> EnumerateLayers(VRCAvatarDescriptor d)
        {
            if (d == null || !d.customizeAnimationLayers) yield break;
            if (d.baseAnimationLayers != null) foreach (var l in d.baseAnimationLayers) yield return l;
            if (d.specialAnimationLayers != null) foreach (var l in d.specialAnimationLayers) yield return l;
        }

        /// <summary>Playable Layers の AnimatorController（重複なし）。</summary>
        public static List<AnimatorController> GetControllers(VRCAvatarDescriptor d)
        {
            var result = new List<AnimatorController>();
            foreach (var l in EnumerateLayers(d))
                if (!l.isDefault && l.animatorController is AnimatorController ac && !result.Contains(ac)) result.Add(ac);
            return result;
        }
    }

    /// <summary>
    /// 保存・書き出し時: クリップが PhysBone の影響範囲の Transform をアニメーションするのに Is Animated が無効なら警告する。
    /// 修正は Is Animated を有効にする（Undo できる）。
    /// </summary>
    [DenAniExtension("vrc.physBoneAnimated", Order = 0)]
    public sealed class PhysBoneAnimatedValidator : IValidator
    {
        public const string Code = "vrc.physBoneNotAnimated";

        public string Id => "vrc.physBoneAnimated";
        public ValidationStage Stages => ValidationStage.Save | ValidationStage.Export;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            var root = context.AvatarRoot;
            if (root == null || context.Compiled == null) yield break;
            var infos = new List<PhysBoneInfo>();
            foreach (var pb in root.GetComponentsInChildren<VRCPhysBone>(true))
            {
                if (pb == null) continue;
                var r = pb.rootTransform != null ? pb.rootTransform : pb.transform;
                infos.Add(new PhysBoneInfo(pb, r, pb.ignoreTransforms, pb.isAnimated));
            }
            if (infos.Count == 0) yield break;
            var animated = PhysBoneCoverage.GetAnimatedTransforms(context.Compiled, root);
            foreach (var c in PhysBoneCoverage.FindConflicts(infos, animated))
            {
                var pb = (VRCPhysBone)c.Bone.Component;
                yield return new ValidationIssue(ValidationSeverity.Warning, Code, Code, pb.name, c.AnimatedTransforms.Count)
                {
                    Context = pb,
                    Source = Id,
                    Fix = () => SetAnimated(pb),
                };
            }
        }

        /// <summary>Is Animated を有効にする（Undo の記録とプレハブの上書きの記録をする）。</summary>
        public static void SetAnimated(VRCPhysBone pb)
        {
            if (pb == null || pb.isAnimated) return;
            Undo.RecordObject(pb, "Enable PhysBone Is Animated");
            pb.isAnimated = true;
            EditorUtility.SetDirty(pb);
            PrefabUtility.RecordPrefabInstancePropertyModifications(pb);
        }
    }

    /// <summary>開始時・書き出し時: Playable Layers のコントローラーで Write Defaults の On / Off が混在していたら警告する。</summary>
    [DenAniExtension("vrc.writeDefaults", Order = 0)]
    public sealed class ControllerWdScanner : IValidator
    {
        public const string Code = "vrc.wdMixed";

        public string Id => "vrc.writeDefaults";
        public ValidationStage Stages => ValidationStage.Start | ValidationStage.Export;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            var d = context.AvatarRoot != null ? context.AvatarRoot.GetComponent<VRCAvatarDescriptor>() : null;
            if (d == null) yield break;
            foreach (var ac in VrcClipSourceProvider.GetControllers(d))
            {
                var report = WriteDefaultsScanner.Scan(ac, ignoreEmptyStates: true);
                if (!report.IsMixed) continue;
                yield return new ValidationIssue(ValidationSeverity.Warning, Code, Code, ac.name, report.OnCount, report.OffCount)
                {
                    Context = ac,
                    Source = Id,
                };
            }
        }
    }

    /// <summary>Play Mode プレビューの間、エミュレーター（Av3Emulator、Gesture Manager）を止める。</summary>
    [DenAniExtension("vrc.emulatorGuard", Order = 0)]
    public sealed class EmulatorGuard : IPlayPreviewHook
    {
        public void OnPlayPreviewStart(GameObject avatarRoot) => EmulatorSuppressor.Suppress(EmulatorDetector.FindInScenes());
        public void OnPlayPreviewStop(GameObject avatarRoot) => EmulatorSuppressor.Restore();
    }

    /// <summary>開始時: 有効なエミュレーターがあれば知らせる（Play Mode プレビューの間は自動で止める）。</summary>
    [DenAniExtension("vrc.emulatorWarning", Order = 0)]
    public sealed class EmulatorGuardValidator : IValidator
    {
        public const string Code = "vrc.emulatorActive";

        public string Id => "vrc.emulatorWarning";
        public ValidationStage Stages => ValidationStage.Start;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            foreach (var e in EmulatorDetector.FindInScenes())
                yield return new ValidationIssue(ValidationSeverity.Info, Code, Code, e.GetType().Name, e.gameObject.name) { Context = e, Source = Id };
        }
    }

    /// <summary>VRC モジュールの文字列。</summary>
    [InitializeOnLoad]
    public static class VrcL10n
    {
        static VrcL10n() => RegisterAll();

        public static void RegisterAll()
        {
            Core.Localization.L10n.Register(PhysBoneAnimatedValidator.Code,
                "PhysBone「{0}」の範囲の Transform（{1} 個）をアニメーションしていますが、Is Animated が無効です",
                "The clip animates {1} transform(s) under PhysBone \"{0}\", but Is Animated is disabled");
            Core.Localization.L10n.Register(ControllerWdScanner.Code,
                "コントローラー「{0}」で Write Defaults の On（{1}）と Off（{2}）が混在しています",
                "Controller \"{0}\" mixes Write Defaults On ({1}) and Off ({2})");
            Core.Localization.L10n.Register(EmulatorGuardValidator.Code,
                "{0}（{1}）が有効です。Play Mode プレビューの間は一時的に無効にします",
                "{0} ({1}) is active. It will be disabled temporarily during Play Mode preview");
        }
    }
}
