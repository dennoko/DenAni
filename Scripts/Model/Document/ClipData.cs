using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>
    /// クリップの設定（AnimationClipSettings とクリップ自体の設定）。値型なので読み取り専用ビューから変更できない。
    /// </summary>
    [Serializable]
    public struct ClipSettingsData : IEquatable<ClipSettingsData>
    {
        public bool loopTime;
        public bool loopBlend;
        public float cycleOffset;
        public float startTime;
        public float stopTime;
        public float orientationOffsetY;
        public float level;
        public bool keepOriginalOrientation;
        public bool keepOriginalPositionY;
        public bool keepOriginalPositionXZ;
        public bool heightFromFeet;
        public bool mirror;
        public bool loopBlendOrientation;
        public bool loopBlendPositionY;
        public bool loopBlendPositionXZ;
        public bool hasAdditiveReferencePose;
        public float additiveReferencePoseTime;
        /// <summary>加算の参照ポーズのクリップ（ジャーナルには保存しない）。</summary>
        public AnimationClip additiveReferencePoseClip;
        /// <summary>AnimationClip.wrapMode。</summary>
        public WrapMode wrapMode;
        /// <summary>AnimationClip.legacy。</summary>
        public bool legacy;

        /// <summary>新規クリップの既定値（AnimationClipSettings の既定に合わせる）。</summary>
        public static ClipSettingsData Default => new ClipSettingsData
        {
            keepOriginalOrientation = false,
            stopTime = 1f,
            wrapMode = WrapMode.Default,
        };

        public bool Equals(ClipSettingsData o) =>
            loopTime == o.loopTime && loopBlend == o.loopBlend && cycleOffset.Equals(o.cycleOffset) &&
            startTime.Equals(o.startTime) && stopTime.Equals(o.stopTime) && orientationOffsetY.Equals(o.orientationOffsetY) &&
            level.Equals(o.level) && keepOriginalOrientation == o.keepOriginalOrientation &&
            keepOriginalPositionY == o.keepOriginalPositionY && keepOriginalPositionXZ == o.keepOriginalPositionXZ &&
            heightFromFeet == o.heightFromFeet && mirror == o.mirror && loopBlendOrientation == o.loopBlendOrientation &&
            loopBlendPositionY == o.loopBlendPositionY && loopBlendPositionXZ == o.loopBlendPositionXZ &&
            hasAdditiveReferencePose == o.hasAdditiveReferencePose && additiveReferencePoseTime.Equals(o.additiveReferencePoseTime) &&
            SameObject(additiveReferencePoseClip, o.additiveReferencePoseClip) && wrapMode == o.wrapMode && legacy == o.legacy;

        public override bool Equals(object obj) => obj is ClipSettingsData o && Equals(o);

        // Unity の == を使う（JsonUtility などで復元した「破棄済み扱いの null」も null と等しくする）
        internal static bool SameObject(UnityEngine.Object a, UnityEngine.Object b) => a == b;
        public override int GetHashCode() => unchecked(loopTime.GetHashCode() * 397 ^ stopTime.GetHashCode() * 31 ^ cycleOffset.GetHashCode());
    }

    /// <summary>アニメーションイベント（AnimationEvent の内容）。値型。</summary>
    [Serializable]
    public struct AnimationEventData : IEquatable<AnimationEventData>
    {
        public float time;
        public string functionName;
        public float floatParameter;
        public int intParameter;
        public string stringParameter;
        /// <summary>オブジェクト参照の引数（ジャーナルには保存しない）。</summary>
        public UnityEngine.Object objectReferenceParameter;
        /// <summary>SendMessageOptions の値。</summary>
        public int messageOptions;

        public bool Equals(AnimationEventData o) =>
            time.Equals(o.time) && string.Equals(functionName ?? "", o.functionName ?? "", StringComparison.Ordinal) &&
            floatParameter.Equals(o.floatParameter) && intParameter == o.intParameter &&
            string.Equals(stringParameter ?? "", o.stringParameter ?? "", StringComparison.Ordinal) &&
            ClipSettingsData.SameObject(objectReferenceParameter, o.objectReferenceParameter) && messageOptions == o.messageOptions;

        public override bool Equals(object obj) => obj is AnimationEventData o && Equals(o);
        public override int GetHashCode() => unchecked(time.GetHashCode() * 397 ^ (functionName ?? "").GetHashCode());
    }

    /// <summary>ObjectReference カーブのキー。</summary>
    [Serializable]
    public struct ObjectReferenceKey
    {
        public float time;
        public UnityEngine.Object value;

        public ObjectReferenceKey(float time, UnityEngine.Object value)
        {
            this.time = time;
            this.value = value;
        }
    }

    /// <summary>
    /// ObjectReference カーブ（マテリアルの差し替えなど）。編集の対象外で、保存時に触れない（Passthrough）。
    /// ジャーナルには保存しない（復旧時は元のアセットに残っている）。
    /// </summary>
    [Serializable]
    public sealed class ObjectReferenceTrack
    {
        [SerializeField] private BindingKey m_Binding;
        [SerializeField] private List<ObjectReferenceKey> m_Keys = new List<ObjectReferenceKey>();

        private ObjectReferenceTrack() { }

        public ObjectReferenceTrack(BindingKey binding, IEnumerable<ObjectReferenceKey> keys)
        {
            m_Binding = binding;
            if (keys != null) m_Keys.AddRange(keys);
        }

        public BindingKey Binding => m_Binding;
        public IReadOnlyList<ObjectReferenceKey> Keys => m_Keys ?? (m_Keys = new List<ObjectReferenceKey>());
        public ObjectReferenceTrack Clone() => new ObjectReferenceTrack(m_Binding, Keys);
    }

    /// <summary>フレームと時刻の変換。</summary>
    public static class FrameMath
    {
        /// <summary>フレーム境界とみなす許容差（フレーム単位）。</summary>
        public const float DefaultFrameTolerance = 1e-3f;

        /// <summary>フレーム番号を秒に変換する。</summary>
        public static float FrameToTime(int frame, float frameRate)
        {
            if (!(frameRate > 0f)) throw new ArgumentOutOfRangeException(nameof(frameRate));
            return (float)(frame / (double)frameRate);
        }

        /// <summary>秒を最も近いフレーム番号に変換する。</summary>
        public static int TimeToNearestFrame(float time, float frameRate)
        {
            if (!(frameRate > 0f)) throw new ArgumentOutOfRangeException(nameof(frameRate));
            return (int)Math.Round(time * (double)frameRate, MidpointRounding.AwayFromZero);
        }

        /// <summary>秒をフレーム単位の実数に変換する。</summary>
        public static double TimeToFrame(float time, float frameRate)
        {
            if (!(frameRate > 0f)) throw new ArgumentOutOfRangeException(nameof(frameRate));
            return time * (double)frameRate;
        }

        /// <summary>time がフレーム境界に乗っているか（P1-TL-12 の警告表示用）。</summary>
        public static bool IsOnFrame(float time, float frameRate, float toleranceFrames = DefaultFrameTolerance)
        {
            double f = TimeToFrame(time, frameRate);
            return Math.Abs(f - Math.Round(f)) <= toleranceFrames;
        }

        /// <summary>time を最も近いフレームの時刻に丸める。</summary>
        public static float SnapToFrame(float time, float frameRate) => FrameToTime(TimeToNearestFrame(time, frameRate), frameRate);
    }
}
