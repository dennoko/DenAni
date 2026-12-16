using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Polish
{
    /// <summary>オーバーラップの設定（ドラッグは同じ処理の設定違い。<see cref="OverlapSettings.Overlap"/>、<see cref="OverlapSettings.Drag"/>）。</summary>
    public sealed class OverlapSettings
    {
        /// <summary>1 段目の遅れ（フレーム）。</summary>
        public float LagFrames = 2f;
        /// <summary>段ごとの遅れの倍率。1 で等間隔、1 より大きいと末端ほど遅れが開く（ドラッグ）。</summary>
        public float LagGrowth = 1f;
        /// <summary>1 段目の効き（0 = 変化なし、1 = 親の遅れた動きを完全に引き継ぐ）。</summary>
        public float Amount = 0.7f;
        /// <summary>段ごとの効きの倍率（減衰）。</summary>
        public float Falloff = 0.85f;
        public bool UseRange;
        public int StartFrame;
        public int EndFrame;
        /// <summary>結果のキーを、見た目をほぼ保ったまま間引く（フレームごとに打ったキーを削る）。</summary>
        public bool Simplify = true;
        /// <summary>対象のトラック（選択したボーンの回転のトラック。null なら対象なし）。</summary>
        public HashSet<TrackId> TrackIds;

        /// <summary>オーバーラップ（追従）: 髪、耳、尻尾のように、遅れて付いてきて少しずつ収まる。</summary>
        public static OverlapSettings Overlap() => new OverlapSettings { LagFrames = 2f, LagGrowth = 1f, Amount = 0.7f, Falloff = 0.85f };
        /// <summary>ドラッグ（引きずり）: 末端ほど大きく遅れる。</summary>
        public static OverlapSettings Drag() => new OverlapSettings { LagFrames = 3f, LagGrowth = 1.4f, Amount = 1f, Falloff = 1f };

        public OverlapSettings Clone()
        {
            var c = (OverlapSettings)MemberwiseClone();
            c.TrackIds = TrackIds != null ? new HashSet<TrackId>(TrackIds) : null;
            return c;
        }
    }

    /// <summary>
    /// オーバーラップ / ドラッグ（P2-POL-01、02）。選んだボーン（Generic の Transform の回転。Humanoid の Muscle も可）に、
    /// 親の回転カーブを時間方向にずらして重ねる。
    /// <list type="bullet">
    /// <item>階層は Transform のパス（親のパスが子のパスの先頭）で決める。選んだボーンのうち祖先にあたるものの数 + 1 が「段」。
    /// 駆動元（ドライバー）は、選んでいない最も近い祖先で、回転のトラックがドキュメントにあるもの。</item>
    /// <item>クォータニオン: <c>R(t) = Slerp(I, Qd(t-l[n-1])^-1 * Qd(t-l[n]), a[n]) * own(t)</c>。段ごとの差分を使うので、段が増えるほど親から遅れて見える。
    /// Euler: <c>own(t) + a[n] * (Ed(t-l[n]) - Ed(t-l[n-1]))</c>。</item>
    /// <item>ドライバーが無いボーン（Humanoid の Muscle を含む）は、自分のカーブを遅らせて混ぜる: <c>lerp(own(t), own(t-l[n]), a[n])</c>。</item>
    /// </list>
    /// 範囲内はフレームごとにキーを打ち直す（Ease None。範囲外のキーは変えない）。評価は必ず <see cref="Curve.Evaluate"/>（ease を含む）。
    /// 保護範囲（denani.protected）のフレームは元の値のままにする。ドキュメントは変えない。
    /// </summary>
    public static class OverlapOperation
    {
        public const string LabelKey = "cmd.polish.overlap";
        public const string NoBonesKey = "features.polish.overlap.noBones";
        public const string NoDriverKey = "features.polish.overlap.noDriver";
        public const string MissingAxisKey = "features.polish.overlap.missingAxis";

        private enum BoneKind { Quaternion, Euler, Scalar }

        private sealed class Bone
        {
            public BoneKind Kind;
            public string Path;
            public string BaseName;
            public IReadOnlyTrack[] Tracks;
            public int Level;
            public Bone Driver;
        }

        public static PolishResult Compute(IReadOnlyClipDocument doc, OverlapSettings s, ReductionContext context = null)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            s = s ?? new OverlapSettings();
            var result = new PolishResult { LabelKey = LabelKey };
            var selected = CollectBones(doc, s.TrackIds, result);
            if (selected.Count == 0)
            {
                if (!result.Warnings.Contains(NoBonesKey)) result.Warnings.Add(NoBonesKey);
                return result;
            }
            AssignLevelsAndDrivers(doc, selected, result);

            float rate = doc.FrameRate > 0f ? doc.FrameRate : 60f;
            int sf = s.UseRange ? Math.Max(0, s.StartFrame) : 0;
            int ef = s.UseRange ? Math.Min(doc.LengthFrames, s.EndFrame) : doc.LengthFrames;
            if (ef <= sf) return result;
            float t0 = sf / rate, t1 = ef / rate;

            foreach (var bone in selected)
            {
                float lagFrames = CumulativeLag(s, bone.Level);
                float prevLagFrames = CumulativeLag(s, bone.Level - 1);
                float amount = s.Amount * (float)Math.Pow(Math.Max(0f, s.Falloff), bone.Level - 1);
                var prot = PolishCommon.ProtectedFor(doc, FirstTrack(bone).Id);
                int n = ef - sf + 1;
                int slots = bone.Tracks.Length;
                var values = new float[slots][];
                for (int i = 0; i < slots; i++) values[i] = new float[n];
                float maxDelta = 0f;
                var own = new float[slots];
                var res = new float[slots];
                for (int f = sf; f <= ef; f++)
                {
                    float t = f / rate;
                    EvalOwn(bone, t, own);
                    if (PolishCommon.InAny(prot, t) || amount == 0f) Array.Copy(own, res, slots);
                    else Compose(bone, t, lagFrames / rate, prevLagFrames / rate, amount, own, res);
                    for (int i = 0; i < slots; i++) values[i][f - sf] = res[i];
                    float d = Delta(bone.Kind, own, res);
                    if (d > maxDelta) maxDelta = d;
                }
                if (maxDelta < 1e-6f) continue;
                for (int i = 0; i < slots; i++)
                {
                    var track = bone.Tracks[i];
                    if (track == null) continue;
                    var keys = new List<Key>();
                    foreach (var k in track.Curve.Keys)
                        if (k.Time < t0 - 1e-5f || k.Time > t1 + 1e-5f) keys.Add(k);
                    for (int f = sf; f <= ef; f++) keys.Add(new Key(f / rate, values[i][f - sf]));
                    var change = PolishCommon.MakeChange(track, keys, true, maxDelta);
                    if (change != null) result.Changes.Add(change);
                }
            }
            if (s.Simplify) PolishCommon.Simplify(doc, result, context);
            return result;
        }

        private static IReadOnlyTrack FirstTrack(Bone b)
        {
            foreach (var t in b.Tracks) if (t != null) return t;
            return null;
        }

        private static float CumulativeLag(OverlapSettings s, int level)
        {
            float lag = 0f;
            for (int i = 1; i <= level; i++) lag += s.LagFrames * (float)Math.Pow(Math.Max(0f, s.LagGrowth), i - 1);
            return lag;
        }

        // ---- ボーンの収集 ----

        private static List<Bone> CollectBones(IReadOnlyClipDocument doc, ICollection<TrackId> ids, PolishResult result)
        {
            var bones = new List<Bone>();
            if (ids == null) return bones;
            var map = new Dictionary<string, Bone>();
            var tracks = PolishCommon.CollectTracks(doc, ids, null, result);
            foreach (var t in tracks)
            {
                if (t.Channel.Kind == ChannelKind.Muscle)
                {
                    bones.Add(new Bone { Kind = BoneKind.Scalar, Path = null, Tracks = new[] { t } });
                    continue;
                }
                if (!TrackGroupRules.TryClassify(t.Channel, out var gid, out var kind, out int slot)) continue;
                if (kind != TrackGroupKind.Quaternion && kind != TrackGroupKind.Euler) continue;
                var b = t.Channel.Binding;
                if (!map.TryGetValue(gid.Value, out var bone))
                {
                    bone = new Bone
                    {
                        Kind = kind == TrackGroupKind.Quaternion ? BoneKind.Quaternion : BoneKind.Euler,
                        Path = b.Path,
                        BaseName = BaseOf(b.PropertyName),
                        Tracks = new IReadOnlyTrack[kind == TrackGroupKind.Quaternion ? 4 : 3],
                    };
                    map.Add(gid.Value, bone);
                    bones.Add(bone);
                }
                if (slot >= 0 && slot < bone.Tracks.Length) bone.Tracks[slot] = t;
            }
            // クォータニオンは 4 成分そろっていないと扱えない（足りない成分はドキュメントから補う）
            for (int i = bones.Count - 1; i >= 0; i--)
            {
                var bone = bones[i];
                if (bone.Kind != BoneKind.Quaternion) continue;
                for (int k = 0; k < 4; k++)
                    if (bone.Tracks[k] == null && doc.TryGetTrackByChannel(ChannelId.ForBinding(bone.Path, BindingKeyTypeName(), bone.BaseName + "." + "xyzw"[k]), out var found) && !found.Passthrough && !found.Locked)
                        bone.Tracks[k] = found;
                bool full = true;
                foreach (var t in bone.Tracks) if (t == null) full = false;
                if (!full)
                {
                    bones.RemoveAt(i);
                    if (!result.Warnings.Contains(MissingAxisKey)) result.Warnings.Add(MissingAxisKey);
                }
            }
            return bones;
        }

        private static string BindingKeyTypeName() => BindingKey.TransformTypeName;

        private static string BaseOf(string property) => property.Length > 2 ? property.Substring(0, property.Length - 2) : property;

        private static void AssignLevelsAndDrivers(IReadOnlyClipDocument doc, List<Bone> selected, PolishResult result)
        {
            foreach (var bone in selected)
            {
                bone.Level = 1;
                if (bone.Path == null) continue;
                foreach (var other in selected)
                    if (other != bone && other.Path != null && IsAncestor(other.Path, bone.Path)) bone.Level++;
                bone.Driver = FindDriver(doc, selected, bone);
                if (bone.Driver == null && !result.Warnings.Contains(NoDriverKey)) result.Warnings.Add(NoDriverKey);
            }
        }

        private static bool IsAncestor(string ancestor, string path) =>
            ancestor.Length == 0 ? path.Length > 0 : path.Length > ancestor.Length && path.StartsWith(ancestor, StringComparison.Ordinal) && path[ancestor.Length] == '/';

        private static Bone FindDriver(IReadOnlyClipDocument doc, List<Bone> selected, Bone bone)
        {
            var path = bone.Path;
            while (!string.IsNullOrEmpty(path))
            {
                int slash = path.LastIndexOf('/');
                path = slash >= 0 ? path.Substring(0, slash) : string.Empty;
                if (path.Length == 0) break;
                bool isSelected = false;
                foreach (var o in selected) if (o.Path == path) { isSelected = true; break; }
                if (isSelected) continue;
                var driver = LoadBone(doc, path, bone.Kind);
                if (driver != null) return driver;
            }
            return null;
        }

        private static Bone LoadBone(IReadOnlyClipDocument doc, string path, BoneKind kind)
        {
            if (kind == BoneKind.Quaternion)
            {
                var tracks = new IReadOnlyTrack[4];
                for (int i = 0; i < 4; i++)
                {
                    if (!doc.TryGetTrackByChannel(ChannelId.ForBinding(path, BindingKeyTypeName(), "m_LocalRotation." + "xyzw"[i]), out var t) || t.Passthrough || t.Curve.Count == 0) return null;
                    tracks[i] = t;
                }
                return new Bone { Kind = BoneKind.Quaternion, Path = path, BaseName = "m_LocalRotation", Tracks = tracks };
            }
            if (kind == BoneKind.Euler)
            {
                foreach (var baseName in new[] { "localEulerAnglesRaw", "localEulerAngles" })
                {
                    var tracks = new IReadOnlyTrack[3];
                    bool any = false;
                    for (int i = 0; i < 3; i++)
                        if (doc.TryGetTrackByChannel(ChannelId.ForBinding(path, BindingKeyTypeName(), baseName + "." + "xyz"[i]), out var t) && !t.Passthrough && t.Curve.Count > 0)
                        {
                            tracks[i] = t;
                            any = true;
                        }
                    if (any) return new Bone { Kind = BoneKind.Euler, Path = path, BaseName = baseName, Tracks = tracks };
                }
            }
            return null;
        }

        // ---- 評価 ----

        private static void EvalOwn(Bone b, float t, float[] values)
        {
            for (int i = 0; i < b.Tracks.Length; i++) values[i] = b.Tracks[i] != null ? b.Tracks[i].Curve.Evaluate(t) : 0f;
        }

        private static Quaternion QuatAt(Bone b, float t)
        {
            var q = new Quaternion(b.Tracks[0].Curve.Evaluate(t), b.Tracks[1].Curve.Evaluate(t), b.Tracks[2].Curve.Evaluate(t), b.Tracks[3].Curve.Evaluate(t));
            float m = (float)Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-6f) return Quaternion.identity;
            return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        private static float EulerAt(Bone b, int slot, float t) =>
            slot < b.Tracks.Length && b.Tracks[slot] != null ? b.Tracks[slot].Curve.Evaluate(t) : 0f;

        private static void Compose(Bone bone, float t, float lag, float prevLag, float amount, float[] own, float[] res)
        {
            switch (bone.Kind)
            {
                case BoneKind.Quaternion:
                {
                    var q = Normalize(new Quaternion(own[0], own[1], own[2], own[3]));
                    Quaternion r;
                    if (bone.Driver != null && bone.Driver.Kind == BoneKind.Quaternion)
                    {
                        var d = Quaternion.Inverse(QuatAt(bone.Driver, t - prevLag)) * QuatAt(bone.Driver, t - lag);
                        r = Quaternion.SlerpUnclamped(Quaternion.identity, d, amount) * q;
                    }
                    else
                    {
                        var delayed = QuatAt(bone, t - lag);
                        if (Quaternion.Dot(delayed, q) < 0f) delayed = new Quaternion(-delayed.x, -delayed.y, -delayed.z, -delayed.w);
                        r = Quaternion.SlerpUnclamped(q, delayed, amount);
                    }
                    r = Normalize(r);
                    if (Quaternion.Dot(r, q) < 0f) r = new Quaternion(-r.x, -r.y, -r.z, -r.w);
                    res[0] = r.x; res[1] = r.y; res[2] = r.z; res[3] = r.w;
                    break;
                }
                case BoneKind.Euler:
                    for (int i = 0; i < res.Length; i++)
                    {
                        if (bone.Driver != null && bone.Driver.Kind == BoneKind.Euler)
                            res[i] = own[i] + amount * (EulerAt(bone.Driver, i, t - lag) - EulerAt(bone.Driver, i, t - prevLag));
                        else
                            res[i] = own[i] + amount * (EvalSelf(bone, i, t - lag) - own[i]);
                    }
                    break;
                default:
                    res[0] = own[0] + amount * (EvalSelf(bone, 0, t - lag) - own[0]);
                    break;
            }
        }

        private static float EvalSelf(Bone b, int slot, float t) => b.Tracks[slot] != null ? b.Tracks[slot].Curve.Evaluate(t) : 0f;

        private static Quaternion Normalize(Quaternion q)
        {
            float m = (float)Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m < 1e-6f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        /// <summary>変化の大きさ（回転は度、そのほかは値のまま）。</summary>
        private static float Delta(BoneKind kind, float[] a, float[] b)
        {
            if (kind == BoneKind.Quaternion)
                return Quaternion.Angle(Normalize(new Quaternion(a[0], a[1], a[2], a[3])), Normalize(new Quaternion(b[0], b[1], b[2], b[3])));
            float m = 0f;
            for (int i = 0; i < a.Length; i++) m = Math.Max(m, Math.Abs(b[i] - a[i]));
            return m;
        }
    }
}
