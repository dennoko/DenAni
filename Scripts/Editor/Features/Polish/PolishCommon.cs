using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Features.Polish
{
    /// <summary>1 本のトラックの変更（キー列の前後）。</summary>
    public sealed class PolishTrackChange
    {
        public TrackId TrackId { get; internal set; }
        public ChannelId Channel { get; internal set; }
        public Key[] Before { get; internal set; }
        public Key[] After { get; internal set; }
        /// <summary>値の変化の最大（キーの値、または評価した値。チャンネルの単位）。</summary>
        public float MaxDelta { get; internal set; }
        public int KeysBefore => Before != null ? Before.Length : 0;
        public int KeysAfter => After != null ? After.Length : 0;
    }

    /// <summary>「磨く」の操作の結果（プレビューと確定で共通。ドキュメントは変えない）。</summary>
    public sealed class PolishResult
    {
        public string LabelKey { get; internal set; }
        public List<PolishTrackChange> Changes { get; } = new List<PolishTrackChange>();
        /// <summary>警告（ローカライズのキー）。</summary>
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>理由があって変えなかったトラックの数（ロック中、保護範囲だけ、など）。</summary>
        public int SkippedTracks { get; internal set; }
        public int TotalKeysBefore { get { int n = 0; foreach (var c in Changes) n += c.KeysBefore; return n; } }
        public int TotalKeysAfter { get { int n = 0; foreach (var c in Changes) n += c.KeysAfter; return n; } }
        public bool HasChanges => Changes.Count > 0;
        public float MaxDelta { get { float m = 0f; foreach (var c in Changes) if (c.MaxDelta > m) m = c.MaxDelta; return m; } }
    }

    /// <summary>「磨く」の共通の補助。</summary>
    public static class PolishCommon
    {
        public const string NothingKey = "features.polish.nothing";
        public const string NoDocumentKey = "features.polish.noDocument";
        public const string LockedWarningKey = "features.lockedTrackSkipped";

        /// <summary>結果をドキュメントに適用するコマンド（1 件の Undo）。変更が無ければ NoChange。</summary>
        public static FeatureOperationResult BuildCommand(IReadOnlyClipDocument document, PolishResult result)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (result == null) throw new ArgumentNullException(nameof(result));
            var cmd = new SetKeysCommand(result.LabelKey);
            var affected = new List<ChannelId>();
            foreach (var c in result.Changes)
            {
                if (!document.TryGetTrack(c.TrackId, out _)) continue;
                cmd.Add(document, c.TrackId, c.After);
                affected.Add(c.Channel);
            }
            if (cmd.IsEmpty) return FeatureOperationResult.NoChange();
            var r = FeatureOperationResult.Ok(cmd);
            r.AffectedChannels.AddRange(affected);
            foreach (var w in result.Warnings) r.Warnings.Add(w);
            return r;
        }

        /// <summary>フレーム → 秒。</summary>
        public static float FrameTime(IReadOnlyClipDocument doc, float frame) => doc.FrameRate > 0f ? frame / doc.FrameRate : 0f;

        /// <summary>対象のトラックを集める（ロック中・Passthrough・空は除く）。filter が null なら全トラック。</summary>
        public static List<IReadOnlyTrack> CollectTracks(IReadOnlyClipDocument doc, ICollection<TrackId> ids, ICollection<ChannelId> channels,
            PolishResult result, bool skipRootMotion = false)
        {
            var list = new List<IReadOnlyTrack>();
            foreach (var t in doc.Tracks)
            {
                if (t.Passthrough || t.Curve.Count == 0) continue;
                if (ids != null && !ids.Contains(t.Id)) continue;
                if (channels != null && !channels.Contains(t.Channel)) continue;
                if (skipRootMotion && t.Channel.Kind == ChannelKind.Root && t.Channel.Component != PoseComponent.TY) continue;
                if (t.Locked)
                {
                    if (result != null)
                    {
                        result.SkippedTracks++;
                        if (!result.Warnings.Contains(LockedWarningKey)) result.Warnings.Add(LockedWarningKey);
                    }
                    continue;
                }
                list.Add(t);
            }
            return list;
        }

        /// <summary>トラックに掛かる保護範囲（denani.protected）。</summary>
        public static List<RangeMarker> ProtectedFor(IReadOnlyClipDocument doc, TrackId track)
        {
            var list = new List<RangeMarker>();
            foreach (var m in Reduction.ProtectedRanges.List(doc))
                if (m.AppliesTo(track)) list.Add(m);
            return list;
        }

        public static bool InAny(List<RangeMarker> markers, float time)
        {
            if (markers == null) return false;
            foreach (var m in markers) if (m.Contains(time)) return true;
            return false;
        }

        /// <summary>キー列を差し替えた結果を作る（Before と同じなら null）。接線は自動のキーだけ計算し直す。</summary>
        public static PolishTrackChange MakeChange(IReadOnlyTrack track, List<Key> keys, bool retangent, float maxDelta)
        {
            var curve = new Curve(keys);
            if (retangent) curve.UpdateAllTangents(false);
            var after = curve.ToArray();
            var before = track.Curve.ToArray();
            if (SameKeys(before, after)) return null;
            return new PolishTrackChange { TrackId = track.Id, Channel = track.Channel, Before = before, After = after, MaxDelta = maxDelta };
        }

        private static bool SameKeys(Key[] a, Key[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;
            return true;
        }

        /// <summary>
        /// 結果のキーを、既存のキー削減（<see cref="Reduction.ReduceOperation"/>、既定の誤差）で間引く。結果の After を差し替える。
        /// フレームごとに打ったキーを、見た目をほぼ保って減らすのに使う。
        /// </summary>
        public static void Simplify(IReadOnlyClipDocument doc, PolishResult result, Reduction.ReductionContext context = null)
        {
            if (result.Changes.Count == 0) return;
            var temp = new ClipDocument(doc.FrameRate, doc.LengthFrames);
            foreach (var c in result.Changes) temp.AddTrack(c.Channel, new Curve(c.After));
            var settings = new Reduction.ReductionSettings { ExcludeEyes = false, ExcludeJaw = false, ExcludeBlendShapes = false };
            var reduced = Reduction.ReduceOperation.Preview(temp, settings, context);
            var byChannel = new Dictionary<ChannelId, Key[]>();
            foreach (var t in reduced.ChangedTracks) byChannel[t.Channel] = t.Keys;
            foreach (var c in result.Changes)
                if (byChannel.TryGetValue(c.Channel, out var keys) && keys != null) c.After = keys;
        }

        /// <summary>階段状のカーブ（全部のキーが Constant）か。平滑化などの対象にしない。</summary>
        public static bool IsStepped(IReadOnlyCurve curve)
        {
            if (curve.Count == 0) return false;
            foreach (var k in curve.Keys)
                if (k.RightTangentMode != TangentMode.Constant && !float.IsInfinity(k.OutTangent)) return false;
            return true;
        }

        /// <summary>ガウスの重み（半径 3σ。σ はフレーム）。</summary>
        public static float[] GaussianKernel(float sigmaFrames, out int radius)
        {
            radius = Math.Max(1, (int)Math.Ceiling(sigmaFrames * 3f));
            var w = new float[radius * 2 + 1];
            float sum = 0f;
            for (int i = -radius; i <= radius; i++)
            {
                float v = (float)Math.Exp(-0.5 * (i * i) / (sigmaFrames * sigmaFrames));
                w[i + radius] = v;
                sum += v;
            }
            for (int i = 0; i < w.Length; i++) w[i] /= sum;
            return w;
        }

        /// <summary>time を中心に、フレーム間隔でガウスの重みを掛けた評価値（評価は必ずカーブ経由 = ease を含む）。</summary>
        public static float GaussianAt(IReadOnlyCurve curve, float time, float dt, float[] kernel, int radius)
        {
            float acc = 0f;
            for (int i = -radius; i <= radius; i++) acc += kernel[i + radius] * curve.Evaluate(time + i * dt);
            return acc;
        }
    }
}
