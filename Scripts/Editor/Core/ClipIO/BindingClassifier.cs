using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.ClipIO
{
    /// <summary>バインディングの分類（トラックの種類。ARCHITECTURE.md §4.2）。</summary>
    public enum BindingCategory
    {
        /// <summary>Humanoid の Muscle。</summary>
        Muscle = 0,
        /// <summary>RootT / RootQ。</summary>
        Root = 1,
        /// <summary>IK ゴール。</summary>
        IkGoal = 2,
        /// <summary>Transform（位置、回転、スケール）。</summary>
        Transform = 3,
        /// <summary>SkinnedMeshRenderer の BlendShape。</summary>
        BlendShape = 4,
        /// <summary>GameObject の有効状態（m_IsActive）。</summary>
        ActiveToggle = 5,
        /// <summary>その他の編集できる float。</summary>
        OtherFloat = 6,
        /// <summary>DenAni では編集しない float（マテリアルのプロパティ、型を解決できないもの）。そのまま書き戻す。</summary>
        Passthrough = 7,
        /// <summary>ObjectReference カーブ（保持するだけ）。</summary>
        ObjectReference = 8,
    }

    /// <summary>1 つのバインディングの分類結果。</summary>
    public sealed class BindingClassification
    {
        public BindingClassification(EditorCurveBinding binding, ChannelId channel, BindingCategory category, bool isMissing, bool isHumanoidBoneTransform)
        {
            Binding = binding;
            Channel = channel;
            Category = category;
            IsMissing = isMissing;
            IsHumanoidBoneTransform = isHumanoidBoneTransform;
        }

        public EditorCurveBinding Binding { get; }
        public ChannelId Channel { get; }
        public BindingCategory Category { get; }
        /// <summary>アバターに対象が無い（Missing。P1-GEN-07）。アバターを指定しないときは常に false。</summary>
        public bool IsMissing { get; }
        /// <summary>Humanoid ボーンのパスを持つ Transform カーブ（P1-POSE-15 の警告対象）。</summary>
        public bool IsHumanoidBoneTransform { get; }
        /// <summary>読み取り専用で書き戻すだけのトラックか。</summary>
        public bool IsPassthrough => Category == BindingCategory.Passthrough || Category == BindingCategory.ObjectReference;
        /// <summary>Humanoid のチャンネルか。</summary>
        public bool IsHumanoid => Category == BindingCategory.Muscle || Category == BindingCategory.Root || Category == BindingCategory.IkGoal;
    }

    /// <summary>分類に使うアバターの情報（任意）。</summary>
    public sealed class BindingClassifierContext
    {
        private readonly HashSet<string> m_HumanoidBonePaths = new HashSet<string>(StringComparer.Ordinal);

        private BindingClassifierContext(GameObject root)
        {
            Root = root;
        }

        /// <summary>アバターのルート（無ければ Missing と Humanoid ボーンの判定をしない）。</summary>
        public GameObject Root { get; }
        /// <summary>Humanoid ボーンのパス（ルートからの相対パス）。</summary>
        public IReadOnlyCollection<string> HumanoidBonePaths => m_HumanoidBonePaths;

        /// <summary>アバターのルートから作る。root が null ならアバター無しの文脈。</summary>
        public static BindingClassifierContext Create(GameObject root)
        {
            var ctx = new BindingClassifierContext(root);
            if (root == null) return ctx;
            var animator = root.GetComponent<Animator>();
            if (animator != null && animator.avatar != null && animator.avatar.isHuman)
            {
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                {
                    Transform t;
                    try { t = animator.GetBoneTransform((HumanBodyBones)i); }
                    catch (Exception) { t = null; }
                    if (t == null || !t.IsChildOf(root.transform)) continue;
                    ctx.m_HumanoidBonePaths.Add(AnimationUtility.CalculateTransformPath(t, root.transform));
                }
            }
            return ctx;
        }

        /// <summary>Humanoid ボーンのパスを直接指定して作る（テスト用）。</summary>
        public static BindingClassifierContext CreateWithBonePaths(GameObject root, IEnumerable<string> bonePaths)
        {
            var ctx = new BindingClassifierContext(root);
            if (bonePaths != null) foreach (var p in bonePaths) ctx.m_HumanoidBonePaths.Add(p ?? string.Empty);
            return ctx;
        }
    }

    /// <summary>
    /// EditorCurveBinding を ChannelId と分類に対応付ける（ClipReader、ClipWriter、書き出しで共通）。
    /// Humanoid: パスが空で型が Animator、プロパティが Muscle / RootT.x / LeftFootT.x などのもの。
    /// Passthrough: マテリアルのプロパティ（material.*）、型を解決できないもの、ObjectReference カーブ。
    /// </summary>
    public static class BindingClassifier
    {
        private const string MaterialPrefix = "material.";

        /// <summary>バインディングを ChannelId にする。</summary>
        public static ChannelId ToChannelId(EditorCurveBinding binding)
        {
            if (!binding.isPPtrCurve && string.IsNullOrEmpty(binding.path) && binding.type == typeof(Animator) &&
                HumanoidChannelNaming.TryParseHumanoidProperty(binding.propertyName, out var humanoid))
                return humanoid;
            if (binding.type == null) return ChannelId.ForBinding(binding.path ?? string.Empty, string.Empty, binding.propertyName ?? string.Empty);
            return ChannelId.ForBinding(binding.path ?? string.Empty, binding.type, binding.propertyName ?? string.Empty);
        }

        /// <summary>チャンネルだけから分類を決める（float カーブとして）。</summary>
        public static BindingCategory Categorize(ChannelId channel)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle: return BindingCategory.Muscle;
                case ChannelKind.Root: return BindingCategory.Root;
                case ChannelKind.IkGoal: return BindingCategory.IkGoal;
                case ChannelKind.Binding:
                {
                    var b = channel.Binding;
                    if (string.IsNullOrEmpty(b.TypeName) || b.ResolveType() == null) return BindingCategory.Passthrough;
                    if (b.PropertyName.StartsWith(MaterialPrefix, StringComparison.Ordinal)) return BindingCategory.Passthrough;
                    if (b.IsTransform) return BindingCategory.Transform;
                    if (b.IsBlendShape) return BindingCategory.BlendShape;
                    if (b.IsActiveToggle) return BindingCategory.ActiveToggle;
                    return BindingCategory.OtherFloat;
                }
                default:
                    return BindingCategory.Passthrough;
            }
        }

        /// <summary>Humanoid のチャンネル（Muscle / Root / IkGoal）か。</summary>
        public static bool IsHumanoidCategory(BindingCategory c) =>
            c == BindingCategory.Muscle || c == BindingCategory.Root || c == BindingCategory.IkGoal;

        /// <summary>バインディングを分類する。context が null ならアバター無しで分類する。</summary>
        public static BindingClassification Classify(EditorCurveBinding binding, BindingClassifierContext context = null)
        {
            var channel = ToChannelId(binding);
            var category = binding.isPPtrCurve ? BindingCategory.ObjectReference : Categorize(channel);
            bool missing = false;
            bool humanoidBone = false;
            var root = context?.Root;
            if (channel.Kind == ChannelKind.Binding && root != null)
            {
                try { missing = AnimationUtility.GetAnimatedObject(root, binding) == null; }
                catch (Exception) { missing = true; }
                if (category == BindingCategory.Transform && context.HumanoidBonePaths.Count > 0)
                {
                    foreach (var p in context.HumanoidBonePaths)
                    {
                        if (string.Equals(p, binding.path, StringComparison.Ordinal)) { humanoidBone = true; break; }
                    }
                }
            }
            return new BindingClassification(binding, channel, category, missing, humanoidBone);
        }

        /// <summary>
        /// ChannelId を書き込み用の EditorCurveBinding にする。型を解決できないバインディングは false（書き込めない）。
        /// </summary>
        public static bool TryGetEditorBinding(ChannelId channel, out EditorCurveBinding binding)
        {
            binding = default;
            switch (channel.Kind)
            {
                case ChannelKind.Muscle:
                case ChannelKind.Root:
                case ChannelKind.IkGoal:
                {
                    var name = HumanoidChannelNaming.GetHumanoidPropertyName(channel);
                    if (string.IsNullOrEmpty(name)) return false;
                    binding = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), name);
                    return true;
                }
                case ChannelKind.Binding:
                {
                    var key = channel.Binding;
                    var type = key.ResolveType();
                    if (type == null) return false;
                    binding = EditorCurveBinding.FloatCurve(key.Path, type, key.PropertyName);
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>ObjectReference カーブの書き込み用バインディング。型を解決できなければ false。</summary>
        public static bool TryGetObjectReferenceBinding(BindingKey key, out EditorCurveBinding binding)
        {
            binding = default;
            var type = key.ResolveType();
            if (type == null) return false;
            binding = EditorCurveBinding.PPtrCurve(key.Path, type, key.PropertyName);
            return true;
        }
    }
}
