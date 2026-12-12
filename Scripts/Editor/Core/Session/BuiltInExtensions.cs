using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>既定のアバターのルートの解決: Animator を持つ最も近い祖先（自分を含む）。</summary>
    [DenAniExtension("core.animatorRoot", Order = 1000)]
    public sealed class AnimatorAvatarRootResolver : IAvatarRootResolver
    {
        public int Priority => 0;

        public bool TryResolve(GameObject candidate, out GameObject root)
        {
            root = FindNearestAnimatorRoot(candidate);
            return root != null;
        }

        public IEnumerable<GameObject> EnumerateCandidates()
        {
            foreach (var a in FindCompat.FindAll<Animator>())
            {
                if (a == null || EditorUtility.IsPersistent(a)) continue;
                var parent = a.transform.parent;
                if (parent != null && parent.GetComponentInParent<Animator>(true) != null) continue;
                yield return a.gameObject;
            }
        }

        /// <summary>Animator を持つ最も近い祖先（自分を含む）。無ければ null。</summary>
        public static GameObject FindNearestAnimatorRoot(GameObject candidate)
        {
            if (candidate == null) return null;
            var a = candidate.GetComponentInParent<Animator>(true);
            return a != null ? a.gameObject : null;
        }
    }

    /// <summary>既定のクリップの候補: Animator のコントローラが参照するクリップ。</summary>
    [DenAniExtension("core.animatorClips", Order = 1000)]
    public sealed class AnimatorControllerClipSourceProvider : IClipSourceProvider
    {
        public int Priority => 0;

        public IEnumerable<ClipSource> GetClips(GameObject avatarRoot)
        {
            var animator = avatarRoot != null ? avatarRoot.GetComponent<Animator>() : null;
            var controller = animator != null ? animator.runtimeAnimatorController : null;
            if (controller == null) yield break;
            var seen = new HashSet<AnimationClip>();
            foreach (var c in controller.animationClips)
                if (c != null && seen.Add(c)) yield return new ClipSource(c, c.name, controller.name);
        }
    }

    /// <summary>開始時の検査: アバターの状態（非アクティブ、Optimize Game Objects、Generic、ほかの AnimationMode）。</summary>
    [DenAniExtension("core.startAvatar", Order = 0)]
    public sealed class AvatarStartValidator : IValidator
    {
        public string Id => "core.startAvatar";
        public ValidationStage Stages => ValidationStage.Start;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            var root = context.AvatarRoot;
            if (root == null) yield break;
            if (!root.activeInHierarchy)
                yield return new ValidationIssue(ValidationSeverity.Error, "start.inactive", "start.inactive", root.name) { Context = root };
            var animator = root.GetComponent<Animator>();
            if (animator != null)
            {
                if (!animator.hasTransformHierarchy)
                    yield return new ValidationIssue(ValidationSeverity.Error, "start.optimizedHierarchy", "start.optimizedHierarchy", root.name) { Context = root };
                if (animator.avatar == null || !animator.avatar.isHuman)
                    yield return new ValidationIssue(ValidationSeverity.Info, "start.genericAvatar", "start.genericAvatar", root.name) { Context = root };
                else if (!animator.avatar.isValid)
                    yield return new ValidationIssue(ValidationSeverity.Error, "start.invalidAvatar", "start.invalidAvatar", root.name) { Context = root };
            }
            if (AnimationModeCompat.IsAnyActive && !context.OwnAnimationModeActive)
                yield return new ValidationIssue(ValidationSeverity.Error, "start.externalAnimationMode", "start.externalAnimationMode");
        }
    }

    /// <summary>保存時・書き出し時の検査: 対象が見つからないパス、Humanoid ボーンの Transform カーブ。</summary>
    [DenAniExtension("core.bindings", Order = 0)]
    public sealed class BindingTargetValidator : IValidator
    {
        public string Id => "core.bindings";
        public ValidationStage Stages => ValidationStage.Save | ValidationStage.Export;

        public IEnumerable<ValidationIssue> Validate(ValidationContext context)
        {
            var compiled = context.Compiled;
            var root = context.AvatarRoot;
            if (compiled == null || root == null) yield break;
            var bonePaths = context.Avatar != null ? new HashSet<string>(context.Avatar.HumanoidBonePaths) : null;
            bool humanoid = context.Avatar != null && context.Avatar.IsHumanoid;
            foreach (var kv in compiled.Curves)
            {
                var ch = kv.Key;
                if (ch.Kind != ChannelKind.Binding || kv.Value.IsPassthrough) continue;
                if (!BindingClassifier.TryGetEditorBinding(ch, out var binding)) continue;
                if (AnimationUtility.GetAnimatedObject(root, binding) == null)
                {
                    yield return new ValidationIssue(ValidationSeverity.Warning, ClipReader.MissingPathCode, "issue.missingPath", ch.Binding.Path, ch.Binding.PropertyName) { Channel = ch };
                    continue;
                }
                if (humanoid && bonePaths != null && ch.Binding.IsTransform && bonePaths.Contains(ch.Binding.Path))
                    yield return new ValidationIssue(ValidationSeverity.Warning, ClipReader.HumanoidBoneTransformCode, "issue.humanoidBoneTransform", ch.Binding.Path) { Channel = ch };
            }
        }
    }
}
