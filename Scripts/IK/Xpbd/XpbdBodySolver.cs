using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Contacts;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Xpbd
{
    /// <summary>
    /// XPBD による位置拘束のフルボディ IK（ARCHITECTURE.md §10.6、P2-FBIK-01〜08）。純 C# で、Burst / Mathematics に依存しない。
    /// 粒子は体幹・首・頭・四肢の Humanoid のボーン（指、目、顎は除く）。拘束は、ボーン長と剛体の部分（骨盤、胸郭）の距離、
    /// 関節の曲がりにくさ（回転の剛性）、姿勢保持（位置の剛性）、エフェクタ、曲げ方向、円錐制限、接触。
    /// 解いた位置から回転を再構成し（<see cref="RotationReconstructor"/>）、有効な手足を Two-Bone IK でスナップする。
    /// 反復中はアロケーションをしない（バッファは作成時に確保する）。§10.4 の補正ループは <see cref="Bake.IkBaker"/> で通す。
    /// </summary>
    public sealed class XpbdBodySolver : IPoseSolver
    {
        private static readonly HumanBodyBones[] s_ParticleBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };

        private readonly RigDescriptor m_Rig;
        /// <summary>Chest エフェクタが指すボーンの作業領域の番号（回転の目標を当てる。無ければ -1）。</summary>
        private readonly int m_ChestBone;
        private readonly int m_Count;
        private readonly int[] m_Bone;
        private readonly HumanBodyBones[] m_Human;
        private readonly int[] m_ParticleOf = new int[BoneTopology.HumanBoneCount];
        private readonly int[] m_Parent;
        private readonly int[] m_PrimaryChild;
        private readonly int[] m_TopologyParent;
        private readonly float[] m_BaseW;
        private readonly Quaternion[] m_Rot0;
        private readonly Quaternion[] m_ParentRot0;
        private readonly XpbdBuffers m_Buffers;
        private readonly int m_HipsP, m_SpineP, m_TopP, m_UpP, m_LatLeftP, m_LatRightP, m_LegLeftP, m_LegRightP;
        private readonly int[] m_SpineChain;
        private readonly List<IContactProvider> m_Providers = new List<IContactProvider>();
        private readonly FloorPlane m_Floor = new FloorPlane();
        private readonly BodyCapsules m_Capsules;
        private StiffnessPreset m_Stiffness;
        private XpbdSettings m_Settings;

        public XpbdBodySolver(RigDescriptor rig, XpbdSettings settings = null, StiffnessPreset stiffness = null)
        {
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
            m_Settings = settings ?? new XpbdSettings();
            m_Stiffness = stiffness ?? rig.DefaultStiffness ?? StiffnessPreset.CreateDefault();
            var topo = rig.Topology;

            var present = new List<HumanBodyBones>();
            foreach (var h in s_ParticleBones) if (topo.HasHumanBone(h)) present.Add(h);
            present.Sort((a, b) => topo.GetBoneIndex(a).CompareTo(topo.GetBoneIndex(b)));
            m_Count = present.Count;
            if (m_Count < 2) throw new ArgumentException("The rig has too few body bones for XPBD.", nameof(rig));
            m_Bone = new int[m_Count];
            m_Human = new HumanBodyBones[m_Count];
            m_Parent = new int[m_Count];
            m_PrimaryChild = new int[m_Count];
            m_TopologyParent = new int[m_Count];
            m_BaseW = new float[m_Count];
            m_Rot0 = new Quaternion[m_Count];
            m_ParentRot0 = new Quaternion[m_Count];
            for (int h = 0; h < m_ParticleOf.Length; h++) m_ParticleOf[h] = -1;
            for (int p = 0; p < m_Count; p++)
            {
                m_Human[p] = present[p];
                m_Bone[p] = topo.GetBoneIndex(present[p]);
                m_ParticleOf[(int)present[p]] = p;
                m_TopologyParent[p] = Math.Max(0, topo.GetParent(m_Bone[p]));
            }
            for (int p = 0; p < m_Count; p++)
            {
                m_Parent[p] = -1;
                for (int a = topo.GetParent(m_Bone[p]); a >= 0; a = topo.GetParent(a))
                {
                    int h = topo.GetHumanBone(a);
                    if (h >= 0 && m_ParticleOf[h] >= 0) { m_Parent[p] = m_ParticleOf[h]; break; }
                }
            }
            for (int p = 0; p < m_Count; p++)
            {
                m_PrimaryChild[p] = -1;
                int childCount = 0, single = -1;
                for (int c = 0; c < m_Count; c++)
                {
                    if (m_Parent[c] != p) continue;
                    childCount++;
                    single = c;
                    if (IsSpineChain(m_Human[c])) m_PrimaryChild[p] = c;
                }
                if (m_PrimaryChild[p] < 0 && childCount == 1) m_PrimaryChild[p] = single;
            }

            m_ChestBone = IkRequest.BoneIndexOf(rig, IkEffector.Chest);
            m_HipsP = P(HumanBodyBones.Hips);
            m_SpineP = P(HumanBodyBones.Spine);
            m_LegLeftP = P(HumanBodyBones.LeftUpperLeg);
            m_LegRightP = P(HumanBodyBones.RightUpperLeg);
            int topBone = rig.TopTorso;
            m_TopP = topBone >= 0 ? P((HumanBodyBones)topo.GetHumanBone(topBone)) : -1;
            m_UpP = m_TopP >= 0 ? m_PrimaryChild[m_TopP] : -1;
            int ls = P(HumanBodyBones.LeftShoulder), rs = P(HumanBodyBones.RightShoulder);
            if (ls >= 0 && rs >= 0 && m_Parent[ls] == m_TopP && m_Parent[rs] == m_TopP) { m_LatLeftP = ls; m_LatRightP = rs; }
            else
            {
                int la = P(HumanBodyBones.LeftUpperArm), ra = P(HumanBodyBones.RightUpperArm);
                if (la >= 0 && ra >= 0 && m_Parent[la] == m_TopP && m_Parent[ra] == m_TopP) { m_LatLeftP = la; m_LatRightP = ra; }
                else { m_LatLeftP = -1; m_LatRightP = -1; }
            }

            var chain = new List<int>();
            for (int p = m_HipsP; p >= 0; p = m_PrimaryChild[p])
            {
                chain.Add(p);
                if (!IsSpineChain(m_Human[p]) && m_Human[p] != HumanBodyBones.Hips) break;
            }
            m_SpineChain = chain.ToArray();

            // 質量 → 逆質量
            var mass = rig.Mass ?? new BodyMassModel(topo);
            float sum = 0f;
            for (int p = 0; p < m_Count; p++) sum += Math.Max(0.002f, mass.GetMass(m_Human[p]));
            float avg = sum / m_Count;
            for (int p = 0; p < m_Count; p++)
            {
                float m = Math.Max(0.002f, mass.GetMass(m_Human[p]));
                m_BaseW[p] = Math.Max(0.25f, Math.Min(4f, avg / m));
            }

            int contactCapacity = m_Count * 4 + 64;
            m_Buffers = new XpbdBuffers(m_Count, m_Count * 4 + 32, IkRequest.EffectorCount, m_Count, Limbs.Count, m_Count + 8, contactCapacity);

            // 接触の半径と印
            float height = rig.Height > 0f ? rig.Height : 1.6f;
            float rootY = rig.GetZeroPosePosition(0).y;
            for (int p = 0; p < m_Count; p++)
            {
                var h = m_Human[p];
                float r = 0f;
                var f = ContactParticleFlags.None;
                switch (h)
                {
                    case HumanBodyBones.Hips: r = 0.07f * height; f = ContactParticleFlags.Environment; break;
                    case HumanBodyBones.Head: r = 0.06f * height; f = ContactParticleFlags.Environment; break;
                    case HumanBodyBones.LeftLowerLeg:
                    case HumanBodyBones.RightLowerLeg: r = 0.035f * height; f = ContactParticleFlags.Environment; break;
                    case HumanBodyBones.LeftFoot:
                    case HumanBodyBones.RightFoot:
                    case HumanBodyBones.LeftToes:
                    case HumanBodyBones.RightToes:
                        r = Math.Max(0.005f * height, Math.Min(0.1f * height, rig.GetZeroPosePosition(m_Bone[p]).y - rootY));
                        f = ContactParticleFlags.Environment;
                        break;
                    case HumanBodyBones.LeftLowerArm:
                    case HumanBodyBones.RightLowerArm: r = 0.025f * height; f = ContactParticleFlags.Environment | ContactParticleFlags.BodyQuery; break;
                    case HumanBodyBones.LeftHand:
                    case HumanBodyBones.RightHand: r = 0.02f * height; f = ContactParticleFlags.Environment | ContactParticleFlags.BodyQuery; break;
                }
                m_Buffers.Radius[p] = r;
                m_Buffers.Flags[p] = f;
            }
            m_Capsules = BodyCapsules.CreateDefault(GetParticle, height, 1f);
        }

        private int P(HumanBodyBones h) => m_ParticleOf[(int)h];

        private static bool IsSpineChain(HumanBodyBones h) =>
            h == HumanBodyBones.Spine || h == HumanBodyBones.Chest || h == HumanBodyBones.UpperChest || h == HumanBodyBones.Neck || h == HumanBodyBones.Head;

        /// <summary>RigDescriptor。</summary>
        public RigDescriptor Rig => m_Rig;

        /// <summary>設定（差し替えると次の解から使う）。</summary>
        public XpbdSettings Settings
        {
            get => m_Settings;
            set => m_Settings = value ?? new XpbdSettings();
        }

        /// <summary>剛性のプリセット（差し替えると次の解から使う）。</summary>
        public StiffnessPreset Stiffness
        {
            get => m_Stiffness;
            set => m_Stiffness = value ?? StiffnessPreset.CreateDefault();
        }

        /// <summary>Two-Bone のスナップの解き直しの最大回数（<see cref="TwoBoneSolver.MaxRefineIterations"/> と同じ既定値）。</summary>
        private const int SnapRefineIterations = 12;

        /// <summary>0 より大きければ、設定の反復回数の代わりに使う（ドラッグ中の自動調整用）。</summary>
        public int IterationsOverride { get; set; }

        /// <summary>追加の接触の提供者（シーンの Collider など）。</summary>
        public List<IContactProvider> ContactProviders => m_Providers;

        /// <summary>床平面（UseFloor のときに使う）。</summary>
        public FloorPlane Floor => m_Floor;

        /// <summary>体のカプセル（UseBodyCapsules のときに使う。半径はここで調整できる）。</summary>
        public BodyCapsules BodyCapsules => m_Capsules;

        /// <summary>粒子の数。</summary>
        public int ParticleCount => m_Count;

        /// <summary>バッファ（診断とテスト用）。</summary>
        public XpbdBuffers Buffers => m_Buffers;

        /// <summary>Humanoid のボーンの粒子のインデックス（無ければ -1）。</summary>
        public int GetParticle(HumanBodyBones bone) => (int)bone >= 0 && (int)bone < m_ParticleOf.Length ? m_ParticleOf[(int)bone] : -1;

        /// <summary>粒子のボーン（BoneTopology のインデックス）。</summary>
        public int GetParticleBone(int particle) => m_Bone[particle];

        /// <summary>直前の解の反復回数。</summary>
        public int LastIterations { get; private set; }

        /// <summary>直前の解の所要時間（ミリ秒）。</summary>
        public double LastSolveMilliseconds { get; private set; }

        public void MarkAffectedBones(IkRequest request, bool[] mask)
        {
            for (int p = 0; p < m_Count; p++)
            {
                if (!m_Stiffness.IsExcluded(m_Human[p])) mask[(int)m_Human[p]] = true;
            }
        }

        public bool AffectsRoot(IkRequest request) => m_HipsP >= 0 && !m_Stiffness.IsExcluded(HumanBodyBones.Hips);

        public void Solve(IPoseWorkspace workspace, IkRequest request)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (workspace.BoneCount != m_Rig.Topology.BoneCount) throw new ArgumentException("The workspace does not match the rig topology.", nameof(workspace));
            long start = Stopwatch.GetTimestamp();
            var s = m_Settings;
            var b = m_Buffers;

            // 1. 今の姿勢を取り込む
            for (int p = 0; p < m_Count; p++)
            {
                b.X0[p] = workspace.GetWorldPosition(m_Bone[p]);
                m_Rot0[p] = workspace.GetWorldRotation(m_Bone[p]);
                m_ParentRot0[p] = workspace.GetWorldRotation(m_TopologyParent[p]);
                b.W[p] = m_BaseW[p];
            }
            for (int p = 0; p < m_Count; p++)
            {
                if (!m_Stiffness.IsExcluded(m_Human[p])) continue;
                // 除外したボーンと、その子の関節は動かさない（P2-FBIK-07）
                b.W[p] = 0f;
                for (int c = 0; c < m_Count; c++) if (m_Parent[c] == p) b.W[c] = 0f;
            }

            // 2. ルート先行
            if (m_HipsP >= 0 && b.W[m_HipsP] > 0f && !request.IsActive(IkEffector.Hips) && s.RootLead > 0f)
            {
                Vector3 lead = Vector3.zero;
                for (int l = 0; l < Limbs.Count; l++)
                {
                    var limb = (LimbId)l;
                    ref var g = ref request[IkRequest.EndEffectorOf(limb)];
                    if (!g.Active || g.PositionWeight <= 0f) continue;
                    int up = P(Limbs.Upper(limb)), mid = P(Limbs.Mid(limb)), end = P(Limbs.End(limb));
                    if (up < 0 || mid < 0 || end < 0) continue;
                    float reach = (PoseMath.Length(b.X0[mid] - b.X0[up]) + PoseMath.Length(b.X0[end] - b.X0[mid])) * 0.98f;
                    Vector3 v = g.Position - b.X0[up];
                    float len = PoseMath.Length(v);
                    if (len > reach && len > 1e-6f) lead += v * ((len - reach) / len);
                }
                lead *= s.RootLead;
                if (PoseMath.Length(lead) > 0f)
                {
                    for (int p = 0; p < m_Count; p++) if (b.W[p] > 0f) b.X0[p] += lead;
                }
            }
            Array.Copy(b.X0, b.X, m_Count);

            // 3. 拘束を作る
            BuildDistances(b, s);
            BuildHolds(b, s);
            BuildEffectors(b, s, request);
            BuildHinges(b, s, workspace);
            BuildCones(b, s);
            b.ResetLambdas();
            CollectContacts(b, s);

            int iterations = IterationsOverride > 0 ? IterationsOverride : Math.Max(1, s.Iterations);
            int refresh = Math.Max(1, s.ContactRefreshInterval);
            var x = b.Positions;
            var w = b.InverseMasses;
            for (int it = 0; it < iterations; it++)
            {
                XpbdKernels.SolvePoint(x, w, new ReadOnlySpan<PointConstraint>(b.Holds, 0, b.HoldCount), new Span<float>(b.HoldLambda, 0, b.HoldCount));
                XpbdKernels.SolveDistance(x, w, new ReadOnlySpan<DistanceConstraint>(b.Distances, 0, b.DistanceCount), new Span<float>(b.DistanceLambda, 0, b.DistanceCount));
                XpbdKernels.SolveHinge(x, w, new ReadOnlySpan<HingeConstraint>(b.Hinges, 0, b.HingeCount));
                XpbdKernels.SolveCone(x, w, new ReadOnlySpan<ConeConstraint>(b.Cones, 0, b.ConeCount), new Span<float>(b.ConeLambda, 0, b.ConeCount));
                XpbdKernels.SolvePoint(x, w, new ReadOnlySpan<PointConstraint>(b.Effectors, 0, b.EffectorCount), new Span<float>(b.EffectorLambda, 0, b.EffectorCount));
                XpbdKernels.SolveContact(x, w, new ReadOnlySpan<ContactConstraint>(b.Contacts, 0, b.ContactCount), new Span<float>(b.ContactLambda, 0, b.ContactCount));
                if ((it + 1) % refresh == 0 && it + 1 < iterations) CollectContacts(b, s);
            }
            // 最後に剛な拘束と接触をもう一度満たす
            XpbdKernels.SolveDistance(x, w, new ReadOnlySpan<DistanceConstraint>(b.Distances, 0, b.DistanceCount), new Span<float>(b.DistanceLambda, 0, b.DistanceCount));
            XpbdKernels.SolveContact(x, w, new ReadOnlySpan<ContactConstraint>(b.Contacts, 0, b.ContactCount), new Span<float>(b.ContactLambda, 0, b.ContactCount));

            // 4. 回転の再構成
            Reconstruct(workspace, request);

            // 5. 有効な手足のスナップ
            if (s.TwoBoneSnap)
            {
                for (int l = 0; l < Limbs.Count; l++)
                {
                    var limb = (LimbId)l;
                    int end = P(Limbs.End(limb));
                    if (end < 0 || b.W[end] <= 0f) continue;
                    LimbSolveTarget target;
                    if (request.IsActive(IkRequest.EndEffectorOf(limb)))
                    {
                        target = TwoBoneSolver.BuildTarget(request, limb, m_Rig);
                    }
                    else
                    {
                        // 目標の無い手足でも、末端が剛な接触（床など）に触れていれば粒子の位置へ合わせる。
                        // 粒子の段階の残差（反復が少ないとき数 cm）で、回転だけの再構成の末端が床へ入るのを防ぐ
                        if (!IsTouchingRigidContact(end)) continue;
                        target = LimbSolveTarget.At(b.X[end]);
                    }
                    target.Mode = SwivelMode.KeepCurrent;
                    target.HasPole = false;
                    target.Position = ProjectOutOfContacts(end, target.Position);
                    var chain = m_Rig.GetLimb(limb);
                    // 末端の向きは再構成の結果（接触を満たした粒子から決めたもの）を保つ。
                    // 保たないと、末端が中間のボーンの回転を受け継ぎ、つま先などが床へ入る
                    Quaternion endRotation = workspace.GetWorldRotation(chain.EndIndex);
                    TwoBoneSolver.SolveLimb(workspace, chain, target, 0.9999f, SnapRefineIterations, 1e-5f);
                    if (!target.UseRotation || target.RotationWeight <= 0f) workspace.SetWorldRotation(chain.EndIndex, endRotation);
                }
            }

            LastIterations = iterations;
            LastSolveMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        }

        private void AddDistance(XpbdBuffers b, int i, int j, float compliance)
        {
            if (i < 0 || j < 0 || i == j) return;
            for (int k = 0; k < b.DistanceCount; k++)
            {
                var d = b.Distances[k];
                if ((d.A == i && d.B == j) || (d.A == j && d.B == i)) return;
            }
            b.AddDistance(new DistanceConstraint(i, j, PoseMath.Length(b.X0[i] - b.X0[j]), compliance));
        }

        private void BuildDistances(XpbdBuffers b, XpbdSettings s)
        {
            b.DistanceCount = 0;
            // ボーン長
            for (int p = 0; p < m_Count; p++) if (m_Parent[p] >= 0) AddDistance(b, m_Parent[p], p, 0f);
            // 骨盤（Hips に固定された関節）と胸郭（体幹の最上位に固定された関節）は剛体
            AddRigidGroup(b, m_HipsP);
            AddRigidGroup(b, m_TopP);
            // 関節の曲がりにくさ（回転の剛性）: 祖父母 → 孫の距離
            for (int p = 0; p < m_Count; p++)
            {
                int pp = m_Parent[p];
                if (pp < 0) continue;
                int ppp = m_Parent[pp];
                if (ppp < 0) continue;
                float a = s.ComplianceFromStiffness(m_Stiffness.GetRotation(m_Human[pp]));
                if (a < 0f) continue;
                AddDistance(b, ppp, p, a);
            }
        }

        private void AddRigidGroup(XpbdBuffers b, int owner)
        {
            if (owner < 0) return;
            // owner と、その子の粒子（owner の回転だけで位置が決まる関節）をすべて互いに結ぶ
            for (int c1 = 0; c1 < m_Count; c1++)
            {
                if (m_Parent[c1] != owner) continue;
                AddDistance(b, owner, c1, 0f);
                for (int c2 = c1 + 1; c2 < m_Count; c2++)
                {
                    if (m_Parent[c2] != owner) continue;
                    AddDistance(b, c1, c2, 0f);
                }
            }
        }

        private void BuildHolds(XpbdBuffers b, XpbdSettings s)
        {
            b.HoldCount = 0;
            for (int p = 0; p < m_Count; p++)
            {
                if (b.W[p] <= 0f) continue;
                float a = s.ComplianceFromStiffness(m_Stiffness.GetPosition(m_Human[p]));
                if (a < 0f) continue;
                b.Holds[b.HoldCount++] = new PointConstraint(p, b.X0[p], a);
            }
        }

        private void BuildEffectors(XpbdBuffers b, XpbdSettings s, IkRequest request)
        {
            b.EffectorCount = 0;
            for (int e = 0; e < IkRequest.EffectorCount; e++)
            {
                var eff = (IkEffector)e;
                ref var g = ref request[eff];
                if (!g.Active || g.PositionWeight <= 0f) continue;
                int bone = IkRequest.BoneIndexOf(m_Rig, eff);
                if (bone < 0) continue;
                int h = m_Rig.Topology.GetHumanBone(bone);
                int p = h >= 0 ? m_ParticleOf[h] : -1;
                if (p < 0) continue;
                bool pole = eff >= IkEffector.LeftElbow;
                float weight = Math.Min(1f, g.PositionWeight);
                float a = (pole ? s.PoleCompliance : s.EffectorCompliance) + (1f - weight) / weight * s.StiffnessCompliance;
                b.Effectors[b.EffectorCount++] = new PointConstraint(p, g.Position, a);
            }
        }

        private void BuildHinges(XpbdBuffers b, XpbdSettings s, IPoseWorkspace ws)
        {
            b.HingeCount = 0;
            for (int l = 0; l < Limbs.Count; l++)
            {
                var limb = (LimbId)l;
                int up = P(Limbs.Upper(limb)), mid = P(Limbs.Mid(limb)), end = P(Limbs.End(limb));
                if (up < 0 || mid < 0 || end < 0) continue;
                var chain = m_Rig.GetLimb(limb);
                Vector3 a = b.X0[up], m = b.X0[mid], c = b.X0[end];
                Vector3 line = PoseMath.Normalize(c - a, Vector3.zero);
                Vector3 offset = PoseMath.RejectFrom(m - a, line);
                float l1 = PoseMath.Length(m - a);
                Vector3 pole;
                if (PoseMath.Length(offset) > 0.05f * l1)
                {
                    pole = PoseMath.Normalize(offset);
                    // 過伸展（曲げる向きと逆に反っている）なら、同じ平面の曲げる側を曲げ方向にする
                    Vector3 hinge = PoseMath.Rotate(ws.GetWorldRotation(chain.UpperIndex), chain.BendNormalUpperLocal);
                    if (PoseMath.Dot(PoseMath.Cross(m - a, c - m), hinge) < 0f) pole = -pole;
                }
                else pole = PoseMath.Rotate(ws.GetWorldRotation(chain.ParentIndex), chain.PoleParentLocal);
                b.Hinges[b.HingeCount++] = new HingeConstraint { Root = up, Mid = mid, End = end, Pole = pole, Margin = s.HingeMargin };
            }
        }

        private void BuildCones(XpbdBuffers b, XpbdSettings s)
        {
            b.ConeCount = 0;
            for (int i = 0; i + 2 < m_SpineChain.Length; i++)
                AddCone(b, m_SpineChain[i], m_SpineChain[i + 1], m_SpineChain[i + 2], s.SpineConeDegrees, true, s.ConeCompliance);
            for (int l = 0; l < Limbs.Count; l++)
            {
                var limb = (LimbId)l;
                int up = P(Limbs.Upper(limb)), mid = P(Limbs.Mid(limb)), end = P(Limbs.End(limb));
                if (up < 0 || mid < 0 || end < 0) continue;
                AddCone(b, up, mid, end, s.LimbConeDegrees, false, s.ConeCompliance);
            }
        }

        private void AddCone(XpbdBuffers b, int a, int m, int c, float degrees, bool relativeToZeroPose, float compliance)
        {
            if (b.ConeCount >= b.Cones.Length) return;
            float rest = 0f;
            if (relativeToZeroPose)
            {
                Vector3 pa = m_Rig.GetZeroPosePosition(m_Bone[a]), pm = m_Rig.GetZeroPosePosition(m_Bone[m]), pc = m_Rig.GetZeroPosePosition(m_Bone[c]);
                rest = PoseMath.AngleBetween(pm - pa, pc - pm) * PoseMath.Rad2Deg;
            }
            float max = Math.Min(179f, rest + degrees);
            b.Cones[b.ConeCount++] = new ConeConstraint { A = a, B = m, C = c, CosMax = (float)Math.Cos(max * PoseMath.Deg2Rad), Compliance = compliance };
        }

        private void CollectContacts(XpbdBuffers b, XpbdSettings s)
        {
            int count = 0;
            var pos = new ReadOnlySpan<Vector3>(b.X, 0, m_Count);
            var radii = new ReadOnlySpan<float>(b.Radius, 0, m_Count);
            var flags = new ReadOnlySpan<ContactParticleFlags>(b.Flags, 0, m_Count);
            if (s.UseFloor)
            {
                m_Floor.Height = s.FloorHeight;
                count += m_Floor.Collect(pos, radii, flags, new Span<ContactConstraint>(b.Contacts, count, b.Contacts.Length - count));
            }
            if (s.UseBodyCapsules)
            {
                m_Capsules.OuterCompliance = s.CapsuleOuterCompliance;
                count += m_Capsules.Collect(pos, radii, flags, new Span<ContactConstraint>(b.Contacts, count, b.Contacts.Length - count));
            }
            for (int i = 0; i < m_Providers.Count; i++)
            {
                var provider = m_Providers[i];
                if (provider == null) continue;
                count += provider.Collect(pos, radii, flags, new Span<ContactConstraint>(b.Contacts, count, b.Contacts.Length - count));
            }
            b.ContactCount = Math.Min(count, b.Contacts.Length);
            Array.Clear(b.ContactLambda, 0, b.ContactLambda.Length);
        }

        private bool IsTouchingRigidContact(int particle)
        {
            var b = m_Buffers;
            float slack = 1e-3f * Math.Max(0.1f, m_Rig.Height);
            for (int i = 0; i < b.ContactCount; i++)
            {
                var c = b.Contacts[i];
                if (c.Particle != particle || c.Compliance > 0f) continue;
                if (PoseMath.Dot(c.Normal, b.X[particle] - c.Point) - c.Radius <= slack) return true;
            }
            return false;
        }

        private Vector3 ProjectOutOfContacts(int particle, Vector3 target)
        {
            var b = m_Buffers;
            for (int i = 0; i < b.ContactCount; i++)
            {
                var c = b.Contacts[i];
                if (c.Particle != particle || c.Compliance > 0f) continue;
                float v = PoseMath.Dot(c.Normal, target - c.Point) - c.Radius;
                if (v < 0f) target -= c.Normal * v;
            }
            return target;
        }

        private void Reconstruct(IPoseWorkspace ws, IkRequest request)
        {
            var b = m_Buffers;
            for (int p = 0; p < m_Count; p++)
            {
                int bone = m_Bone[p];
                var h = m_Human[p];
                if (m_Stiffness.IsExcluded(h))
                {
                    if (p == m_HipsP) ws.SetWorldPosition(bone, b.X0[p]);
                    ws.SetWorldRotation(bone, m_Rot0[p]);
                    continue;
                }
                Quaternion parentNew = ws.GetWorldRotation(m_TopologyParent[p]);
                Quaternion rot;
                if (p == m_HipsP)
                {
                    if (m_SpineP >= 0 && m_LegLeftP >= 0 && m_LegRightP >= 0)
                    {
                        rot = RotationReconstructor.TwoAxis(m_Rot0[p],
                            b.X0[m_SpineP] - b.X0[p], b.X0[m_LegRightP] - b.X0[m_LegLeftP],
                            b.X[m_SpineP] - b.X[p], b.X[m_LegRightP] - b.X[m_LegLeftP]);
                    }
                    else rot = SwingOrCarry(p, parentNew);
                    ws.SetWorldPosition(bone, b.X[p]);
                }
                else if (p == m_TopP && m_UpP >= 0 && m_LatLeftP >= 0)
                {
                    rot = RotationReconstructor.TwoAxis(m_Rot0[p],
                        b.X0[m_UpP] - b.X0[p], b.X0[m_LatRightP] - b.X0[m_LatLeftP],
                        b.X[m_UpP] - b.X[p], b.X[m_LatRightP] - b.X[m_LatLeftP]);
                }
                else rot = SwingOrCarry(p, parentNew);

                bool hasRotationEffector = TryGetRotationEffector(h, out var eff);
                if (!hasRotationEffector && m_ChestBone >= 0 && bone == m_ChestBone)
                {
                    eff = IkEffector.Chest;
                    hasRotationEffector = true;
                }
                if (hasRotationEffector)
                {
                    ref var g = ref request[eff];
                    if (g.Active && g.UseRotation && g.RotationWeight > 0f)
                        rot = PoseMath.Slerp(rot, g.Rotation, Math.Min(1f, g.RotationWeight));
                }
                ws.SetWorldRotation(bone, rot);
            }
        }

        private Quaternion SwingOrCarry(int p, Quaternion parentNew)
        {
            var b = m_Buffers;
            int c = m_PrimaryChild[p];
            if (c >= 0)
                return RotationReconstructor.Swing(parentNew, m_ParentRot0[p], m_Rot0[p], b.X0[c] - b.X0[p], b.X[c] - b.X[p]);
            return RotationReconstructor.Carry(parentNew, m_ParentRot0[p], m_Rot0[p]);
        }

        private static bool TryGetRotationEffector(HumanBodyBones h, out IkEffector effector)
        {
            switch (h)
            {
                case HumanBodyBones.LeftHand: effector = IkEffector.LeftHand; return true;
                case HumanBodyBones.RightHand: effector = IkEffector.RightHand; return true;
                case HumanBodyBones.LeftFoot: effector = IkEffector.LeftFoot; return true;
                case HumanBodyBones.RightFoot: effector = IkEffector.RightFoot; return true;
                case HumanBodyBones.Hips: effector = IkEffector.Hips; return true;
                case HumanBodyBones.Head: effector = IkEffector.Head; return true;
                default: effector = default; return false;
            }
        }
    }
}
