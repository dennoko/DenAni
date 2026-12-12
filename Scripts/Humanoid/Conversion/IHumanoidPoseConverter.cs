using System;
using Dennokoworks.DenAni.Humanoid.Workspace;

namespace Dennokoworks.DenAni.Humanoid.Conversion
{
    /// <summary>
    /// Muscle 空間とボーン空間の変換器（ARCHITECTURE.md §8.2）。セッションごとに 1 つ作り、使い終わったら Dispose する。
    /// 作業領域は <see cref="Topology"/> と同じ構造であること（<see cref="PoseConverterExtensions.CreateWorkspace"/> で作る）。
    /// </summary>
    public interface IHumanoidPoseConverter : IDisposable
    {
        /// <summary>変換器が扱うボーンの構造。</summary>
        BoneTopology Topology { get; }

        /// <summary>
        /// Muscle の姿勢を作業領域に反映する（SetHumanPose 相当）。Humanoid のボーンとその祖先のローカル値を書き換える。
        /// それ以外のボーン（Humanoid でないもの）には触れない。
        /// </summary>
        void MusclesToWorkspace(in HumanPoseData pose, IPoseWorkspace workspace);

        /// <summary>作業領域の姿勢を Muscle に変換する（GetHumanPose 相当）。pose の配列は再利用する。</summary>
        void WorkspaceToMuscles(IPoseWorkspace workspace, ref HumanPoseData pose);
    }

    /// <summary>変換器の補助メソッド。</summary>
    public static class PoseConverterExtensions
    {
        /// <summary>変換器と同じ構造の作業領域を作る（バインドポーズで初期化）。</summary>
        public static ArrayPoseWorkspace CreateWorkspace(this IHumanoidPoseConverter converter)
        {
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            return new ArrayPoseWorkspace(converter.Topology);
        }

        /// <summary>作業領域の姿勢を Muscle に変換した新しい姿勢を返す。</summary>
        public static HumanPoseData ToMuscles(this IHumanoidPoseConverter converter, IPoseWorkspace workspace)
        {
            var pose = HumanPoseData.Create();
            converter.WorkspaceToMuscles(workspace, ref pose);
            return pose;
        }
    }
}
