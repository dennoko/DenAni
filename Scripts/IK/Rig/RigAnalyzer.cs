using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Xpbd;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Rig
{
    /// <summary>RigAnalyzer の入力。</summary>
    public sealed class RigAnalyzerOptions
    {
        /// <summary>Muscle の可動域（null なら制限の情報を持たない。LookAt などは既定の角度を使う）。</summary>
        public MuscleLimits Limits;
        /// <summary>Twist 分配の設定。</summary>
        public TwistSettings Twist = TwistSettings.Default;
        /// <summary>Animator.humanScale（0 以下なら近似値を求める）。</summary>
        public float HumanScale;
        /// <summary>キャッシュのキー（RigDescriptor.CacheKey にそのまま入れる）。</summary>
        public int CacheKey;
    }

    /// <summary>
    /// アバターの自動解析（ARCHITECTURE.md §10.2、P1-IK-02）。手動でボーンを登録する手順は無い。
    /// 変換器の構造（Humanoid のボーンの割り当て）と、全 Muscle を 0 にした姿勢から、チェーン、セグメント長、
    /// 曲げ軸（<see cref="BendAxisDetector"/>）、頭と目の向き、スケールを求める。
    /// </summary>
    public static class RigAnalyzer
    {
        /// <summary>IK に必須のボーン（Unity の Humanoid の必須ボーンと同じ）。</summary>
        public static readonly IReadOnlyList<HumanBodyBones> RequiredBones = new[]
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        /// <summary>必須のボーンがそろっているか。</summary>
        public static bool Validate(BoneTopology topology, out string missing)
        {
            if (topology == null) throw new ArgumentNullException(nameof(topology));
            var list = new List<string>();
            foreach (var b in RequiredBones) if (!topology.HasHumanBone(b)) list.Add(b.ToString());
            missing = list.Count == 0 ? null : string.Join(", ", list);
            return list.Count == 0;
        }

        /// <summary>
        /// Avatar の humanDescription（可動域、Twist）を使って解析する。メインスレッドから呼ぶこと。
        /// humanScale は Animator.humanScale（0 以下なら近似値）。
        /// </summary>
        public static RigDescriptor Analyze(IHumanoidPoseConverter converter, Avatar avatar, float humanScale = 0f)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            var desc = avatar.humanDescription;
            var options = new RigAnalyzerOptions
            {
                Limits = MuscleLimits.FromHumanDescription(desc),
                Twist = TwistSettings.FromHumanDescription(desc),
                HumanScale = humanScale,
                CacheKey = ComputeCacheKey(avatar),
            };
            return Analyze(converter, options);
        }

        /// <summary>
        /// 解析する。referencePose を渡すと、そのボーン以外の値（Armature のスケールなど）とルートの配置を基準にする
        /// （null なら変換器の構造のバインドポーズ）。
        /// </summary>
        public static RigDescriptor Analyze(IHumanoidPoseConverter converter, RigAnalyzerOptions options = null, IPoseWorkspace referencePose = null)
        {
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            options ??= new RigAnalyzerOptions();
            var topo = converter.Topology;
            if (!Validate(topo, out string missing)) throw new ArgumentException("Required humanoid bones are missing: " + missing, nameof(converter));

            var ws = new ArrayPoseWorkspace(topo);
            if (referencePose != null) ws.CopyFrom(referencePose);
            var reference = converter.ToMuscles(ws);
            var zero = reference.Clone();
            Array.Clear(zero.Muscles, 0, zero.Muscles.Length);
            converter.MusclesToWorkspace(zero, ws);

            Quaternion rootRot = ws.GetWorldRotation(0);
            Vector3 forward = PoseMath.Rotate(rootRot, new Vector3(0f, 0f, 1f));
            Vector3 up = PoseMath.Rotate(rootRot, new Vector3(0f, 1f, 0f));

            var limbs = new LimbChain[Limbs.Count];
            var scratch = new ArrayPoseWorkspace(topo);
            for (int l = 0; l < Limbs.Count; l++)
            {
                var limb = (LimbId)l;
                int upper = topo.GetBoneIndex(Limbs.Upper(limb));
                int mid = topo.GetBoneIndex(Limbs.Mid(limb));
                int end = topo.GetBoneIndex(Limbs.End(limb));
                var chain = new LimbChain(limb, Math.Max(0, topo.GetParent(upper)), upper, mid, end)
                {
                    UpperLength = PoseMath.Length(ws.GetWorldPosition(mid) - ws.GetWorldPosition(upper)),
                    LowerLength = PoseMath.Length(ws.GetWorldPosition(end) - ws.GetWorldPosition(mid)),
                };
                BendAxisDetector.Detect(converter, zero, ws, scratch, chain, forward);
                limbs[l] = chain;
            }

            var rig = new RigDescriptor(topo, limbs)
            {
                Limits = options.Limits,
                Twist = options.Twist,
                CacheKey = options.CacheKey,
                DefaultStiffness = StiffnessPreset.CreateDefault(),
                Mass = new BodyMassModel(topo),
            };

            int head = topo.GetBoneIndex(HumanBodyBones.Head);
            Quaternion headRot = ws.GetWorldRotation(head);
            Quaternion headInv = PoseMath.Inverse(headRot);
            Vector3 headPos = ws.GetWorldPosition(head);
            rig.HeadForwardLocal = PoseMath.Normalize(PoseMath.Rotate(headInv, forward), new Vector3(0f, 0f, 1f));
            rig.HeadUpLocal = PoseMath.Normalize(PoseMath.Rotate(headInv, up), new Vector3(0f, 1f, 0f));
            int le = topo.GetBoneIndex(HumanBodyBones.LeftEye);
            int re = topo.GetBoneIndex(HumanBodyBones.RightEye);
            Vector3 origin = headPos;
            if (le >= 0 && re >= 0) origin = (ws.GetWorldPosition(le) + ws.GetWorldPosition(re)) * 0.5f;
            else if (le >= 0) origin = ws.GetWorldPosition(le);
            else if (re >= 0) origin = ws.GetWorldPosition(re);
            rig.LookOriginHeadLocal = PoseMath.Rotate(headInv, origin - headPos);
            rig.LeftEyeForwardLocal = le >= 0 ? PoseMath.Rotate(PoseMath.Inverse(ws.GetWorldRotation(le)), forward) : new Vector3(0f, 0f, 1f);
            rig.RightEyeForwardLocal = re >= 0 ? PoseMath.Rotate(PoseMath.Inverse(ws.GetWorldRotation(re)), forward) : new Vector3(0f, 0f, 1f);

            Vector3 rootPos = ws.GetWorldPosition(0);
            rig.RootScale = ws.GetWorldMatrix(0).AxisLengths;
            float hipsHeight = PoseMath.Dot(ws.GetWorldPosition(topo.GetBoneIndex(HumanBodyBones.Hips)) - rootPos, up);
            rig.HumanScale = options.HumanScale > 0f ? options.HumanScale : Math.Max(1e-4f, hipsHeight);
            float headHeight = PoseMath.Dot(headPos - rootPos, up);
            rig.Height = Math.Max(1e-3f, headHeight * 1.1f);

            var zeroPositions = new Vector3[topo.BoneCount];
            for (int i = 0; i < zeroPositions.Length; i++) zeroPositions[i] = ws.GetWorldPosition(i);
            rig.ZeroPoseWorldPositions = zeroPositions;
            return rig;
        }

        /// <summary>
        /// キャッシュのキー（Avatar の名前と humanDescription の内容のハッシュ。FNV-1a）。同じ内容なら同じ値になる。
        /// </summary>
        public static int ComputeCacheKey(Avatar avatar)
        {
            if (avatar == null) return 0;
            var desc = avatar.humanDescription;
            var sb = new StringBuilder();
            sb.Append(avatar.name).Append('|');
            if (desc.human != null)
                foreach (var h in desc.human) sb.Append(h.humanName).Append('=').Append(h.boneName).Append(';');
            if (desc.skeleton != null)
            {
                foreach (var s in desc.skeleton)
                {
                    sb.Append(s.name).Append(':')
                        .Append(Round(s.position.x)).Append(',').Append(Round(s.position.y)).Append(',').Append(Round(s.position.z)).Append(',')
                        .Append(Round(s.rotation.x)).Append(',').Append(Round(s.rotation.y)).Append(',').Append(Round(s.rotation.z)).Append(',').Append(Round(s.rotation.w)).Append(';');
                }
            }
            sb.Append(Round(desc.upperArmTwist)).Append(',').Append(Round(desc.lowerArmTwist)).Append(',')
                .Append(Round(desc.upperLegTwist)).Append(',').Append(Round(desc.lowerLegTwist));
            return Fnv1a(sb.ToString());
        }

        private static string Round(float v) => Math.Round(v, 5).ToString("R", CultureInfo.InvariantCulture);

        /// <summary>文字列の FNV-1a ハッシュ（決定的。string.GetHashCode は実行ごとに変わりうるので使わない）。</summary>
        public static int Fnv1a(string text)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in text)
                {
                    h ^= c;
                    h *= 16777619;
                }
                return (int)h;
            }
        }
    }
}
