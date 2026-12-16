using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.PoseLibrary
{
    /// <summary>
    /// ポーズライブラリ（IM5）の、セッションに対する操作: 今のフレームから保存、適用（強さのブレンド、部位の限定、左右反転、他のアバターへの対応づけ）。
    /// 値の準備は Core の <see cref="PoseLibraryOperations"/>、ブレンドは <see cref="PoseBlend"/>、書き込みは <see cref="MirrorOperation.ApplyValues"/>
    /// （仮ポーズ。オートキー ON ならキー 1 件）。
    /// <para>
    /// 他の機能（IM11 のポーズブレンド UI など）は、<see cref="Prepare"/> で得た <see cref="PoseApplyPlan.Values"/>（アバターに合わせたポーズ）を
    /// <see cref="PoseBlend.Blend"/> や <see cref="PoseBlend.ApplyToPending"/> に渡して使える。
    /// </para>
    /// </summary>
    public static class PoseLibraryApply
    {
        public const string LabelKey = "cmd.poseLibrary.apply";
        public const string NothingToApplyKey = "op.poseLib.nothingToApply";

        /// <summary>ポーズをセッションのアバターに合わせた値にする（部位の限定、反転、無いものの除外）。</summary>
        public static PoseApplyPlan Prepare(EditSession session, DenPoseFile file, PoseApplyOptions options = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            return PoseLibraryOperations.Prepare(file, session.Avatar, options);
        }

        /// <summary>ファイルを読んで <see cref="Prepare"/> する。読めなければ失敗の結果を result に返し、null を返す。</summary>
        public static PoseApplyPlan Prepare(EditSession session, string assetPath, PoseApplyOptions options, out OperationResult result)
        {
            result = PoseLibraryOperations.Load(assetPath, out var file);
            return result.Success ? Prepare(session, file, options) : null;
        }

        /// <summary>
        /// ポーズを今のフレームに適用する。strength は 0〜1（0 = 今のまま、1 = ポーズそのもの）。
        /// asKeys が false なら仮ポーズ、true ならキー（オートキー ON のとき）。
        /// </summary>
        public static OperationResult Apply(EditSession session, DenPoseFile file, PoseApplyOptions options, float strength, bool asKeys)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var plan = Prepare(session, file, options);
            var result = ApplyPlan(session, plan, strength, asKeys);
            PoseLibraryOperations.AddWarnings(result, plan);
            return result;
        }

        /// <summary>準備した値（<see cref="PoseApplyPlan.Values"/>）を strength でブレンドして今のフレームに書く。</summary>
        public static OperationResult ApplyPlan(EditSession session, PoseApplyPlan plan, float strength, bool asKeys)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (plan == null || plan.Values.Count == 0) return OperationResult.Error(NothingToApplyKey);
            float w = float.IsNaN(strength) ? 0f : Mathf.Clamp01(strength);
            var current = PoseBlend.SampleCurrent(session);
            // クリップにトラックの無い Generic のチャンネルは、アバターの初期値から混ぜる（それも無ければ強さが 1 のときだけ適用する）
            var pose = new ChannelValues();
            foreach (var kv in plan.Values)
            {
                var ch = kv.Key;
                if (!ch.IsHumanoid && !current.Contains(ch))
                {
                    if (ch.Kind == ChannelKind.Binding && session.Avatar != null && session.Avatar.InitialValues.TryGetValue(ch.Binding, out float init)) current.Set(ch, init);
                    else if (w >= 0.999f) current.Set(ch, kv.Value);
                    else continue;
                }
                pose.Set(ch, kv.Value);
            }
            var blended = PoseBlend.Blend(current, pose, w);
            var changed = new ChannelValues();
            foreach (var kv in blended)
            {
                if (current.TryGetValue(kv.Key, out var v) && Mathf.Approximately(v, kv.Value)) continue;
                changed.Set(kv.Key, kv.Value);
            }
            if (changed.Count == 0) return OperationResult.Error(NothingToApplyKey);
            return MirrorOperation.ApplyValues(session, changed, asKeys, LabelKey);
        }

        /// <summary>
        /// 今のフレームのポーズから .denpose の中身を作る（保存はしない）。Humanoid のセッションではカーブの無い Muscle を 0 で補う。
        /// withThumbnail が true なら <see cref="AvatarSnapshot"/> で撮った画像を付ける（撮れなくても作れる）。入れるものが無ければ null。
        /// </summary>
        public static DenPoseFile CaptureCurrent(EditSession session, string name, PoseParts parts, IEnumerable<string> tags, bool withThumbnail)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var values = PoseBlend.SampleCurrent(session);
            bool humanoid = PoseChannelSets.IsHumanoid(session);
            if (humanoid)
                foreach (var ch in HumanChannels.MuscleChannels)
                    if (!values.Contains(ch)) values.Set(ch, 0f);
            var avatar = session.Avatar;
            var file = PoseLibraryOperations.Create(values, name, parts, tags, humanoid, avatar != null ? avatar.Name : null);
            if (file != null && withThumbnail && avatar != null && avatar.IsAlive) AttachThumbnail(file, avatar.Root);
            return file;
        }

        /// <summary>アバターを撮ってサムネイルを付ける（設定の大きさ。撮れなければ何もしない）。付けたら true。</summary>
        public static bool AttachThumbnail(DenPoseFile file, GameObject avatarRoot)
        {
            int size = Mathf.Clamp(DenAniProjectSettings.instance.PoseThumbnailSize, 32, 512);
            var tex = AvatarSnapshot.Capture(avatarRoot, new AvatarSnapshotOptions { Width = size, Height = size, Transparent = true });
            if (tex == null) return false;
            try
            {
                PoseLibraryOperations.SetThumbnail(file, tex);
                return file.HasThumbnail;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        /// <summary>今のフレームのポーズを保存する（設定の保存先と名前の形式）。保存したパスを assetPath に返す。</summary>
        public static OperationResult SaveCurrent(EditSession session, string name, PoseParts parts, IEnumerable<string> tags, bool withThumbnail, out string assetPath)
        {
            assetPath = null;
            var file = CaptureCurrent(session, name, parts, tags, withThumbnail);
            if (file == null) return OperationResult.Error(PoseLibraryOperations.NoChannelsKey);
            return PoseLibraryOperations.SaveNew(file, out assetPath);
        }
    }
}
