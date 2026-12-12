using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Mirror
{
    /// <summary>
    /// Generic の Transform の左右反転（ARCHITECTURE.md §8.4、P1-POSE-13）。
    /// <see cref="MirrorNameResolver"/> で左右のボーンを対応付け、アバタールートの YZ 平面で鏡映する。
    /// 対応が無いボーンは自分自身を鏡映する。
    /// 左右のボーンの座標系の違いは、バインドポーズから求めた補正回転 c で吸収する:
    /// ボーン B（相手 A、親 pB）のローカル値は q'_B = c_pB⁻¹ · M(q_A) · c_B、t'_B = c_pB⁻¹ · (−t_A.x, t_A.y, t_A.z)。
    /// ここで M(q) = (x, −y, −z, w)、c_B = M(Rb_A)⁻¹ · Rb_B（Rb はルート空間でのバインドポーズの回転）。
    /// この式は 2 回適用すると元に戻る（対合）。B の親が A の親の相手であることを前提にする（名前の規則で対応付けた階層では通常成り立つ）。
    /// スケールは相手の値をそのまま使う（補正回転で軸が入れ替わる非均一スケールは扱わない）。
    /// </summary>
    public sealed class GenericMirror
    {
        private readonly BoneTopology m_Topology;
        private readonly MirrorNameResolver m_Resolver;
        private readonly int[] m_Mirror;
        private readonly Quaternion[] m_Correction;

        public GenericMirror(BoneTopology topology, MirrorNameResolver resolver = null)
        {
            m_Topology = topology ?? throw new ArgumentNullException(nameof(topology));
            m_Resolver = resolver ?? new MirrorNameResolver();
            int n = topology.BoneCount;
            m_Mirror = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (i == 0) { m_Mirror[i] = 0; continue; }
                int m = topology.FindByPath(m_Resolver.GetMirrorPath(topology.GetPath(i)));
                m_Mirror[i] = m >= 0 ? m : i;
            }
            // 対応が片方向だけのとき（A→B だが B→C）は、自分自身に戻す
            for (int i = 0; i < n; i++)
            {
                if (m_Mirror[m_Mirror[i]] != i) m_Mirror[i] = i;
            }

            // ルート空間でのバインドポーズの回転
            var bindRoot = new Quaternion[n];
            bindRoot[0] = PoseMath.Identity;
            for (int i = 1; i < n; i++)
            {
                int p = topology.GetParent(i);
                // ルート自身の回転は含めない（ルート空間）
                Quaternion parentRot = p <= 0 ? PoseMath.Identity : bindRoot[p];
                bindRoot[i] = PoseMath.Normalize(PoseMath.Mul(parentRot, topology.GetBindLocalRotation(i)));
            }
            m_Correction = new Quaternion[n];
            m_Correction[0] = PoseMath.Identity;
            for (int i = 1; i < n; i++)
            {
                int a = m_Mirror[i];
                m_Correction[i] = PoseMath.Normalize(PoseMath.Mul(PoseMath.Inverse(HumanoidMirror.MirrorRotation(bindRoot[a])), bindRoot[i]));
            }
        }

        /// <summary>ボーンの構造。</summary>
        public BoneTopology Topology => m_Topology;

        /// <summary>名前の規則。</summary>
        public MirrorNameResolver Resolver => m_Resolver;

        /// <summary>左右の相手のボーン（無ければ自分自身）。</summary>
        public int GetMirrorBone(int bone) => m_Mirror[bone];

        /// <summary>ボーンの補正回転 c。</summary>
        public Quaternion GetCorrection(int bone) => m_Correction[bone];

        /// <summary>
        /// 相手のボーン source のローカル値から、destination（= GetMirrorBone(source)）のローカル値を求める。
        /// </summary>
        public void MirrorLocal(int source, Vector3 position, Quaternion rotation, Vector3 scale,
            out int destination, out Vector3 mirroredPosition, out Quaternion mirroredRotation, out Vector3 mirroredScale)
        {
            if (source <= 0) throw new ArgumentOutOfRangeException(nameof(source), "The root cannot be mirrored.");
            destination = m_Mirror[source];
            int parent = m_Topology.GetParent(destination);
            Quaternion cp = parent <= 0 ? PoseMath.Identity : m_Correction[parent];
            Quaternion cpInv = PoseMath.Inverse(cp);
            mirroredRotation = PoseMath.Normalize(PoseMath.Mul(cpInv, PoseMath.Mul(HumanoidMirror.MirrorRotation(rotation), m_Correction[destination])));
            mirroredPosition = PoseMath.Rotate(cpInv, HumanoidMirror.MirrorPosition(position));
            mirroredScale = scale;
        }

        /// <summary>
        /// 作業領域の姿勢を反転して destination に書く。includeHumanBones が false なら Humanoid のボーン（とルート）には触れない
        /// （Humanoid のボーンは Muscle のミラーで扱う）。source と destination は別の作業領域にすること。
        /// </summary>
        public void MirrorWorkspace(IPoseWorkspace source, IPoseWorkspace destination, bool includeHumanBones = false)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (ReferenceEquals(source, destination)) throw new ArgumentException("source and destination must differ.");
            for (int b = 1; b < m_Topology.BoneCount; b++)
            {
                if (!includeHumanBones && m_Topology.GetHumanBone(b) >= 0) continue;
                int a = m_Mirror[b];
                MirrorLocal(a, source.GetLocalPosition(a), source.GetLocalRotation(a), source.GetLocalScale(a), out _, out var p, out var q, out var s);
                destination.SetLocalPosition(b, p);
                destination.SetLocalRotation(b, q);
                destination.SetLocalScale(b, s);
            }
        }

        private struct Group
        {
            public int Bone;
            public bool Position, Quaternion, Euler, Scale;
            public string EulerPrefix;
            public Vector3 P, S, E;
            public Quaternion Q;
        }

        /// <summary>
        /// Transform のバインディングのチャンネル値を反転する。
        /// 値が一部の成分しか無いときは、current（今の姿勢）で補う。出力は相手のボーンのチャンネルで、
        /// 入力にあった種類（位置、クォータニオン、Euler、スケール）ごとに全成分を書く（鏡映で成分が混ざるため）。
        /// Euler は eulerReference（相手のボーンの今の Euler の値など）に最も近い表現を選ぶ。無ければ入力の Euler を鏡映した値に近づける。
        /// ルート（パスが空）と、構造に無いパスのチャンネルは出力しない。Transform 以外のバインディングも出力しない。
        /// </summary>
        public ChannelValues MirrorChannels(IReadOnlyChannelValues source, IPoseWorkspace current, IReadOnlyChannelValues eulerReference = null, ChannelValues destination = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (current == null) throw new ArgumentNullException(nameof(current));
            var dst = destination ?? new ChannelValues();
            var groups = new Dictionary<int, Group>();
            foreach (var kv in source)
            {
                if (!TransformProperty.TryParse(kv.Key, out var kind, out int comp, out string prefix)) continue;
                int bone = m_Topology.FindByPath(kv.Key.Binding.Path);
                if (bone <= 0) continue;
                if (!groups.TryGetValue(bone, out var g))
                {
                    g = new Group
                    {
                        Bone = bone,
                        P = current.GetLocalPosition(bone),
                        Q = current.GetLocalRotation(bone),
                        S = current.GetLocalScale(bone),
                    };
                    g.E = PoseMath.QuaternionToEuler(g.Q);
                }
                switch (kind)
                {
                    case TransformPropertyKind.Position:
                        g.Position = true;
                        g.P[comp] = kv.Value;
                        break;
                    case TransformPropertyKind.Quaternion:
                        g.Quaternion = true;
                        g.Q[comp] = kv.Value;
                        break;
                    case TransformPropertyKind.Euler:
                        g.Euler = true;
                        g.EulerPrefix = prefix;
                        g.E[comp] = kv.Value;
                        break;
                    case TransformPropertyKind.Scale:
                        g.Scale = true;
                        g.S[comp] = kv.Value;
                        break;
                }
                groups[bone] = g;
            }

            foreach (var g in groups.Values)
            {
                Quaternion q = g.Euler && !g.Quaternion ? PoseMath.EulerToQuaternion(g.E) : PoseMath.Normalize(g.Q);
                MirrorLocal(g.Bone, g.P, q, g.S, out int dstBone, out var p, out var mq, out var s);
                string path = m_Topology.GetPath(dstBone);
                if (g.Position)
                {
                    for (int c = 0; c < 3; c++) dst.Set(TransformProperty.Channel(path, TransformProperty.PositionPrefix, c), p[c]);
                }
                if (g.Quaternion)
                {
                    // 符号は入力のクォータニオンの鏡映（w を保つ側）にそろえる
                    mq = PoseMath.SameHemisphere(mq, HumanoidMirror.MirrorRotation(PoseMath.Normalize(g.Q)));
                    for (int c = 0; c < 4; c++) dst.Set(TransformProperty.Channel(path, TransformProperty.QuaternionPrefix, c), mq[c]);
                }
                if (g.Euler)
                {
                    Vector3 reference = new Vector3(g.E.x, -g.E.y, -g.E.z);
                    if (eulerReference != null)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            if (eulerReference.TryGetValue(TransformProperty.Channel(path, g.EulerPrefix, c), out float r)) reference[c] = r;
                        }
                    }
                    Vector3 e = PoseMath.QuaternionToEuler(mq, reference);
                    for (int c = 0; c < 3; c++) dst.Set(TransformProperty.Channel(path, g.EulerPrefix, c), e[c]);
                }
                if (g.Scale)
                {
                    for (int c = 0; c < 3; c++) dst.Set(TransformProperty.Channel(path, TransformProperty.ScalePrefix, c), s[c]);
                }
            }
            return dst;
        }
    }
}
