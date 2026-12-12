using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Workspace
{
    /// <summary>
    /// 姿勢の作業領域（ARCHITECTURE.md §8.2）。ボーンのローカル TRS と、遅延評価のワールド姿勢を持つ。
    /// IK ソルバはこのインターフェースだけを操作し、Transform を知らない。
    /// ワールドはボーン 0（アバタールート）の親の空間（通常はシーンのワールド）。ボーン 0 のローカル値はワールド値と同じ。
    /// ワールド位置は非均一スケールによるせん断を含めて Unity の Transform と同じ規則で求める。
    /// ワールド回転は Unity と同じく、ローカル回転の積（スケールを無視）とする。
    /// </summary>
    public interface IPoseWorkspace
    {
        /// <summary>ボーンの構造。</summary>
        BoneTopology Topology { get; }

        /// <summary>ボーンの数（Topology.BoneCount と同じ）。</summary>
        int BoneCount { get; }

        Vector3 GetLocalPosition(int bone);
        void SetLocalPosition(int bone, Vector3 value);
        Quaternion GetLocalRotation(int bone);
        void SetLocalRotation(int bone, Quaternion value);
        Vector3 GetLocalScale(int bone);
        void SetLocalScale(int bone, Vector3 value);

        /// <summary>ワールド位置（遅延評価のキャッシュ）。</summary>
        Vector3 GetWorldPosition(int bone);

        /// <summary>ワールド回転（遅延評価のキャッシュ）。</summary>
        Quaternion GetWorldRotation(int bone);

        /// <summary>ワールドの変換行列（スケールとせん断を含む）。</summary>
        Affine3 GetWorldMatrix(int bone);

        /// <summary>ワールド回転を設定する（親のワールド回転から逆算してローカルに書く）。</summary>
        void SetWorldRotation(int bone, Quaternion value);

        /// <summary>ワールド位置を設定する（親のワールド行列から逆算してローカルに書く）。</summary>
        void SetWorldPosition(int bone, Vector3 value);

        /// <summary>同じ構造の作業領域からローカル値をすべて写す。</summary>
        void CopyFrom(IPoseWorkspace other);
    }
}
