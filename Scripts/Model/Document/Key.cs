using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>
    /// カーブのキー。UnityEngine.Keyframe の内容に、左右の接線モード、Broken フラグ、予約済みの ease を加えたもの。
    /// </summary>
    [Serializable]
    public struct Key : IEquatable<Key>
    {
        /// <summary>重みの既定値（Unity と同じ 1/3）。</summary>
        public const float DefaultWeight = 1f / 3f;

        /// <summary>履歴のメモリ見積もりに使う 1 キーあたりのバイト数。</summary>
        public const int EstimatedSize = 64;

        private const int kBrokenMask = 1;
        private const int kLeftTangentMask = 0x1E;
        private const int kRightTangentMask = 0x1E0;

        [SerializeField] private float m_Time;
        [SerializeField] private float m_Value;
        [SerializeField] private float m_InTangent;
        [SerializeField] private float m_OutTangent;
        [SerializeField] private float m_InWeight;
        [SerializeField] private float m_OutWeight;
        [SerializeField] private WeightedMode m_WeightedMode;
        [SerializeField] private TangentMode m_LeftTangentMode;
        [SerializeField] private TangentMode m_RightTangentMode;
        [SerializeField] private bool m_Broken;
        [SerializeField] private KeyEase m_Ease;

        /// <summary>
        /// 新しいキー（左右とも ClampedAuto、接線 0、重み 1/3）。
        /// 接線は <see cref="Curve.UpdateTangentsAround"/> などで計算する。
        /// </summary>
        public Key(float time, float value)
            : this(time, value, 0f, 0f, TangentMode.ClampedAuto, TangentMode.ClampedAuto, false)
        {
        }

        /// <summary>接線を指定したキー（左右とも Free、Broken は in と out が異なるとき true）。</summary>
        public Key(float time, float value, float inTangent, float outTangent)
            : this(time, value, inTangent, outTangent, TangentMode.Free, TangentMode.Free, !inTangent.Equals(outTangent))
        {
        }

        /// <summary>すべてを指定したキー（重みは 1/3、重み付きではない）。</summary>
        public Key(float time, float value, float inTangent, float outTangent, TangentMode left, TangentMode right, bool broken)
        {
            m_Time = time;
            m_Value = value;
            m_InTangent = inTangent;
            m_OutTangent = outTangent;
            m_InWeight = DefaultWeight;
            m_OutWeight = DefaultWeight;
            m_WeightedMode = WeightedMode.None;
            m_LeftTangentMode = left;
            m_RightTangentMode = right;
            m_Broken = broken;
            m_Ease = KeyEase.None;
        }

        public float Time { get => m_Time; set => m_Time = value; }
        public float Value { get => m_Value; set => m_Value = value; }
        public float InTangent { get => m_InTangent; set => m_InTangent = value; }
        public float OutTangent { get => m_OutTangent; set => m_OutTangent = value; }
        public float InWeight { get => m_InWeight; set => m_InWeight = value; }
        public float OutWeight { get => m_OutWeight; set => m_OutWeight = value; }
        public WeightedMode WeightedMode { get => m_WeightedMode; set => m_WeightedMode = value; }
        public TangentMode LeftTangentMode { get => m_LeftTangentMode; set => m_LeftTangentMode = value; }
        public TangentMode RightTangentMode { get => m_RightTangentMode; set => m_RightTangentMode = value; }
        /// <summary>左右の接線を独立に扱うか（Unity の Broken）。</summary>
        public bool Broken { get => m_Broken; set => m_Broken = value; }
        /// <summary>右側の区間の ease（Phase 1 は常に None）。</summary>
        public KeyEase Ease { get => m_Ease; set => m_Ease = value; }

        /// <summary>左側（in）が重み付きか。</summary>
        public bool IsInWeighted => (m_WeightedMode & WeightedMode.In) != 0;
        /// <summary>右側（out）が重み付きか。</summary>
        public bool IsOutWeighted => (m_WeightedMode & WeightedMode.Out) != 0;

        /// <summary>左右に同じモードを設定する。</summary>
        public void SetBothTangentModes(TangentMode mode)
        {
            m_LeftTangentMode = mode;
            m_RightTangentMode = mode;
        }

        public Key WithTime(float time) { var k = this; k.m_Time = time; return k; }
        public Key WithValue(float value) { var k = this; k.m_Value = value; return k; }
        public Key WithTangents(float inTangent, float outTangent) { var k = this; k.m_InTangent = inTangent; k.m_OutTangent = outTangent; return k; }
        public Key WithTangentModes(TangentMode left, TangentMode right) { var k = this; k.m_LeftTangentMode = left; k.m_RightTangentMode = right; return k; }

        /// <summary>Unity の Keyframe.tangentMode と同じビット表現（bit0: Broken、bit1-4: 左、bit5-8: 右）。</summary>
        public int ToUnityTangentModeBits()
        {
            return (m_Broken ? kBrokenMask : 0) | (((int)m_LeftTangentMode << 1) & kLeftTangentMask) | (((int)m_RightTangentMode << 5) & kRightTangentMask);
        }

        /// <summary>Unity の Keyframe.tangentMode のビット表現を分解する。</summary>
        public static void DecodeUnityTangentModeBits(int bits, out TangentMode left, out TangentMode right, out bool broken)
        {
            broken = (bits & kBrokenMask) != 0;
            left = (TangentMode)((bits & kLeftTangentMask) >> 1);
            right = (TangentMode)((bits & kRightTangentMask) >> 5);
        }

        /// <summary>UnityEngine.Keyframe に変換する（接線モードは含まない。設定は Editor 側で AnimationUtility を使う）。</summary>
        public Keyframe ToKeyframe()
        {
            return new Keyframe(m_Time, m_Value, m_InTangent, m_OutTangent, m_InWeight, m_OutWeight)
            {
                weightedMode = m_WeightedMode,
            };
        }

        /// <summary>UnityEngine.Keyframe と接線モードからキーを作る。</summary>
        public static Key FromKeyframe(Keyframe keyframe, TangentMode left, TangentMode right, bool broken)
        {
            var k = new Key(keyframe.time, keyframe.value, keyframe.inTangent, keyframe.outTangent, left, right, broken)
            {
                m_InWeight = keyframe.inWeight,
                m_OutWeight = keyframe.outWeight,
                m_WeightedMode = keyframe.weightedMode,
            };
            return k;
        }

        /// <summary>すべてのフィールドが一致するか（float はビット単位。NaN 同士も一致）。</summary>
        public bool Equals(Key other) =>
            m_Time.Equals(other.m_Time) && m_Value.Equals(other.m_Value) &&
            m_InTangent.Equals(other.m_InTangent) && m_OutTangent.Equals(other.m_OutTangent) &&
            m_InWeight.Equals(other.m_InWeight) && m_OutWeight.Equals(other.m_OutWeight) &&
            m_WeightedMode == other.m_WeightedMode &&
            m_LeftTangentMode == other.m_LeftTangentMode && m_RightTangentMode == other.m_RightTangentMode &&
            m_Broken == other.m_Broken && m_Ease.Equals(other.m_Ease);

        public override bool Equals(object obj) => obj is Key other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = m_Time.GetHashCode();
                h = h * 397 ^ m_Value.GetHashCode();
                h = h * 397 ^ m_InTangent.GetHashCode();
                h = h * 397 ^ m_OutTangent.GetHashCode();
                h = h * 397 ^ ToUnityTangentModeBits();
                return h;
            }
        }

        public static bool operator ==(Key a, Key b) => a.Equals(b);
        public static bool operator !=(Key a, Key b) => !a.Equals(b);

        public override string ToString() =>
            $"Key(t={m_Time}, v={m_Value}, in={m_InTangent}, out={m_OutTangent}, {m_LeftTangentMode}/{m_RightTangentMode}{(m_Broken ? ", broken" : "")})";
    }
}
