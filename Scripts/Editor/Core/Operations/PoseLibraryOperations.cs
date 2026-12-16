using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// ポーズライブラリの操作（IM5。UnityEditor に依存する Core の部分）: チャンネル値からの作成、
    /// .anim からの取り込み、他のアバターへの対応づけ（名前の対応と警告）、左右反転、部位の限定。
    /// ファイルの読み書きは <see cref="PoseFileIO"/>、サムネイルは <see cref="PoseThumbnails"/>、パスは <see cref="PosePathUtil"/>。
    /// 強さのブレンドと仮ポーズ / キーへの書き込みは Features の PoseLibraryApply が <c>PoseBlend</c> を使って行う
    /// （Features は Core より上のため、Core からは PoseBlend を呼ばない）。
    /// </summary>
    public static class PoseLibraryOperations
    {
        public const string NoChannelsKey = "op.poseLib.noChannels";
        public const string SaveFailedKey = "op.poseLib.saveFailed";
        public const string LoadFailedKey = "op.poseLib.loadFailed";
        public const string NoClipKey = "op.poseLib.noClip";
        public const string ClipNoValuesKey = "op.poseLib.clipNoValues";
        public const string MissingKey = "op.poseLib.missing";
        public const string NotHumanoidKey = "op.poseLib.notHumanoid";
        public const string MirrorGenericSkippedKey = "op.poseLib.mirrorGenericSkipped";

        // ---------------- 作成 ----------------

        /// <summary>
        /// チャンネル値から .denpose の中身を作る。parts に含まれないチャンネルと IK ゴール（Foot IK が再生成するもの）、NaN は入れない。
        /// 入れるものが無ければ null。
        /// </summary>
        public static DenPoseFile Create(IReadOnlyChannelValues values, string name, PoseParts parts, IEnumerable<string> tags = null,
            bool humanoid = false, string sourceAvatar = null)
        {
            if (values == null) return null;
            var channels = new List<ChannelId>();
            foreach (var kv in values)
            {
                var ch = kv.Key;
                if (!ch.IsValid || ch.Kind == ChannelKind.IkGoal) continue;
                if (float.IsNaN(kv.Value) || float.IsInfinity(kv.Value)) continue;
                if (!PosePartsUtil.Includes(parts, ch)) continue;
                channels.Add(ch);
            }
            if (channels.Count == 0) return null;
            channels.Sort();
            var file = new DenPoseFile
            {
                name = name ?? string.Empty,
                humanoid = humanoid,
                parts = (int)parts,
                created = DateTime.Now.ToString("s"),
                sourceAvatar = sourceAvatar ?? string.Empty,
            };
            foreach (var ch in channels) file.entries.Add(new DenPoseEntry { c = ch.ToStableString(), v = values[ch] });
            if (tags != null) foreach (var t in tags) AddTag(file, t);
            return file;
        }

        /// <summary>タグを足す（空白を詰め、空と重複は無視）。足したら true。</summary>
        public static bool AddTag(DenPoseFile file, string tag)
        {
            if (file == null || string.IsNullOrWhiteSpace(tag)) return false;
            tag = tag.Trim();
            file.tags = file.tags ?? new List<string>();
            foreach (var t in file.tags) if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) return false;
            file.tags.Add(tag);
            return true;
        }

        /// <summary>「a, b、c」のようなタグの入力を分ける（カンマ、読点、空白で区切る）。</summary>
        public static List<string> ParseTags(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return result;
            foreach (var part in text.Split(new[] { ',', '、', '，', ' ', '　', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                if (p.Length > 0 && !result.Contains(p)) result.Add(p);
            }
            return result;
        }

        /// <summary>
        /// 既存の .anim の時刻 time のポーズから .denpose の中身を作る（取り込み）。クリップにカーブのあるチャンネルだけが入る。
        /// 値が無ければ null。avatarRoot を渡すと Missing パスなどの検査もする（値の取り出しには影響しない）。
        /// </summary>
        public static DenPoseFile FromClip(AnimationClip clip, float time, PoseParts parts, string name = null, GameObject avatarRoot = null)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            var read = ClipReader.Read(clip, avatarRoot);
            var values = new ChannelValues();
            bool humanoid = false;
            foreach (var t in read.Document.Tracks)
            {
                if (t.Passthrough || t.Curve.Count == 0) continue;
                values.Set(t.Channel, t.Curve.Evaluate(time));
                if (t.Channel.IsHumanoid) humanoid = true;
            }
            return Create(values, string.IsNullOrEmpty(name) ? clip.name : name, parts, null, humanoid, null);
        }

        // ---------------- 適用の準備 ----------------

        /// <summary>ファイルのチャンネル値（部位で絞る。読めないチャンネルの文字列は飛ばす）。</summary>
        public static ChannelValues ToValues(DenPoseFile file, PoseParts parts = PoseParts.All)
        {
            var values = new ChannelValues();
            if (file?.entries == null) return values;
            foreach (var e in file.entries)
            {
                if (e == null || !ChannelId.TryParse(e.c, out var ch)) continue;
                if (float.IsNaN(e.v) || float.IsInfinity(e.v)) continue;
                if (!PosePartsUtil.Includes(parts, ch)) continue;
                values.Set(ch, e.v);
            }
            return values;
        }

        /// <summary>
        /// ポーズを avatar に適用する準備をする: 部位で絞り、必要なら左右反転し、このアバターに無いチャンネル（Generic のパス、BlendShape、
        /// Humanoid でないアバターへの Humanoid のチャンネル）を除いて <see cref="PoseApplyPlan.Missing"/> に書く。
        /// avatar が null なら対応づけはしない（絞りと反転だけ）。
        /// </summary>
        public static PoseApplyPlan Prepare(DenPoseFile file, AvatarContext avatar, PoseApplyOptions options = null)
        {
            options = options ?? new PoseApplyOptions();
            var plan = new PoseApplyPlan();
            var values = ToValues(file, options.Parts);
            GenericMirrorContext generic = null;
            if (options.Mirror)
            {
                bool hasTransforms = false;
                foreach (var kv in values)
                    if (kv.Key.Kind == ChannelKind.Binding && kv.Key.Binding.IsTransform) { hasTransforms = true; break; }
                if (hasTransforms) generic = GenericMirrorContext.Create(avatar);
                plan.GenericMirrorSkipped = hasTransforms && generic == null;
                values = MirrorValues(values, generic);
            }

            var missing = new HashSet<string>(StringComparer.Ordinal);
            var order = new List<string>();
            var root = avatar != null && avatar.IsAlive ? avatar.Root : null;
            bool humanoidAvatar = avatar == null || avatar.IsHumanoid;
            foreach (var kv in values)
            {
                var ch = kv.Key;
                if (ch.IsHumanoid)
                {
                    if (!humanoidAvatar) { plan.SkippedHumanoidCount++; continue; }
                    plan.Values.Set(ch, kv.Value);
                    continue;
                }
                if (root != null && !ExistsOn(root, ch, out string what))
                {
                    plan.MissingChannelCount++;
                    if (missing.Add(what)) order.Add(what);
                    continue;
                }
                plan.Values.Set(ch, kv.Value);
            }
            plan.Missing.AddRange(order);
            return plan;
        }

        /// <summary>
        /// 値を左右反転する（Humanoid は <see cref="HumanoidMirror"/>、Generic の Transform は generic があれば <see cref="GenericMirror"/>、
        /// BlendShape とそのほかはそのまま）。generic が無いと Generic の Transform は落とす。
        /// </summary>
        public static ChannelValues MirrorValues(IReadOnlyChannelValues values, GenericMirrorContext generic)
        {
            var result = HumanoidMirror.Mirror(values, false);
            var transforms = new ChannelValues();
            foreach (var kv in values)
            {
                var ch = kv.Key;
                if (ch.IsHumanoid) continue;
                if (ch.Kind == ChannelKind.Binding && ch.Binding.IsTransform) transforms.Set(ch, kv.Value);
                else result.Set(ch, kv.Value);
            }
            if (generic != null && transforms.Count > 0) generic.Mirror.MirrorChannels(transforms, generic.BindWorkspace, transforms, result);
            return result;
        }

        /// <summary>Binding のチャンネルがアバターに存在するか。what には無いものの表示（パス、または BlendShape の名前）を返す。</summary>
        public static bool ExistsOn(GameObject root, ChannelId channel, out string what)
        {
            what = null;
            if (root == null || channel.Kind != ChannelKind.Binding) return true;
            var b = channel.Binding;
            string path = b.Path;
            var t = string.IsNullOrEmpty(path) ? root.transform : root.transform.Find(path);
            if (t == null)
            {
                what = path;
                return false;
            }
            if (b.IsBlendShape)
            {
                var smr = t.GetComponent<SkinnedMeshRenderer>();
                string shape = b.PropertyName.Substring("blendShape.".Length);
                if (smr == null || smr.sharedMesh == null || smr.sharedMesh.GetBlendShapeIndex(shape) < 0)
                {
                    what = shape;
                    return false;
                }
            }
            return true;
        }

        /// <summary>飛ばしたものの警告を結果に足す（無ければ何もしない）。</summary>
        public static void AddWarnings(OperationResult result, PoseApplyPlan plan)
        {
            if (result == null || plan == null) return;
            if (plan.MissingChannelCount > 0) result.AddWarning(MissingKey, plan.MissingChannelCount, Summarize(plan.Missing, 5));
            if (plan.SkippedHumanoidCount > 0) result.AddWarning(NotHumanoidKey, plan.SkippedHumanoidCount);
            if (plan.GenericMirrorSkipped) result.AddWarning(MirrorGenericSkippedKey);
        }

        /// <summary>先頭の max 個を "a, b, c, …" の形にする。</summary>
        public static string Summarize(IReadOnlyList<string> items, int max)
        {
            if (items == null || items.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            for (int i = 0; i < items.Count && i < max; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(string.IsNullOrEmpty(items[i]) ? "(root)" : items[i]);
            }
            if (items.Count > max) sb.Append(", ...");
            return sb.ToString();
        }
    }
}
