using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.ClipIO
{
    /// <summary>書き込みの結果。</summary>
    public sealed class ApplyResult
    {
        /// <summary>書き込んだ（追加・変更した）float カーブの数。</summary>
        public int Written { get; internal set; }
        /// <summary>削除した float カーブの数。</summary>
        public int Removed { get; internal set; }
        /// <summary>書き込めなかった（型を解決できない）チャンネル。</summary>
        public List<ChannelId> Skipped { get; } = new List<ChannelId>();
        /// <summary>書き込んだ ObjectReference カーブの数。</summary>
        public int ObjectReferencesWritten { get; internal set; }

        public override string ToString() => $"ApplyResult(written={Written}, removed={Removed}, skipped={Skipped.Count}, objRefs={ObjectReferencesWritten})";
    }

    /// <summary>
    /// CompiledClip を AnimationClip に書き込む唯一の変換器（CompiledCurve → AnimationCurve の変換はここだけ）。
    /// プレビュー用クリップ（PreviewClipBuilder）、上書き保存（ClipWriter）、書き出し（ExportService）、
    /// リセット用クリップのすべてがこれを使う。アセットの保存（SetDirty / SaveAssetIfDirty）は呼び出し側が行う。
    /// </summary>
    public static class CompiledClipApplier
    {
        /// <summary>キーの列を AnimationCurve に変換する（接線モード、Broken、重みを含む。接線の値は Key の値を保つ）。</summary>
        public static AnimationCurve ToAnimationCurve(IReadOnlyList<Key> keys, WrapMode preWrap, WrapMode postWrap)
        {
            int n = keys?.Count ?? 0;
            var frames = new Keyframe[n];
            for (int i = 0; i < n; i++) frames[i] = keys[i].ToKeyframe();
            var curve = new AnimationCurve(frames) { preWrapMode = preWrap, postWrapMode = postWrap };
            if (n == 0) return curve;

            // 接線モードを設定する（AnimationUtility は自動の接線を計算し直すので、その後で Key の値に戻す）
            for (int i = 0; i < n; i++)
            {
                var k = keys[i];
                AnimationUtility.SetKeyBroken(curve, i, k.Broken);
                AnimationUtility.SetKeyLeftTangentMode(curve, i, (AnimationUtility.TangentMode)(int)k.LeftTangentMode);
                AnimationUtility.SetKeyRightTangentMode(curve, i, (AnimationUtility.TangentMode)(int)k.RightTangentMode);
            }
            var withModes = curve.keys; // tangentMode のビットを持ったコピー
            for (int i = 0; i < n; i++)
            {
                var k = keys[i];
                withModes[i].time = k.Time;
                withModes[i].value = k.Value;
                withModes[i].inTangent = k.InTangent;
                withModes[i].outTangent = k.OutTangent;
                withModes[i].inWeight = k.InWeight;
                withModes[i].outWeight = k.OutWeight;
                withModes[i].weightedMode = k.WeightedMode;
            }
            curve.keys = withModes;
            return curve;
        }

        /// <summary>コンパイル済みのカーブを AnimationCurve に変換する。</summary>
        public static AnimationCurve ToAnimationCurve(CompiledCurve curve)
        {
            if (curve == null) throw new ArgumentNullException(nameof(curve));
            return ToAnimationCurve(curve.Keys, curve.PreWrapMode, curve.PostWrapMode);
        }

        /// <summary>
        /// 前回書き込んだ内容（previous）との差分だけを書き込む。変わったカーブと追加したカーブを書き、消えたカーブを削除する。
        /// 変わっていないカーブ（Passthrough を含む）には触れない。設定とイベントは書き直す。
        /// previous が null なら <see cref="WriteFull"/> と同じ。
        /// </summary>
        public static ApplyResult WriteDiff(AnimationClip target, CompiledClip current, CompiledClip previous)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (previous == null) return WriteFull(target, current);

            var result = new ApplyResult();
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            foreach (var ch in current.Channels)
            {
                var cc = current.Curves[ch];
                if (previous.TryGetCurve(ch, out var pc) && pc.ContentEquals(cc)) continue;
                if (!BindingClassifier.TryGetEditorBinding(ch, out var b)) { result.Skipped.Add(ch); continue; }
                bindings.Add(b);
                curves.Add(ToAnimationCurve(cc));
                result.Written++;
            }
            foreach (var ch in previous.Channels)
            {
                if (current.Contains(ch)) continue;
                if (!BindingClassifier.TryGetEditorBinding(ch, out var b)) { result.Skipped.Add(ch); continue; }
                RemoveCurve(target, b);
                result.Removed++;
            }
            if (bindings.Count > 0) AnimationUtility.SetEditorCurves(target, bindings.ToArray(), curves.ToArray());
            WriteSettingsAndEvents(target, current);
            return result;
        }

        /// <summary>
        /// クリップの内容を CompiledClip に一致させる。クリップにあって CompiledClip に無い float カーブは削除する
        /// （型を解決できないバインディングは触れずに残す）。ObjectReference カーブは、クリップに無いものだけを書き込む。
        /// </summary>
        public static ApplyResult WriteFull(AnimationClip target, CompiledClip compiled)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            var result = new ApplyResult();
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();

            foreach (var existing in AnimationUtility.GetCurveBindings(target))
            {
                var ch = BindingClassifier.ToChannelId(existing);
                if (compiled.Contains(ch)) continue;
                if (existing.type == null) continue;
                RemoveCurve(target, existing);
                result.Removed++;
            }
            foreach (var ch in compiled.Channels)
            {
                if (!BindingClassifier.TryGetEditorBinding(ch, out var b)) { result.Skipped.Add(ch); continue; }
                bindings.Add(b);
                curves.Add(ToAnimationCurve(compiled.Curves[ch]));
                result.Written++;
            }
            if (bindings.Count > 0) AnimationUtility.SetEditorCurves(target, bindings.ToArray(), curves.ToArray());
            result.ObjectReferencesWritten = WriteMissingObjectReferences(target, compiled.ObjectReferenceTracks);
            WriteSettingsAndEvents(target, compiled);
            return result;
        }

        /// <summary>
        /// channels のカーブだけでクリップを作り直す（書き出しとリセット用クリップ）。既存のカーブはすべて消す。
        /// </summary>
        public static ApplyResult WriteSubset(AnimationClip target, CompiledClip compiled, IEnumerable<ChannelId> channels,
            bool includeEvents, bool includeObjectReferences)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            var result = new ApplyResult();
            target.ClearCurves();
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            var seen = new HashSet<ChannelId>();
            if (channels != null)
            {
                foreach (var ch in channels)
                {
                    if (!seen.Add(ch) || !compiled.TryGetCurve(ch, out var cc)) continue;
                    if (!BindingClassifier.TryGetEditorBinding(ch, out var b)) { result.Skipped.Add(ch); continue; }
                    bindings.Add(b);
                    curves.Add(ToAnimationCurve(cc));
                    result.Written++;
                }
            }
            if (bindings.Count > 0) AnimationUtility.SetEditorCurves(target, bindings.ToArray(), curves.ToArray());
            if (includeObjectReferences) result.ObjectReferencesWritten = WriteMissingObjectReferences(target, compiled.ObjectReferenceTracks);
            WriteSettings(target, compiled);
            AnimationUtility.SetAnimationEvents(target, includeEvents ? ToUnityEvents(compiled.Events) : Array.Empty<AnimationEvent>());
            return result;
        }

        // SetEditorCurves に null を渡しても削除されないため、削除は 1 本ずつ SetEditorCurve(null) で行う
        private static void RemoveCurve(AnimationClip target, EditorCurveBinding binding) =>
            AnimationUtility.SetEditorCurve(target, binding, null);

        /// <summary>クリップの設定、fps、イベントを書く。</summary>
        public static void WriteSettingsAndEvents(AnimationClip target, CompiledClip compiled)
        {
            WriteSettings(target, compiled);
            AnimationUtility.SetAnimationEvents(target, ToUnityEvents(compiled.Events));
        }

        /// <summary>
        /// クリップの設定と fps を書く。stopTime はドキュメントの長さ（LengthSeconds）にする。
        /// カーブを書いた後に呼ぶこと（カーブの書き込みで stopTime が更新されるため）。
        /// </summary>
        public static void WriteSettings(AnimationClip target, CompiledClip compiled)
        {
            if (!Mathf.Approximately(target.frameRate, compiled.FrameRate)) target.frameRate = compiled.FrameRate;
            var s = compiled.Settings;
            var settings = AnimationUtility.GetAnimationClipSettings(target);
            settings.loopTime = s.loopTime;
            settings.loopBlend = s.loopBlend;
            settings.cycleOffset = s.cycleOffset;
            settings.startTime = Mathf.Min(s.startTime, compiled.LengthSeconds);
            settings.stopTime = compiled.LengthSeconds;
            settings.orientationOffsetY = s.orientationOffsetY;
            settings.level = s.level;
            settings.keepOriginalOrientation = s.keepOriginalOrientation;
            settings.keepOriginalPositionY = s.keepOriginalPositionY;
            settings.keepOriginalPositionXZ = s.keepOriginalPositionXZ;
            settings.heightFromFeet = s.heightFromFeet;
            settings.mirror = s.mirror;
            settings.loopBlendOrientation = s.loopBlendOrientation;
            settings.loopBlendPositionY = s.loopBlendPositionY;
            settings.loopBlendPositionXZ = s.loopBlendPositionXZ;
            settings.hasAdditiveReferencePose = s.hasAdditiveReferencePose;
            settings.additiveReferencePoseTime = s.additiveReferencePoseTime;
            settings.additiveReferencePoseClip = s.additiveReferencePoseClip;
            AnimationUtility.SetAnimationClipSettings(target, settings);
            if (target.wrapMode != s.wrapMode) target.wrapMode = s.wrapMode;
            if (target.legacy != s.legacy) target.legacy = s.legacy;
        }

        /// <summary>イベントを Unity の形式にする。</summary>
        public static AnimationEvent[] ToUnityEvents(IReadOnlyList<AnimationEventData> events)
        {
            if (events == null || events.Count == 0) return Array.Empty<AnimationEvent>();
            var result = new AnimationEvent[events.Count];
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                result[i] = new AnimationEvent
                {
                    time = e.time,
                    functionName = e.functionName ?? string.Empty,
                    floatParameter = e.floatParameter,
                    intParameter = e.intParameter,
                    stringParameter = e.stringParameter ?? string.Empty,
                    objectReferenceParameter = e.objectReferenceParameter,
                    messageOptions = (SendMessageOptions)e.messageOptions,
                };
            }
            return result;
        }

        private static int WriteMissingObjectReferences(AnimationClip target, IReadOnlyList<ObjectReferenceTrack> tracks)
        {
            if (tracks == null || tracks.Count == 0) return 0;
            var existing = new HashSet<(string, Type, string)>();
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(target)) existing.Add((b.path, b.type, b.propertyName));
            int written = 0;
            foreach (var t in tracks)
            {
                if (t == null || !BindingClassifier.TryGetObjectReferenceBinding(t.Binding, out var b)) continue;
                if (existing.Contains((b.path, b.type, b.propertyName))) continue;
                var keys = new ObjectReferenceKeyframe[t.Keys.Count];
                for (int i = 0; i < keys.Length; i++) keys[i] = new ObjectReferenceKeyframe { time = t.Keys[i].time, value = t.Keys[i].value };
                AnimationUtility.SetObjectReferenceCurve(target, b, keys);
                written++;
            }
            return written;
        }
    }
}
