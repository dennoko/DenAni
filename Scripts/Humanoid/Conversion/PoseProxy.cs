using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Humanoid.Conversion
{
    /// <summary>
    /// アバターの Transform 階層だけを複製したプロキシ骨格（ARCHITECTURE.md §8.2）。
    /// GameObject は <c>HideFlags.HideAndDontSave</c> で作り、シーンにもアセットにも保存されない。
    /// ルートには同じ Avatar の Animator（無効）を付ける。ボーンの並びは <see cref="Topology"/> と 1 対 1 に対応する。
    /// 複製元のアバターには一切書き込まない。使い終わったら必ず Dispose する。
    /// </summary>
    public sealed class PoseProxy : IDisposable
    {
        private GameObject m_RootObject;
        private readonly Transform[] m_Transforms;

        private PoseProxy(GameObject root, Transform[] transforms, BoneTopology topology, Avatar avatar)
        {
            m_RootObject = root;
            m_Transforms = transforms;
            Topology = topology;
            Avatar = avatar;
        }

        /// <summary>ボーンの構造。バインドポーズは複製した時点のアバターのローカル値（ルートはワールド値）。</summary>
        public BoneTopology Topology { get; }

        /// <summary>プロキシに設定した Avatar。</summary>
        public Avatar Avatar { get; }

        /// <summary>プロキシのルート。破棄後は null。</summary>
        public Transform Root => m_RootObject != null ? m_RootObject.transform : null;

        /// <summary>破棄されたか。</summary>
        public bool IsDisposed => m_RootObject == null;

        /// <summary>ボーンに対応するプロキシの Transform。</summary>
        public Transform GetTransform(int bone) => m_Transforms[bone];

        /// <summary>Animator から作る（Humanoid のボーンは Animator.GetBoneTransform で解決する）。</summary>
        public static PoseProxy Create(Animator animator)
        {
            if (animator == null) throw new ArgumentNullException(nameof(animator));
            var avatar = animator.avatar;
            ValidateAvatar(avatar);
            return Create(animator.transform, avatar, b => animator.GetBoneTransform(b));
        }

        /// <summary>アバタールートと Avatar から作る（Humanoid のボーンは humanDescription の名前で解決する）。</summary>
        public static PoseProxy Create(Transform avatarRoot, Avatar avatar)
        {
            if (avatarRoot == null) throw new ArgumentNullException(nameof(avatarRoot));
            ValidateAvatar(avatar);
            var byHuman = ResolveByHumanDescription(avatarRoot, avatar);
            return Create(avatarRoot, avatar, b => byHuman.TryGetValue(b, out var t) ? t : null);
        }

        /// <summary>
        /// アバタールートと Humanoid のボーンの解決関数から作る。
        /// 階層の Transform をすべて（深さ優先の前順で）複製する。
        /// </summary>
        public static PoseProxy Create(Transform avatarRoot, Avatar avatar, Func<HumanBodyBones, Transform> resolveHumanBone)
        {
            if (avatarRoot == null) throw new ArgumentNullException(nameof(avatarRoot));
            if (resolveHumanBone == null) throw new ArgumentNullException(nameof(resolveHumanBone));
            ValidateAvatar(avatar);

            var humanOf = new Dictionary<Transform, int>();
            for (int h = 0; h < BoneTopology.HumanBoneCount; h++)
            {
                var t = resolveHumanBone((HumanBodyBones)h);
                if (t != null && !humanOf.ContainsKey(t) && t.IsChildOf(avatarRoot) && t != avatarRoot) humanOf.Add(t, h);
            }

            var sources = new List<Transform>();
            var defs = new List<BoneDefinition>();
            void Visit(Transform t, int parent)
            {
                int index = sources.Count;
                sources.Add(t);
                int human = humanOf.TryGetValue(t, out int h) ? h : -1;
                if (parent < 0)
                    defs.Add(new BoneDefinition(t.name, -1, -1, t.position, t.rotation, t.lossyScale));
                else
                    defs.Add(new BoneDefinition(t.name, parent, human, t.localPosition, t.localRotation, t.localScale));
                for (int c = 0; c < t.childCount; c++) Visit(t.GetChild(c), index);
            }
            Visit(avatarRoot, -1);
            var topology = BoneTopology.Create(defs);

            var transforms = new Transform[sources.Count];
            GameObject rootObject = null;
            try
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    var go = new GameObject(defs[i].Name) { hideFlags = HideFlags.HideAndDontSave };
                    var t = go.transform;
                    if (i == 0)
                    {
                        rootObject = go;
                        PlaceRootAtOrigin(t);
                    }
                    else
                    {
                        t.SetParent(transforms[defs[i].Parent], false);
                        t.localPosition = defs[i].LocalPosition;
                        t.localRotation = defs[i].LocalRotation;
                        t.localScale = defs[i].LocalScale;
                    }
                    transforms[i] = t;
                }
                var animator = rootObject.AddComponent<Animator>();
                animator.hideFlags = HideFlags.HideAndDontSave;
                animator.avatar = avatar;
                animator.enabled = false;
            }
            catch
            {
                if (rootObject != null) Object.DestroyImmediate(rootObject);
                throw;
            }
            return new PoseProxy(rootObject, transforms, topology, avatar);
        }

        private static void ValidateAvatar(Avatar avatar)
        {
            if (avatar == null) throw new ArgumentNullException(nameof(avatar));
            if (!avatar.isValid || !avatar.isHuman) throw new ArgumentException("A valid humanoid Avatar is required.", nameof(avatar));
        }

        /// <summary>humanDescription の名前から Humanoid のボーンを探す（同名が複数あれば前順で最初のもの）。</summary>
        public static Dictionary<HumanBodyBones, Transform> ResolveByHumanDescription(Transform avatarRoot, Avatar avatar)
        {
            var result = new Dictionary<HumanBodyBones, Transform>();
            var humanIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var names = HumanTrait.BoneName;
            for (int i = 0; i < names.Length && i < BoneTopology.HumanBoneCount; i++) humanIndex[names[i]] = i;

            var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            void Visit(Transform t)
            {
                if (!byName.ContainsKey(t.name)) byName.Add(t.name, t);
                for (int c = 0; c < t.childCount; c++) Visit(t.GetChild(c));
            }
            for (int c = 0; c < avatarRoot.childCount; c++) Visit(avatarRoot.GetChild(c));

            foreach (var hb in avatar.humanDescription.human)
            {
                if (string.IsNullOrEmpty(hb.humanName) || string.IsNullOrEmpty(hb.boneName)) continue;
                if (!humanIndex.TryGetValue(hb.humanName, out int h)) continue;
                if (byName.TryGetValue(hb.boneName, out var t)) result[(HumanBodyBones)h] = t;
            }
            return result;
        }

        /// <summary>作業領域のローカル値をプロキシの Transform に書く（指定したボーンだけ）。</summary>
        public void ReadFromWorkspace(IPoseWorkspace workspace, IReadOnlyList<int> bones)
        {
            ThrowIfDisposed();
            for (int k = 0; k < bones.Count; k++)
            {
                int i = bones[k];
                var t = m_Transforms[i];
                if (i == 0)
                {
                    PlaceRootAtOrigin(t);
                }
                else
                {
                    t.localPosition = workspace.GetLocalPosition(i);
                    t.localRotation = workspace.GetLocalRotation(i);
                    t.localScale = workspace.GetLocalScale(i);
                }
            }
        }

        /// <summary>
        /// プロキシのルートは常に原点・回転なし・スケール 1 に置く。HumanPose の BodyPosition / BodyRotation は
        /// アバターのルートから見た値（クリップの RootT / RootQ と同じ空間）になり、ルートの配置に左右されない。
        /// （ルートを動かすと GetHumanPose と SetHumanPose で座標系が一致しないことを Unity 上のテストで確認した）
        /// </summary>
        private static void PlaceRootAtOrigin(Transform root)
        {
            root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.localScale = Vector3.one;
        }

        /// <summary>プロキシの Transform のローカル値を作業領域に書く（指定したボーンだけ。ルートは書かない）。</summary>
        public void WriteToWorkspace(IPoseWorkspace workspace, IReadOnlyList<int> bones)
        {
            ThrowIfDisposed();
            for (int k = 0; k < bones.Count; k++)
            {
                int i = bones[k];
                if (i == 0) continue;
                var t = m_Transforms[i];
                if (workspace is ArrayPoseWorkspace a) a.SetLocalTrs(i, t.localPosition, t.localRotation, t.localScale);
                else
                {
                    workspace.SetLocalPosition(i, t.localPosition);
                    workspace.SetLocalRotation(i, t.localRotation);
                    workspace.SetLocalScale(i, t.localScale);
                }
            }
        }

        private void ThrowIfDisposed()
        {
            if (m_RootObject == null) throw new ObjectDisposedException(nameof(PoseProxy));
        }

        /// <summary>プロキシの GameObject をすべて破棄する。</summary>
        public void Dispose()
        {
            if (m_RootObject != null)
            {
                Object.DestroyImmediate(m_RootObject);
                m_RootObject = null;
            }
        }
    }
}
