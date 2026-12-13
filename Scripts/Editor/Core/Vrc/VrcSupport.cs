using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Editor.Core.Vrc
{
    // VRC モジュール（Scripts/Editor/VRC。DENANI_VRCSDK のときだけコンパイルされる）が使う、SDK に依存しない計算。
    // SDK の型に触れないので、VRC を参照しないテストから検査できる。

    /// <summary>PhysBone 1 つの情報（SDK の型から VRC モジュールが作る）。</summary>
    public sealed class PhysBoneInfo
    {
        public PhysBoneInfo(Object component, Transform root, IEnumerable<Transform> ignoreTransforms, bool isAnimated)
        {
            Component = component;
            Root = root;
            if (ignoreTransforms != null) foreach (var t in ignoreTransforms) if (t != null) Ignore.Add(t);
            IsAnimated = isAnimated;
        }

        /// <summary>PhysBone のコンポーネント（修正の対象）。</summary>
        public Object Component { get; }
        /// <summary>揺れものの根元（rootTransform。未指定ならコンポーネントの Transform）。</summary>
        public Transform Root { get; }
        public List<Transform> Ignore { get; } = new List<Transform>();
        public bool IsAnimated { get; }
    }

    /// <summary>アニメーションしている Transform と、Is Animated が無効な PhysBone の重なり。</summary>
    public sealed class PhysBoneConflict
    {
        public PhysBoneConflict(PhysBoneInfo bone, List<Transform> animated)
        {
            Bone = bone;
            AnimatedTransforms = animated;
        }

        public PhysBoneInfo Bone { get; }
        /// <summary>PhysBone の影響範囲にある、クリップがアニメーションする Transform。</summary>
        public List<Transform> AnimatedTransforms { get; }
    }

    /// <summary>
    /// PhysBone の影響範囲（根元とその子孫。Ignore の Transform とその子孫は除く）と、クリップがアニメーションする Transform の重なりを調べる。
    /// </summary>
    public static class PhysBoneCoverage
    {
        /// <summary>PhysBone が動かす Transform（根元を含む）。</summary>
        public static HashSet<Transform> GetAffected(PhysBoneInfo bone)
        {
            var result = new HashSet<Transform>();
            if (bone?.Root == null) return result;
            var ignore = new HashSet<Transform>(bone.Ignore);
            var stack = new Stack<Transform>();
            stack.Push(bone.Root);
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (ignore.Contains(t)) continue;
                result.Add(t);
                for (int i = 0; i < t.childCount; i++) stack.Push(t.GetChild(i));
            }
            return result;
        }

        /// <summary>
        /// コンパイル結果がアニメーションする Transform（Transform のバインディングのパスを avatarRoot から解決したもの）。
        /// extra には Humanoid の Muscle で動くボーンなど、呼び出し側で求めた Transform を足せる。
        /// </summary>
        public static HashSet<Transform> GetAnimatedTransforms(CompiledClip compiled, GameObject avatarRoot, IEnumerable<Transform> extra = null)
        {
            var result = new HashSet<Transform>();
            if (avatarRoot != null && compiled != null)
            {
                foreach (var kv in compiled.Curves)
                {
                    var ch = kv.Key;
                    if (ch.Kind != ChannelKind.Binding || !ch.Binding.IsTransform) continue;
                    var path = ch.Binding.Path;
                    var t = string.IsNullOrEmpty(path) ? avatarRoot.transform : avatarRoot.transform.Find(path);
                    if (t != null) result.Add(t);
                }
            }
            if (extra != null) foreach (var t in extra) if (t != null) result.Add(t);
            return result;
        }

        /// <summary>Is Animated が無効で、影響範囲がアニメーションする Transform を含む PhysBone。</summary>
        public static List<PhysBoneConflict> FindConflicts(IEnumerable<PhysBoneInfo> bones, ICollection<Transform> animated)
        {
            var result = new List<PhysBoneConflict>();
            if (bones == null || animated == null || animated.Count == 0) return result;
            foreach (var b in bones)
            {
                if (b == null || b.IsAnimated) continue;
                var affected = GetAffected(b);
                var hits = new List<Transform>();
                foreach (var t in animated) if (affected.Contains(t)) hits.Add(t);
                if (hits.Count > 0)
                {
                    hits.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
                    result.Add(new PhysBoneConflict(b, hits));
                }
            }
            return result;
        }
    }

    /// <summary>Write Defaults の設定の集計。</summary>
    public sealed class WriteDefaultsReport
    {
        public sealed class Entry
        {
            public Entry(string layer, string state, bool writeDefaults, bool hasMotion)
            {
                Layer = layer;
                State = state;
                WriteDefaults = writeDefaults;
                HasMotion = hasMotion;
            }

            public string Layer { get; }
            public string State { get; }
            public bool WriteDefaults { get; }
            public bool HasMotion { get; }
            public override string ToString() => $"{Layer}/{State} WD={(WriteDefaults ? "On" : "Off")}";
        }

        public List<Entry> States { get; } = new List<Entry>();
        public int OnCount { get { int n = 0; foreach (var s in States) if (s.WriteDefaults) n++; return n; } }
        public int OffCount => States.Count - OnCount;
        /// <summary>On と Off が混在しているか。</summary>
        public bool IsMixed => OnCount > 0 && OffCount > 0;
        /// <summary>少ないほうの設定のステート（修正の候補として表示する）。</summary>
        public List<Entry> Minority
        {
            get
            {
                bool minorityValue = OnCount < OffCount;
                var list = new List<Entry>();
                if (!IsMixed) return list;
                foreach (var s in States) if (s.WriteDefaults == minorityValue) list.Add(s);
                return list;
            }
        }
    }

    /// <summary>AnimatorController の Write Defaults の混在を調べる（P2-VRC。VRChat ではレイヤー間で揃えることが推奨される）。</summary>
    public static class WriteDefaultsScanner
    {
        /// <summary>
        /// すべてのレイヤーのステート（サブステートマシンを含む）の Write Defaults を集める。ignoreEmptyStates なら Motion の無いステートは
        /// 数えない（空のステートの WD は結果に影響しないことが多いため）。
        /// </summary>
        public static WriteDefaultsReport Scan(AnimatorController controller, bool ignoreEmptyStates = false)
        {
            var report = new WriteDefaultsReport();
            if (controller == null) return report;
            foreach (var layer in controller.layers)
            {
                if (layer == null || layer.stateMachine == null) continue;
                Collect(layer.name, layer.stateMachine, report, ignoreEmptyStates);
            }
            return report;
        }

        private static void Collect(string layer, AnimatorStateMachine machine, WriteDefaultsReport report, bool ignoreEmpty)
        {
            foreach (var cs in machine.states)
            {
                var st = cs.state;
                if (st == null) continue;
                bool hasMotion = st.motion != null;
                if (ignoreEmpty && !hasMotion) continue;
                report.States.Add(new WriteDefaultsReport.Entry(layer, st.name, st.writeDefaultValues, hasMotion));
            }
            foreach (var sub in machine.stateMachines)
                if (sub.stateMachine != null) Collect(layer, sub.stateMachine, report, ignoreEmpty);
        }
    }

    /// <summary>
    /// アバターのエミュレーター（Av3Emulator、Gesture Manager など）の検出（P2-PLAY-04）。型の名前で調べるので、パッケージが無くてもコンパイルできる。
    /// </summary>
    public static class EmulatorDetector
    {
        /// <summary>既知のエミュレーターの型の完全名。</summary>
        public static readonly IReadOnlyList<string> KnownTypeNames = new[]
        {
            "Lyuma.Av3Emulator.Runtime.LyumaAv3Emulator",
            "Lyuma.Av3Emulator.Runtime.LyumaAv3Runtime",
            "LyumaAv3Emulator",
            "LyumaAv3Runtime",
            "BlackStartX.GestureManager.GestureManager",
            "GestureManager.Scripts.GestureManager",
        };

        /// <summary>型の完全名が既知のエミュレーターか。</summary>
        public static bool IsEmulatorTypeName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return false;
            foreach (var k in KnownTypeNames) if (string.Equals(fullName, k, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>型（または基底の型）がエミュレーターか（完全名の一致）。</summary>
        public static bool IsEmulatorType(Type type)
        {
            for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                if (IsEmulatorTypeName(t.FullName)) return true;
            return false;
        }

        /// <summary>components の中のエミュレーター。</summary>
        public static List<Behaviour> Filter(IEnumerable<Behaviour> components)
        {
            var result = new List<Behaviour>();
            if (components == null) return result;
            foreach (var c in components) if (c != null && IsEmulatorType(c.GetType())) result.Add(c);
            return result;
        }

        /// <summary>開いているシーンの、有効なエミュレーター（アセットは除く）。</summary>
        public static List<Behaviour> FindInScenes()
        {
            var result = new List<Behaviour>();
            foreach (var b in Filter(FindCompat.FindAll<MonoBehaviour>()))
            {
                if (EditorUtility.IsPersistent(b)) continue;
                if (b.isActiveAndEnabled) result.Add(b);
            }
            return result;
        }
    }

    /// <summary>
    /// エミュレーターを Play Mode プレビューの間だけ止める（GameObject を非アクティブにして、終わったら戻す）。止めたものは SessionState に
    /// GlobalObjectId で記録するので、ドメインリロードを越えて戻せる。
    /// </summary>
    public static class EmulatorSuppressor
    {
        public const string StateKey = "Dennokoworks.DenAni.Vrc.SuppressedEmulators";

        /// <summary>止める。止めた数を返す。</summary>
        public static int Suppress(IEnumerable<Behaviour> emulators)
        {
            var ids = new List<string>(Load());
            int n = 0;
            if (emulators != null)
            {
                foreach (var e in emulators)
                {
                    if (e == null || !e.gameObject.activeSelf) continue;
                    var id = ObjectIdCompat.GetGlobalIdString(e.gameObject);
                    if (string.IsNullOrEmpty(id) || ids.Contains(id)) continue;
                    e.gameObject.SetActive(false);
                    ids.Add(id);
                    n++;
                }
            }
            Save(ids);
            return n;
        }

        /// <summary>止めたものを戻す。戻した数を返す。</summary>
        public static int Restore()
        {
            int n = 0;
            foreach (var id in Load())
            {
                if (ObjectIdCompat.ResolveGlobalId(id) is GameObject go && go != null && !go.activeSelf)
                {
                    go.SetActive(true);
                    n++;
                }
            }
            SessionState.EraseString(StateKey);
            return n;
        }

        /// <summary>止めているものの GlobalObjectId。</summary>
        public static IReadOnlyList<string> Load()
        {
            var s = SessionState.GetString(StateKey, string.Empty);
            return string.IsNullOrEmpty(s) ? Array.Empty<string>() : s.Split('\n');
        }

        private static void Save(List<string> ids)
        {
            if (ids.Count == 0) SessionState.EraseString(StateKey);
            else SessionState.SetString(StateKey, string.Join("\n", ids));
        }
    }
}
