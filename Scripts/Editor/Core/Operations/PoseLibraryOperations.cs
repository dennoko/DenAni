using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Model.Channels;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>.denpose の 1 つのチャンネルの値。</summary>
    [Serializable]
    public sealed class DenPoseEntry
    {
        /// <summary>チャンネルの安定した文字列（<see cref="ChannelId.ToStableString"/>）。</summary>
        public string c;
        /// <summary>値。</summary>
        public float v;
    }

    /// <summary>
    /// ポーズライブラリのファイル（.denpose。JSON）の中身（IM5）。Humanoid は Muscle と RootT / RootQ、Generic は Transform のパス付きの値、
    /// BlendShape は名前付きの値を持つ。サムネイルは小さな PNG を Base64 で持つ（無くてもよい）。
    /// </summary>
    [Serializable]
    public sealed class DenPoseFile
    {
        public const int CurrentVersion = 1;
        public const string Extension = ".denpose";

        public int version = CurrentVersion;
        public string name = string.Empty;
        public List<string> tags = new List<string>();
        public bool favorite;
        /// <summary>保存したアバターが Humanoid だったか。</summary>
        public bool humanoid;
        /// <summary>保存した部位（<see cref="PoseParts"/>）。</summary>
        public int parts = (int)PoseParts.All;
        /// <summary>保存した日時（ISO 8601）。</summary>
        public string created = string.Empty;
        /// <summary>保存したアバターの名前（参考）。</summary>
        public string sourceAvatar = string.Empty;
        public List<DenPoseEntry> entries = new List<DenPoseEntry>();
        /// <summary>サムネイルの PNG（Base64。空ならサムネイル無し）。</summary>
        public string thumbnailPng = string.Empty;

        public PoseParts Parts => (PoseParts)parts;

        public bool HasThumbnail => !string.IsNullOrEmpty(thumbnailPng);
    }

    /// <summary>ライブラリの 1 件（ファイルのパスと中身）。</summary>
    public sealed class PoseLibraryEntry
    {
        public PoseLibraryEntry(string assetPath, DenPoseFile file)
        {
            AssetPath = assetPath;
            File = file;
        }

        /// <summary>プロジェクトからのパス（"Assets/…/x.denpose"）。</summary>
        public string AssetPath { get; }
        public DenPoseFile File { get; }
        public string DisplayName => string.IsNullOrEmpty(File.name) ? Path.GetFileNameWithoutExtension(AssetPath) : File.name;
    }

    /// <summary>ポーズを適用するときの指定。</summary>
    public sealed class PoseApplyOptions
    {
        /// <summary>適用する部位。</summary>
        public PoseParts Parts = PoseParts.All;
        /// <summary>左右反転して適用するか。</summary>
        public bool Mirror;
    }

    /// <summary>適用の準備の結果: アバターに合わせたチャンネル値と、飛ばしたものの一覧。</summary>
    public sealed class PoseApplyPlan
    {
        /// <summary>適用するチャンネル値（ブレンド前の「ポーズ」そのもの。PoseBlend などにそのまま渡せる）。</summary>
        public ChannelValues Values { get; } = new ChannelValues();
        /// <summary>このアバターに無くて飛ばした対象（パスや BlendShape の名前。重複なし）。</summary>
        public List<string> Missing { get; } = new List<string>();
        /// <summary>飛ばしたチャンネルの数。</summary>
        public int MissingChannelCount { get; internal set; }
        /// <summary>Humanoid のポーズを Humanoid でないアバターに適用しようとして飛ばしたチャンネルの数。</summary>
        public int SkippedHumanoidCount { get; internal set; }
        /// <summary>Generic のボーンを反転できなかったか（反転を求めたがミラーの文脈が作れなかった）。</summary>
        public bool GenericMirrorSkipped { get; internal set; }
    }

    /// <summary>
    /// ポーズライブラリの操作（IM5。UnityEditor に依存する Core の部分）: .denpose の保存・読み込み・一覧、チャンネル値からの作成、
    /// .anim からの取り込み、他のアバターへの対応づけ（名前の対応と警告）、左右反転、部位の限定。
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

        // ---------------- JSON と保存 ----------------

        /// <summary>JSON にする（見やすい整形）。</summary>
        public static string ToJson(DenPoseFile file)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            return JsonUtility.ToJson(file, true);
        }

        /// <summary>JSON から読む。壊れていたり新しすぎるバージョンなら false。</summary>
        public static bool TryFromJson(string json, out DenPoseFile file, out string error)
        {
            file = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json)) { error = "empty"; return false; }
            try
            {
                file = JsonUtility.FromJson<DenPoseFile>(json);
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
            if (file == null || file.entries == null) { error = "invalid"; file = null; return false; }
            if (file.version > DenPoseFile.CurrentVersion) { error = "version " + file.version; file = null; return false; }
            file.tags = file.tags ?? new List<string>();
            file.name = file.name ?? string.Empty;
            file.thumbnailPng = file.thumbnailPng ?? string.Empty;
            return true;
        }

        /// <summary>ファイルから読む（Assets からのパスでも絶対パスでもよい）。</summary>
        public static OperationResult Load(string path, out DenPoseFile file)
        {
            file = null;
            try
            {
                string text = File.ReadAllText(ToAbsolute(path), Encoding.UTF8);
                if (!TryFromJson(text, out file, out string error)) return OperationResult.Error(LoadFailedKey, error);
                return OperationResult.NoChange();
            }
            catch (Exception e)
            {
                return OperationResult.Error(LoadFailedKey, e.Message);
            }
        }

        /// <summary>assetPath（Assets からのパス）に保存し、アセットとして取り込む。</summary>
        public static OperationResult Save(DenPoseFile file, string assetPath)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            try
            {
                string abs = ToAbsolute(assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(abs));
                File.WriteAllText(abs, ToJson(file), new UTF8Encoding(false));
                if (assetPath.StartsWith("Assets", StringComparison.Ordinal)) AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                return OperationResult.NoChange();
            }
            catch (Exception e)
            {
                return OperationResult.Error(SaveFailedKey, e.Message);
            }
        }

        /// <summary>新しいポーズを設定の保存先と名前の形式に従って保存する。保存したパスを assetPath に返す。</summary>
        public static OperationResult SaveNew(DenPoseFile file, out string assetPath)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            var settings = DenAniProjectSettings.instance;
            assetPath = BuildNewPath(DenAniProjectSettings.NormalizePoseFolder(settings.PoseLibraryFolder), settings.PoseNamePattern, file.name, DateTime.Now,
                p => File.Exists(ToAbsolute(p)));
            return Save(file, assetPath);
        }

        /// <summary>
        /// 保存先のパスを作る。pattern の {name}（ファイル名に使えない文字は '_' に）と {date}（yyyyMMdd_HHmmss）を置き換え、
        /// exists が true を返すときは "_2"、"_3" … を足す。
        /// </summary>
        public static string BuildNewPath(string folder, string pattern, string name, DateTime now, Func<string, bool> exists)
        {
            if (string.IsNullOrWhiteSpace(pattern)) pattern = DenAniProjectSettings.DefaultPoseNamePattern;
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? "Pose" : name);
            string stem = SanitizeFileName(pattern.Replace("{name}", safeName).Replace("{date}", now.ToString("yyyyMMdd_HHmmss")));
            if (string.IsNullOrEmpty(stem)) stem = "Pose";
            string path = folder.TrimEnd('/') + "/" + stem + DenPoseFile.Extension;
            for (int i = 2; exists != null && exists(path) && i < 10000; i++)
                path = folder.TrimEnd('/') + "/" + stem + "_" + i + DenPoseFile.Extension;
            return path;
        }

        /// <summary>ファイル名に使えない文字を '_' に直す。</summary>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var sb = new StringBuilder(name.Length);
            var invalid = Path.GetInvalidFileNameChars();
            foreach (char c in name.Trim())
                sb.Append(Array.IndexOf(invalid, c) >= 0 || c == '/' || c == '\\' ? '_' : c);
            return sb.ToString();
        }

        /// <summary>フォルダの中（サブフォルダを含む）の .denpose をすべて読む。読めないファイルは飛ばす。名前順。</summary>
        public static List<PoseLibraryEntry> Scan(string folder)
        {
            var result = new List<PoseLibraryEntry>();
            if (string.IsNullOrEmpty(folder)) return result;
            string abs = ToAbsolute(folder);
            if (!Directory.Exists(abs)) return result;
            foreach (var file in Directory.GetFiles(abs, "*" + DenPoseFile.Extension, SearchOption.AllDirectories))
            {
                try
                {
                    if (!TryFromJson(File.ReadAllText(file, Encoding.UTF8), out var pose, out _)) continue;
                    result.Add(new PoseLibraryEntry(ToAssetPath(file), pose));
                }
                catch (Exception) { /* 読めないものは一覧に出さない */ }
            }
            result.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>ポーズの名前・タグ・お気に入りの変更を同じファイルに書く（サムネイルと値は保つ）。</summary>
        public static OperationResult UpdateMetadata(string assetPath, Action<DenPoseFile> edit)
        {
            var r = Load(assetPath, out var file);
            if (!r.Success) return r;
            edit?.Invoke(file);
            return Save(file, assetPath);
        }

        /// <summary>ファイルを削除する（アセットとして）。成功したら true。</summary>
        public static bool Delete(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            if (assetPath.StartsWith("Assets", StringComparison.Ordinal)) return AssetDatabase.DeleteAsset(assetPath);
            try { File.Delete(assetPath); return true; }
            catch (Exception) { return false; }
        }

        // ---------------- サムネイル ----------------

        /// <summary>サムネイルを設定する（PNG にして Base64 で持つ）。texture が null なら外す。</summary>
        public static void SetThumbnail(DenPoseFile file, Texture2D texture)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            if (texture == null) { file.thumbnailPng = string.Empty; return; }
            try { file.thumbnailPng = Convert.ToBase64String(texture.EncodeToPNG()); }
            catch (Exception) { file.thumbnailPng = string.Empty; }
        }

        /// <summary>サムネイルのテクスチャを作る（呼び出し側が破棄する）。無い、または壊れていれば null。</summary>
        public static Texture2D CreateThumbnailTexture(DenPoseFile file)
        {
            if (file == null || !file.HasThumbnail) return null;
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                if (tex.LoadImage(Convert.FromBase64String(file.thumbnailPng))) return tex;
                UnityEngine.Object.DestroyImmediate(tex);
            }
            catch (Exception) { /* 壊れたサムネイルは無いものとする */ }
            return null;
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

        // ---------------- パス ----------------

        private static string ToAbsolute(string path)
        {
            if (Path.IsPathRooted(path)) return path;
            return Path.GetFullPath(Path.Combine(DenAniProjectSettings.ProjectRoot, path));
        }

        private static string ToAssetPath(string absolute)
        {
            string root = DenAniProjectSettings.ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            string p = absolute.Replace('\\', '/');
            return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p.Substring(root.Length) : p;
        }
    }
}
