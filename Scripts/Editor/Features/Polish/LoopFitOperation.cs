using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Polish
{
    /// <summary>ループ合わせで、先頭と末尾のどちらの値に合わせるか。</summary>
    public enum LoopFitTarget
    {
        /// <summary>先頭の値を末尾へ（末尾を先頭に合わせる）。</summary>
        StartToEnd = 0,
        /// <summary>末尾の値を先頭へ。</summary>
        EndToStart = 1,
        /// <summary>2 つの平均に合わせる。</summary>
        Average = 2,
    }

    /// <summary>ループ合わせの設定。</summary>
    public sealed class LoopFitSettings
    {
        public LoopFitTarget Target = LoopFitTarget.Average;
        /// <summary>継ぎ目の手前（と先頭の後）で、差を徐々に消していくフレーム数（0 なら両端のキーだけ）。</summary>
        public int BlendFrames = 6;
        /// <summary>先頭の出る傾きと末尾の入る傾きを揃える（速度の連続）。</summary>
        public bool MatchVelocity = true;
        /// <summary>範囲（フレーム）。UseRange が false ならクリップ全体（0 〜 長さ）。</summary>
        public bool UseRange;
        public int StartFrame;
        public int EndFrame;
        /// <summary>対象のチャンネル（null = 全部。ルートの水平移動と回転は常に除く）。</summary>
        public HashSet<ChannelId> Channels;
        /// <summary>対象のトラック（null = 全部）。</summary>
        public HashSet<TrackId> TrackIds;

        public LoopFitSettings Clone()
        {
            var c = (LoopFitSettings)MemberwiseClone();
            c.Channels = Channels != null ? new HashSet<ChannelId>(Channels) : null;
            c.TrackIds = TrackIds != null ? new HashSet<TrackId>(TrackIds) : null;
            return c;
        }
    }

    /// <summary>
    /// ループ合わせ（P2-POL-03）: 範囲の先頭と末尾の値をそろえ、継ぎ目の差を手前のキーへ滑らかに配り、速度（接線）をつなぐ。
    /// 両端にキーが無いトラックは、その時刻にキーを作る（値は <see cref="Curve.Evaluate"/> の評価値、Ease None、自動の接線。
    /// 挿入する区間の左のキーに Ease があれば None にする = 区間の形が変わる。IM3 のメモ）。
    /// ドキュメントは変えない（<see cref="Compute"/> の結果を <see cref="PolishCommon.BuildCommand"/> で確定する）。
    /// </summary>
    public static class LoopFitOperation
    {
        public const string LabelKey = "cmd.polish.loopFit";

        public static PolishResult Compute(IReadOnlyClipDocument doc, LoopFitSettings s)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            s = s ?? new LoopFitSettings();
            var result = new PolishResult { LabelKey = LabelKey };
            int sf = s.UseRange ? s.StartFrame : 0;
            int ef = s.UseRange ? s.EndFrame : doc.LengthFrames;
            if (ef <= sf) return result;
            float ta = PolishCommon.FrameTime(doc, sf), tb = PolishCommon.FrameTime(doc, ef);
            float dt = doc.FrameRate > 0f ? 1f / doc.FrameRate : 1f / 60f;
            float blend = Math.Max(0, s.BlendFrames) * dt;
            if (blend > (tb - ta) * 0.5f) blend = (tb - ta) * 0.5f;

            foreach (var track in PolishCommon.CollectTracks(doc, s.TrackIds, s.Channels, result, skipRootMotion: true))
            {
                var curve = track.Curve;
                if (PolishCommon.IsStepped(curve)) continue;
                var keys = new List<Key>(curve.Keys);
                int ia = EnsureKey(keys, curve, ta, dt);
                int ib = EnsureKey(keys, curve, tb, dt);
                if (ia < 0 || ib < 0) continue;
                // 挿入でインデックスがずれるので、時刻で引き直す
                ia = IndexAt(keys, ta, dt);
                ib = IndexAt(keys, tb, dt);
                float va = keys[ia].Value, vb = keys[ib].Value;
                float targetA, targetB;
                switch (s.Target)
                {
                    case LoopFitTarget.StartToEnd: targetA = va; targetB = va; break;
                    case LoopFitTarget.EndToStart: targetA = vb; targetB = vb; break;
                    default: targetA = targetB = (va + vb) * 0.5f; break;
                }
                float deltaA = targetA - va, deltaB = targetB - vb;
                float maxDelta = Math.Max(Math.Abs(deltaA), Math.Abs(deltaB));
                for (int i = 0; i < keys.Count; i++)
                {
                    var k = keys[i];
                    float w = 0f;
                    float d = 0f;
                    if (i == ia) { keys[i] = k.WithValue(targetA); continue; }
                    if (i == ib) { keys[i] = k.WithValue(targetB); continue; }
                    if (blend > 1e-6f)
                    {
                        if (k.Time > ta && k.Time < ta + blend) { w = Smooth(1f - (k.Time - ta) / blend); d = deltaA; }
                        else if (k.Time < tb && k.Time > tb - blend) { w = Smooth(1f - (tb - k.Time) / blend); d = deltaB; }
                    }
                    if (w > 0f && Math.Abs(d) > 0f)
                    {
                        // 差を配る。キーが少ないと手前のキーだけが動く
                        keys[i] = k.WithValue(k.Value + d * w);
                    }
                }
                var change = BuildChange(track, keys, ia, ib, s.MatchVelocity, maxDelta);
                if (change != null) result.Changes.Add(change);
            }
            return result;
        }

        private static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private static PolishTrackChange BuildChange(IReadOnlyTrack track, List<Key> keys, int ia, int ib, bool matchVelocity, float maxDelta)
        {
            var curve = new Curve(keys);
            curve.UpdateAllTangents(false);
            if (matchVelocity && curve.Count >= 2)
            {
                var ka = curve[ia];
                var kb = curve[ib];
                float slope = (ka.OutTangent + kb.InTangent) * 0.5f;
                if (!float.IsInfinity(slope) && !float.IsNaN(slope))
                {
                    ka.LeftTangentMode = TangentMode.Free; ka.RightTangentMode = TangentMode.Free; ka.Broken = false;
                    ka.InTangent = slope; ka.OutTangent = slope;
                    kb.LeftTangentMode = TangentMode.Free; kb.RightTangentMode = TangentMode.Free; kb.Broken = false;
                    kb.InTangent = slope; kb.OutTangent = slope;
                    curve.SetKey(ka);
                    curve.SetKey(kb);
                }
            }
            var after = curve.ToArray();
            var before = track.Curve.ToArray();
            bool same = before.Length == after.Length;
            for (int i = 0; same && i < before.Length; i++) if (!before[i].Equals(after[i])) same = false;
            if (same) return null;
            return new PolishTrackChange { TrackId = track.Id, Channel = track.Channel, Before = before, After = after, MaxDelta = maxDelta };
        }

        private static int IndexAt(List<Key> keys, float time, float dt)
        {
            float tol = dt * 0.01f;
            for (int i = 0; i < keys.Count; i++) if (Math.Abs(keys[i].Time - time) <= tol) return i;
            return -1;
        }

        /// <summary>time にキーが無ければ作る（評価値、Ease None）。作ったら、挿入した区間の左のキーの Ease を None にする。</summary>
        private static int EnsureKey(List<Key> keys, IReadOnlyCurve curve, float time, float dt)
        {
            int existing = IndexAt(keys, time, dt);
            if (existing >= 0) return existing;
            float value = curve.Evaluate(time);
            int insert = 0;
            while (insert < keys.Count && keys[insert].Time < time) insert++;
            if (insert > 0)
            {
                var left = keys[insert - 1];
                if (left.Ease.Kind != EaseKind.None) { left.Ease = KeyEase.None; keys[insert - 1] = left; }
            }
            keys.Insert(insert, new Key(time, value));
            return insert;
        }
    }

    /// <summary>
    /// 検査パネルの「ループ合わせ」（<see cref="ILoopFitLauncher"/>）。検査で差があったチャンネルだけを対象に、
    /// 既定の設定で先頭と末尾を合わせる（1 件の Undo。パネル「磨く」のループ合わせに対象が引き継がれる）。
    /// </summary>
    [Dennokoworks.DenAni.Model.Extensions.DenAniExtension("denani.loopFitLauncher")]
    public sealed class LoopFitLauncher : ILoopFitLauncher
    {
        public string LabelKey => "features.vrc.loopFit";

        public void Launch(EditSession session, IReadOnlyList<ChannelId> channels)
        {
            if (session == null) return;
            var set = new HashSet<ChannelId>();
            if (channels != null) foreach (var c in channels) set.Add(c);
            PolishState.LoopFitChannels = set.Count > 0 ? set : null;
            var settings = PolishState.LoopFit.Clone();
            settings.Channels = PolishState.LoopFitChannels;
            var result = LoopFitOperation.Compute(session.Document, settings);
            var op = PolishCommon.BuildCommand(session.Document, result);
            if (!FeatureOperations.Run(session, op)) Debug.Log(Dennokoworks.DenAni.Editor.Core.Localization.L10n.Get(PolishCommon.NothingKey));
        }
    }
}
