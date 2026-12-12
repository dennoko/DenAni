using System;
using Dennokoworks.DenAni.IK.Contacts;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>
    /// XPBD のバッファ（ARCHITECTURE.md §10.6）。事前に確保した配列を所有する。
    /// 位置 X、解く前の位置 X0、逆質量 W、半径、接触の印、拘束の種類ごとの構造体配列と λ。
    /// 各配列の有効な長さは *Count で表し、カーネルには Span で切り出して渡す。
    /// </summary>
    public sealed class XpbdBuffers
    {
        public XpbdBuffers(int particleCount, int distanceCapacity, int pointCapacity, int holdCapacity, int hingeCapacity, int coneCapacity, int contactCapacity)
        {
            if (particleCount <= 0) throw new ArgumentOutOfRangeException(nameof(particleCount));
            ParticleCount = particleCount;
            X = new Vector3[particleCount];
            X0 = new Vector3[particleCount];
            W = new float[particleCount];
            Radius = new float[particleCount];
            Flags = new ContactParticleFlags[particleCount];
            Distances = new DistanceConstraint[Math.Max(1, distanceCapacity)];
            DistanceLambda = new float[Distances.Length];
            Effectors = new PointConstraint[Math.Max(1, pointCapacity)];
            EffectorLambda = new float[Effectors.Length];
            Holds = new PointConstraint[Math.Max(1, holdCapacity)];
            HoldLambda = new float[Holds.Length];
            Hinges = new HingeConstraint[Math.Max(1, hingeCapacity)];
            Cones = new ConeConstraint[Math.Max(1, coneCapacity)];
            ConeLambda = new float[Cones.Length];
            Contacts = new ContactConstraint[Math.Max(1, contactCapacity)];
            ContactLambda = new float[Contacts.Length];
        }

        public int ParticleCount { get; }

        /// <summary>位置。</summary>
        public readonly Vector3[] X;
        /// <summary>解く前の位置（姿勢保持の目標）。</summary>
        public readonly Vector3[] X0;
        /// <summary>逆質量（0 は固定）。</summary>
        public readonly float[] W;
        /// <summary>接触の半径。</summary>
        public readonly float[] Radius;
        /// <summary>接触の印。</summary>
        public readonly ContactParticleFlags[] Flags;

        public readonly DistanceConstraint[] Distances;
        public readonly float[] DistanceLambda;
        public int DistanceCount;

        public readonly PointConstraint[] Effectors;
        public readonly float[] EffectorLambda;
        public int EffectorCount;

        public readonly PointConstraint[] Holds;
        public readonly float[] HoldLambda;
        public int HoldCount;

        public readonly HingeConstraint[] Hinges;
        public int HingeCount;

        public readonly ConeConstraint[] Cones;
        public readonly float[] ConeLambda;
        public int ConeCount;

        public readonly ContactConstraint[] Contacts;
        public readonly float[] ContactLambda;
        public int ContactCount;

        /// <summary>λ をすべて 0 に戻す（解くたびに呼ぶ）。</summary>
        public void ResetLambdas()
        {
            Array.Clear(DistanceLambda, 0, DistanceLambda.Length);
            Array.Clear(EffectorLambda, 0, EffectorLambda.Length);
            Array.Clear(HoldLambda, 0, HoldLambda.Length);
            Array.Clear(ConeLambda, 0, ConeLambda.Length);
            Array.Clear(ContactLambda, 0, ContactLambda.Length);
        }

        /// <summary>距離の拘束を足す（容量を超えたら false）。</summary>
        public bool AddDistance(in DistanceConstraint c)
        {
            if (DistanceCount >= Distances.Length) return false;
            Distances[DistanceCount++] = c;
            return true;
        }

        public Span<Vector3> Positions => new Span<Vector3>(X, 0, ParticleCount);
        public ReadOnlySpan<float> InverseMasses => new ReadOnlySpan<float>(W, 0, ParticleCount);
    }
}
