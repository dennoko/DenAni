using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Vrc
{
    // IM9: クリップを AnimatorController のステートに割り当てる（P2-VRC-03）。VRC SDK に依存しないので、SDK が無いプロジェクトでも使える。
    // SDK があるときは、Playable Layers のコントローラーを候補に足す（<see cref="IControllerCandidateProvider"/>。VRC モジュールが実装する）。

    /// <summary>コントローラーの候補 1 件。</summary>
    public sealed class ControllerCandidate
    {
        public ControllerCandidate(AnimatorController controller, string label, string layerType = null)
        {
            Controller = controller;
            Label = label ?? (controller != null ? controller.name : string.Empty);
            LayerType = layerType ?? string.Empty;
        }

        public AnimatorController Controller { get; }
        /// <summary>表示名。</summary>
        public string Label { get; }
        /// <summary>Playable Layers の種類（"FX"、"Action" など。無ければ空）。</summary>
        public string LayerType { get; }
    }

    /// <summary>割り当て先のコントローラーの候補を列挙する（拡張ポイント。VRC モジュールが Playable Layers を返す）。</summary>
    public interface IControllerCandidateProvider
    {
        int Priority { get; }
        IEnumerable<ControllerCandidate> GetControllers(GameObject avatarRoot);
    }

    /// <summary>コントローラーの候補の集計（アバターの Animator のコントローラー + 拡張の候補）。</summary>
    public static class ControllerCandidates
    {
        /// <summary>候補（コントローラーの重複なし。拡張の候補が先）。</summary>
        public static List<ControllerCandidate> Collect(GameObject avatarRoot)
        {
            var result = new List<ControllerCandidate>();
            var seen = new HashSet<AnimatorController>();
            var providers = new List<IControllerCandidateProvider>(ExtensionRegistry.GetAll<IControllerCandidateProvider>());
            providers.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            foreach (var p in providers)
            {
                IEnumerable<ControllerCandidate> list;
                try { list = p.GetControllers(avatarRoot); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    continue;
                }
                if (list == null) continue;
                foreach (var c in list) if (c != null && c.Controller != null && seen.Add(c.Controller)) result.Add(c);
            }
            var animator = avatarRoot != null ? avatarRoot.GetComponent<Animator>() : null;
            var ac = FromRuntime(animator != null ? animator.runtimeAnimatorController : null);
            if (ac != null && seen.Add(ac)) result.Add(new ControllerCandidate(ac, ac.name, "Animator"));
            return result;
        }

        /// <summary>RuntimeAnimatorController から AnimatorController を得る（Override Controller なら元のコントローラー）。</summary>
        public static AnimatorController FromRuntime(RuntimeAnimatorController controller)
        {
            if (controller == null) return null;
            if (controller is AnimatorOverrideController o) return FromRuntime(o.runtimeAnimatorController);
            return controller as AnimatorController;
        }
    }

    /// <summary>コントローラーの中のステート 1 つ。</summary>
    public sealed class ControllerStateRef
    {
        public ControllerStateRef(int layerIndex, string layerName, string path, AnimatorState state)
        {
            LayerIndex = layerIndex;
            LayerName = layerName ?? string.Empty;
            Path = path ?? string.Empty;
            State = state;
        }

        public int LayerIndex { get; }
        public string LayerName { get; }
        /// <summary>サブステートマシンを含む階層（"Sub/State" の形。直下なら State の名前だけ）。</summary>
        public string Path { get; }
        public AnimatorState State { get; }
        /// <summary>今のモーションの名前（無ければ空。BlendTree なら "(BlendTree)" を付ける）。</summary>
        public string MotionName
        {
            get
            {
                var m = State != null ? State.motion : null;
                if (m == null) return string.Empty;
                return m is BlendTree ? m.name + " (BlendTree)" : m.name;
            }
        }

        /// <summary>クリップを直接差し替えられるか（BlendTree は差し替えない）。</summary>
        public bool CanReplace => State != null && !(State.motion is BlendTree);
    }

    /// <summary>割り当ての結果。</summary>
    public sealed class AssignmentResult
    {
        public bool Success => ErrorKey == null;
        public string ErrorKey { get; internal set; }
        public object[] ErrorArgs { get; internal set; } = Array.Empty<object>();
        /// <summary>追加または変更したステート。</summary>
        public AnimatorState State { get; internal set; }
        /// <summary>バックアップのファイル（作れなかったときは null）。</summary>
        public string BackupPath { get; internal set; }
        /// <summary>新しくステートを追加したか（false なら既存のクリップの差し替え）。</summary>
        public bool Added { get; internal set; }
        /// <summary>差し替える前のモーション（新規なら null）。</summary>
        public Motion PreviousMotion { get; internal set; }

        internal static AssignmentResult Fail(string key, params object[] args) => new AssignmentResult { ErrorKey = key, ErrorArgs = args };
    }

    /// <summary>
    /// クリップのコントローラーのステートへの割り当て。新規ステートの追加と、既存ステートのクリップの差し替え。
    /// どちらも変更の前にコントローラーのアセットをバックアップし（<see cref="BackupService"/>）、Unity の Undo に記録する。
    /// 新しいステートの Write Defaults は、コントローラーの既存のステートの多数派に合わせる（VRChat は混在を避けるのが推奨）。
    /// </summary>
    public static class ControllerAssignment
    {
        public const string UndoName = "DenAni: Assign Clip to Controller";
        public const string NoControllerKey = "vrc.assign.noController";
        public const string NoClipKey = "vrc.assign.noClip";
        public const string NoLayerKey = "vrc.assign.noLayer";
        public const string NoStateKey = "vrc.assign.noState";
        public const string BlendTreeKey = "vrc.assign.blendTree";
        public const string ClipNotAssetKey = "vrc.assign.clipNotAsset";
        public const string BackupFailedKey = "vrc.assign.backupFailed";

        /// <summary>レイヤー名の一覧（添字がレイヤーの番号）。</summary>
        public static List<string> ListLayers(AnimatorController controller)
        {
            var result = new List<string>();
            if (controller == null) return result;
            foreach (var l in controller.layers) result.Add(l != null ? l.name : string.Empty);
            return result;
        }

        /// <summary>レイヤーのステートの一覧（サブステートマシンを含む）。</summary>
        public static List<ControllerStateRef> ListStates(AnimatorController controller, int layerIndex)
        {
            var result = new List<ControllerStateRef>();
            if (controller == null) return result;
            var layers = controller.layers;
            if (layerIndex < 0 || layerIndex >= layers.Length || layers[layerIndex].stateMachine == null) return result;
            Collect(layerIndex, layers[layerIndex].name, layers[layerIndex].stateMachine, string.Empty, result);
            return result;
        }

        /// <summary>新しいステートを追加してクリップを割り当てる。stateName が空ならクリップの名前。</summary>
        public static AssignmentResult AddState(AnimatorController controller, int layerIndex, AnimationClip clip, string stateName = null,
            BackupService backup = null, string sessionId = null)
        {
            var check = Validate(controller, clip);
            if (check != null) return check;
            var layers = controller.layers;
            if (layerIndex < 0 || layerIndex >= layers.Length || layers[layerIndex].stateMachine == null) return AssignmentResult.Fail(NoLayerKey, layerIndex);
            var machine = layers[layerIndex].stateMachine;
            var result = new AssignmentResult { Added = true };
            if (!TryBackup(controller, backup, sessionId, result)) return result;

            bool wd = WriteDefaultsMajority(controller);
            var position = NextPosition(machine);
            Undo.RecordObject(controller, UndoName);
            Undo.RecordObject(machine, UndoName);
            var state = machine.AddState(string.IsNullOrEmpty(stateName) ? clip.name : stateName, position);
            Undo.RegisterCreatedObjectUndo(state, UndoName);
            state.motion = clip;
            state.writeDefaultValues = wd;
            EditorUtility.SetDirty(state);
            EditorUtility.SetDirty(machine);
            EditorUtility.SetDirty(controller);
            result.State = state;
            return result;
        }

        /// <summary>既存のステートのクリップを差し替える（BlendTree のステートは差し替えない）。</summary>
        public static AssignmentResult ReplaceClip(AnimatorController controller, AnimatorState state, AnimationClip clip,
            BackupService backup = null, string sessionId = null)
        {
            var check = Validate(controller, clip);
            if (check != null) return check;
            if (state == null) return AssignmentResult.Fail(NoStateKey);
            if (state.motion is BlendTree) return AssignmentResult.Fail(BlendTreeKey, state.name);
            var result = new AssignmentResult { PreviousMotion = state.motion };
            if (!TryBackup(controller, backup, sessionId, result)) return result;
            Undo.RecordObject(state, UndoName);
            state.motion = clip;
            EditorUtility.SetDirty(state);
            EditorUtility.SetDirty(controller);
            result.State = state;
            return result;
        }

        /// <summary>Write Defaults が On のステートが過半数か（Motion の無いステートは数えない。ステートが無ければ false）。</summary>
        public static bool WriteDefaultsMajority(AnimatorController controller)
        {
            var report = WriteDefaultsScanner.Scan(controller, ignoreEmptyStates: true);
            return report.OnCount > report.OffCount;
        }

        private static AssignmentResult Validate(AnimatorController controller, AnimationClip clip)
        {
            if (controller == null) return AssignmentResult.Fail(NoControllerKey);
            if (clip == null) return AssignmentResult.Fail(NoClipKey);
            if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(clip))) return AssignmentResult.Fail(ClipNotAssetKey, clip.name);
            return null;
        }

        /// <summary>コントローラーのアセットをバックアップする。アセットでない（メモリ上の）コントローラーは何もしない。失敗したら結果にエラーを入れて false。</summary>
        private static bool TryBackup(AnimatorController controller, BackupService backup, string sessionId, AssignmentResult result)
        {
            var path = AssetDatabase.GetAssetPath(controller);
            if (string.IsNullOrEmpty(path)) return true;
            try
            {
                if (EditorUtility.IsDirty(controller)) AssetDatabase.SaveAssetIfDirty(controller);
                var guid = AssetDatabase.AssetPathToGUID(path);
                var entry = (backup ?? new BackupService()).BackupFile(BackupService.ToAbsolutePath(path), path, guid, guid, controller.name,
                    BackupReason.Manual, sessionId);
                result.BackupPath = entry?.FilePath;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                result.ErrorKey = BackupFailedKey;
                result.ErrorArgs = new object[] { controller.name };
                return false;
            }
        }

        private static void Collect(int layerIndex, string layerName, AnimatorStateMachine machine, string prefix, List<ControllerStateRef> result)
        {
            foreach (var cs in machine.states)
                if (cs.state != null) result.Add(new ControllerStateRef(layerIndex, layerName, prefix + cs.state.name, cs.state));
            foreach (var sub in machine.stateMachines)
                if (sub.stateMachine != null) Collect(layerIndex, layerName, sub.stateMachine, prefix + sub.stateMachine.name + "/", result);
        }

        private static Vector3 NextPosition(AnimatorStateMachine machine)
        {
            var states = machine.states;
            if (states.Length == 0) return new Vector3(300f, 0f, 0f);
            float x = states[0].position.x, maxY = states[0].position.y;
            foreach (var s in states) if (s.position.y > maxY) maxY = s.position.y;
            return new Vector3(x, maxY + 60f, 0f);
        }
    }
}
