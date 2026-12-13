using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.IK.Contacts;
using Dennokoworks.DenAni.IK.Xpbd;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Editor.Features.Colliders
{
    /// <summary>
    /// 接触の設定のドキュメント拡張（P2-COL-01、02。typeId "contacts"。変更は SetExtensionCommand）。
    /// 床の高さはアバターのルートの位置からの高さ（m）。
    /// </summary>
    [Serializable]
    [DenAniTypeId(TypeIdValue)]
    public sealed class ContactSettingsExtension : IDocumentExtension
    {
        public const string TypeIdValue = "contacts";

        [SerializeField] public bool UseFloor = true;
        [SerializeField] public float FloorHeight;
        [SerializeField] public bool UseSceneColliders;
        [SerializeField] public int LayerMask = ~0;
        [SerializeField] public bool UseBodyCapsules;
        [SerializeField] public float Margin = 0.05f;

        public ContactSettingsExtension() { }

        public string TypeId => TypeIdValue;
        public int SchemaVersion => 1;

        public string ToJson() => JsonUtility.ToJson(this);

        public IDocumentExtension CloneDeep() => Clone();

        public ContactSettingsExtension Clone() => (ContactSettingsExtension)MemberwiseClone();
    }

    /// <summary>
    /// シーンの Collider を IK の接触として提供する（P2-COL-01。Edit Mode で動く）。Environment の粒子ごとに、半径 + Margin の球に重なる
    /// Collider を調べ、最も近い点（めり込んでいれば押し出しの方向と距離）から拘束を作る。アバター自身の Collider とトリガーは除く。
    /// <para>
    /// 解く前に <see cref="Prepare"/> を呼ぶ（Physics.SyncTransforms。Edit Mode では Transform の変更が物理に自動で反映されないため）。
    /// <see cref="Collect"/> はメモリを確保しない。めり込みの計算に非表示の球の Collider を 1 つ作るので、使い終わったら Dispose する。
    /// </para>
    /// </summary>
    public sealed class SceneColliderContactProvider : IContactProvider, IDisposable
    {
        private readonly Collider[] m_Hits;
        private readonly HashSet<Collider> m_Own = new HashSet<Collider>();
        private GameObject m_Avatar;
        private GameObject m_ProbeObject;
        private SphereCollider m_Probe;

        public SceneColliderContactProvider(GameObject avatarRoot = null, int maxHitsPerParticle = 16)
        {
            m_Avatar = avatarRoot;
            m_Hits = new Collider[Math.Max(1, maxHitsPerParticle)];
        }

        /// <summary>調べるレイヤー。</summary>
        public int LayerMask { get; set; } = ~0;
        /// <summary>粒子の半径にこれを足した範囲の Collider から拘束を作る（m）。</summary>
        public float Margin { get; set; } = 0.05f;
        /// <summary>拘束のコンプライアンス（0 で侵入不可）。</summary>
        public float Compliance { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>除外するアバター（この下の Collider は使わない）。</summary>
        public GameObject AvatarRoot
        {
            get => m_Avatar;
            set { m_Avatar = value; m_Own.Clear(); }
        }

        /// <summary>解く前に呼ぶ: Transform を物理に反映し、アバター自身の Collider の一覧を作る。</summary>
        public void Prepare()
        {
            Physics.SyncTransforms();
            m_Own.Clear();
            if (m_Avatar != null) foreach (var c in m_Avatar.GetComponentsInChildren<Collider>(true)) m_Own.Add(c);
            EnsureProbe();
        }

        public int Collect(ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> radii, ReadOnlySpan<ContactParticleFlags> flags, Span<ContactConstraint> output)
        {
            if (!Enabled) return 0;
            int count = 0;
            for (int i = 0; i < positions.Length && count < output.Length; i++)
            {
                if ((flags[i] & ContactParticleFlags.Environment) == 0) continue;
                var p = positions[i];
                float r = Math.Max(0f, radii[i]);
                int hits = Physics.OverlapSphereNonAlloc(p, r + Math.Max(0f, Margin), m_Hits, LayerMask, QueryTriggerInteraction.Ignore);
                for (int h = 0; h < hits && count < output.Length; h++)
                {
                    var col = m_Hits[h];
                    if (col == null || ReferenceEquals(col, m_Probe) || !col.enabled || col.isTrigger || m_Own.Contains(col)) continue;
                    if (TryMakeConstraint(col, p, r, out var normal, out var point))
                        output[count++] = new ContactConstraint(i, normal, point, r, Compliance);
                }
            }
            return count;
        }

        /// <summary>
        /// 1 つの Collider と球（中心 p、半径 r）の拘束（n·(x − point) − r ≥ 0）を求める。めり込んでいれば押し出す方向と距離から、
        /// そうでなければ最も近い点から作る。
        /// </summary>
        public bool TryMakeConstraint(Collider col, Vector3 p, float r, out Vector3 normal, out Vector3 point)
        {
            normal = Vector3.up;
            point = p;
            var t = col.transform;
            bool closestSupported = SupportsClosestPoint(col);
            if (closestSupported)
            {
                var q = Physics.ClosestPoint(p, col, t.position, t.rotation);
                var d = p - q;
                float dist = d.magnitude;
                if (dist > 1e-5f)
                {
                    normal = d / dist;
                    point = q;
                    return true;
                }
            }
            // 中心が Collider の中（または最も近い点が求められない形）: 球の Collider で押し出しを求める
            EnsureProbe();
            if (m_Probe == null) return false;
            m_Probe.radius = Math.Max(r, 1e-3f);
            if (!Physics.ComputePenetration(m_Probe, p, Quaternion.identity, col, t.position, t.rotation, out var dir, out var depth)) return false;
            if (dir.sqrMagnitude < 1e-12f) return false;
            normal = dir.normalized;
            // 押し出した後（p + n·depth）でちょうど n·(x − point) − r = 0 になる点
            point = p + normal * (depth - r);
            return true;
        }

        private static bool SupportsClosestPoint(Collider col) =>
            col is BoxCollider || col is SphereCollider || col is CapsuleCollider || (col is MeshCollider mc && mc.convex);

        private void EnsureProbe()
        {
            if (m_Probe != null) return;
            m_ProbeObject = new GameObject("DenAniContactProbe") { hideFlags = HideFlags.HideAndDontSave };
            m_ProbeObject.layer = 2; // Ignore Raycast
            m_Probe = m_ProbeObject.AddComponent<SphereCollider>();
            m_Probe.isTrigger = true;
            m_Probe.radius = 0.05f;
        }

        public void Dispose()
        {
            if (m_ProbeObject != null) Object.DestroyImmediate(m_ProbeObject);
            m_ProbeObject = null;
            m_Probe = null;
            m_Own.Clear();
        }
    }

    /// <summary>体のカプセルの表示用のデータ（SceneView のギズモ。UI が描く）。</summary>
    public readonly struct CapsuleGizmo
    {
        public CapsuleGizmo(Vector3 a, Vector3 b, float innerRadius, float outerRadius)
        {
            A = a;
            B = b;
            InnerRadius = innerRadius;
            OuterRadius = outerRadius;
        }

        public Vector3 A { get; }
        public Vector3 B { get; }
        public float InnerRadius { get; }
        public float OuterRadius { get; }
    }

    /// <summary>接触の設定をソルバーに反映する。</summary>
    public static class ContactSetup
    {
        /// <summary>
        /// 設定を XPBD のソルバーに反映する（床、体のカプセル、シーンの Collider）。シーンの Collider を使うなら提供者を作って登録し、返す
        /// （前の提供者は外して Dispose する）。使わなければ null。avatarRoot は床の基準とアバター自身の Collider の除外に使う。
        /// </summary>
        public static SceneColliderContactProvider Configure(XpbdBodySolver solver, ContactSettingsExtension settings, GameObject avatarRoot)
        {
            if (solver == null) throw new ArgumentNullException(nameof(solver));
            settings = settings ?? new ContactSettingsExtension();
            var s = solver.Settings.Clone();
            s.UseFloor = settings.UseFloor;
            s.FloorHeight = (avatarRoot != null ? avatarRoot.transform.position.y : 0f) + settings.FloorHeight;
            s.UseBodyCapsules = settings.UseBodyCapsules;
            solver.Settings = s;
            solver.Floor.Margin = Math.Max(0f, settings.Margin);

            for (int i = solver.ContactProviders.Count - 1; i >= 0; i--)
            {
                if (solver.ContactProviders[i] is SceneColliderContactProvider old)
                {
                    solver.ContactProviders.RemoveAt(i);
                    old.Dispose();
                }
            }
            if (!settings.UseSceneColliders) return null;
            var provider = new SceneColliderContactProvider(avatarRoot) { LayerMask = settings.LayerMask, Margin = Math.Max(0f, settings.Margin) };
            provider.Prepare();
            solver.ContactProviders.Add(provider);
            return provider;
        }

        /// <summary>ソルバーの体のカプセルの位置（最後の解の粒子の位置）を result に入れる。</summary>
        public static int GetCapsuleGizmos(XpbdBodySolver solver, List<CapsuleGizmo> result)
        {
            if (solver == null || result == null) return 0;
            int before = result.Count;
            var x = solver.Buffers?.X;
            if (x == null) return 0;
            foreach (var c in solver.BodyCapsules.Capsules)
            {
                if (c.A < 0 || c.B < 0 || c.A >= x.Length || c.B >= x.Length) continue;
                result.Add(new CapsuleGizmo(x[c.A], x[c.B], c.InnerRadius, c.OuterRadius));
            }
            return result.Count - before;
        }
    }
}
