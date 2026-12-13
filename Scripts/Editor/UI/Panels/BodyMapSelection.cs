using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// 全身図からの Humanoid のボーンの選択（P1-POSE-11、P1-TL-07）。Scene のボーンの選択と同じ形で
    /// <see cref="SelectionState"/> を書く: ボーンのパス、操作対象の Humanoid ボーン（最後に選んだもの）、そのボーンのトラック
    /// （Muscle と、Hips なら Root）。選択は Scene とタイムラインに連動する。
    /// </summary>
    public static class BodyMapSelection
    {
        /// <summary>今選んでいる Humanoid のボーン（<see cref="PoseChannelSets.GetSelectedHumanBones"/>）。</summary>
        public static List<HumanBodyBones> GetSelected(EditSession session) => PoseChannelSets.GetSelectedHumanBones(session);

        /// <summary>ボーンを選んでいるか。</summary>
        public static bool IsSelected(EditSession session, HumanBodyBones bone) => GetSelected(session).Contains(bone);

        /// <summary>
        /// アバターでそのボーンが割り当てられているか（任意のボーン（UpperChest、指、目など）は割り当てが無いことがある）。
        /// Humanoid の Animator が無いときは true（全部出す）。
        /// </summary>
        public static bool IsMapped(EditSession session, HumanBodyBones bone)
        {
            var animator = session?.Avatar?.Animator;
            if (animator == null || !animator.isHuman) return true;
            try { return animator.GetBoneTransform(bone) != null; }
            catch (Exception) { return false; }
        }

        /// <summary>ボーンのアバターのルートからのパス（分からなければ null）。</summary>
        public static string GetBonePath(EditSession session, HumanBodyBones bone)
        {
            var avatar = session?.Avatar;
            var root = avatar?.Root;
            var animator = avatar?.Animator;
            if (root == null || animator == null || !animator.isHuman) return null;
            Transform t;
            try { t = animator.GetBoneTransform(bone); }
            catch (Exception) { t = null; }
            if (t == null || !t.IsChildOf(root.transform)) return null;
            return t == root.transform ? string.Empty : AnimationUtility.CalculateTransformPath(t, root.transform);
        }

        /// <summary>ボーンのトラック（Muscle と、Hips なら RootT / RootQ）を result に足す。</summary>
        public static void CollectTracks(IReadOnlyClipDocument document, HumanBodyBones bone, ICollection<TrackId> result)
        {
            if (document == null || result == null) return;
            foreach (int m in MuscleMap.GetMusclesOfBone(bone))
                if (document.TryGetTrackByChannel(ChannelId.Muscle(m), out var t) && !result.Contains(t.Id)) result.Add(t.Id);
            if (bone == HumanBodyBones.Hips)
                for (int c = 0; c < 7; c++)
                    if (document.TryGetTrackByChannel(ChannelId.Root(c), out var t) && !result.Contains(t.Id)) result.Add(t.Id);
        }

        /// <summary>
        /// ボーンをクリックしたとき: additive（Shift）でなければそのボーンだけを選ぶ。additive なら追加し、既に選んでいれば外す。
        /// </summary>
        public static void Select(EditSession session, HumanBodyBones bone, bool additive)
        {
            if (session == null) return;
            var current = additive ? GetSelected(session) : new List<HumanBodyBones>();
            if (additive && current.Contains(bone))
            {
                current.Remove(bone);
                Apply(session, current, additive: true, removed: new[] { bone });
                return;
            }
            current.Remove(bone);
            current.Add(bone);
            Apply(session, current, additive, removed: null);
        }

        /// <summary>部位の見出しをクリックしたとき: 部位のボーン（割り当てのあるもの）をまとめて選ぶ（additive なら追加）。</summary>
        public static void SelectPart(EditSession session, HumanPart part, bool additive)
        {
            if (session == null) return;
            var current = additive ? GetSelected(session) : new List<HumanBodyBones>();
            foreach (var b in BodyMapLayout.GetBonesOfPart(part))
            {
                if (!IsMapped(session, b)) continue;
                current.Remove(b);
                current.Add(b);
            }
            Apply(session, current, additive, removed: null);
        }

        /// <summary>選んだボーンの部位（重複を除き、選んだ順）。</summary>
        public static List<HumanPart> GetSelectedParts(EditSession session)
        {
            var parts = new List<HumanPart>();
            foreach (var b in GetSelected(session))
            {
                HumanPart p;
                try { p = MuscleMap.GetPartOfBone(b); }
                catch (ArgumentOutOfRangeException) { continue; }
                if (!parts.Contains(p)) parts.Add(p);
            }
            return parts;
        }

        private static void Apply(EditSession session, List<HumanBodyBones> bones, bool additive, IReadOnlyList<HumanBodyBones> removed)
        {
            var sel = session.Viewport.Selection;
            var doc = session.Document;
            var paths = new List<string>();
            if (additive)
            {
                // Humanoid でないボーン（Generic のパス）の選択は残す
                foreach (var p in sel.BonePaths)
                    if (PoseChannelSets.FindHumanBone(session.Avatar, p) < 0) paths.Add(p);
            }
            foreach (var b in bones)
            {
                string path = GetBonePath(session, b);
                if (path != null && !paths.Contains(path)) paths.Add(path);
            }
            int active = bones.Count > 0 ? (int)bones[bones.Count - 1] : SelectionState.NoHumanBone;

            var tracks = new List<TrackId>();
            if (additive) tracks.AddRange(sel.Tracks);
            if (removed != null)
            {
                var drop = new List<TrackId>();
                foreach (var b in removed) CollectTracks(doc, b, drop);
                tracks.RemoveAll(drop.Contains);
            }
            foreach (var b in bones) CollectTracks(doc, b, tracks);
            sel.SetBones(paths, active);
            sel.SetTracks(tracks);
        }
    }
}
