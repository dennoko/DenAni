using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// ボーン・選択・全身とチャンネルの対応（キー登録、中割り、ボーンの状態の問い合わせで共有する）。
    /// <list type="bullet">
    /// <item>Humanoid のボーン → そのボーンの Muscle（MuscleMap）。Hips → RootT / RootQ（7 成分）</item>
    /// <item>Generic のボーン（パス） → そのパスの Transform のトラック（あるものだけ）</item>
    /// <item>Humanoid の全身 → 全 Muscle と RootT / RootQ</item>
    /// </list>
    /// </summary>
    public static class PoseChannelSets
    {
        private static GameObject s_MapRoot;
        private static Dictionary<string, int> s_PathToBone;

        static PoseChannelSets()
        {
            EditorApplication.hierarchyChanged += () => s_PathToBone = null;
        }

        /// <summary>Humanoid のボーンのチャンネル（Muscle。Hips は RootT / RootQ）を result に足す。</summary>
        public static void AddHumanBoneChannels(HumanBodyBones bone, ICollection<ChannelId> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (bone == HumanBodyBones.Hips)
            {
                foreach (var ch in HumanChannels.RootChannels) AddUnique(result, ch);
                return;
            }
            foreach (int m in MuscleMap.GetMusclesOfBone(bone)) AddUnique(result, ChannelId.Muscle(m));
        }

        /// <summary>Humanoid の全身のチャンネル（全 Muscle と RootT / RootQ）を result に足す。</summary>
        public static void AddFullBodyChannels(ICollection<ChannelId> result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            foreach (var ch in HumanChannels.MuscleChannels) AddUnique(result, ch);
            foreach (var ch in HumanChannels.RootChannels) AddUnique(result, ch);
        }

        /// <summary>path の Transform のトラック（Passthrough を除く）のチャンネルを result に足す。</summary>
        public static void AddTransformChannelsOfPath(IReadOnlyClipDocument document, string path, ICollection<ChannelId> result)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (result == null) throw new ArgumentNullException(nameof(result));
            path = path ?? string.Empty;
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough || t.Channel.Kind != ChannelKind.Binding || !t.Channel.Binding.IsTransform) continue;
                if (string.Equals(t.Channel.Binding.Path, path, StringComparison.Ordinal)) AddUnique(result, t.Channel);
            }
        }

        /// <summary>
        /// チャンネルが属する Humanoid のボーン（Muscle → そのボーン、Root → Hips）。Humanoid のボーンのチャンネルでなければ -1。
        /// </summary>
        public static int GetHumanBoneOfChannel(ChannelId channel)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle:
                    return channel.Index >= 0 && channel.Index < MuscleMap.MuscleCount ? (int)MuscleMap.GetBone(channel.Index) : -1;
                case ChannelKind.Root:
                    return (int)HumanBodyBones.Hips;
                default:
                    return -1;
            }
        }

        /// <summary>
        /// アバターのルートからのパスの Humanoid のボーン（無ければ -1）。Animator から求め、アバターと階層が変わるまでキャッシュする。
        /// </summary>
        public static int FindHumanBone(AvatarContext avatar, string path)
        {
            if (avatar == null || path == null) return -1;
            var root = avatar.Root;
            var animator = avatar.Animator;
            if (root == null || animator == null || !avatar.IsHumanoid || !animator.isHuman) return -1;
            if (s_PathToBone == null || s_MapRoot != root)
            {
                s_MapRoot = root;
                s_PathToBone = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int h = 0; h < (int)HumanBodyBones.LastBone; h++)
                {
                    Transform t;
                    try { t = animator.GetBoneTransform((HumanBodyBones)h); }
                    catch (Exception) { t = null; }
                    if (t == null || !t.IsChildOf(root.transform)) continue;
                    string p = t == root.transform ? string.Empty : AnimationUtility.CalculateTransformPath(t, root.transform);
                    if (!s_PathToBone.ContainsKey(p)) s_PathToBone[p] = h;
                }
            }
            return s_PathToBone.TryGetValue(path, out int bone) ? bone : -1;
        }

        /// <summary>
        /// 選んでいる Humanoid のボーン（<see cref="SelectionState.ActiveHumanBone"/> と、選んだパスのうち Humanoid のボーンのもの）。
        /// </summary>
        public static List<HumanBodyBones> GetSelectedHumanBones(EditSession session)
        {
            var result = new List<HumanBodyBones>();
            if (session == null) return result;
            var sel = session.Viewport.Selection;
            if (sel.ActiveHumanBone >= 0 && sel.ActiveHumanBone < (int)HumanBodyBones.LastBone) result.Add((HumanBodyBones)sel.ActiveHumanBone);
            foreach (var path in sel.BonePaths)
            {
                int h = FindHumanBone(session.Avatar, path);
                if (h >= 0 && !result.Contains((HumanBodyBones)h)) result.Add((HumanBodyBones)h);
            }
            return result;
        }

        /// <summary>
        /// 選択のチャンネル: 選んだ Humanoid のボーンのチャンネル、選んだ Generic のボーンの Transform のトラック、選んだトラック（Passthrough を除く）。
        /// 何も選んでいなければ空。
        /// </summary>
        public static HashSet<ChannelId> CollectSelectionChannels(EditSession session)
        {
            var result = new HashSet<ChannelId>();
            if (session == null) return result;
            var doc = session.Document;
            var sel = session.Viewport.Selection;
            foreach (var bone in GetSelectedHumanBones(session)) AddHumanBoneChannels(bone, result);
            foreach (var path in sel.BonePaths)
            {
                if (FindHumanBone(session.Avatar, path) >= 0) continue;
                AddTransformChannelsOfPath(doc, path, result);
            }
            foreach (var id in sel.Tracks)
            {
                if (doc.TryGetTrack(id, out var track) && !track.Passthrough) result.Add(track.Channel);
            }
            return result;
        }

        /// <summary>セッションのアバターを Humanoid として扱うか（アバターが無ければ、ドキュメントに Humanoid のトラックがあるか）。</summary>
        public static bool IsHumanoid(EditSession session)
        {
            if (session == null) return false;
            if (session.Avatar != null) return session.Avatar.IsHumanoid;
            foreach (var t in session.Document.Tracks)
                if (t.Channel.IsHumanoid) return true;
            return false;
        }

        private static void AddUnique(ICollection<ChannelId> result, ChannelId ch)
        {
            if (result is ISet<ChannelId> set) set.Add(ch);
            else if (!result.Contains(ch)) result.Add(ch);
        }
    }
}
