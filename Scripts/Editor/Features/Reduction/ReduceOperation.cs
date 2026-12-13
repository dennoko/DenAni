using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Reduction
{
    /// <summary>誤差の測り方。</summary>
    public enum ReductionMetric
    {
        /// <summary>値の差 × 単位（Muscle は度、BlendShape・その他は値のまま）。</summary>
        Scalar = 0,
        /// <summary>位置の距離（m）。</summary>
        Distance = 1,
        /// <summary>クォータニオンの回転の差の角度（度）。</summary>
        QuaternionAngle = 2,
        /// <summary>オイラー角の成分の差の最大（度）。</summary>
        Euler = 3,
        /// <summary>スケールの成分の相対誤差の最大。</summary>
        ScaleRatio = 4,
        /// <summary>完全一致だけを許す（m_IsActive、階段状のカーブ）。</summary>
        Exact = 5,
    }

    /// <summary>1 本のトラックの削減の結果。</summary>
    public sealed class ReductionTrackResult
    {
        public TrackId TrackId { get; internal set; }
        public ChannelId Channel { get; internal set; }
        public int KeysBefore { get; internal set; }
        public int KeysAfter { get; internal set; }
        /// <summary>削減後のキー（プレビューの表示と、コマンドの作成に使う）。</summary>
        public Key[] Keys { get; internal set; }
        public bool Changed => KeysAfter != KeysBefore;
    }

    /// <summary>まとめて削減した単位（1 本のトラック、またはベクトル・回転のグループ）の結果。</summary>
    public sealed class ReductionUnitResult
    {
        public string Label { get; internal set; }
        public ReductionMetric Metric { get; internal set; }
        /// <summary>誤差の上限（メトリックの単位）。</summary>
        public float Tolerance { get; internal set; }
        /// <summary>元のカーブとの誤差の最大（全フレームと削除したキーの時刻で測る。メトリックの単位）。</summary>
        public float MaxError { get; internal set; }
        public List<ReductionTrackResult> Tracks { get; } = new List<ReductionTrackResult>();
        public int KeysBefore { get { int n = 0; foreach (var t in Tracks) n += t.KeysBefore; return n; } }
        public int KeysAfter { get { int n = 0; foreach (var t in Tracks) n += t.KeysAfter; return n; } }
    }

    /// <summary>削減の結果（プレビュー用。ドキュメントは変えない）。</summary>
    public sealed class ReductionResult
    {
        public List<ReductionUnitResult> Units { get; } = new List<ReductionUnitResult>();
        /// <summary>除外したチャンネル（設定による）。</summary>
        public List<ChannelId> ExcludedChannels { get; } = new List<ChannelId>();
        public int TotalKeysBefore { get { int n = 0; foreach (var u in Units) n += u.KeysBefore; return n; } }
        public int TotalKeysAfter { get { int n = 0; foreach (var u in Units) n += u.KeysAfter; return n; } }
        /// <summary>削除したキーの割合（0..1）。</summary>
        public float RemovedRatio => TotalKeysBefore > 0 ? 1f - (float)TotalKeysAfter / TotalKeysBefore : 0f;

        public IEnumerable<ReductionTrackResult> ChangedTracks
        {
            get { foreach (var u in Units) foreach (var t in u.Tracks) if (t.Changed) yield return t; }
        }

        public ReductionTrackResult Find(ChannelId channel)
        {
            foreach (var u in Units) foreach (var t in u.Tracks) if (t.Channel == channel) return t;
            return null;
        }
    }

    /// <summary>
    /// キー削減（P2-RED-01〜03）。誤差の上限の中で、トラック（回転・位置のグループはまとめて）のキーを貪欲法で減らす:
    /// 削除したときの誤差（元のカーブとの差を、周囲のフレームごとに測る）が最も小さいキーから順に、上限を超えるまで削除する。
    /// 削除したキーの隣の自動接線は計算し直す。保護範囲（denani.protected）は Skip なら範囲内のキーを残し範囲内のカーブも変えず、
    /// HighPrecision なら範囲内の上限を小さくする。
    /// UI（削減ダイアログ）は <see cref="Preview"/> の結果を表示し、確定で <see cref="BuildCommand"/> を実行する。
    /// </summary>
    public static class ReduceOperation
    {
        public const string LabelKey = "cmd.reduce";
        private const float TimeTolerance = 1e-5f;
        private const float ExactEpsilon = 1e-6f;

        private sealed class Member
        {
            public IReadOnlyTrack Track;
            public IReadOnlyCurve Original;
            public List<Key> Keys;
            public bool Reducible;
            public int KeysBefore;
        }

        private sealed class Unit
        {
            public string Label;
            public ReductionMetric Metric;
            public float Scale = 1f;
            public float Tolerance;
            public Member[] Slots;
            public List<RangeMarker> Protected = new List<RangeMarker>();
        }

        /// <summary>削減した結果を計算する（ドキュメントは変えない）。</summary>
        public static ReductionResult Preview(IReadOnlyClipDocument document, ReductionSettings settings = null, ReductionContext context = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            settings = settings ?? ReductionSettings.Default;
            context = context ?? ReductionContext.Default;
            var result = new ReductionResult();
            foreach (var unit in BuildUnits(document, settings, context, result))
                result.Units.Add(Reduce(document, unit, settings));
            return result;
        }

        /// <summary>結果をドキュメントに適用するコマンド（変わったトラックだけ）。変更が無ければ NoChange。</summary>
        public static FeatureOperationResult BuildCommand(IReadOnlyClipDocument document, ReductionResult result)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (result == null) throw new ArgumentNullException(nameof(result));
            var cmd = new SetKeysCommand(LabelKey);
            var affected = new List<ChannelId>();
            foreach (var t in result.ChangedTracks)
            {
                if (!document.TryGetTrack(t.TrackId, out _)) continue;
                cmd.Add(document, t.TrackId, t.Keys);
                affected.Add(t.Channel);
            }
            if (cmd.IsEmpty) return FeatureOperationResult.NoChange();
            var r = FeatureOperationResult.Ok(cmd);
            r.AffectedChannels.AddRange(affected);
            return r;
        }

        /// <summary>セッションで削減を実行する（アバターから誤差の単位を求める）。</summary>
        public static FeatureOperationResult Run(EditSession session, ReductionSettings settings = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var preview = Preview(session.Document, settings, ReductionContext.FromAvatar(session.Avatar));
            var r = BuildCommand(session.Document, preview);
            FeatureOperations.Run(session, r);
            return r;
        }

        // ---- 単位の作成 ----

        private static List<Unit> BuildUnits(IReadOnlyClipDocument doc, ReductionSettings s, ReductionContext ctx, ReductionResult result)
        {
            var units = new List<Unit>();
            var grouped = new Dictionary<TrackGroupId, Unit>();
            foreach (var track in doc.Tracks)
            {
                if (track.Passthrough) continue;
                bool reducible = track.Curve.Count >= 3 && (s.TrackFilter == null || s.TrackFilter(track));
                if (reducible && s.IsExcluded(track.Channel))
                {
                    result.ExcludedChannels.Add(track.Channel);
                    reducible = false;
                }
                var member = new Member
                {
                    Track = track,
                    Original = track.Curve,
                    Keys = new List<Key>(track.Curve.Keys),
                    Reducible = reducible,
                    KeysBefore = track.Curve.Count,
                };
                bool stepped = IsStepped(track.Curve);
                if (!stepped && !track.CustomGroup.IsValid && TrackGroupRules.TryClassify(track.Channel, out var gid, out var kind, out int slot) && kind != TrackGroupKind.Custom)
                {
                    if (!grouped.TryGetValue(gid, out var gu))
                    {
                        gu = CreateGroupUnit(gid, kind, s, ctx);
                        grouped.Add(gid, gu);
                        units.Add(gu);
                    }
                    if (slot >= 0 && slot < gu.Slots.Length) gu.Slots[slot] = member;
                    continue;
                }
                var u = CreateScalarUnit(track.Channel, stepped, s, ctx);
                u.Slots = new[] { member };
                units.Add(u);
            }

            var kept = new List<Unit>();
            foreach (var u in units)
            {
                bool any = false;
                foreach (var m in u.Slots) if (m != null && m.Reducible) any = true;
                foreach (var marker in doc.Markers)
                {
                    if (marker.Tag != RangeMarkerTags.Protected) continue;
                    foreach (var m in u.Slots)
                    {
                        if (m != null && marker.AppliesTo(m.Track.Id)) { u.Protected.Add(marker); break; }
                    }
                }
                if (any) kept.Add(u);
            }
            return kept;
        }

        private static Unit CreateGroupUnit(TrackGroupId gid, TrackGroupKind kind, ReductionSettings s, ReductionContext ctx)
        {
            var u = new Unit { Label = gid.Value };
            float height = Math.Max(1e-3f, ctx.AvatarHeight);
            switch (kind)
            {
                case TrackGroupKind.RootT:
                case TrackGroupKind.IkGoalT:
                    u.Metric = ReductionMetric.Distance; u.Scale = ctx.HumanScale; u.Tolerance = s.PositionToleranceRatio * height; u.Slots = new Member[3];
                    break;
                case TrackGroupKind.Position:
                    u.Metric = ReductionMetric.Distance; u.Scale = 1f; u.Tolerance = s.PositionToleranceRatio * height; u.Slots = new Member[3];
                    break;
                case TrackGroupKind.Euler:
                    u.Metric = ReductionMetric.Euler; u.Tolerance = s.RotationToleranceDegrees; u.Slots = new Member[3];
                    break;
                case TrackGroupKind.Scale:
                    u.Metric = ReductionMetric.ScaleRatio; u.Tolerance = s.ScaleToleranceRatio; u.Slots = new Member[3];
                    break;
                default: // RootQ, IkGoalQ, Quaternion
                    u.Metric = ReductionMetric.QuaternionAngle; u.Tolerance = s.RotationToleranceDegrees; u.Slots = new Member[4];
                    break;
            }
            return u;
        }

        private static Unit CreateScalarUnit(ChannelId ch, bool stepped, ReductionSettings s, ReductionContext ctx)
        {
            var u = new Unit { Label = ch.ToStableString(), Metric = ReductionMetric.Scalar };
            if (stepped || (ch.Kind == ChannelKind.Binding && ch.Binding.IsActiveToggle))
            {
                u.Metric = ReductionMetric.Exact;
                u.Tolerance = 0f;
            }
            else if (ch.Kind == ChannelKind.Muscle)
            {
                u.Scale = ReductionContext.MuscleDegreesPerUnit(ch.Index);
                u.Tolerance = s.RotationToleranceDegrees;
            }
            else if (ch.Kind == ChannelKind.Binding && ch.Binding.IsBlendShape) u.Tolerance = s.BlendShapeTolerance;
            else u.Tolerance = s.GenericTolerance;
            return u;
        }

        private static bool IsStepped(IReadOnlyCurve curve)
        {
            if (curve.Count == 0) return false;
            foreach (var k in curve.Keys) if (k.RightTangentMode != TangentMode.Constant && !float.IsInfinity(k.OutTangent)) return false;
            return true;
        }

        // ---- 削減 ----

        private static ReductionUnitResult Reduce(IReadOnlyClipDocument doc, Unit u, ReductionSettings s)
        {
            float fps = doc.FrameRate > 0f ? doc.FrameRate : 60f;

            // 削除の候補の時刻 = 削減するメンバーのキーの時刻の和集合
            var times = new List<float>();
            foreach (var m in u.Slots)
            {
                if (m == null || !m.Reducible) continue;
                foreach (var k in m.Keys) times.Add(k.Time);
            }
            times.Sort();
            var uniq = new List<float>();
            foreach (var t in times) if (uniq.Count == 0 || t - uniq[uniq.Count - 1] > TimeTolerance) uniq.Add(t);
            int n = uniq.Count;
            var alive = new bool[n];
            var cost = new float[n];
            for (int i = 0; i < n; i++) alive[i] = true;

            for (int i = 1; i < n - 1; i++) cost[i] = RemovableAt(u, s, uniq[i]) ? Evaluate(u, s, uniq, alive, i, fps, false) : float.PositiveInfinity;
            if (n > 0) { cost[0] = float.PositiveInfinity; cost[n - 1] = float.PositiveInfinity; }

            while (true)
            {
                int best = -1;
                float bestCost = float.PositiveInfinity;
                for (int i = 1; i < n - 1; i++)
                {
                    if (alive[i] && cost[i] < bestCost) { bestCost = cost[i]; best = i; }
                }
                if (best < 0 || !(bestCost <= 1f)) break;
                // 保存した誤差は前の削除で古くなっていることがあるので、今の状態で測り直してから削除する
                float now = Evaluate(u, s, uniq, alive, best, fps, false);
                if (!(now <= 1f))
                {
                    cost[best] = now;
                    continue;
                }
                Evaluate(u, s, uniq, alive, best, fps, true);
                alive[best] = false;
                int p = best, q = best;
                for (int step = 0; step < 4; step++)
                {
                    p = Prev(alive, p);
                    q = Next(alive, q);
                    if (p > 0) cost[p] = RemovableAt(u, s, uniq[p]) ? Evaluate(u, s, uniq, alive, p, fps, false) : float.PositiveInfinity;
                    if (q >= 0 && q < n - 1) cost[q] = RemovableAt(u, s, uniq[q]) ? Evaluate(u, s, uniq, alive, q, fps, false) : float.PositiveInfinity;
                    if (p < 0) p = 0;
                    if (q < 0) q = n - 1;
                }
            }

            var r = new ReductionUnitResult { Label = u.Label, Metric = u.Metric, Tolerance = u.Tolerance };
            r.MaxError = MeasureMaxError(u, doc, fps);
            foreach (var m in u.Slots)
            {
                if (m == null || !m.Reducible) continue;
                r.Tracks.Add(new ReductionTrackResult
                {
                    TrackId = m.Track.Id,
                    Channel = m.Track.Channel,
                    KeysBefore = m.KeysBefore,
                    KeysAfter = m.Keys.Count,
                    Keys = m.Keys.ToArray(),
                });
            }
            return r;
        }

        private static int Prev(bool[] alive, int i)
        {
            for (int j = i - 1; j >= 0; j--) if (alive[j]) return j;
            return -1;
        }

        private static int Next(bool[] alive, int i)
        {
            for (int j = i + 1; j < alive.Length; j++) if (alive[j]) return j;
            return -1;
        }

        private static bool RemovableAt(Unit u, ReductionSettings s, float t)
        {
            if (s.UseTimeRange && (t < s.RangeStart - TimeTolerance || t > s.RangeEnd + TimeTolerance)) return false;
            if (s.ProtectedMode == ProtectedRangeMode.Skip)
                foreach (var m in u.Protected) if (m.Contains(t)) return false;
            // メンバーのキーが 0 本にならないこと
            foreach (var m in u.Slots)
            {
                if (m == null || !m.Reducible) continue;
                if (m.Keys.Count <= 1 && FindKey(m.Keys, t) >= 0) return false;
            }
            return true;
        }

        /// <summary>
        /// uniq[index] のキーを削除したときの誤差の比（誤差 ÷ 上限の最大。1 以下なら削除してよい）。commit なら実際に削除する。
        /// </summary>
        private static float Evaluate(Unit u, ReductionSettings s, List<float> uniq, bool[] alive, int index, float fps, bool commit)
        {
            float t = uniq[index];
            // 誤差を測る範囲: 削除するキーの隣のキーの接線が変わるので、各メンバーの 2 つ前のキーから 2 つ後のキーまで
            float wStart = t, wEnd = t;
            var trial = new List<Key>[u.Slots.Length];
            for (int i = 0; i < u.Slots.Length; i++)
            {
                var m = u.Slots[i];
                if (m == null) continue;
                if (!m.Reducible || FindKey(m.Keys, t) < 0) { trial[i] = null; continue; }
                var keys = commit ? m.Keys : new List<Key>(m.Keys);
                int k = FindKey(keys, t);
                wStart = Math.Min(wStart, keys[Math.Max(0, k - 2)].Time);
                wEnd = Math.Max(wEnd, keys[Math.Min(keys.Count - 1, k + 2)].Time);
                keys.RemoveAt(k);
                if (k - 1 >= 0) TangentRules.UpdateTangents(keys, k - 1, false);
                if (k < keys.Count) TangentRules.UpdateTangents(keys, k, false);
                trial[i] = keys;
            }
            if (commit) return 0f;

            float worst = 0f;
            int f0 = (int)Math.Ceiling(wStart * fps - 1e-3);
            int f1 = (int)Math.Floor(wEnd * fps + 1e-3);
            for (int f = f0; f <= f1 + 1; f++)
            {
                float st = f <= f1 ? FrameMath.FrameToTime(f, fps) : t;
                float ratio = SampleRatio(u, s, trial, st);
                if (ratio > worst) worst = ratio;
                if (float.IsPositiveInfinity(worst)) break;
            }
            return worst;
        }

        private static float SampleRatio(Unit u, ReductionSettings s, List<Key>[] trial, float time)
        {
            float err = Error(u, trial, time);
            float tol = u.Tolerance;
            foreach (var m in u.Protected)
            {
                if (!m.Contains(time)) continue;
                tol = s.ProtectedMode == ProtectedRangeMode.Skip ? 0f : tol * Math.Max(0f, s.HighPrecisionFactor);
                break;
            }
            if (tol <= 0f) return err > ExactEpsilon ? float.PositiveInfinity : 0f;
            return err / tol;
        }

        private static float MeasureMaxError(Unit u, IReadOnlyClipDocument doc, float fps)
        {
            float max = 0f;
            float end = 0f;
            foreach (var m in u.Slots) if (m != null && m.Original.Count > 0) end = Math.Max(end, m.Original.Keys[m.Original.Count - 1].Time);
            int last = (int)Math.Ceiling(end * fps - 1e-3);
            var times = new List<float>();
            for (int f = 0; f <= last; f++) times.Add(FrameMath.FrameToTime(f, fps));
            foreach (var m in u.Slots) if (m != null) foreach (var k in m.Original.Keys) times.Add(k.Time);
            foreach (var t in times) max = Math.Max(max, Error(u, null, t));
            return max;
        }

        /// <summary>時刻 time の誤差（trial[i] が null ならメンバーの今のキー）。</summary>
        private static float Error(Unit u, List<Key>[] trial, float time)
        {
            int count = u.Slots.Length;
            Span<float> a = stackalloc float[4];
            Span<float> b = stackalloc float[4];
            for (int i = 0; i < count; i++)
            {
                var m = u.Slots[i];
                if (m == null)
                {
                    float d = u.Metric == ReductionMetric.QuaternionAngle && i == 3 ? 1f : u.Metric == ReductionMetric.ScaleRatio ? 1f : 0f;
                    a[i] = d; b[i] = d;
                    continue;
                }
                IReadOnlyList<Key> keys = trial != null && trial[i] != null ? trial[i] : m.Keys;
                a[i] = CurveEvaluator.Evaluate(keys, time, m.Original.PreWrapMode, m.Original.PostWrapMode);
                b[i] = m.Original.Evaluate(time);
            }
            switch (u.Metric)
            {
                case ReductionMetric.Distance:
                {
                    double sum = 0;
                    for (int i = 0; i < count; i++) { double d = a[i] - b[i]; sum += d * d; }
                    return (float)Math.Sqrt(sum) * u.Scale;
                }
                case ReductionMetric.QuaternionAngle:
                {
                    var qa = Normalize(a);
                    var qb = Normalize(b);
                    double dot = Math.Abs((double)qa.x * qb.x + (double)qa.y * qb.y + (double)qa.z * qb.z + (double)qa.w * qb.w);
                    if (dot > 1.0) dot = 1.0;
                    return (float)(2.0 * Math.Acos(dot) * (180.0 / Math.PI));
                }
                case ReductionMetric.ScaleRatio:
                {
                    float max = 0f;
                    for (int i = 0; i < count; i++) max = Math.Max(max, Math.Abs(a[i] - b[i]) / Math.Max(Math.Abs(b[i]), 0.01f));
                    return max;
                }
                default:
                {
                    float max = 0f;
                    for (int i = 0; i < count; i++) max = Math.Max(max, Math.Abs(a[i] - b[i]));
                    return float.IsNaN(max) ? float.PositiveInfinity : max * u.Scale;
                }
            }
        }

        private static Quaternion Normalize(Span<float> c)
        {
            double len = Math.Sqrt((double)c[0] * c[0] + (double)c[1] * c[1] + (double)c[2] * c[2] + (double)c[3] * c[3]);
            if (len < 1e-8) return Quaternion.identity;
            return new Quaternion((float)(c[0] / len), (float)(c[1] / len), (float)(c[2] / len), (float)(c[3] / len));
        }

        private static int FindKey(List<Key> keys, float time)
        {
            int lo = 0, hi = keys.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                float d = keys[mid].Time - time;
                if (Math.Abs(d) <= TimeTolerance) return mid;
                if (d < 0f) lo = mid + 1; else hi = mid - 1;
            }
            return -1;
        }
    }
}
