using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// アバターの Transform 階層からボーンの構造を作る（Generic のミラーなど、Humanoid の変換器を使わない処理用）。
    /// バインドポーズは初期値スナップショット（AnimationMode の前の素の値）を優先し、無ければ今の値を使う。
    /// ルートの値はワールド値（<see cref="IPoseWorkspace"/> の規約）。
    /// </summary>
    public static class GenericRigBuilder
    {
        /// <summary>root の階層（前順）から構造を作る。initial があれば Transform の値はそこから読む。</summary>
        public static BoneTopology BuildTopology(GameObject root, InitialValueSnapshot initial = null)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var defs = new List<BoneDefinition>();
            var rootTransform = root.transform;
            void Visit(Transform t, int parent)
            {
                int index = defs.Count;
                if (parent < 0)
                {
                    defs.Add(new BoneDefinition(t.name, -1, -1, t.position, t.rotation, t.lossyScale));
                }
                else
                {
                    string path = AnimationUtility.CalculateTransformPath(t, rootTransform);
                    var p = t.localPosition;
                    var q = t.localRotation;
                    var s = t.localScale;
                    if (initial != null)
                    {
                        TryRead(initial, path, "m_LocalPosition", ref p);
                        TryReadRotation(initial, path, ref q);
                        TryRead(initial, path, "m_LocalScale", ref s);
                    }
                    defs.Add(new BoneDefinition(t.name, parent, -1, p, q, s));
                }
                for (int c = 0; c < t.childCount; c++) Visit(t.GetChild(c), index);
            }
            Visit(rootTransform, -1);
            return BoneTopology.Create(defs);
        }

        private static void TryRead(InitialValueSnapshot initial, string path, string prefix, ref Vector3 v)
        {
            var r = v;
            bool ok = initial.TryGetValue(BindingKey.Create(path, typeof(Transform), prefix + ".x"), out r.x)
                      & initial.TryGetValue(BindingKey.Create(path, typeof(Transform), prefix + ".y"), out r.y)
                      & initial.TryGetValue(BindingKey.Create(path, typeof(Transform), prefix + ".z"), out r.z);
            if (ok) v = r;
        }

        private static void TryReadRotation(InitialValueSnapshot initial, string path, ref Quaternion q)
        {
            var r = q;
            bool ok = initial.TryGetValue(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.x"), out r.x)
                      & initial.TryGetValue(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.y"), out r.y)
                      & initial.TryGetValue(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.z"), out r.z)
                      & initial.TryGetValue(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.w"), out r.w);
            if (ok) q = r;
        }
    }

    /// <summary>Generic のミラーに必要なもの（<see cref="GenericMirror"/> とバインドポーズの作業領域）。</summary>
    public sealed class GenericMirrorContext
    {
        public GenericMirrorContext(GenericMirror mirror, IPoseWorkspace bindWorkspace)
        {
            Mirror = mirror ?? throw new ArgumentNullException(nameof(mirror));
            BindWorkspace = bindWorkspace ?? throw new ArgumentNullException(nameof(bindWorkspace));
        }

        public GenericMirror Mirror { get; }
        /// <summary>バインドポーズ（カーブの無い成分の値に使う）。</summary>
        public IPoseWorkspace BindWorkspace { get; }

        /// <summary>構造と名前の規則から作る。</summary>
        public static GenericMirrorContext Create(BoneTopology topology, MirrorNameResolver resolver = null)
        {
            if (topology == null) throw new ArgumentNullException(nameof(topology));
            return new GenericMirrorContext(new GenericMirror(topology, resolver), new ArrayPoseWorkspace(topology));
        }

        /// <summary>セッションのアバターから作る（アバターが無ければ null）。resolver を省略するとプロジェクトの設定の名前の規則を使う。</summary>
        public static GenericMirrorContext Create(AvatarContext avatar, MirrorNameResolver resolver = null)
        {
            if (avatar == null || !avatar.IsAlive) return null;
            return Create(GenericRigBuilder.BuildTopology(avatar.Root, avatar.InitialValues), resolver ?? MirrorNameSettings.CreateResolver());
        }
    }
}
