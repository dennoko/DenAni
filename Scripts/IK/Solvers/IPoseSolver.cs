using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>
    /// 姿勢ソルバ（ARCHITECTURE.md §10.1）。<see cref="IPoseWorkspace"/> だけを操作し、Transform を知らない。
    /// 結果は作業領域の姿勢として返し、状態を永続化しない（A-3）。
    /// </summary>
    public interface IPoseSolver
    {
        /// <summary>要求に従って作業領域の姿勢を解く。</summary>
        void Solve(IPoseWorkspace workspace, IkRequest request);

        /// <summary>
        /// この要求で姿勢が変わりうる Humanoid のボーンに印を付ける（mask は長さ HumanBodyBones.LastBone、インデックスは HumanBodyBones の値）。
        /// IkBaker はこのボーンに属する Muscle だけを差し替える。
        /// </summary>
        void MarkAffectedBones(IkRequest request, bool[] mask);

        /// <summary>この要求で RootT / RootQ（体の中心）が変わりうるか。</summary>
        bool AffectsRoot(IkRequest request);
    }

    /// <summary>複数のソルバを順に適用する。</summary>
    public sealed class CompositeSolver : IPoseSolver
    {
        private readonly IPoseSolver[] m_Solvers;

        public CompositeSolver(params IPoseSolver[] solvers)
        {
            if (solvers == null) throw new ArgumentNullException(nameof(solvers));
            foreach (var s in solvers) if (s == null) throw new ArgumentException("Null solver.", nameof(solvers));
            m_Solvers = (IPoseSolver[])solvers.Clone();
        }

        /// <summary>構成するソルバ（適用順）。</summary>
        public IReadOnlyList<IPoseSolver> Solvers => m_Solvers;

        public void Solve(IPoseWorkspace workspace, IkRequest request)
        {
            for (int i = 0; i < m_Solvers.Length; i++) m_Solvers[i].Solve(workspace, request);
        }

        public void MarkAffectedBones(IkRequest request, bool[] mask)
        {
            for (int i = 0; i < m_Solvers.Length; i++) m_Solvers[i].MarkAffectedBones(request, mask);
        }

        public bool AffectsRoot(IkRequest request)
        {
            for (int i = 0; i < m_Solvers.Length; i++) if (m_Solvers[i].AffectsRoot(request)) return true;
            return false;
        }
    }

    /// <summary>IK ハンドルの空間（P1-IK-07）。</summary>
    public enum IkHandleSpace
    {
        /// <summary>ワールドに固定（ピン留め）。</summary>
        World = 0,
        /// <summary>親に追従（親ボーンの空間での相対値を保つ）。</summary>
        Local = 1,
        /// <summary>任意のオブジェクトを基準にする（例: 右手の武器を左手で持つ）。</summary>
        Object = 2,
    }

    /// <summary>
    /// 基準の座標系（位置と回転）に対するハンドルの相対値。ハンドルの空間の切り替えで、
    /// ワールドの目標と相対値を相互に変換する。スケールは扱わない（基準の座標系は剛体として扱う）。
    /// </summary>
    [Serializable]
    public struct IkAnchor
    {
        /// <summary>基準の座標系での位置。</summary>
        public Vector3 LocalPosition;
        /// <summary>基準の座標系での回転。</summary>
        public Quaternion LocalRotation;

        /// <summary>ワールドの姿勢を基準の座標系での相対値にする。</summary>
        public static IkAnchor FromWorld(Vector3 worldPosition, Quaternion worldRotation, Vector3 framePosition, Quaternion frameRotation)
        {
            Quaternion inv = PoseMath.Inverse(frameRotation);
            return new IkAnchor
            {
                LocalPosition = PoseMath.Rotate(inv, worldPosition - framePosition),
                LocalRotation = PoseMath.Normalize(PoseMath.Mul(inv, worldRotation)),
            };
        }

        /// <summary>基準の座標系の今の姿勢から、ワールドの姿勢を求める。</summary>
        public void ToWorld(Vector3 framePosition, Quaternion frameRotation, out Vector3 worldPosition, out Quaternion worldRotation)
        {
            worldPosition = framePosition + PoseMath.Rotate(frameRotation, LocalPosition);
            worldRotation = PoseMath.Normalize(PoseMath.Mul(frameRotation, LocalRotation));
        }
    }
}
