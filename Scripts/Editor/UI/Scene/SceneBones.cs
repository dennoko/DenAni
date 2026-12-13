using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>Scene ビューに出すボーン。</summary>
    public sealed class SceneBone
    {
        public Transform Transform;
        /// <summary>アバターのルートからのパス。</summary>
        public string Path;
        /// <summary>表示上の親（-1 なら無し）。</summary>
        public int Parent;
        /// <summary>Humanoid のボーン（無ければ -1）。</summary>
        public int HumanBone = SelectionState.NoHumanBone;
    }

    /// <summary>
    /// アバターの表示するボーンの一覧（P1-UI-06）。Humanoid は HumanBodyBones の Transform（親は最も近い Humanoid の祖先）、
    /// Generic はルートの下の Transform（多すぎる場合は先頭の <see cref="MaxGenericBones"/> 個）。階層が変わったら作り直す。
    /// </summary>
    public static class SceneBones
    {
        public const int MaxGenericBones = 400;
        private static GameObject s_Root;
        private static List<SceneBone> s_Bones;

        static SceneBones()
        {
            EditorApplication.hierarchyChanged += () => s_Bones = null;
        }

        /// <summary>セッションのアバターのボーン。</summary>
        public static IReadOnlyList<SceneBone> Get(AvatarContext avatar)
        {
            var root = avatar != null ? avatar.Root : null;
            if (root == null) return System.Array.Empty<SceneBone>();
            if (s_Bones != null && s_Root == root) return s_Bones;
            s_Root = root;
            s_Bones = Build(root, avatar.IsHumanoid ? avatar.Animator : null);
            return s_Bones;
        }

        /// <summary>ボーンの一覧を作る（animator が Humanoid ならその骨格、そうでなければ階層）。</summary>
        public static List<SceneBone> Build(GameObject root, Animator animator)
        {
            var list = new List<SceneBone>();
            var rootT = root.transform;
            if (animator != null && animator.isHuman)
            {
                var index = new Dictionary<Transform, int>();
                for (int h = 0; h < (int)HumanBodyBones.LastBone; h++)
                {
                    var t = animator.GetBoneTransform((HumanBodyBones)h);
                    if (t == null || index.ContainsKey(t)) continue;
                    index[t] = list.Count;
                    list.Add(new SceneBone { Transform = t, Path = AnimationUtility.CalculateTransformPath(t, rootT), HumanBone = h, Parent = -1 });
                }
                foreach (var b in list)
                {
                    for (var p = b.Transform.parent; p != null && p != rootT; p = p.parent)
                    {
                        if (index.TryGetValue(p, out int pi)) { b.Parent = pi; break; }
                    }
                }
                return list;
            }
            var stack = new Stack<(Transform t, int parent)>();
            for (int c = rootT.childCount - 1; c >= 0; c--) stack.Push((rootT.GetChild(c), -1));
            while (stack.Count > 0 && list.Count < MaxGenericBones)
            {
                var (t, parent) = stack.Pop();
                // 描画用のメッシュだけのオブジェクトは除く
                if (t.childCount == 0 && t.GetComponent<Renderer>() != null) continue;
                int me = list.Count;
                list.Add(new SceneBone { Transform = t, Path = AnimationUtility.CalculateTransformPath(t, rootT), Parent = parent });
                for (int c = t.childCount - 1; c >= 0; c--) stack.Push((t.GetChild(c), me));
            }
            return list;
        }

        /// <summary>
        /// ボーンを選択する（P1-UI-06）。ビューポートのボーンの選択に加え、そのボーンのトラックを選ぶ
        /// （Humanoid はそのボーンの Muscle と、Hips なら Root。Generic はそのパスの Transform のトラック）。
        /// </summary>
        public static void Select(EditSession session, SceneBone bone, bool additive = false)
        {
            if (session == null || bone == null) return;
            var sel = session.Viewport.Selection;
            var paths = new List<string>();
            if (additive) paths.AddRange(sel.BonePaths);
            if (!paths.Contains(bone.Path)) paths.Add(bone.Path);
            sel.SetBones(paths, bone.HumanBone);
            var tracks = new List<TrackId>();
            if (additive) tracks.AddRange(sel.Tracks);
            CollectTracks(session.Document, bone, tracks);
            sel.SetTracks(tracks);
        }

        /// <summary>ボーンのトラック。</summary>
        public static void CollectTracks(IReadOnlyClipDocument doc, SceneBone bone, List<TrackId> result)
        {
            if (bone.HumanBone >= 0)
            {
                foreach (int m in MuscleMap.GetMusclesOfBone((HumanBodyBones)bone.HumanBone))
                    if (doc.TryGetTrackByChannel(ChannelId.Muscle(m), out var t) && !result.Contains(t.Id)) result.Add(t.Id);
                if (bone.HumanBone == (int)HumanBodyBones.Hips)
                    for (int c = 0; c < 7; c++)
                        if (doc.TryGetTrackByChannel(ChannelId.Root(c), out var t) && !result.Contains(t.Id)) result.Add(t.Id);
                return;
            }
            foreach (var t in doc.Tracks)
            {
                if (t.Channel.Kind != ChannelKind.Binding || !t.Channel.Binding.IsTransform) continue;
                if (t.Channel.Binding.Path == bone.Path && !result.Contains(t.Id)) result.Add(t.Id);
            }
        }

        /// <summary>今選ばれているボーン（無ければ null）。</summary>
        public static SceneBone GetSelected(EditSession session)
        {
            if (session == null) return null;
            var sel = session.Viewport.Selection;
            var bones = Get(session.Avatar);
            if (sel.ActiveHumanBone >= 0)
                foreach (var b in bones) if (b.HumanBone == sel.ActiveHumanBone) return b;
            if (sel.BonePaths.Count > 0)
            {
                string path = sel.BonePaths[sel.BonePaths.Count - 1];
                foreach (var b in bones) if (b.Path == path) return b;
            }
            return null;
        }

        /// <summary>ボーンのクリック用のボタンを描く。クリックされたら選択して true。</summary>
        public static bool DrawPickButtons(ToolContext context)
        {
            var bones = Get(context.Session.Avatar);
            var selected = GetSelected(context.Session);
            bool picked = false;
            foreach (var b in bones)
            {
                if (b.Transform == null) continue;
                var pos = b.Transform.position;
                float size = HandleUtility.GetHandleSize(pos) * 0.04f;
                Handles.color = b == selected ? new Color(1f, 0.6f, 0.15f) : new Color(0.3f, 0.8f, 1f, 0.8f);
                if (Handles.Button(pos, Quaternion.identity, size, size * 1.5f, Handles.SphereHandleCap))
                {
                    Select(context.Session, b, Event.current.shift);
                    picked = true;
                }
            }
            return picked;
        }
    }

    /// <summary>ボーンの表示（設定の「ボーンを表示」が ON のとき）。</summary>
    [DenAniExtension("denani.scene.bones", Order = 0)]
    public sealed class BoneDisplayOverlay : ISceneOverlay
    {
        public string Id => "denani.scene.bones";
        public int Order => 0;
        public bool Enabled => DenAniUserPrefs.ShowBones;

        public void Draw(SceneOverlayContext context)
        {
            var session = context.Session;
            if (session == null) return;
            var bones = SceneBones.Get(session.Avatar);
            var selected = SceneBones.GetSelected(session);
            var normal = new Color(0.3f, 0.8f, 1f, 0.7f);
            var highlight = new Color(1f, 0.6f, 0.15f, 1f);
            foreach (var b in bones)
            {
                if (b.Transform == null || b.Parent < 0) continue;
                var parent = bones[b.Parent].Transform;
                if (parent == null) continue;
                Handles.color = b == selected || bones[b.Parent] == selected ? highlight : normal;
                Handles.DrawLine(parent.position, b.Transform.position);
            }
        }
    }
}
