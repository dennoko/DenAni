using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Workspace
{
    /// <summary>
    /// 3x3 の線形部分（列ベクトル C0, C1, C2）と平行移動 T からなるアフィン変換。
    /// Transform の親子の連鎖（非均一スケールによるせん断を含む）を、Unity と同じ規則で表すために使う。
    /// blittable な構造体。
    /// </summary>
    [Serializable]
    public struct Affine3
    {
        public Vector3 C0;
        public Vector3 C1;
        public Vector3 C2;
        public Vector3 T;

        /// <summary>恒等変換。</summary>
        public static Affine3 Identity => new Affine3
        {
            C0 = new Vector3(1f, 0f, 0f),
            C1 = new Vector3(0f, 1f, 0f),
            C2 = new Vector3(0f, 0f, 1f),
            T = Vector3.zero,
        };

        /// <summary>平行移動・回転・スケールから作る（M = T * R * S）。</summary>
        public static Affine3 FromTrs(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            return new Affine3
            {
                C0 = PoseMath.Rotate(rotation, new Vector3(scale.x, 0f, 0f)),
                C1 = PoseMath.Rotate(rotation, new Vector3(0f, scale.y, 0f)),
                C2 = PoseMath.Rotate(rotation, new Vector3(0f, 0f, scale.z)),
                T = position,
            };
        }

        /// <summary>線形部分だけを掛ける（方向ベクトルの変換）。</summary>
        public Vector3 MultiplyVector(Vector3 v) => C0 * v.x + C1 * v.y + C2 * v.z;

        /// <summary>点を変換する。</summary>
        public Vector3 MultiplyPoint(Vector3 p) => C0 * p.x + C1 * p.y + C2 * p.z + T;

        /// <summary>合成（this の後に child: this * child）。</summary>
        public Affine3 Multiply(in Affine3 child) => new Affine3
        {
            C0 = MultiplyVector(child.C0),
            C1 = MultiplyVector(child.C1),
            C2 = MultiplyVector(child.C2),
            T = MultiplyPoint(child.T),
        };

        /// <summary>行列式（線形部分）。</summary>
        public float Determinant => PoseMath.Dot(C0, PoseMath.Cross(C1, C2));

        /// <summary>線形部分の逆行列で方向ベクトルを戻す。特異なら false。</summary>
        public bool TryInverseMultiplyVector(Vector3 v, out Vector3 result)
        {
            // M^-1 = adj(M) / det。行ベクトルは列ベクトルの外積
            Vector3 r0 = PoseMath.Cross(C1, C2);
            Vector3 r1 = PoseMath.Cross(C2, C0);
            Vector3 r2 = PoseMath.Cross(C0, C1);
            float det = PoseMath.Dot(C0, r0);
            if (Math.Abs(det) < 1e-20f)
            {
                result = Vector3.zero;
                return false;
            }
            float inv = 1f / det;
            result = new Vector3(PoseMath.Dot(r0, v) * inv, PoseMath.Dot(r1, v) * inv, PoseMath.Dot(r2, v) * inv);
            return true;
        }

        /// <summary>点を逆変換する。特異なら false。</summary>
        public bool TryInverseMultiplyPoint(Vector3 p, out Vector3 result) => TryInverseMultiplyVector(p - T, out result);

        /// <summary>各軸の長さ（lossyScale の大きさに相当。符号は持たない）。</summary>
        public Vector3 AxisLengths => new Vector3(PoseMath.Length(C0), PoseMath.Length(C1), PoseMath.Length(C2));
    }
}
