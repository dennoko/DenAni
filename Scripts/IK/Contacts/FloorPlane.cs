using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Xpbd;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Contacts
{
    /// <summary>
    /// 床平面（P2-COL-01）。法線 Normal、原点からの高さ Height の平面を、FBIK の不等式拘束にする。
    /// Environment の印のある粒子のうち、平面から Margin 以内に近づいたものに拘束を出す。
    /// </summary>
    public sealed class FloorPlane : IContactProvider
    {
        private Vector3 m_Normal = new Vector3(0f, 1f, 0f);

        /// <summary>高さ（法線方向の原点からの距離。既定 0）。</summary>
        public float Height { get; set; }

        /// <summary>法線（正規化して保持する。既定 +Y）。</summary>
        public Vector3 Normal
        {
            get => m_Normal;
            set => m_Normal = PoseMath.Normalize(value, new Vector3(0f, 1f, 0f));
        }

        /// <summary>拘束を出し始める距離（既定 0.05）。</summary>
        public float Margin { get; set; } = 0.05f;

        /// <summary>コンプライアンス（0 で侵入不可）。</summary>
        public float Compliance { get; set; }

        /// <summary>有効か。</summary>
        public bool Enabled { get; set; } = true;

        public FloorPlane() { }

        public FloorPlane(float height)
        {
            Height = height;
        }

        /// <summary>平面上の基準点。</summary>
        public Vector3 PointOnPlane => m_Normal * Height;

        /// <summary>点を平面の上（半径 radius だけ離れた位置）へ押し出す。</summary>
        public Vector3 ProjectOut(Vector3 position, float radius)
        {
            float c = PoseMath.Dot(m_Normal, position - PointOnPlane) - radius;
            return c < 0f ? position - m_Normal * c : position;
        }

        public int Collect(ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> radii, ReadOnlySpan<ContactParticleFlags> flags, Span<ContactConstraint> output)
        {
            if (!Enabled) return 0;
            int count = 0;
            Vector3 p0 = PointOnPlane;
            for (int i = 0; i < positions.Length && count < output.Length; i++)
            {
                if ((flags[i] & ContactParticleFlags.Environment) == 0) continue;
                float r = radii[i];
                float c = PoseMath.Dot(m_Normal, positions[i] - p0) - r;
                if (c > Margin) continue;
                output[count++] = new ContactConstraint(i, m_Normal, p0, r, Compliance);
            }
            return count;
        }
    }
}
