using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Xpbd;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Contacts
{
    /// <summary>体のカプセル（2 つの粒子を結ぶ線分と、内側・外側の半径）。</summary>
    [Serializable]
    public struct BodyCapsule
    {
        /// <summary>端の粒子のインデックス。</summary>
        public int A;
        public int B;
        /// <summary>内側の半径（侵入不可）。</summary>
        public float InnerRadius;
        /// <summary>外側の半径（減衰の領域）。InnerRadius 以上。</summary>
        public float OuterRadius;

        public BodyCapsule(int a, int b, float innerRadius, float outerRadius)
        {
            A = a;
            B = b;
            InnerRadius = innerRadius;
            OuterRadius = Math.Max(innerRadius, outerRadius);
        }
    }

    /// <summary>
    /// 体のボーンから自動生成したカプセル（P2-COL-03）。手のめり込み対策に使う。
    /// カプセルは 2 重構造で、内側は侵入不可（コンプライアンス 0）、外側は <see cref="OuterCompliance"/> で柔らかく押し返す。
    /// カプセルの端は粒子の位置に追従する（問い合わせのたびに今の位置で計算する）。セッション内だけのデータで、シーンには何も追加しない。
    /// BodyQuery の印のある粒子（手、前腕）だけが対象で、カプセルの端の粒子自身は対象にしない。
    /// </summary>
    public sealed class BodyCapsules : IContactProvider
    {
        private readonly List<BodyCapsule> m_Capsules = new List<BodyCapsule>();

        /// <summary>カプセルの一覧。</summary>
        public List<BodyCapsule> Capsules => m_Capsules;

        /// <summary>外側の領域のコンプライアンス（大きいほど柔らかい。既定 0.01）。</summary>
        public float OuterCompliance { get; set; } = 0.01f;

        /// <summary>拘束を出し始める余裕（外側の半径からの距離。既定 0.02）。</summary>
        public float Margin { get; set; } = 0.02f;

        /// <summary>有効か。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 既定のカプセル（体幹、胸、腰回り、太もも）を作る。particleOf は Humanoid のボーンから粒子のインデックス（無ければ -1）を返す。
        /// 半径は身長 height に対する比で決め、radiusScale を掛ける。
        /// </summary>
        public static BodyCapsules CreateDefault(Func<HumanBodyBones, int> particleOf, float height, float radiusScale = 1f)
        {
            if (particleOf == null) throw new ArgumentNullException(nameof(particleOf));
            var caps = new BodyCapsules();
            float h = height * radiusScale;
            int hips = particleOf(HumanBodyBones.Hips);
            int spine = particleOf(HumanBodyBones.Spine);
            int chest = particleOf(HumanBodyBones.Chest);
            int upper = particleOf(HumanBodyBones.UpperChest);
            int neck = particleOf(HumanBodyBones.Neck);
            int head = particleOf(HumanBodyBones.Head);
            int top = upper >= 0 ? upper : chest >= 0 ? chest : spine;
            int neckOrHead = neck >= 0 ? neck : head;
            if (hips >= 0 && top >= 0) caps.m_Capsules.Add(new BodyCapsule(hips, top, 0.075f * h, 0.09f * h));
            if (top >= 0 && neckOrHead >= 0) caps.m_Capsules.Add(new BodyCapsule(top, neckOrHead, 0.065f * h, 0.08f * h));
            int lu = particleOf(HumanBodyBones.LeftUpperLeg), ru = particleOf(HumanBodyBones.RightUpperLeg);
            if (lu >= 0 && ru >= 0) caps.m_Capsules.Add(new BodyCapsule(lu, ru, 0.065f * h, 0.08f * h));
            int ll = particleOf(HumanBodyBones.LeftLowerLeg), rl = particleOf(HumanBodyBones.RightLowerLeg);
            if (lu >= 0 && ll >= 0) caps.m_Capsules.Add(new BodyCapsule(lu, ll, 0.045f * h, 0.055f * h));
            if (ru >= 0 && rl >= 0) caps.m_Capsules.Add(new BodyCapsule(ru, rl, 0.045f * h, 0.055f * h));
            return caps;
        }

        /// <summary>線分 ab 上で p に最も近い点。</summary>
        public static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float len2 = PoseMath.Dot(ab, ab);
            if (len2 < 1e-12f) return a;
            float t = PoseMath.Dot(p - a, ab) / len2;
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            return a + ab * t;
        }

        public int Collect(ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> radii, ReadOnlySpan<ContactParticleFlags> flags, Span<ContactConstraint> output)
        {
            if (!Enabled) return 0;
            int count = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                if ((flags[i] & ContactParticleFlags.BodyQuery) == 0) continue;
                Vector3 x = positions[i];
                float r = radii[i];
                for (int k = 0; k < m_Capsules.Count; k++)
                {
                    var cap = m_Capsules[k];
                    if (cap.A == i || cap.B == i || cap.A >= positions.Length || cap.B >= positions.Length) continue;
                    Vector3 q = ClosestPointOnSegment(positions[cap.A], positions[cap.B], x);
                    Vector3 d = x - q;
                    float dist = PoseMath.Length(d);
                    if (dist > cap.OuterRadius + r + Margin) continue;
                    Vector3 n;
                    if (dist > 1e-6f) n = d / dist;
                    else n = PoseMath.AnyPerpendicular(positions[cap.B] - positions[cap.A]);
                    if (count < output.Length) output[count++] = new ContactConstraint(i, n, q, cap.InnerRadius + r, 0f);
                    if (cap.OuterRadius > cap.InnerRadius && count < output.Length)
                        output[count++] = new ContactConstraint(i, n, q, cap.OuterRadius + r, OuterCompliance);
                }
            }
            return count;
        }
    }
}
