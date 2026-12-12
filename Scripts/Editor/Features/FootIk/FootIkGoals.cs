using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.FootIk
{
    /// <summary>IK ゴールのカーブの生成のしかた（P2-FIK-03）。</summary>
    public enum FootIkGenerationMode
    {
        /// <summary>生成しない（ドキュメントの IK ゴールのトラックをそのまま保存する）。</summary>
        Off = 0,
        /// <summary>保存・書き出しのたびに、確定した Muscle から自動で生成する（FootIkStage）。</summary>
        AutoOnSave = 1,
        /// <summary>手動で再生成する（<see cref="FootIkOperations.BuildBake"/> がドキュメントのトラックに書き込む）。</summary>
        Manual = 2,
    }

    /// <summary>FootIk の設定のドキュメント拡張（typeId "footik"。小さいので変更は SetExtensionCommand で行う）。</summary>
    [Serializable]
    [DenAniTypeId(TypeIdValue)]
    public sealed class FootIkSettingsExtension : IDocumentExtension
    {
        public const string TypeIdValue = "footik";

        [SerializeField] private FootIkGenerationMode m_Mode = FootIkGenerationMode.AutoOnSave;
        [SerializeField] private bool m_IncludeHands;

        public FootIkSettingsExtension() { }

        public FootIkSettingsExtension(FootIkGenerationMode mode, bool includeHands)
        {
            m_Mode = mode;
            m_IncludeHands = includeHands;
        }

        public string TypeId => TypeIdValue;
        public int SchemaVersion => 1;
        public FootIkGenerationMode Mode => m_Mode;
        /// <summary>手（LeftHand / RightHand）の IK ゴールも生成するか（既定は足だけ）。</summary>
        public bool IncludeHands => m_IncludeHands;

        public string ToJson() => JsonUtility.ToJson(this);
        public IDocumentExtension CloneDeep() => new FootIkSettingsExtension(m_Mode, m_IncludeHands);
    }

    /// <summary>1 つの IK ゴールの姿勢（クリップに書く値。位置は humanScale で正規化したルート空間、回転はルート空間）。</summary>
    public struct GoalPose
    {
        public Vector3 Position;
        public Quaternion Rotation;
    }

    /// <summary>
    /// Humanoid の姿勢から IK ゴールの値を求める。添字は AvatarIKGoal（LeftFoot=0, RightFoot=1, LeftHand=2, RightHand=3）。
    /// </summary>
    public interface IFootIkGoalSolver
    {
        /// <summary>pose の 4 つのゴールを output（長さ 4 以上）に書く。求められなければ false。</summary>
        bool TryCompute(in HumanPoseData pose, GoalPose[] output);
    }

    /// <summary>
    /// 姿勢変換器で作業領域にポーズを作り、手足のボーンの姿勢からゴールを求める（P2-FIK-02 の定義）。
    /// <list type="bullet">
    /// <item>位置: ルートのボーン（作業領域の 0 番）の空間での足首（手首）のボーンの位置 ÷ humanScale（RootT と同じ空間・単位）</item>
    /// <item>回転: ルート空間でのボーンの回転 × （全 Muscle 0・体の回転が単位のときのルート空間での回転）⁻¹（T ポーズで単位回転）</item>
    /// </list>
    /// FBX インポーターが生成する値との一致は Unity 上で確認する（ハンドオフの手動確認項目）。
    /// </summary>
    public sealed class ConverterFootIkGoalSolver : IFootIkGoalSolver, IDisposable
    {
        private static readonly HumanBodyBones[] s_GoalBones = { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand };

        private readonly IHumanoidPoseConverter m_Converter;
        private readonly bool m_OwnsConverter;
        private readonly ArrayPoseWorkspace m_Workspace;
        private readonly int[] m_Bones = new int[4];
        private readonly Quaternion[] m_ReferenceInverse = new Quaternion[4];
        private readonly float m_HumanScale;

        public ConverterFootIkGoalSolver(IHumanoidPoseConverter converter, float humanScale, bool ownsConverter = false)
        {
            m_Converter = converter ?? throw new ArgumentNullException(nameof(converter));
            m_OwnsConverter = ownsConverter;
            m_HumanScale = humanScale > 0f && !float.IsInfinity(humanScale) ? humanScale : 1f;
            m_Workspace = converter.CreateWorkspace();
            var topology = converter.Topology;
            for (int i = 0; i < 4; i++) m_Bones[i] = topology.GetBoneIndex(s_GoalBones[i]);

            var zero = HumanPoseData.Create();
            zero.BodyPosition = new Vector3(0f, 1f, 0f);
            m_Converter.MusclesToWorkspace(zero, m_Workspace);
            var rootInv = PoseMath.Inverse(m_Workspace.GetWorldRotation(0));
            for (int i = 0; i < 4; i++)
            {
                m_ReferenceInverse[i] = m_Bones[i] >= 0
                    ? PoseMath.Inverse(PoseMath.Normalize(PoseMath.Mul(rootInv, m_Workspace.GetWorldRotation(m_Bones[i]))))
                    : PoseMath.Identity;
            }
        }

        public float HumanScale => m_HumanScale;

        public bool TryCompute(in HumanPoseData pose, GoalPose[] output)
        {
            if (output == null || output.Length < 4) throw new ArgumentException("output needs 4 elements.", nameof(output));
            if (!pose.IsValid) return false;
            m_Converter.MusclesToWorkspace(pose, m_Workspace);
            var rootPos = m_Workspace.GetWorldPosition(0);
            var rootInv = PoseMath.Inverse(m_Workspace.GetWorldRotation(0));
            for (int i = 0; i < 4; i++)
            {
                if (m_Bones[i] < 0)
                {
                    output[i] = new GoalPose { Position = Vector3.zero, Rotation = PoseMath.Identity };
                    continue;
                }
                var p = PoseMath.Rotate(rootInv, m_Workspace.GetWorldPosition(m_Bones[i]) - rootPos) / m_HumanScale;
                var r = PoseMath.Mul(PoseMath.Mul(rootInv, m_Workspace.GetWorldRotation(m_Bones[i])), m_ReferenceInverse[i]);
                output[i] = new GoalPose { Position = p, Rotation = PoseMath.Normalize(r) };
            }
            return true;
        }

        public void Dispose()
        {
            if (m_OwnsConverter) m_Converter.Dispose();
        }
    }

    /// <summary>IK ゴールのカーブの生成（FootIkStage と手動の再生成が共通で使う）。</summary>
    public static class FootIkGenerator
    {
        private static readonly AvatarIKGoal[] s_Feet = { AvatarIKGoal.LeftFoot, AvatarIKGoal.RightFoot };
        private static readonly AvatarIKGoal[] s_All = { AvatarIKGoal.LeftFoot, AvatarIKGoal.RightFoot, AvatarIKGoal.LeftHand, AvatarIKGoal.RightHand };
        private static List<ChannelId> s_AllChannels;

        /// <summary>生成の対象のゴール。</summary>
        public static IReadOnlyList<AvatarIKGoal> GetGoals(bool includeHands) => includeHands ? s_All : s_Feet;

        /// <summary>ゴールの 7 チャンネル（T.xyz、Q.xyzw）。</summary>
        public static IEnumerable<ChannelId> GoalChannels(AvatarIKGoal goal)
        {
            for (int c = 0; c < 7; c++) yield return ChannelId.IkGoal(goal, (PoseComponent)c);
        }

        /// <summary>4 つのゴールの全チャンネル（28 本）。</summary>
        public static IReadOnlyList<ChannelId> AllGoalChannels
        {
            get
            {
                if (s_AllChannels == null)
                {
                    var list = new List<ChannelId>();
                    foreach (var g in s_All) list.AddRange(GoalChannels(g));
                    s_AllChannels = list;
                }
                return s_AllChannels;
            }
        }

        /// <summary>
        /// 0 フレームから lastFrame まで、毎フレームの姿勢から IK ゴールのキーを作る。evaluate は（チャンネル, 時刻）の値（無ければ null）。
        /// クォータニオンは前のフレームと同じ半球にそろえる。接線は ClampedAuto。失敗したら null。
        /// </summary>
        public static Dictionary<ChannelId, Key[]> Generate(Func<ChannelId, float, float?> evaluate, float frameRate, int lastFrame,
            IFootIkGoalSolver solver, bool includeHands)
        {
            if (evaluate == null) throw new ArgumentNullException(nameof(evaluate));
            if (solver == null) throw new ArgumentNullException(nameof(solver));
            lastFrame = Math.Max(0, lastFrame);
            var goals = GetGoals(includeHands);
            var keys = new Dictionary<ChannelId, Key[]>();
            foreach (var g in goals) foreach (var ch in GoalChannels(g)) keys[ch] = new Key[lastFrame + 1];

            var pose = HumanPoseData.Create();
            var output = new GoalPose[4];
            var previous = new Quaternion?[4];
            for (int f = 0; f <= lastFrame; f++)
            {
                float t = FrameMath.FrameToTime(f, frameRate);
                PoseSampling.FillHumanPose(evaluate, t, ref pose);
                if (!solver.TryCompute(pose, output)) return null;
                foreach (var g in goals)
                {
                    int gi = (int)g;
                    var q = output[gi].Rotation;
                    if (previous[gi].HasValue) q = PoseMath.SameHemisphere(q, previous[gi].Value);
                    previous[gi] = q;
                    var p = output[gi].Position;
                    keys[ChannelId.IkGoal(g, PoseComponent.TX)][f] = new Key(t, p.x);
                    keys[ChannelId.IkGoal(g, PoseComponent.TY)][f] = new Key(t, p.y);
                    keys[ChannelId.IkGoal(g, PoseComponent.TZ)][f] = new Key(t, p.z);
                    keys[ChannelId.IkGoal(g, PoseComponent.QX)][f] = new Key(t, q.x);
                    keys[ChannelId.IkGoal(g, PoseComponent.QY)][f] = new Key(t, q.y);
                    keys[ChannelId.IkGoal(g, PoseComponent.QZ)][f] = new Key(t, q.z);
                    keys[ChannelId.IkGoal(g, PoseComponent.QW)][f] = new Key(t, q.w);
                }
            }
            foreach (var k in keys.Values) TangentRules.UpdateAllTangents(k);
            return keys;
        }
    }
}
