using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Shared
{
    /// <summary>
    /// GameObject を作らないテスト用のリグ一式: <see cref="TestSkeletonLayout"/> の構造、<see cref="FakeHumanoidConverter"/>、
    /// <see cref="RigAnalyzer"/> の解析結果、全 Muscle を 0 にした姿勢。ソルバ、IkBaker、区間ベイク、XPBD を
    /// Unity のネイティブ API 無しで決定的にテストするために使う（UnityEngine.Object を作らないので後始末は不要）。
    /// </summary>
    public sealed class TestRig
    {
        private TestRig(TestSkeletonLayout layout, FakeHumanoidConverter converter, RigDescriptor rig, HumanPoseData zeroPose)
        {
            Layout = layout;
            Converter = converter;
            Rig = rig;
            m_ZeroPose = zeroPose;
        }

        private readonly HumanPoseData m_ZeroPose;

        /// <summary>骨格の配置。</summary>
        public TestSkeletonLayout Layout { get; }
        /// <summary>テスト用の変換器（Muscle 0 が T ポーズ）。</summary>
        public FakeHumanoidConverter Converter { get; }
        /// <summary>解析結果。</summary>
        public RigDescriptor Rig { get; }
        /// <summary>ボーンの構造（バインドポーズは初期姿勢）。</summary>
        public BoneTopology Topology => Converter.Topology;

        /// <summary>全 Muscle が 0 の姿勢の複製（BodyPosition / BodyRotation はバインドポーズのもの）。</summary>
        public HumanPoseData ZeroPose => m_ZeroPose.Clone();

        /// <summary>設定から作る（null なら T ポーズ）。limits を省略すると全 Muscle ±90°（LookAt の制限などに使う）。</summary>
        public static TestRig Create(TestAvatarOptions options = null, MuscleLimits limits = null)
        {
            var layout = TestSkeletonLayout.Create(options ?? new TestAvatarOptions());
            var converter = new FakeHumanoidConverter(layout);
            var rig = RigAnalyzer.Analyze(converter, new RigAnalyzerOptions { Limits = limits ?? MuscleLimits.Uniform(-90f, 90f) });
            var ws = new ArrayPoseWorkspace(converter.Topology);
            var zero = converter.ToMuscles(ws);
            Array.Clear(zero.Muscles, 0, zero.Muscles.Length);
            return new TestRig(layout, converter, rig, zero);
        }

        /// <summary>姿勢を反映した作業領域を作る。</summary>
        public ArrayPoseWorkspace CreateWorkspace(in HumanPoseData pose)
        {
            var ws = new ArrayPoseWorkspace(Topology);
            Converter.MusclesToWorkspace(pose, ws);
            return ws;
        }

        /// <summary>全 Muscle が 0 の姿勢（T ポーズ）を反映した作業領域を作る。</summary>
        public ArrayPoseWorkspace CreateZeroPoseWorkspace() => CreateWorkspace(m_ZeroPose);

        /// <summary>Humanoid のボーンのインデックス。</summary>
        public int Bone(HumanBodyBones bone) => Topology.GetBoneIndex(bone);

        /// <summary>
        /// ゼロ姿勢から、指定したボーンの Muscle を ±amplitude の一様乱数にした姿勢を作る（bones が空なら体幹と四肢と首・頭）。
        /// </summary>
        public HumanPoseData RandomPose(TestRandom random, float amplitude, params HumanBodyBones[] bones)
        {
            var pose = ZeroPose;
            if (bones == null || bones.Length == 0) bones = BodyBones;
            foreach (var b in bones)
            {
                var muscles = MuscleMap.GetMusclesOfBone(b);
                for (int k = 0; k < muscles.Count; k++) pose.Muscles[muscles[k]] = random.Range(-amplitude, amplitude);
            }
            return pose;
        }

        /// <summary>RandomPose の既定の対象（体幹、首、頭、肩、四肢）。</summary>
        public static readonly HumanBodyBones[] BodyBones =
        {
            HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };
    }

    /// <summary>シード固定の乱数（System.Random の薄い包み。UnityEngine.Random は使わない）。</summary>
    public sealed class TestRandom
    {
        private readonly System.Random m_Random;

        public TestRandom(int seed)
        {
            m_Random = new System.Random(seed);
        }

        /// <summary>[min, max) の一様乱数。</summary>
        public float Range(float min, float max) => min + (float)m_Random.NextDouble() * (max - min);

        /// <summary>[min, max) の整数。</summary>
        public int Range(int min, int max) => m_Random.Next(min, max);

        /// <summary>単位球面上の一様な点。</summary>
        public Vector3 OnUnitSphere()
        {
            while (true)
            {
                var v = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
                float len = PoseMath.Length(v);
                if (len > 1e-3f && len <= 1f) return v / len;
            }
        }

        /// <summary>単位球の内部の一様な点。</summary>
        public Vector3 InsideUnitSphere()
        {
            while (true)
            {
                var v = new Vector3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
                if (PoseMath.Length(v) <= 1f) return v;
            }
        }

        /// <summary>ランダムな回転（角度は maxDegrees 以下）。</summary>
        public Quaternion Rotation(float maxDegrees = 180f) =>
            PoseMath.AngleAxis(Range(0f, maxDegrees) * PoseMath.Deg2Rad, OnUnitSphere());
    }
}
