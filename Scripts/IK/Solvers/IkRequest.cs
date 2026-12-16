using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Solvers
{
    /// <summary>IK のエフェクタ（P1-IK-04、P2-FBIK-02）。肘と膝はポール（曲げ方向の目標）として働く。</summary>
    public enum IkEffector
    {
        LeftHand = 0,
        RightHand = 1,
        LeftFoot = 2,
        RightFoot = 3,
        Hips = 4,
        Chest = 5,
        Head = 6,
        LeftElbow = 7,
        RightElbow = 8,
        LeftKnee = 9,
        RightKnee = 10,
    }

    /// <summary>手足のスウィベル（曲げ平面の向き）の決め方。</summary>
    public enum SwivelMode
    {
        /// <summary>今の曲げ平面を保つ（中間の関節が今出ている側。まっすぐなら Natural と同じ）。</summary>
        KeepCurrent = 0,
        /// <summary>RigDescriptor の自然な曲げ方向（親ボーンの空間で固定）を、根元→目標の軸まわりにスウィベル角だけ回したもの。</summary>
        Natural = 1,
    }

    /// <summary>1 つのエフェクタの目標。</summary>
    [Serializable]
    public struct EffectorGoal
    {
        /// <summary>有効か（FBIK では「アクティブ（固定）」）。</summary>
        public bool Active;
        /// <summary>目標のワールド位置。</summary>
        public Vector3 Position;
        /// <summary>目標のワールド回転（UseRotation のときだけ使う）。</summary>
        public Quaternion Rotation;
        /// <summary>回転も合わせるか。</summary>
        public bool UseRotation;
        /// <summary>位置の重み（0..1。1 で完全に合わせる）。</summary>
        public float PositionWeight;
        /// <summary>回転の重み（0..1）。</summary>
        public float RotationWeight;
        /// <summary>
        /// 手足の末端の回転のうち、前腕・下腿の軸まわりのねじれを中間ボーンへ分配する割合（0..1。0 で分配しない = 従来どおり）。
        /// 手首・足首の Muscle で表せないねじれを、前腕・下腿の Twist で表すために使う（<see cref="LimbTwist"/>）。手足の末端のエフェクタだけが使う。
        /// </summary>
        public float TwistShare;

        /// <summary>位置だけの目標。</summary>
        public static EffectorGoal AtPosition(Vector3 position) =>
            new EffectorGoal { Active = true, Position = position, Rotation = PoseMath.Identity, PositionWeight = 1f, RotationWeight = 1f };

        /// <summary>位置と回転の目標。</summary>
        public static EffectorGoal AtPose(Vector3 position, Quaternion rotation, float twistShare = 0f) =>
            new EffectorGoal { Active = true, Position = position, Rotation = rotation, UseRotation = true, PositionWeight = 1f, RotationWeight = 1f, TwistShare = twistShare };
    }

    /// <summary>注視の目標（P1-IK-05）。</summary>
    [Serializable]
    public struct LookAtGoal
    {
        public bool Active;
        /// <summary>注視点（ワールド）。</summary>
        public Vector3 Target;
        /// <summary>全体の重み（0..1）。</summary>
        public float Weight;
        /// <summary>首への配分（既定 0.4）。</summary>
        public float NeckWeight;
        /// <summary>頭への配分（既定 0.6）。</summary>
        public float HeadWeight;
        /// <summary>目も向けるか。</summary>
        public bool UseEyes;

        /// <summary>既定の配分で作る。</summary>
        public static LookAtGoal At(Vector3 target, bool useEyes = false) =>
            new LookAtGoal { Active = true, Target = target, Weight = 1f, NeckWeight = 0.4f, HeadWeight = 0.6f, UseEyes = useEyes };
    }

    /// <summary>
    /// IK の要求。エフェクタの目標、手足のスウィベル、注視の目標を持つ。座標はすべて作業領域のワールド。
    /// ハンドルの空間（ローカル、ワールド、任意オブジェクト基準。P1-IK-07）は、ツール側で <see cref="IkAnchor"/> などを使ってワールドに解決してから渡す。
    /// 使い回してアロケーションを避けられるよう、クラスにしてある。
    /// </summary>
    public sealed class IkRequest
    {
        /// <summary>エフェクタの数。</summary>
        public const int EffectorCount = 11;

        private readonly EffectorGoal[] m_Effectors = new EffectorGoal[EffectorCount];
        private readonly float[] m_SwivelRadians = new float[Limbs.Count];

        /// <summary>注視の目標。</summary>
        public LookAtGoal LookAt;

        /// <summary>肘・膝の目標を、曲げ方向の目安ではなく位置の目標として扱うか（ピン止め。<see cref="PinSolver"/>）。</summary>
        public bool MidJointsAreTargets;

        /// <summary>スウィベルの決め方。</summary>
        public SwivelMode SwivelMode = SwivelMode.KeepCurrent;

        /// <summary>エフェクタの目標（参照で書き換えられる）。</summary>
        public ref EffectorGoal this[IkEffector effector] => ref m_Effectors[(int)effector];

        /// <summary>エフェクタの目標を設定する。</summary>
        public void Set(IkEffector effector, in EffectorGoal goal) => m_Effectors[(int)effector] = goal;

        /// <summary>エフェクタが有効か。</summary>
        public bool IsActive(IkEffector effector) => m_Effectors[(int)effector].Active;

        /// <summary>手足のスウィベル角（ラジアン。根元→目標の軸まわり）。</summary>
        public float GetSwivel(LimbId limb) => m_SwivelRadians[(int)limb];

        public void SetSwivel(LimbId limb, float radians) => m_SwivelRadians[(int)limb] = radians;

        /// <summary>すべて無効にする。</summary>
        public void Clear()
        {
            Array.Clear(m_Effectors, 0, m_Effectors.Length);
            Array.Clear(m_SwivelRadians, 0, m_SwivelRadians.Length);
            LookAt = default;
            MidJointsAreTargets = false;
            SwivelMode = SwivelMode.KeepCurrent;
        }

        /// <summary>他の要求の内容を写す。</summary>
        public void CopyFrom(IkRequest other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            Array.Copy(other.m_Effectors, m_Effectors, m_Effectors.Length);
            Array.Copy(other.m_SwivelRadians, m_SwivelRadians, m_SwivelRadians.Length);
            LookAt = other.LookAt;
            MidJointsAreTargets = other.MidJointsAreTargets;
            SwivelMode = other.SwivelMode;
        }

        /// <summary>複製。</summary>
        public IkRequest Clone()
        {
            var r = new IkRequest();
            r.CopyFrom(this);
            return r;
        }

        /// <summary>手足の末端のエフェクタ。</summary>
        public static IkEffector EndEffectorOf(LimbId limb) => (IkEffector)(int)limb;

        /// <summary>手足のポールのエフェクタ（肘・膝）。</summary>
        public static IkEffector PoleEffectorOf(LimbId limb) => (IkEffector)((int)IkEffector.LeftElbow + (int)limb);

        /// <summary>末端のエフェクタなら手足を返す。</summary>
        public static bool TryGetLimb(IkEffector effector, out LimbId limb)
        {
            int e = (int)effector;
            limb = (LimbId)(e <= 3 ? e : 0);
            return e <= 3;
        }

        /// <summary>エフェクタが位置を測るボーン（肘・膝は中間の関節）。</summary>
        public static HumanBodyBones BoneOf(IkEffector effector)
        {
            switch (effector)
            {
                case IkEffector.LeftHand: return HumanBodyBones.LeftHand;
                case IkEffector.RightHand: return HumanBodyBones.RightHand;
                case IkEffector.LeftFoot: return HumanBodyBones.LeftFoot;
                case IkEffector.RightFoot: return HumanBodyBones.RightFoot;
                case IkEffector.Hips: return HumanBodyBones.Hips;
                case IkEffector.Chest: return HumanBodyBones.Chest;
                case IkEffector.Head: return HumanBodyBones.Head;
                case IkEffector.LeftElbow: return HumanBodyBones.LeftLowerArm;
                case IkEffector.RightElbow: return HumanBodyBones.RightLowerArm;
                case IkEffector.LeftKnee: return HumanBodyBones.LeftLowerLeg;
                case IkEffector.RightKnee: return HumanBodyBones.RightLowerLeg;
                default: throw new ArgumentOutOfRangeException(nameof(effector));
            }
        }

        /// <summary>
        /// エフェクタの位置を測るボーンのインデックス。Chest が無ければ UpperChest → Spine の順に代わりを使う。無ければ -1。
        /// </summary>
        public static int BoneIndexOf(RigDescriptor rig, IkEffector effector)
        {
            if (effector == IkEffector.Chest)
            {
                int c = rig.Chest;
                if (c < 0) c = rig.UpperChest;
                if (c < 0) c = rig.Spine;
                return c;
            }
            return rig.GetBoneIndex(BoneOf(effector));
        }

        /// <summary>今の姿勢のエフェクタの位置と回転で目標を作る（固定するエフェクタの記録に使う）。</summary>
        public void PinToCurrent(IPoseWorkspace workspace, RigDescriptor rig, IkEffector effector, bool useRotation = true)
        {
            int bone = BoneIndexOf(rig, effector);
            if (bone < 0) return;
            m_Effectors[(int)effector] = new EffectorGoal
            {
                Active = true,
                Position = workspace.GetWorldPosition(bone),
                Rotation = workspace.GetWorldRotation(bone),
                UseRotation = useRotation,
                PositionWeight = 1f,
                RotationWeight = 1f,
            };
        }
    }
}
