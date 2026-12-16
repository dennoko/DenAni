using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Features.Polish
{
    /// <summary>平滑化の種類。</summary>
    public enum SmoothMode
    {
        /// <summary>滑らかに: カーブ全体をガウスのぼかしに近づける（山も丸くなる）。</summary>
        Smooth = 0,
        /// <summary>ノイズの除去: ぼかしとの差のうち、小さな揺れ（しきい値以下）だけを削る。大きな動きは残す。</summary>
        Denoise = 1,
    }

    /// <summary>平滑化・ノイズ除去の設定。</summary>
    public sealed class SmoothSettings
    {
        public SmoothMode Mode = SmoothMode.Smooth;
        /// <summary>ぼかしの広さ（ガウスの σ。フレーム）。大きいほど強い。</summary>
        public float SigmaFrames = 2f;
        /// <summary>ノイズの除去で削る揺れの大きさ（カーブの値の幅に対する割合。0.02 = 2%）。</summary>
        public float NoiseThreshold = 0.02f;
        /// <summary>範囲を使う（false なら全体）。</summary>
        public bool UseRange;
        public int RangeStartFrame;
        public int RangeEndFrame;
        /// <summary>保護範囲（接地保護など）のキーを動かさない。</summary>
        public bool RespectProtected = true;
        /// <summary>対象のトラック（null = 全部）。</summary>
        public HashSet<TrackId> TrackIds;

        public SmoothSettings Clone()
        {
            var c = (SmoothSettings)MemberwiseClone();
            c.TrackIds = TrackIds != null ? new HashSet<TrackId>(TrackIds) : null;
            return c;
        }
    }

    /// <summary>
    /// 滑らかに / ノイズの除去（P2-POL-04、05）。既存のキーの値を、元のカーブをガウスで平均した値（ease を含む評価）へ動かす。
    /// キーの数・時刻・Ease は変えない（<c>WithValue</c>）。接線は自動のキーだけ計算し直す。保護範囲のキーは動かさない。
    /// ドキュメントは変えない（<see cref="Compute"/> の結果を <see cref="PolishCommon.BuildCommand"/> で確定する）。
    /// </summary>
    public static class SmoothOperation
    {
        public const string SmoothLabelKey = "cmd.polish.smooth";
        public const string DenoiseLabelKey = "cmd.polish.denoise";

        public static PolishResult Compute(IReadOnlyClipDocument doc, SmoothSettings s)
        {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            s = s ?? new SmoothSettings();
            var result = new PolishResult { LabelKey = s.Mode == SmoothMode.Smooth ? SmoothLabelKey : DenoiseLabelKey };
            float sigma = Math.Max(0.1f, s.SigmaFrames);
            var kernel = PolishCommon.GaussianKernel(sigma, out int radius);
            float dt = doc.FrameRate > 0f ? 1f / doc.FrameRate : 1f / 60f;
            float t0 = s.UseRange ? PolishCommon.FrameTime(doc, s.RangeStartFrame) : float.NegativeInfinity;
            float t1 = s.UseRange ? PolishCommon.FrameTime(doc, s.RangeEndFrame) : float.PositiveInfinity;

            foreach (var track in PolishCommon.CollectTracks(doc, s.TrackIds, null, result))
            {
                var curve = track.Curve;
                if (curve.Count < 2 || PolishCommon.IsStepped(curve)) continue;
                if (track.Channel.Kind == ChannelKind.Binding && track.Channel.Binding.IsActiveToggle) continue;
                var prot = s.RespectProtected ? PolishCommon.ProtectedFor(doc, track.Id) : null;
                float min = float.MaxValue, max = float.MinValue;
                foreach (var k in curve.Keys) { if (k.Value < min) min = k.Value; if (k.Value > max) max = k.Value; }
                float threshold = Math.Max(1e-6f, (max - min) * Math.Max(0f, s.NoiseThreshold));

                var keys = new List<Key>(curve.Keys);
                float maxDelta = 0f;
                bool any = false;
                for (int i = 0; i < keys.Count; i++)
                {
                    var key = keys[i];
                    if (key.Time < t0 - 1e-5f || key.Time > t1 + 1e-5f) continue;
                    if (PolishCommon.InAny(prot, key.Time)) continue;
                    float smooth = PolishCommon.GaussianAt(curve, key.Time, dt, kernel, radius);
                    float target;
                    if (s.Mode == SmoothMode.Smooth) target = smooth;
                    else
                    {
                        float hf = key.Value - smooth;
                        float keep = Math.Max(0f, Math.Abs(hf) - threshold) * Math.Sign(hf);
                        target = smooth + keep;
                    }
                    float d = Math.Abs(target - key.Value);
                    if (d <= 1e-7f) continue;
                    any = true;
                    if (d > maxDelta) maxDelta = d;
                    keys[i] = key.WithValue(target);
                }
                if (!any) continue;
                var change = PolishCommon.MakeChange(track, keys, true, maxDelta);
                if (change != null) result.Changes.Add(change);
            }
            return result;
        }
    }
}
