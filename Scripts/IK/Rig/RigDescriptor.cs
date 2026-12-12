using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Xpbd;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Rig
{
    /// <summary>
    /// アバターの IK 用の解析結果（ARCHITECTURE.md §10.2、P1-IK-02）。<see cref="RigAnalyzer"/> が作る。
    /// チェーンごとのボーン列とセグメント長、任意ボーンの有無、曲げ軸と自然な曲げ方向、頭と目の向き、スケール、
    /// （P2）剛性のプリセット、質量の近似、関節の円錐制限を持つ。
    /// 方向の値は、全 Muscle を 0 にした姿勢で求め、各ボーンのローカル空間で保存する。
    /// </summary>
    public sealed class RigDescriptor
    {
        private readonly LimbChain[] m_Limbs;

        internal RigDescriptor(BoneTopology topology, LimbChain[] limbs)
        {
            Topology = topology ?? throw new ArgumentNullException(nameof(topology));
            m_Limbs = limbs ?? throw new ArgumentNullException(nameof(limbs));
            if (limbs.Length != Limbs.Count) throw new ArgumentException("Four limbs are required.", nameof(limbs));
        }

        /// <summary>ボーンの構造。</summary>
        public BoneTopology Topology { get; }

        /// <summary>手足のチェーン。</summary>
        public LimbChain GetLimb(LimbId limb) => m_Limbs[(int)limb];

        /// <summary>Humanoid のボーンのインデックス（無ければ -1）。</summary>
        public int GetBoneIndex(HumanBodyBones bone) => Topology.GetBoneIndex(bone);

        /// <summary>Humanoid のボーンがあるか（UpperChest、Neck、Shoulder、Toes、目、顎などの任意ボーンの判定に使う）。</summary>
        public bool HasBone(HumanBodyBones bone) => Topology.HasHumanBone(bone);

        public int Hips => GetBoneIndex(HumanBodyBones.Hips);
        public int Spine => GetBoneIndex(HumanBodyBones.Spine);
        /// <summary>Chest（任意。無ければ -1）。</summary>
        public int Chest => GetBoneIndex(HumanBodyBones.Chest);
        /// <summary>UpperChest（任意。無ければ -1）。</summary>
        public int UpperChest => GetBoneIndex(HumanBodyBones.UpperChest);
        /// <summary>Neck（任意。無ければ -1）。</summary>
        public int Neck => GetBoneIndex(HumanBodyBones.Neck);
        public int Head => GetBoneIndex(HumanBodyBones.Head);

        /// <summary>体幹の最上位のボーン（UpperChest → Chest → Spine の順に、あるもの）。</summary>
        public int TopTorso => UpperChest >= 0 ? UpperChest : Chest >= 0 ? Chest : Spine;

        /// <summary>頭の前方向（アバタールートの +Z）を Head のローカル空間で表したもの。</summary>
        public Vector3 HeadForwardLocal { get; internal set; }
        /// <summary>頭の上方向（アバタールートの +Y）を Head のローカル空間で表したもの。</summary>
        public Vector3 HeadUpLocal { get; internal set; }
        /// <summary>注視の原点（両目の中点。目が無ければ Head の位置）を Head のローカル空間で表したもの。</summary>
        public Vector3 LookOriginHeadLocal { get; internal set; }
        /// <summary>左目の前方向（左目のローカル空間）。目が無ければ +Z。</summary>
        public Vector3 LeftEyeForwardLocal { get; internal set; }
        /// <summary>右目の前方向（右目のローカル空間）。</summary>
        public Vector3 RightEyeForwardLocal { get; internal set; }

        /// <summary>解析時のアバタールートのワールドのスケール（lossyScale 相当）。</summary>
        public Vector3 RootScale { get; internal set; }
        /// <summary>Animator.humanScale 相当（指定が無ければ、Muscle 0 の姿勢での Hips の高さの近似）。</summary>
        public float HumanScale { get; internal set; }
        /// <summary>おおよその身長（ワールドの長さ）。接触の半径などの既定値の基準に使う。</summary>
        public float Height { get; internal set; }

        /// <summary>Muscle の可動域。</summary>
        public MuscleLimits Limits { get; internal set; }
        /// <summary>Twist 分配の設定。</summary>
        public TwistSettings Twist { get; internal set; }

        /// <summary>（P2）剛性の既定のプリセット。</summary>
        public StiffnessPreset DefaultStiffness { get; internal set; }
        /// <summary>（P2）部位ごとの質量の近似。</summary>
        public BodyMassModel Mass { get; internal set; }

        /// <summary>Muscle 0 の姿勢（解析に使ったもの。Hips の高さなどの基準）での各ボーンのワールド位置。</summary>
        internal Vector3[] ZeroPoseWorldPositions { get; set; }

        /// <summary>Muscle 0 の姿勢でのボーンのワールド位置（解析時）。</summary>
        public Vector3 GetZeroPosePosition(int bone) => ZeroPoseWorldPositions != null ? ZeroPoseWorldPositions[bone] : Vector3.zero;

        /// <summary>キャッシュのキー（RigAnalyzer.ComputeCacheKey の値。指定が無ければ 0）。</summary>
        public int CacheKey { get; internal set; }
    }
}
