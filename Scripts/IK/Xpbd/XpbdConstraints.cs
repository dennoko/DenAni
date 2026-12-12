using System.Runtime.InteropServices;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    // 拘束はすべて unmanaged（blittable）な構造体にする（ARCHITECTURE.md §10.6）。
    // NativeArray と同じメモリ配置にでき、将来 Burst に移すときにそのまま使える。

    /// <summary>距離の拘束: C = |x_a − x_b| − RestLength。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DistanceConstraint
    {
        public int A;
        public int B;
        public float RestLength;
        /// <summary>コンプライアンス α（0 で剛）。</summary>
        public float Compliance;

        public DistanceConstraint(int a, int b, float restLength, float compliance)
        {
            A = a;
            B = b;
            RestLength = restLength;
            Compliance = compliance;
        }
    }

    /// <summary>点の拘束（エフェクタ、姿勢保持）: C = |x − Target|。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PointConstraint
    {
        public int Particle;
        public Vector3 Target;
        public float Compliance;

        public PointConstraint(int particle, Vector3 target, float compliance)
        {
            Particle = particle;
            Target = target;
            Compliance = compliance;
        }
    }

    /// <summary>
    /// 曲げ方向の拘束（不等式）: Pole · (x_mid − proj) ≥ Margin × |x_mid − x_root|。
    /// proj は x_mid を x_root → x_end の直線に射影した点。Pole は解くたびに親の向きから更新するワールドの方向。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct HingeConstraint
    {
        public int Root;
        public int Mid;
        public int End;
        public Vector3 Pole;
        /// <summary>中間の関節を曲げ方向の側に押し出すときの余裕（上位セグメント長に対する比）。</summary>
        public float Margin;
    }

    /// <summary>円錐制限: セグメント a→b と b→c のなす角が acos(CosMax) 以下。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ConeConstraint
    {
        public int A;
        public int B;
        public int C;
        public float CosMax;
        public float Compliance;
    }

    /// <summary>接触（不等式）: C = Normal · (x − Point) − Radius ≥ 0。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ContactConstraint
    {
        public int Particle;
        public Vector3 Normal;
        public Vector3 Point;
        public float Radius;
        /// <summary>0 で侵入不可（内側）。正の値は減衰の領域（外側）。</summary>
        public float Compliance;

        public ContactConstraint(int particle, Vector3 normal, Vector3 point, float radius, float compliance)
        {
            Particle = particle;
            Normal = normal;
            Point = point;
            Radius = radius;
            Compliance = compliance;
        }
    }
}
