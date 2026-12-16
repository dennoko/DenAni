using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>ease の種類。名前付きのプリセットは種類にせず、<see cref="EasePresets"/> の 4 点ベジェの値の表で持つ。</summary>
    public enum EaseKind
    {
        /// <summary>ease なし（エルミート補間）。</summary>
        None = 0,
        /// <summary>4 点ベジェ（MMD 方式の時間の再マップ）。制御点は (x1, y1)、(x2, y2)。x は 0..1、y は行き過ぎ（Back など）のため範囲外も許す。</summary>
        CubicBezier = 1,
        /// <summary>階段（区間の終わりまで左キーの値を保ち、右キーで跳ぶ）。制御点は使わない。</summary>
        Hold = 2,
    }

    /// <summary>
    /// キーの右側の区間に掛ける ease（区間の正規化時刻 t を ease(t) に置き換えてからエルミート評価する）。
    /// 評価は <see cref="Dennokoworks.DenAni.Model.Evaluation.EaseMath"/>、書き出しは EaseBakeStage（サンプリングして追加キーに焼く）。
    /// </summary>
    [Serializable]
    public struct KeyEase : IEquatable<KeyEase>
    {
        [SerializeField] private EaseKind m_Kind;
        [SerializeField] private float m_X1;
        [SerializeField] private float m_Y1;
        [SerializeField] private float m_X2;
        [SerializeField] private float m_Y2;

        public KeyEase(EaseKind kind, float x1, float y1, float x2, float y2)
        {
            m_Kind = kind;
            m_X1 = x1;
            m_Y1 = y1;
            m_X2 = x2;
            m_Y2 = y2;
        }

        /// <summary>ease なし。</summary>
        public static KeyEase None => default;

        /// <summary>4 点ベジェの ease（制御点は 0..1 の正規化座標）。</summary>
        public static KeyEase CubicBezier(float x1, float y1, float x2, float y2) => new KeyEase(EaseKind.CubicBezier, x1, y1, x2, y2);

        public EaseKind Kind => m_Kind;
        public float X1 => m_X1;
        public float Y1 => m_Y1;
        public float X2 => m_X2;
        public float Y2 => m_Y2;
        /// <summary>階段（Hold）の ease。</summary>
        public static KeyEase Hold => new KeyEase(EaseKind.Hold, 0f, 0f, 0f, 0f);

        public bool IsNone => m_Kind == EaseKind.None;

        /// <summary>
        /// 区間を時間方向に反転した ease（Reverse 用）。ベジェは (1−x2, 1−y2, 1−x1, 1−y1)。
        /// Hold は反転すると「始めに跳んで保つ」になるので、ほぼ同じ形の 4 点ベジェ (0, 1, 0, 1) にする。
        /// </summary>
        public KeyEase Reversed()
        {
            switch (m_Kind)
            {
                case EaseKind.CubicBezier: return CubicBezier(Mirrored(m_X2), Mirrored(m_Y2), Mirrored(m_X1), Mirrored(m_Y1));
                case EaseKind.Hold: return CubicBezier(0f, 1f, 0f, 1f);
                default: return None;
            }
        }

        // 1 − v。float のまま引くと丸め誤差で 2 回反転しても元の値に戻らないので、小数第 6 位で丸める
        private static float Mirrored(float v) => (float)Math.Round(1.0 - v, 6);

        /// <summary>制御点を有効な範囲（x は 0..1、y は ±<see cref="MaxAbsY"/>、NaN は 0）に収めた ease。</summary>
        public KeyEase Sanitized()
        {
            if (m_Kind != EaseKind.CubicBezier) return m_Kind == EaseKind.Hold ? Hold : None;
            return CubicBezier(Clamp(m_X1, 0f, 1f), Clamp(m_Y1, -MaxAbsY, MaxAbsY), Clamp(m_X2, 0f, 1f), Clamp(m_Y2, -MaxAbsY, MaxAbsY));
        }

        /// <summary>y 方向の制御点の絶対値の上限。</summary>
        public const float MaxAbsY = 3f;

        private static float Clamp(float v, float lo, float hi) => float.IsNaN(v) ? 0f : (v < lo ? lo : (v > hi ? hi : v));

        public bool Equals(KeyEase other) =>
            m_Kind == other.m_Kind && m_X1.Equals(other.m_X1) && m_Y1.Equals(other.m_Y1) &&
            m_X2.Equals(other.m_X2) && m_Y2.Equals(other.m_Y2);

        public override bool Equals(object obj) => obj is KeyEase other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = (int)m_Kind;
                h = h * 397 ^ m_X1.GetHashCode();
                h = h * 397 ^ m_Y1.GetHashCode();
                h = h * 397 ^ m_X2.GetHashCode();
                h = h * 397 ^ m_Y2.GetHashCode();
                return h;
            }
        }

        public static bool operator ==(KeyEase a, KeyEase b) => a.Equals(b);
        public static bool operator !=(KeyEase a, KeyEase b) => !a.Equals(b);

        public override string ToString() => IsNone ? "None" : $"{m_Kind}({m_X1}, {m_Y1}, {m_X2}, {m_Y2})";
    }
}
