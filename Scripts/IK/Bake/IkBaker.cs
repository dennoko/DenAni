using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Bake
{
    /// <summary>IkBaker の結果。</summary>
    public sealed class IkBakeResult
    {
        /// <summary>ベイク後の姿勢（対象のボーンの Muscle と、必要なら RootT / RootQ だけが基準の姿勢から変わる）。</summary>
        public HumanPoseData Pose;
        /// <summary>変わったチャンネルの値（対象のボーンの Muscle、必要なら RootT / RootQ）。</summary>
        public readonly ChannelValues Values = new ChannelValues();
        /// <summary>Muscle に変換した後の、有効なエフェクタの位置の誤差の最大値（ワールドの長さ）。</summary>
        public float PositionError;
        /// <summary>回転の誤差の最大値（度）。</summary>
        public float RotationErrorDegrees;
        /// <summary>行った補正のパス数（1..MaxPasses）。</summary>
        public int Passes;
        /// <summary>許容値以内に収まったか。</summary>
        public bool Converged;
    }

    /// <summary>
    /// IK の結果を Muscle に焼き込む補正ループ（ARCHITECTURE.md §10.4、P1-IK-09）。
    /// <code>
    /// ws ← MusclesToWorkspace(基準の姿勢)
    /// for pass in 0..MaxPasses-1:
    ///     solver.Solve(ws, 補正した要求)
    ///     WorkspaceToMuscles(ws) → 対象のボーンの Muscle だけを差し替えた pose'
    ///     MusclesToWorkspace(pose') → 末端の誤差 e を測る
    ///     if e &lt; Tolerance: break
    ///     要求の目標を e だけ逆に補正する
    /// </code>
    /// Twist の分配や可動域の制限で Muscle 空間に表せない成分は、ここで誤差として吸収する。
    /// 作業領域とバッファは使い回すので、同じインスタンスを複数のスレッドから同時に使わないこと。
    /// </summary>
    public sealed class IkBaker
    {
        private readonly IHumanoidPoseConverter m_Converter;
        private readonly RigDescriptor m_Rig;
        private readonly ArrayPoseWorkspace m_Workspace;
        private readonly bool[] m_BoneMask = new bool[BoneTopology.HumanBoneCount];
        private readonly bool[] m_MuscleMask = new bool[MuscleMap.MuscleCount];
        private readonly IkRequest m_Work = new IkRequest();
        private HumanPoseData m_Solved = HumanPoseData.Create();
        private HumanPoseData m_Best = HumanPoseData.Create();

        public IkBaker(IHumanoidPoseConverter converter, RigDescriptor rig)
        {
            m_Converter = converter ?? throw new ArgumentNullException(nameof(converter));
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
            if (rig.Topology.BoneCount != converter.Topology.BoneCount) throw new ArgumentException("Rig and converter topologies differ.");
            m_Workspace = new ArrayPoseWorkspace(converter.Topology);
        }

        /// <summary>位置の許容誤差（ワールドの長さ。既定 1 mm）。</summary>
        public float Tolerance { get; set; } = 0.001f;

        /// <summary>回転の許容誤差（度。既定 0.5°）。</summary>
        public float RotationToleranceDegrees { get; set; } = 0.5f;

        /// <summary>
        /// 補正の最大パス数（既定 8）。誤差が前のパスより 10% 以上小さくならなければ、そこで打ち切る。
        /// 結果は、測った誤差が最も小さかったパスの姿勢になる。
        /// </summary>
        public int MaxPasses { get; set; } = 8;

        /// <summary>Muscle を -1..1 に制限するか（既定 true。可動域に収まらない成分を捨てる）。</summary>
        public bool ClampMuscles { get; set; } = true;

        /// <summary>
        /// 最後のベイクの姿勢を反映した作業領域（Muscle に変換した後の、実際に再生される姿勢）。次のベイクで上書きされる。
        /// </summary>
        public ArrayPoseWorkspace Workspace => m_Workspace;

        /// <summary>変換器。</summary>
        public IHumanoidPoseConverter Converter => m_Converter;

        /// <summary>RigDescriptor。</summary>
        public RigDescriptor Rig => m_Rig;

        /// <summary>
        /// 基準の姿勢に IK を適用して焼き込む。baseWorkspace を渡すと、Humanoid 以外のボーン（Armature のスケールなど）をそこから写す。
        /// result を渡すと使い回す（Values は書き直す）。
        /// </summary>
        public IkBakeResult Bake(in HumanPoseData basePose, IkRequest request, IPoseSolver solver, IPoseWorkspace baseWorkspace = null, IkBakeResult result = null)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (solver == null) throw new ArgumentNullException(nameof(solver));
            result ??= new IkBakeResult();
            result.Values.Clear();
            if (!result.Pose.IsValid) result.Pose = HumanPoseData.Create();
            result.Pose.CopyFrom(basePose);

            Array.Clear(m_BoneMask, 0, m_BoneMask.Length);
            solver.MarkAffectedBones(request, m_BoneMask);
            bool affectsRoot = solver.AffectsRoot(request);
            Array.Clear(m_MuscleMask, 0, m_MuscleMask.Length);
            for (int h = 0; h < m_BoneMask.Length; h++)
            {
                if (!m_BoneMask[h]) continue;
                var muscles = MuscleMap.GetMusclesOfBone((HumanBodyBones)h);
                for (int k = 0; k < muscles.Count; k++) m_MuscleMask[muscles[k]] = true;
            }

            if (baseWorkspace != null) m_Workspace.CopyFrom(baseWorkspace);
            m_Converter.MusclesToWorkspace(result.Pose, m_Workspace);
            m_Work.CopyFrom(request);

            int passes = Math.Max(1, MaxPasses);
            float bestPos = float.PositiveInfinity, bestRot = float.PositiveInfinity;
            int bestPass = 0;
            for (int pass = 0; pass < passes; pass++)
            {
                solver.Solve(m_Workspace, m_Work);
                m_Converter.WorkspaceToMuscles(m_Workspace, ref m_Solved);
                for (int m = 0; m < MuscleMap.MuscleCount; m++)
                {
                    if (!m_MuscleMask[m]) continue;
                    float v = m_Solved.Muscles[m];
                    if (ClampMuscles) v = v < -1f ? -1f : v > 1f ? 1f : v;
                    result.Pose.Muscles[m] = v;
                }
                if (affectsRoot)
                {
                    result.Pose.BodyPosition = m_Solved.BodyPosition;
                    result.Pose.BodyRotation = PoseMath.Normalize(m_Solved.BodyRotation);
                }
                m_Converter.MusclesToWorkspace(result.Pose, m_Workspace);
                result.Passes = pass + 1;

                MeasureAndCorrect(request, m_Work, out float posError, out float rotError, pass < passes - 1);
                bool improved = pass == 0 || Score(posError, rotError) < Score(bestPos, bestRot);
                bool improvedEnough = pass == 0 || Score(posError, rotError) < 0.9f * Score(bestPos, bestRot);
                if (improved)
                {
                    bestPos = posError;
                    bestRot = rotError;
                    bestPass = pass + 1;
                    m_Best.CopyFrom(result.Pose);
                }
                if (posError <= Tolerance && rotError <= RotationToleranceDegrees) break;
                if (!improvedEnough) break;
            }

            // 最も誤差の小さかったパスの姿勢を結果にする（最後のパスで悪化した場合）
            if (bestPass != result.Passes)
            {
                result.Pose.CopyFrom(m_Best);
                m_Converter.MusclesToWorkspace(result.Pose, m_Workspace);
            }
            result.PositionError = bestPos;
            result.RotationErrorDegrees = bestRot;
            result.Converged = bestPos <= Tolerance && bestRot <= RotationToleranceDegrees;

            for (int m = 0; m < MuscleMap.MuscleCount; m++)
            {
                if (m_MuscleMask[m]) result.Values.Set(ChannelId.Muscle(m), result.Pose.Muscles[m]);
            }
            if (affectsRoot) result.Pose.WriteRootChannels(result.Values);
            return result;
        }

        // 位置（許容値で割る）と回転（許容値で割る）の大きい方
        private float Score(float pos, float rot) =>
            Math.Max(pos / Math.Max(Tolerance, 1e-6f), rot / Math.Max(RotationToleranceDegrees, 1e-6f));

        /// <summary>今の作業領域での誤差を測り、必要なら作業用の要求の目標を補正する。</summary>
        private void MeasureAndCorrect(IkRequest original, IkRequest work, out float posError, out float rotError, bool correct)
        {
            posError = 0f;
            rotError = 0f;
            for (int e = 0; e < IkRequest.EffectorCount; e++)
            {
                var eff = (IkEffector)e;
                // 肘・膝はポールの目安なので誤差に含めない
                if (eff >= IkEffector.LeftElbow) continue;
                ref var goal = ref original[eff];
                if (!goal.Active || goal.PositionWeight <= 0f) continue;
                int bone = IkRequest.BoneIndexOf(m_Rig, eff);
                if (bone < 0) continue;
                Vector3 achieved = m_Workspace.GetWorldPosition(bone);
                Vector3 target = goal.Position;
                if (goal.PositionWeight < 1f) continue; // 部分的な重みの目標は補正しない（基準の姿勢に依存するため）
                Vector3 err = target - achieved;
                posError = Math.Max(posError, PoseMath.Length(err));
                ref var w = ref work[eff];
                if (correct) w.Position += err;
                if (goal.UseRotation && goal.RotationWeight >= 1f)
                {
                    Quaternion ach = m_Workspace.GetWorldRotation(bone);
                    Quaternion diff = PoseMath.Mul(PoseMath.Normalize(goal.Rotation), PoseMath.Inverse(ach));
                    rotError = Math.Max(rotError, PoseMath.Angle(diff) * PoseMath.Rad2Deg);
                    if (correct) w.Rotation = PoseMath.Normalize(PoseMath.Mul(diff, w.Rotation));
                }
            }
            if (original.LookAt.Active && original.LookAt.Weight >= 1f && m_Rig.Head >= 0)
            {
                float err = LookAtSolver.MeasureError(m_Workspace, m_Rig, original.LookAt.Target, out var aim);
                posError = Math.Max(posError, err);
                if (correct) work.LookAt.Target += original.LookAt.Target - aim;
            }
        }
    }
}
