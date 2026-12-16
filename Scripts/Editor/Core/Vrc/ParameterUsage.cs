using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using UnityEditor.Animations;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Vrc
{
    // IM9: クリップが使うパラメータの名前の表示（P2-VRC-07）。検査ではなく補助情報（メモ欄に出す）。
    // コントローラーの中でクリップを使うステートについて、そのステートに入る条件、再生の速度・時間などに使うパラメータを集める（SDK に依存しない）。
    // VRC SDK があれば、Expression Parameters の宣言（<see cref="IExpressionParametersProvider"/>）と照合する。

    /// <summary>Expression Parameters の 1 項目（VRC モジュールが SDK の型から作る）。</summary>
    public sealed class ExpressionParameterInfo
    {
        public ExpressionParameterInfo(string name, string valueType, bool saved, bool networkSynced, float defaultValue)
        {
            Name = name ?? string.Empty;
            ValueType = valueType ?? string.Empty;
            Saved = saved;
            NetworkSynced = networkSynced;
            DefaultValue = defaultValue;
        }

        public string Name { get; }
        /// <summary>"Int"、"Float"、"Bool"。</summary>
        public string ValueType { get; }
        public bool Saved { get; }
        public bool NetworkSynced { get; }
        public float DefaultValue { get; }
    }

    /// <summary>アバターの Expression Parameters を返す（拡張ポイント。VRC モジュールが実装する）。</summary>
    public interface IExpressionParametersProvider
    {
        IEnumerable<ExpressionParameterInfo> GetParameters(GameObject avatarRoot);
    }

    /// <summary>クリップが（コントローラーの中で）使うパラメータ 1 つ。</summary>
    public sealed class ParameterUsage
    {
        public ParameterUsage(string name)
        {
            Name = name;
        }

        public string Name { get; }
        /// <summary>コントローラーでの型（宣言が無ければ null）。</summary>
        public AnimatorControllerParameterType? Type { get; internal set; }
        /// <summary>使われ方（"FX / Wave: 遷移の条件 Wave == 1" のような短い説明）。</summary>
        public List<string> Uses { get; } = new List<string>();
        /// <summary>VRChat が自動で用意する組み込みパラメータか。</summary>
        public bool IsBuiltIn { get; internal set; }
        /// <summary>Expression Parameters に宣言があるか（宣言の一覧を渡さなかったら null）。</summary>
        public bool? InExpressionParameters { get; internal set; }
    }

    /// <summary>クリップを使うステートからパラメータを集める。</summary>
    public static class ParameterUsageFinder
    {
        /// <summary>VRChat の組み込みパラメータ（Expression Parameters に宣言しなくても使える）。</summary>
        public static readonly HashSet<string> BuiltInParameters = new HashSet<string>(StringComparer.Ordinal)
        {
            "IsLocal", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight",
            "AngularY", "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude", "Upright", "Grounded", "Seated",
            "AFK", "TrackingType", "VRMode", "MuteSelf", "InStation", "Earmuffs", "IsOnFriendsList", "AvatarVersion",
            "IsAnimatorEnabled", "ScaleModified", "ScaleFactor", "ScaleFactorInverse", "EyeHeightAsMeters",
            "EyeHeightAsPercent", "PreviewMode",
        };

        /// <summary>
        /// controller の中で clip を使うステートのパラメータ。declared を渡すと、Expression Parameters の宣言の有無を調べる。
        /// 結果は名前の順。
        /// </summary>
        public static List<ParameterUsage> Find(AnimatorController controller, AnimationClip clip, IEnumerable<ExpressionParameterInfo> declared = null)
        {
            var map = new Dictionary<string, ParameterUsage>(StringComparer.Ordinal);
            if (controller == null || clip == null) return new List<ParameterUsage>();
            var types = new Dictionary<string, AnimatorControllerParameterType>(StringComparer.Ordinal);
            foreach (var p in controller.parameters) types[p.name] = p.type;

            void Add(string name, string use)
            {
                if (string.IsNullOrEmpty(name)) return;
                if (!map.TryGetValue(name, out var u))
                {
                    u = new ParameterUsage(name) { IsBuiltIn = BuiltInParameters.Contains(name) };
                    if (types.TryGetValue(name, out var t)) u.Type = t;
                    map.Add(name, u);
                }
                if (!u.Uses.Contains(use)) u.Uses.Add(use);
            }

            var layers = controller.layers;
            for (int li = 0; li < layers.Length; li++)
            {
                var machine = layers[li].stateMachine;
                if (machine == null) continue;
                var targets = new List<(AnimatorState state, string path)>();
                var all = new List<(AnimatorStateMachine machine, AnimatorState state, string path)>();
                CollectStates(machine, string.Empty, all);
                foreach (var entry in all)
                {
                    bool hit = entry.state.motion != null && ContainsClip(entry.state.motion, clip, out _);
                    if (!hit) continue;
                    targets.Add((entry.state, entry.path));
                }
                foreach (var (state, path) in targets)
                {
                    string where = layers[li].name + " / " + path;
                    // ステート自身のパラメータ
                    if (state.timeParameterActive) Add(state.timeParameter, where + ": Motion Time");
                    if (state.speedParameterActive) Add(state.speedParameter, where + ": Speed");
                    if (state.mirrorParameterActive) Add(state.mirrorParameter, where + ": Mirror");
                    if (state.cycleOffsetParameterActive) Add(state.cycleOffsetParameter, where + ": Cycle Offset");
                    // BlendTree のパラメータ
                    if (state.motion is BlendTree) CollectBlendTree((BlendTree)state.motion, clip, where, Add);
                    // ステートに入る遷移の条件
                    foreach (var other in all)
                    {
                        foreach (var tr in other.state.transitions)
                            if (tr != null && tr.destinationState == state) AddConditions(tr.conditions, where, Add);
                    }
                    foreach (var tr in machine.anyStateTransitions)
                        if (tr != null && tr.destinationState == state) AddConditions(tr.conditions, where, Add);
                    foreach (var tr in machine.entryTransitions)
                        if (tr != null && tr.destinationState == state) AddConditions(tr.conditions, where, Add);
                }
            }

            if (declared != null)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var d in declared) if (d != null && !string.IsNullOrEmpty(d.Name)) names.Add(d.Name);
                foreach (var u in map.Values) u.InExpressionParameters = names.Contains(u.Name);
            }
            var list = new List<ParameterUsage>(map.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        /// <summary>メモ欄に出す文章（1 行 1 パラメータ。使われ方は 2 行目以降にインデント）。</summary>
        public static string FormatMemo(IReadOnlyList<ParameterUsage> usages, Func<string, string> localize)
        {
            var sb = new StringBuilder();
            if (usages == null) return string.Empty;
            foreach (var u in usages)
            {
                sb.Append(u.Name);
                if (u.Type.HasValue) sb.Append(" (").Append(u.Type.Value).Append(')');
                if (u.IsBuiltIn) sb.Append("  [").Append(localize("vrc.param.builtIn")).Append(']');
                else if (u.InExpressionParameters.HasValue)
                    sb.Append("  [").Append(localize(u.InExpressionParameters.Value ? "vrc.param.declared" : "vrc.param.notDeclared")).Append(']');
                sb.AppendLine();
                foreach (var use in u.Uses) sb.Append("    ").AppendLine(use);
            }
            return sb.ToString().TrimEnd();
        }

        private static void AddConditions(AnimatorCondition[] conditions, string where, Action<string, string> add)
        {
            if (conditions == null) return;
            foreach (var c in conditions)
                add(c.parameter, where + ": " + c.mode + " " + c.threshold.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void CollectBlendTree(BlendTree tree, AnimationClip clip, string where, Action<string, string> add)
        {
            if (tree == null || !ContainsClip(tree, clip, out _)) return;
            add(tree.blendParameter, where + ": Blend Tree " + tree.name);
            if (tree.blendType != BlendTreeType.Simple1D && tree.blendType != BlendTreeType.Direct) add(tree.blendParameterY, where + ": Blend Tree " + tree.name + " (Y)");
            foreach (var child in tree.children)
            {
                if (tree.blendType == BlendTreeType.Direct) add(child.directBlendParameter, where + ": Direct Blend " + tree.name);
                if (child.motion is BlendTree sub) CollectBlendTree(sub, clip, where, add);
            }
        }

        /// <summary>motion が clip を（BlendTree の中も含めて）使うか。</summary>
        public static bool ContainsClip(Motion motion, AnimationClip clip, out bool viaBlendTree)
        {
            viaBlendTree = false;
            if (motion == null || clip == null) return false;
            if (motion == clip) return true;
            if (motion is BlendTree tree)
            {
                foreach (var child in tree.children)
                {
                    if (ContainsClip(child.motion, clip, out _))
                    {
                        viaBlendTree = true;
                        return true;
                    }
                }
            }
            return false;
        }

        private static void CollectStates(AnimatorStateMachine machine, string prefix, List<(AnimatorStateMachine, AnimatorState, string)> result)
        {
            foreach (var cs in machine.states)
                if (cs.state != null) result.Add((machine, cs.state, prefix + cs.state.name));
            foreach (var sub in machine.stateMachines)
                if (sub.stateMachine != null) CollectStates(sub.stateMachine, prefix + sub.stateMachine.name + "/", result);
        }
    }
}
