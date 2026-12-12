using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>ease の種類。Phase 1 では None だけを使う。</summary>
    public enum EaseKind
    {
        /// <summary>ease なし（エルミート補間）。</summary>
        None = 0,
        /// <summary>4 点ベジェ（MMD 方式の時間の再マップ）。Phase 3 で実装する。</summary>
        CubicBezier = 1,
    }

    /// <summary>
    /// キーの右側の区間に掛ける ease（Phase 3 の 4 点ベジェ補間用に予約）。
    /// Phase 1 では常に <see cref="None"/>。評価器とコンパイラは None 以外を Phase 3 で実装する。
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
        public bool IsNone => m_Kind == EaseKind.None;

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
