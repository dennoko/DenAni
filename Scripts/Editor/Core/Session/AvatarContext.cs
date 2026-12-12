using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Model.Serialization;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>
    /// セッションのアバターの情報（ARCHITECTURE.md §4.1）。変更できるのはセッションの開始と再開のときだけ。
    /// <list type="bullet">
    /// <item>同定: シーン上の参照と GlobalObjectId（参照が切れたら GlobalObjectId で探し直す）</item>
    /// <item>初期値スナップショット（P1-SES-09）とスケール（ルートの localScale / lossyScale、humanScale）</item>
    /// <item>付随サービス（<see cref="IAvatarService"/>）: 姿勢変換器や RigDescriptor などのネイティブ資源。
    ///   シリアライズせず、ライフサイクルのポリシーに従って破棄・再構築する。WP4 以降が <see cref="IAvatarServiceFactory"/> で足す</item>
    /// </list>
    /// </summary>
    [Serializable]
    public sealed class AvatarContext
    {
        [SerializeField] private GameObject m_Root;
        [SerializeField] private string m_GlobalObjectId = string.Empty;
        [SerializeField] private string m_ScenePath = string.Empty;
        [SerializeField] private string m_Name = string.Empty;
        [SerializeField] private bool m_IsHumanoid;
        [SerializeField] private Avatar m_Avatar;
        [SerializeField] private Vector3 m_RootLocalScale = Vector3.one;
        [SerializeField] private Vector3 m_RootLossyScale = Vector3.one;
        [SerializeField] private float m_HumanScale = 1f;
        [SerializeField] private InitialValueSnapshot m_InitialValues = new InitialValueSnapshot();
        [SerializeField] private List<string> m_HumanoidBonePaths = new List<string>();

        [NonSerialized] private Dictionary<Type, IAvatarService> m_Services;

        private AvatarContext() { }

        /// <summary>
        /// アバターの情報と初期値を記録する。AnimationMode を始める前（アバターが素の状態のとき）に呼ぶこと。
        /// root は Animator を持つこと。
        /// </summary>
        public static AvatarContext Capture(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var animator = root.GetComponent<Animator>();
            if (animator == null) throw new ArgumentException("The avatar root must have an Animator.", nameof(root));
            var ctx = new AvatarContext
            {
                m_Root = root,
                m_GlobalObjectId = ObjectIdCompat.GetGlobalIdString(root),
                m_ScenePath = root.scene.IsValid() ? root.scene.path : string.Empty,
                m_Name = root.name,
                m_Avatar = animator.avatar,
                m_IsHumanoid = animator.avatar != null && animator.avatar.isHuman,
                m_RootLocalScale = root.transform.localScale,
                m_RootLossyScale = root.transform.lossyScale,
            };
            try { ctx.m_HumanScale = ctx.m_IsHumanoid ? animator.humanScale : 1f; }
            catch (Exception) { ctx.m_HumanScale = 1f; }
            if (!(ctx.m_HumanScale > 0f) || float.IsInfinity(ctx.m_HumanScale)) ctx.m_HumanScale = 1f;
            ctx.m_InitialValues = InitialValueSnapshot.Capture(root);
            if (ctx.m_IsHumanoid)
            {
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                {
                    Transform t;
                    try { t = animator.GetBoneTransform((HumanBodyBones)i); }
                    catch (Exception) { t = null; }
                    if (t == null || !t.IsChildOf(root.transform)) continue;
                    ctx.m_HumanoidBonePaths.Add(t == root.transform ? string.Empty : AnimationUtility.CalculateTransformPath(t, root.transform));
                }
            }
            return ctx;
        }

        /// <summary>アバターのルート。参照が切れていれば GlobalObjectId で探し直す。見つからなければ null。</summary>
        public GameObject Root
        {
            get
            {
                if (m_Root == null && !string.IsNullOrEmpty(m_GlobalObjectId))
                {
                    var resolved = ObjectIdCompat.ResolveGlobalId(m_GlobalObjectId) as GameObject;
                    if (resolved != null) m_Root = resolved;
                }
                return m_Root;
            }
        }

        /// <summary>ルートの Animator（無ければ null）。</summary>
        public Animator Animator => Root != null ? Root.GetComponent<Animator>() : null;
        /// <summary>アバターが存在するか（削除されていないか）。</summary>
        public bool IsAlive => Root != null;
        /// <summary>アバターが存在し、Hierarchy でアクティブか。</summary>
        public bool IsActiveInHierarchy => Root != null && Root.activeInHierarchy;
        public string GlobalObjectId => m_GlobalObjectId ?? string.Empty;
        public string ScenePath => m_ScenePath ?? string.Empty;
        public string Name => m_Name ?? string.Empty;
        /// <summary>Humanoid の Avatar を持つか（false なら Generic のトラックだけを編集する。P1-SES-08）。</summary>
        public bool IsHumanoid => m_IsHumanoid;
        /// <summary>開始時の Avatar アセット。</summary>
        public Avatar AvatarAsset => m_Avatar;
        public Vector3 RootLocalScale => m_RootLocalScale;
        public Vector3 RootLossyScale => m_RootLossyScale;
        /// <summary>Animator.humanScale（Generic では 1）。</summary>
        public float HumanScale => m_HumanScale;
        /// <summary>初期値のスナップショット。</summary>
        public InitialValueSnapshot InitialValues => m_InitialValues ?? (m_InitialValues = new InitialValueSnapshot());
        /// <summary>Humanoid ボーンのパス（ルートからの相対パス）。</summary>
        public IReadOnlyList<string> HumanoidBonePaths => m_HumanoidBonePaths ?? (m_HumanoidBonePaths = new List<string>());

        /// <summary>ジャーナル用のアバターの参照。</summary>
        public AvatarRefDto ToRefDto() => new AvatarRefDto { globalObjectId = GlobalObjectId, scenePath = ScenePath, name = Name };

        // ---- 付随サービス（拡張の差し込み口） ----

        private Dictionary<Type, IAvatarService> Services => m_Services ?? (m_Services = new Dictionary<Type, IAvatarService>());

        /// <summary>サービスが 1 つでもあるか。</summary>
        public bool HasServices => m_Services != null && m_Services.Count > 0;

        /// <summary>型 T のサービスを返す（無ければ null）。</summary>
        public T GetService<T>() where T : class, IAvatarService
        {
            if (m_Services == null) return null;
            foreach (var kv in m_Services)
                if (kv.Value is T t) return t;
            return null;
        }

        /// <summary>サービスを設定する（同じキーの古いサービスは破棄する）。service が null なら外して破棄する。</summary>
        public void SetService(Type key, IAvatarService service)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (Services.TryGetValue(key, out var old) && !ReferenceEquals(old, service)) SafeDispose(old);
            if (service == null) Services.Remove(key);
            else Services[key] = service;
        }

        /// <summary>
        /// ファクトリからサービスを作る（既にあるものは作らない）。失敗はログに出して続行する。作った数を返す。
        /// </summary>
        public int BuildServices(IEnumerable<IAvatarServiceFactory> factories)
        {
            if (factories == null || !IsAlive) return 0;
            int built = 0;
            foreach (var f in factories)
            {
                if (f == null || f.ServiceType == null || Services.ContainsKey(f.ServiceType)) continue;
                try
                {
                    if (!f.IsSupported(this)) continue;
                    var service = f.Create(this);
                    if (service == null) continue;
                    Services[f.ServiceType] = service;
                    built++;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
            return built;
        }

        /// <summary>サービスをすべて破棄する（Suspend / Close のポリシー）。</summary>
        public void DisposeServices()
        {
            if (m_Services == null) return;
            foreach (var s in m_Services.Values) SafeDispose(s);
            m_Services.Clear();
        }

        private static void SafeDispose(IAvatarService s)
        {
            try { s?.Dispose(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        // ---- 救済 ----

        /// <summary>
        /// 初期値スナップショットからアバターを元に戻す救済コマンド（AnimationMode の停止に失敗したときなど）。
        /// AnimationMode を止めてから呼ぶこと。値が違うものだけを書き戻し、書き戻した数を返す。
        /// </summary>
        public int RestoreInitialValues()
        {
            var root = Root;
            if (root == null) return 0;
            int changed = 0;
            var rootTransform = root.transform;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string path = t == rootTransform ? string.Empty : AnimationUtility.CalculateTransformPath(t, rootTransform);
                if (TryGetVector(path, "m_LocalPosition", out var p) && t.localPosition != p) { t.localPosition = p; changed++; }
                if (TryGetQuaternion(path, out var q) && t.localRotation != q) { t.localRotation = q; changed++; }
                if (TryGetVector(path, "m_LocalScale", out var s) && t.localScale != s) { t.localScale = s; changed++; }
                if (InitialValues.TryGetValue(BindingKeyFor(path, typeof(GameObject), "m_IsActive"), out var active))
                {
                    bool a = active > 0.5f;
                    if (t.gameObject.activeSelf != a) { t.gameObject.SetActive(a); changed++; }
                }
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null || c is Transform) continue;
                    if (InitialValues.TryGetValue(BindingKeyFor(path, c.GetType(), "m_Enabled"), out var en))
                    {
                        bool e = en > 0.5f;
                        if (c is Behaviour b && b.enabled != e) { b.enabled = e; changed++; }
                        else if (c is Renderer r && r.enabled != e) { r.enabled = e; changed++; }
                    }
                    if (c is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        var mesh = smr.sharedMesh;
                        for (int i = 0; i < mesh.blendShapeCount; i++)
                        {
                            if (!InitialValues.TryGetValue(BindingKeyFor(path, typeof(SkinnedMeshRenderer), "blendShape." + mesh.GetBlendShapeName(i)), out var w)) continue;
                            if (!Mathf.Approximately(smr.GetBlendShapeWeight(i), w)) { smr.SetBlendShapeWeight(i, w); changed++; }
                        }
                    }
                }
            }
            return changed;
        }

        private static Model.Channels.BindingKey BindingKeyFor(string path, Type type, string property) =>
            Model.Channels.BindingKey.Create(path, type, property);

        private bool TryGetVector(string path, string baseName, out Vector3 v)
        {
            v = default;
            return InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), baseName + ".x"), out v.x) &
                   InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), baseName + ".y"), out v.y) &
                   InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), baseName + ".z"), out v.z);
        }

        private bool TryGetQuaternion(string path, out Quaternion q)
        {
            q = default;
            return InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), "m_LocalRotation.x"), out q.x) &
                   InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), "m_LocalRotation.y"), out q.y) &
                   InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), "m_LocalRotation.z"), out q.z) &
                   InitialValues.TryGetValue(BindingKeyFor(path, typeof(Transform), "m_LocalRotation.w"), out q.w);
        }
    }
}
