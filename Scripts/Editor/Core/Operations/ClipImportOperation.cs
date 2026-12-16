using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>取り込んだ区間の位置の合わせ方。</summary>
    public enum ClipImportAlignment
    {
        /// <summary>そのまま（取り込み元の値をそのまま貼る）。</summary>
        AsIs = 0,
        /// <summary>Hips を合わせる（取り込み元の区間の最初の Hips の位置の XZ と向き（Y 軸まわり）を、今のクリップの貼る位置のものに揃える）。</summary>
        MatchHips = 1,
    }

    /// <summary>取り込みの指定。</summary>
    public sealed class ClipImportOptions
    {
        /// <summary>取り込み元の区間の最初のフレーム（取り込み元のフレームレートで数える）。</summary>
        public int SourceStartFrame;
        /// <summary>取り込み元の区間の最後のフレーム（含む）。</summary>
        public int SourceEndFrame;
        /// <summary>貼る位置（今のクリップのフレーム。通常は再生ヘッド）。</summary>
        public int DestinationFrame;
        public ClipImportAlignment Alignment = ClipImportAlignment.AsIs;
        /// <summary>貼った区間の最初と最後の N フレームで、元のクリップとブレンドする（0 でなし）。</summary>
        public int BlendFrames;
        /// <summary>取り込む部位。</summary>
        public PoseParts Parts = PoseParts.All;
    }

    /// <summary>
    /// 別のクリップの区間を、今のクリップの再生ヘッドの位置へ貼る（IM6）。
    /// <list type="bullet">
    /// <item>読み込みは <see cref="ClipReader"/>。トラックの対応はチャンネルの同一性（Humanoid の名前、バインディングのパスと型とプロパティ）。
    ///   今のクリップに無いトラックは飛ばして警告する（トラックは増やさない）。ロック中と Passthrough のトラックも飛ばす</item>
    /// <item>貼った範囲 [貼る位置, 貼る位置 + 区間の長さ] の今のキーは置き換える。範囲の両端にはキーを置く。クリップの長さを超える分は切る</item>
    /// <item>キーは取り込み元のキーを時間をずらして写す（接線も保つ）。「Hips を合わせる」のときの RootT / RootQ は 1 フレームごとにキーを打つ</item>
    /// <item>BlendFrames が N なら、貼った区間の最初と最後の N フレームで、元のクリップの値と貼った値をブレンドする
    ///   （最初は元の側から貼った側へ、最後は貼った側から元の側へ。weight = (i+1)/(N+1)。回転のグループは slerp。内側の端のフレームは貼った値そのもの）</item>
    /// </list>
    /// 全体を 1 つの CompositeCommand にまとめる（Undo 1 回）。
    /// </summary>
    public static class ClipImportOperation
    {
        public const string LabelKey = "cmd.clipImport";
        public const string NoClipKey = "op.clipImport.noClip";
        public const string BadRangeKey = "op.clipImport.badRange";
        public const string NothingKey = "op.clipImport.nothing";
        public const string SkippedKey = "op.clipImport.skipped";
        public const string LockedKey = "op.clipImport.locked";
        public const string NoRootKey = "op.clipImport.noRoot";

        private const float Tol = 1e-4f;

        /// <summary>取り込み元のクリップを読む（avatarRoot を渡すと Missing パスの検査もする）。</summary>
        public static OperationResult ReadSource(AnimationClip clip, GameObject avatarRoot, out ClipDocument document)
        {
            document = null;
            if (clip == null) return OperationResult.Error(NoClipKey);
            document = ClipReader.Read(clip, avatarRoot).Document;
            return OperationResult.NoChange();
        }

        /// <summary>セッションで取り込む（読み込み、コマンドの作成、実行）。</summary>
        public static OperationResult Run(EditSession session, AnimationClip clip, ClipImportOptions options)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var read = ReadSource(clip, session.Avatar != null && session.Avatar.IsAlive ? session.Avatar.Root : null, out var source);
            if (!read.Success) return read;
            var result = Build(session.Document, source, options);
            OperationRunner.Run(session, result);
            return result;
        }

        /// <summary>取り込みのコマンドを作る（実行はしない）。</summary>
        public static OperationResult Build(IReadOnlyClipDocument target, IReadOnlyClipDocument source, ClipImportOptions options)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (source == null) return OperationResult.Error(NoClipKey);
            float fpsS = source.FrameRate > 0f ? source.FrameRate : 60f;
            float fpsT = target.FrameRate;
            if (options.SourceStartFrame < 0 || options.SourceEndFrame <= options.SourceStartFrame || options.DestinationFrame < 0) return OperationResult.Error(BadRangeKey);

            int ds = options.DestinationFrame;
            float srcT0 = options.SourceStartFrame / fpsS;
            float lengthSec = (options.SourceEndFrame - options.SourceStartFrame) / fpsS;
            int de = ds + Math.Max(1, Mathf.RoundToInt(lengthSec * fpsT));
            if (de > target.LengthFrames) de = target.LengthFrames;
            if (de <= ds) return OperationResult.Error(BadRangeKey);
            float tds = FrameMath.FrameToTime(ds, fpsT);
            float tde = FrameMath.FrameToTime(de, fpsT);
            // 時間の対応: target の時刻 t ↔ source の時刻 srcT0 + (t - tds) / scale（rate の違いの丸めを範囲の両端に合わせる）
            float srcLen = lengthSec;
            if (de < ds + Mathf.RoundToInt(lengthSec * fpsT)) srcLen = (tde - tds); // 長さで切ったとき（等速）
            float scale = (tde - tds) / srcLen;
            float srcT1 = srcT0 + srcLen;

            var result = new OperationResult();
            var pairs = new List<Pair>();
            int skipped = 0, locked = 0;
            foreach (var st in source.Tracks)
            {
                if (st.Passthrough || st.Curve.Count == 0) continue;
                if (!PosePartsUtil.Includes(options.Parts, st.Channel)) continue;
                if (!target.TryGetTrackByChannel(st.Channel, out var tt)) { skipped++; continue; }
                if (tt.Passthrough) continue;
                if (tt.Locked) { locked++; continue; }
                pairs.Add(new Pair { Source = st, Target = tt });
            }
            if (skipped > 0) result.AddWarning(SkippedKey, skipped);
            if (locked > 0) result.AddWarning(LockedKey, locked);
            if (pairs.Count == 0) return Fail(result, NothingKey);

            var channels = new List<ChannelId>();
            foreach (var p in pairs) channels.Add(p.Source.Channel);

            // Hips の位置合わせ
            var align = new HipsAlignment();
            bool matchHips = options.Alignment == ClipImportAlignment.MatchHips;
            if (matchHips && !align.TryInit(source, target, srcT0, tds, pairs))
            {
                matchHips = false;
                result.AddWarning(NoRootKey);
            }

            // 区間のブレンドのフレーム
            int n = Math.Max(0, Math.Min(options.BlendFrames, (de - ds + 1) / 2));
            var zone = new Dictionary<int, ChannelValues>();
            for (int i = 0; i < n; i++)
            {
                AddZoneFrame(zone, pairs, channels, source, align, matchHips, ds + i, (i + 1f) / (n + 1f), tds, srcT0, scale, fpsT);
                AddZoneFrame(zone, pairs, channels, source, align, matchHips, de - i, (i + 1f) / (n + 1f), tds, srcT0, scale, fpsT);
            }
            if (n > 0)
            {
                // ブレンドの内側の端: 取り込んだ値そのもの（ここから先は取り込み元のカーブに戻る）
                AddZoneFrame(zone, pairs, channels, source, align, matchHips, ds + n, 1f, tds, srcT0, scale, fpsT);
                AddZoneFrame(zone, pairs, channels, source, align, matchHips, de - n, 1f, tds, srcT0, scale, fpsT);
            }

            var set = new SetKeysCommand(LabelKey);
            var committed = new List<ChannelId>();
            foreach (var p in pairs)
            {
                var ch = p.Source.Channel;
                var curve = new Curve();
                var keep = new List<Key>();
                foreach (var k in p.Target.Curve.Keys)
                    if (k.Time < tds - Tol || k.Time > tde + Tol) keep.Add(k);
                curve.PreWrapMode = p.Target.Curve.PreWrapMode;
                curve.PostWrapMode = p.Target.Curve.PostWrapMode;
                curve.SetKeys(keep);

                var fresh = new List<float>();
                bool dense = matchHips && ch.Kind == ChannelKind.Root;
                if (dense)
                {
                    for (int f = ds; f <= de; f++)
                    {
                        float t = FrameMath.FrameToTime(f, fpsT);
                        fresh.Add(t);
                        curve.SetKey(new Key(t, ImportedAt(source, ch, align, matchHips, srcT0 + (t - tds) / scale)));
                    }
                }
                else
                {
                    bool atStart = false, atEnd = false;
                    foreach (var k in p.Source.Curve.Keys)
                    {
                        if (k.Time < srcT0 - Tol || k.Time > srcT1 + Tol) continue;
                        float t = Mathf.Clamp(tds + (k.Time - srcT0) * scale, tds, tde);
                        if (Mathf.Abs(t - tds) <= Tol) { atStart = true; t = tds; }
                        if (Mathf.Abs(t - tde) <= Tol) { atEnd = true; t = tde; }
                        curve.SetKey(k.WithTime(t));
                    }
                    if (!atStart) { fresh.Add(tds); curve.SetKey(new Key(tds, p.Source.Curve.Evaluate(srcT0))); }
                    if (!atEnd) { fresh.Add(tde); curve.SetKey(new Key(tde, p.Source.Curve.Evaluate(srcT1))); }
                }
                foreach (var kv in zone)
                {
                    if (!kv.Value.TryGetValue(ch, out float v)) continue;
                    float t = FrameMath.FrameToTime(kv.Key, fpsT);
                    fresh.Add(t);
                    curve.SetKey(new Key(t, v));
                }
                fresh.Add(tds);
                fresh.Add(tde);
                foreach (float t in fresh)
                {
                    int idx = curve.FindKeyIndex(t, Tol);
                    if (idx >= 0) curve.UpdateTangentsAround(idx, includeFree: false);
                }
                if (curve.ContentEquals(p.Target.Curve)) continue;
                set.Add(target, p.Target.Id, curve.Keys);
                committed.Add(ch);
            }
            if (set.IsEmpty) return Fail(result, NothingKey);

            var composite = new CompositeCommand(LabelKey);
            composite.Add(set);
            composite.WithHints(ViewHint.MoveTo(tds), ViewHint.MoveTo(tds));
            result.Command = composite;
            result.CommittedChannels = committed;
            return result;
        }

        // ---------------- 内部 ----------------

        private sealed class Pair
        {
            public IReadOnlyTrack Source;
            public IReadOnlyTrack Target;
        }

        private static OperationResult Fail(OperationResult carried, string key)
        {
            var r = OperationResult.Error(key);
            foreach (var w in carried.Warnings) r.Warnings.Add(w);
            return r;
        }

        private static void AddZoneFrame(Dictionary<int, ChannelValues> zone, List<Pair> pairs, List<ChannelId> channels, IReadOnlyClipDocument source,
            HipsAlignment align, bool matchHips, int frame, float weight, float tds, float srcT0, float scale, float fpsT)
        {
            if (zone.ContainsKey(frame)) return;
            float t = FrameMath.FrameToTime(frame, fpsT);
            float srcTime = srcT0 + (t - tds) / scale;
            var original = new ChannelValues();
            var imported = new ChannelValues();
            foreach (var p in pairs)
            {
                var ch = p.Source.Channel;
                original.Set(ch, p.Target.Curve.Evaluate(t));
                imported.Set(ch, ImportedAt(source, ch, align, matchHips, srcTime));
            }
            var blended = new ChannelValues();
            ChannelBlend.Interpolate(channels, original, imported, weight, blended);
            zone[frame] = blended;
        }

        /// <summary>取り込み元の時刻 srcTime でのチャンネルの値（「Hips を合わせる」なら Root は変換後）。</summary>
        private static float ImportedAt(IReadOnlyClipDocument source, ChannelId ch, HipsAlignment align, bool matchHips, float srcTime)
        {
            if (matchHips && ch.Kind == ChannelKind.Root) return align.Transform(source, srcTime)[ch.Index];
            source.TryGetTrackByChannel(ch, out var t);
            return t.Curve.Evaluate(srcTime);
        }

        /// <summary>
        /// 「Hips を合わせる」: 取り込み元の最初の RootT / RootQ を、今のクリップの貼る位置の RootT / RootQ に合わせる変換
        /// （XZ の位置と Y 軸まわりの向き。高さと、向き以外の回転は取り込み元のまま）。
        /// </summary>
        private sealed class HipsAlignment
        {
            private Vector3 m_SrcP0;
            private Vector3 m_TgtP0;
            private Quaternion m_Rot = Quaternion.identity;
            private Quaternion m_TgtQ0 = Quaternion.identity;
            private float m_Sign = 1f;

            public bool TryInit(IReadOnlyClipDocument source, IReadOnlyClipDocument target, float srcT0, float tds, List<Pair> pairs)
            {
                for (int i = 0; i < 7; i++)
                {
                    bool inPairs = false;
                    foreach (var p in pairs) if (p.Source.Channel == ChannelId.Root(i)) { inPairs = true; break; }
                    if (!inPairs) return false;
                }
                if (!Read(source, srcT0, out m_SrcP0, out var sq)) return false;
                if (!Read(target, tds, out m_TgtP0, out m_TgtQ0)) return false;
                float dYaw = Yaw(m_TgtQ0) - Yaw(sq);
                m_Rot = Quaternion.AngleAxis(dYaw * Mathf.Rad2Deg, Vector3.up);
                // 回転の符号は、貼る位置の今の回転と同じ半球にそろえる（以降は取り込み元の連続性を保つ）
                var n0 = m_Rot * sq;
                m_Sign = m_TgtQ0.x * n0.x + m_TgtQ0.y * n0.y + m_TgtQ0.z * n0.z + m_TgtQ0.w * n0.w < 0f ? -1f : 1f;
                return true;
            }

            /// <summary>srcTime での変換後の RootT.xyz、RootQ.xyzw（7 要素）。</summary>
            public float[] Transform(IReadOnlyClipDocument source, float srcTime)
            {
                Read(source, srcTime, out var p, out var q);
                var d = m_Rot * new Vector3(p.x - m_SrcP0.x, 0f, p.z - m_SrcP0.z);
                var np = new Vector3(m_TgtP0.x + d.x, p.y, m_TgtP0.z + d.z);
                var nq = m_Rot * q;
                return new[] { np.x, np.y, np.z, nq.x * m_Sign, nq.y * m_Sign, nq.z * m_Sign, nq.w * m_Sign };
            }

            private static bool Read(IReadOnlyClipDocument doc, float time, out Vector3 p, out Quaternion q)
            {
                p = Vector3.zero;
                var comps = new float[7];
                for (int i = 0; i < 7; i++)
                {
                    if (!doc.TryGetTrackByChannel(ChannelId.Root(i), out var t) || t.Curve.Count == 0) { q = Quaternion.identity; return false; }
                    comps[i] = t.Curve.Evaluate(time);
                }
                p = new Vector3(comps[0], comps[1], comps[2]);
                q = new Quaternion(comps[3], comps[4], comps[5], comps[6]);
                float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                q = m < 1e-6f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
                return true;
            }

            private static float Yaw(Quaternion q)
            {
                var f = q * Vector3.forward;
                return Mathf.Atan2(f.x, f.z);
            }
        }
    }
}
