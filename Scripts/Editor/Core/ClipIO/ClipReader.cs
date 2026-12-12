using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.ClipIO
{
    /// <summary>ClipReader の結果。</summary>
    public sealed class ClipReadResult
    {
        internal ClipReadResult(ClipDocument document)
        {
            Document = document;
        }

        /// <summary>読み込んだドキュメント。</summary>
        public ClipDocument Document { get; }
        /// <summary>float カーブと ObjectReference カーブの分類。</summary>
        public List<BindingClassification> Bindings { get; } = new List<BindingClassification>();
        /// <summary>読み込み時の注意（Missing パス、Humanoid ボーンの Transform カーブ、フレーム境界に無いキーなど）。</summary>
        public List<ValidationIssue> Issues { get; } = new List<ValidationIssue>();
        /// <summary>フレーム境界に乗っていないキーの数（P1-TL-12）。</summary>
        public int OffFrameKeyCount { get; internal set; }

        /// <summary>Humanoid ボーンのパス付き Transform カーブがあるか（P1-POSE-15）。</summary>
        public bool HasHumanoidBoneTransformCurves
        {
            get
            {
                foreach (var b in Bindings) if (b.IsHumanoidBoneTransform) return true;
                return false;
            }
        }
    }

    /// <summary>
    /// AnimationClip を ClipDocument に読み込む（ARCHITECTURE.md §9.1）。
    /// カーブと接線モード、ラップモード、クリップの設定、イベント、frameRate、ObjectReference カーブを写す。
    /// </summary>
    public static class ClipReader
    {
        public const string MissingPathCode = "clip.missingPath";
        public const string HumanoidBoneTransformCode = "clip.humanoidBoneTransform";
        public const string OffFrameKeysCode = "clip.offFrameKeys";
        public const string DuplicateChannelCode = "clip.duplicateChannel";

        /// <summary>クリップを読み込む。avatarRoot を指定すると Missing パスと Humanoid ボーンの検査も行う。</summary>
        public static ClipReadResult Read(AnimationClip clip, GameObject avatarRoot = null)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            float fps = clip.frameRate > 0f && !float.IsInfinity(clip.frameRate) ? clip.frameRate : ClipDocument.DefaultFrameRate;
            var settings = ReadSettings(clip);
            int lengthFrames = ComputeLengthFrames(clip, settings, fps);

            var doc = new ClipDocument(fps, lengthFrames)
            {
                Name = clip.name,
            };
            var path = AssetDatabase.GetAssetPath(clip);
            if (!string.IsNullOrEmpty(path)) doc.TargetGuid = AssetDatabase.AssetPathToGUID(path);
            doc.SetSettings(settings);
            doc.SetEvents(ReadEvents(clip));

            var result = new ClipReadResult(doc);
            var context = BindingClassifierContext.Create(avatarRoot);

            int offFrame = 0;
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var cls = BindingClassifier.Classify(binding, context);
                result.Bindings.Add(cls);
                if (doc.ContainsChannel(cls.Channel))
                {
                    result.Issues.Add(new ValidationIssue(ValidationSeverity.Warning, DuplicateChannelCode, "issue.duplicateChannel", cls.Channel.ToString()) { Channel = cls.Channel });
                    continue;
                }
                var animCurve = AnimationUtility.GetEditorCurve(clip, binding);
                if (animCurve == null) continue;
                var curve = ToCurve(animCurve);
                foreach (var k in curve.Keys) if (!FrameMath.IsOnFrame(k.Time, fps)) offFrame++;
                var track = doc.AddTrack(cls.Channel, curve);
                track.Passthrough = cls.IsPassthrough;
                if (cls.IsMissing)
                    result.Issues.Add(new ValidationIssue(ValidationSeverity.Warning, MissingPathCode, "issue.missingPath", binding.path, binding.propertyName) { Channel = cls.Channel });
                if (cls.IsHumanoidBoneTransform)
                    result.Issues.Add(new ValidationIssue(ValidationSeverity.Warning, HumanoidBoneTransformCode, "issue.humanoidBoneTransform", binding.path, binding.propertyName) { Channel = cls.Channel });
            }

            var objectRefs = new List<ObjectReferenceTrack>();
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                var cls = BindingClassifier.Classify(binding, context);
                result.Bindings.Add(cls);
                var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding) ?? Array.Empty<ObjectReferenceKeyframe>();
                var list = new List<ObjectReferenceKey>(keys.Length);
                foreach (var k in keys) list.Add(new ObjectReferenceKey(k.time, k.value));
                var key = binding.type != null
                    ? BindingKey.Create(binding.path ?? string.Empty, binding.type, binding.propertyName ?? string.Empty)
                    : new BindingKey(binding.path, string.Empty, binding.propertyName);
                objectRefs.Add(new ObjectReferenceTrack(key, list));
                if (cls.IsMissing)
                    result.Issues.Add(new ValidationIssue(ValidationSeverity.Warning, MissingPathCode, "issue.missingPath", binding.path, binding.propertyName));
            }
            doc.SetObjectReferenceTracks(objectRefs);

            result.OffFrameKeyCount = offFrame;
            if (offFrame > 0)
                result.Issues.Add(new ValidationIssue(ValidationSeverity.Info, OffFrameKeysCode, "issue.offFrameKeys", offFrame));
            return result;
        }

        /// <summary>
        /// クリップの長さ（フレーム）。設定の stopTime − startTime（無ければ clip.length）を fps で丸める。
        /// 0 になるとき（空のクリップ）は 1 秒にする。
        /// </summary>
        public static int ComputeLengthFrames(AnimationClip clip, ClipSettingsData settings, float fps)
        {
            float seconds = settings.stopTime - settings.startTime;
            if (!(seconds > 0f)) seconds = clip != null ? clip.length : 0f;
            int frames = seconds > 0f ? FrameMath.TimeToNearestFrame(seconds, fps) : 0;
            return frames > 0 ? frames : Math.Max(1, (int)Math.Round(fps));
        }

        /// <summary>AnimationCurve を Curve に変換する（接線モード、Broken、重み、ラップモードを含む）。</summary>
        public static Curve ToCurve(AnimationCurve curve)
        {
            var result = new Curve();
            if (curve == null) return result;
            var keys = curve.keys;
            var list = new List<Key>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                var left = (TangentMode)(int)AnimationUtility.GetKeyLeftTangentMode(curve, i);
                var right = (TangentMode)(int)AnimationUtility.GetKeyRightTangentMode(curve, i);
                bool broken = AnimationUtility.GetKeyBroken(curve, i);
                list.Add(Key.FromKeyframe(keys[i], left, right, broken));
            }
            result.SetKeys(list);
            result.PreWrapMode = curve.preWrapMode;
            result.PostWrapMode = curve.postWrapMode;
            return result;
        }

        /// <summary>クリップの設定を読む。</summary>
        public static ClipSettingsData ReadSettings(AnimationClip clip)
        {
            var s = AnimationUtility.GetAnimationClipSettings(clip);
            return new ClipSettingsData
            {
                loopTime = s.loopTime,
                loopBlend = s.loopBlend,
                cycleOffset = s.cycleOffset,
                startTime = s.startTime,
                stopTime = s.stopTime,
                orientationOffsetY = s.orientationOffsetY,
                level = s.level,
                keepOriginalOrientation = s.keepOriginalOrientation,
                keepOriginalPositionY = s.keepOriginalPositionY,
                keepOriginalPositionXZ = s.keepOriginalPositionXZ,
                heightFromFeet = s.heightFromFeet,
                mirror = s.mirror,
                loopBlendOrientation = s.loopBlendOrientation,
                loopBlendPositionY = s.loopBlendPositionY,
                loopBlendPositionXZ = s.loopBlendPositionXZ,
                hasAdditiveReferencePose = s.hasAdditiveReferencePose,
                additiveReferencePoseTime = s.additiveReferencePoseTime,
                additiveReferencePoseClip = s.additiveReferencePoseClip,
                wrapMode = clip.wrapMode,
                legacy = clip.legacy,
            };
        }

        /// <summary>イベントを読む。</summary>
        public static List<AnimationEventData> ReadEvents(AnimationClip clip)
        {
            var list = new List<AnimationEventData>();
            foreach (var e in AnimationUtility.GetAnimationEvents(clip))
            {
                list.Add(new AnimationEventData
                {
                    time = e.time,
                    functionName = e.functionName,
                    floatParameter = e.floatParameter,
                    intParameter = e.intParameter,
                    stringParameter = e.stringParameter,
                    objectReferenceParameter = e.objectReferenceParameter,
                    messageOptions = (int)e.messageOptions,
                });
            }
            return list;
        }
    }
}
