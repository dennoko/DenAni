using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Vrc
{
    // IM9: ループと終端の検査、エモート用の検査（P2-VRC-04、05）。コンパイル結果（CompiledClip）だけを読む純粋な計算で、SDK に依存しない。
    // 検査器（IValidator）への変換は Features の ClipCheckValidators が行う。

    /// <summary>チャンネルごとの「同じとみなす差」と表示名。</summary>
    public static class PoseDiff
    {
        /// <summary>この差までは同じ値とみなす（Muscle は正規化値、Root は humanScale で正規化した長さ、BlendShape は 0〜100）。</summary>
        public static float Tolerance(ChannelId channel)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle: return 0.02f;
                case ChannelKind.Root: return channel.Component <= PoseComponent.TZ ? 0.01f : 0.005f;
                case ChannelKind.IkGoal: return channel.Component <= PoseComponent.TZ ? 0.01f : 0.005f;
                case ChannelKind.Binding:
                    {
                        var b = channel.Binding;
                        if (b.IsBlendShape) return 1f;
                        if (b.IsActiveToggle) return 0.5f;
                        string p = b.PropertyName;
                        if (p.StartsWith("localEulerAngles", StringComparison.Ordinal) || p.StartsWith("m_LocalEulerAngles", StringComparison.Ordinal)) return 1f;
                        if (p.StartsWith("m_LocalRotation", StringComparison.Ordinal)) return 0.005f;
                        return 0.001f;
                    }
                default: return 0.001f;
            }
        }

        /// <summary>ルートの水平移動（RootT の X、Z）。ループや終端の比較では差を見ない（移動はあってよい）。</summary>
        public static bool IsRootPlane(ChannelId channel) =>
            channel.Kind == ChannelKind.Root && (channel.Component == PoseComponent.TX || channel.Component == PoseComponent.TZ);

        /// <summary>ルートの回転（RootQ）。ループや終端の比較では見ない（Loop Pose の向きの設定で扱う）。</summary>
        public static bool IsRootRotation(ChannelId channel) =>
            channel.Kind == ChannelKind.Root && channel.Component >= PoseComponent.QX;

        /// <summary>メッセージに出すチャンネルの名前。</summary>
        public static string Label(ChannelId channel)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle: return HumanoidChannelNaming.GetMuscleClipName(channel.Index);
                case ChannelKind.Root: return HumanoidChannelNaming.GetRootPropertyName(channel.Component);
                case ChannelKind.IkGoal: return HumanoidChannelNaming.GetHumanoidPropertyName(channel);
                case ChannelKind.Binding:
                    return string.IsNullOrEmpty(channel.Binding.Path) ? channel.Binding.PropertyName : channel.Binding.Path + "." + channel.Binding.PropertyName;
                default: return channel.ToString();
            }
        }
    }

    /// <summary>チャンネル 1 つの 2 点の差。</summary>
    public sealed class ChannelDelta
    {
        public ChannelDelta(ChannelId channel, float a, float b)
        {
            Channel = channel;
            A = a;
            B = b;
            Tolerance = PoseDiff.Tolerance(channel);
        }

        public ChannelId Channel { get; }
        public float A { get; }
        public float B { get; }
        public float Delta => Math.Abs(B - A);
        public float Tolerance { get; }
        /// <summary>差が許容の何倍か。</summary>
        public float Ratio => Tolerance > 0f ? Delta / Tolerance : Delta;
        public string Label => PoseDiff.Label(Channel);
    }

    /// <summary>ループの検査の結果。</summary>
    public sealed class LoopReport
    {
        /// <summary>クリップの Loop Time。</summary>
        public bool LoopTime { get; internal set; }
        /// <summary>クリップの Loop Pose（loopBlend）。</summary>
        public bool LoopPose { get; internal set; }
        /// <summary>Humanoid の Muscle を含むか。</summary>
        public bool HasHumanoid { get; internal set; }
        /// <summary>先頭と末尾で許容を超えて違うチャンネル（差の大きい順）。</summary>
        public List<ChannelDelta> Mismatches { get; } = new List<ChannelDelta>();
        /// <summary>動きがあるか（全チャンネルが一定なら false）。</summary>
        public bool IsAnimated { get; internal set; }

        public ChannelDelta Worst => Mismatches.Count > 0 ? Mismatches[0] : null;
        /// <summary>Loop Time が無効だが、先頭と末尾が一致していて動きのあるクリップ（ループの可能性）。</summary>
        public bool LooksLikeLoop => !LoopTime && IsAnimated && Mismatches.Count == 0;
    }

    /// <summary>
    /// 後から「ループ合わせ」（IM8）へ誘導するための拡張点。実装は [DenAniExtension] を付ける。
    /// ループの検査のパネルは、実装があれば「ループ合わせ」のボタンを出し、先頭と末尾の差があるチャンネルを渡す。
    /// </summary>
    public interface ILoopFitLauncher
    {
        /// <summary>表示名のローカライズキー。</summary>
        string LabelKey { get; }
        /// <summary>channels の先頭と末尾を合わせる操作を始める。</summary>
        void Launch(EditSession session, IReadOnlyList<ChannelId> channels);
    }

    /// <summary>ループと終端の検査。</summary>
    public static class LoopChecks
    {
        /// <summary>検査の結果の機械可読なコード（ValidationIssue.Code）。IM8 などが差のある検査結果を見つけるのに使う。</summary>
        public const string MismatchCode = "clipcheck.loop.mismatch";
        public const string NoLoopPoseCode = "clipcheck.loop.noLoopPose";
        public const string LooksLikeLoopCode = "clipcheck.loop.looksLike";

        /// <summary>先頭（時刻 0）と末尾（クリップの長さ）の値を比べる。</summary>
        public static LoopReport Analyze(CompiledClip compiled)
        {
            var report = new LoopReport();
            if (compiled == null) return report;
            report.LoopTime = compiled.Settings.loopTime;
            report.LoopPose = compiled.Settings.loopBlend;
            float end = compiled.LengthSeconds;
            foreach (var ch in compiled.Channels)
            {
                if (!compiled.TryGetCurve(ch, out var curve) || curve.IsPassthrough || curve.Count == 0) continue;
                if (ch.Kind == ChannelKind.Muscle) report.HasHumanoid = true;
                float tol = PoseDiff.Tolerance(ch);
                if (!report.IsAnimated && Range(curve) > tol) report.IsAnimated = true;
                if (PoseDiff.IsRootPlane(ch) || PoseDiff.IsRootRotation(ch)) continue;
                var d = new ChannelDelta(ch, curve.Evaluate(0f), curve.Evaluate(end));
                if (d.Ratio > 1f) report.Mismatches.Add(d);
            }
            report.Mismatches.Sort((x, y) => y.Ratio.CompareTo(x.Ratio));
            return report;
        }

        private static float Range(CompiledCurve curve)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var k in curve.Keys)
            {
                if (k.Value < min) min = k.Value;
                if (k.Value > max) max = k.Value;
            }
            return max - min;
        }
    }

    /// <summary>足の滑り 1 区間。</summary>
    public sealed class FootSlide
    {
        public FootSlide(int goal, int startFrame, int endFrame, float distance)
        {
            Goal = goal;
            StartFrame = startFrame;
            EndFrame = endFrame;
            Distance = distance;
        }

        /// <summary>IK ゴール（AvatarIKGoal の値。0 = 左足、1 = 右足）。</summary>
        public int Goal { get; }
        public int StartFrame { get; }
        public int EndFrame { get; }
        /// <summary>接地の間に足が水平に動いた距離の合計（humanScale で正規化）。</summary>
        public float Distance { get; }
    }

    /// <summary>エモートの検査の設定（既定値は Action レイヤーのエモートの目安）。</summary>
    public sealed class EmoteCheckOptions
    {
        /// <summary>Hips（RootT）が最初のフレームから水平に離れてよい距離（humanScale で正規化）。</summary>
        public float HipsMaxHorizontal = 0.3f;
        /// <summary>Hips が最初のフレームから垂直に動いてよい量。</summary>
        public float HipsMaxVertical = 0.5f;
        /// <summary>足が床にあるとみなす高さ（足ごとの最も低い位置からの差）。</summary>
        public float ContactHeight = 0.03f;
        /// <summary>接地の間に水平に動いてよい距離の合計。これを超えると滑りとみなす。</summary>
        public float SlideDistance = 0.03f;
        /// <summary>先頭・末尾のポーズの差の許容（チャンネルごとの許容の何倍まで）。</summary>
        public float EdgeRatioLimit = 3f;
        /// <summary>Locomotion との境のポーズ（立ち姿勢など）。指定すると先頭と末尾をこれと比べる。指定しなければ先頭と末尾を比べる。</summary>
        public IReadOnlyChannelValues ReferencePose;
    }

    /// <summary>エモートの検査の結果。</summary>
    public sealed class EmoteReport
    {
        /// <summary>RootT（Hips）のカーブがあるか。</summary>
        public bool HasRoot { get; internal set; }
        /// <summary>最初のフレームからの水平の最大の移動量。</summary>
        public float HipsHorizontal { get; internal set; }
        /// <summary>最初のフレームからの垂直の最大の移動量。</summary>
        public float HipsVertical { get; internal set; }
        /// <summary>足の滑りを調べられたか（IK ゴールのカーブがあったか）。</summary>
        public bool FootChecked { get; internal set; }
        public List<FootSlide> FootSlides { get; } = new List<FootSlide>();
        /// <summary>先頭のポーズの差（基準のポーズ、無ければ末尾との差）が許容を超えたチャンネル。</summary>
        public List<ChannelDelta> StartMismatches { get; } = new List<ChannelDelta>();
        /// <summary>末尾のポーズの差（基準のポーズとの差）が許容を超えたチャンネル。基準が無いときは空。</summary>
        public List<ChannelDelta> EndMismatches { get; } = new List<ChannelDelta>();
        /// <summary>先頭・末尾を基準のポーズと比べたか（false なら先頭と末尾を比べた）。</summary>
        public bool UsedReference { get; internal set; }
        /// <summary>Loop Time が有効か（有効ならループの検査の対象で、ここの先頭と末尾の比較は行わない）。</summary>
        public bool LoopTime { get; internal set; }
    }

    /// <summary>エモート用の検査: Hips の移動量、足の滑り、1 フレーム目と末尾のポーズ。</summary>
    public static class EmoteChecks
    {
        public const string HipsCode = "clipcheck.emote.hips";
        public const string FootSlideCode = "clipcheck.emote.footSlide";
        public const string StartPoseCode = "clipcheck.emote.startPose";
        public const string EndPoseCode = "clipcheck.emote.endPose";
        public const string EdgeMismatchCode = "clipcheck.emote.edgeMismatch";

        public static EmoteReport Analyze(CompiledClip compiled, EmoteCheckOptions options = null)
        {
            options = options ?? new EmoteCheckOptions();
            var report = new EmoteReport();
            if (compiled == null) return report;
            report.LoopTime = compiled.Settings.loopTime;
            int frames = Math.Max(1, compiled.LengthFrames);
            float fps = compiled.FrameRate > 0f ? compiled.FrameRate : ClipDocument.DefaultFrameRate;

            AnalyzeHips(compiled, frames, fps, report);
            AnalyzeFeet(compiled, frames, fps, options, report);
            AnalyzeEdges(compiled, options, report);
            return report;
        }

        private static void AnalyzeHips(CompiledClip compiled, int frames, float fps, EmoteReport report)
        {
            bool hasX = compiled.TryGetCurve(ChannelId.Root(PoseComponent.TX), out var cx);
            bool hasY = compiled.TryGetCurve(ChannelId.Root(PoseComponent.TY), out var cy);
            bool hasZ = compiled.TryGetCurve(ChannelId.Root(PoseComponent.TZ), out var cz);
            if (!hasX && !hasY && !hasZ) return;
            report.HasRoot = true;
            float x0 = hasX ? cx.Evaluate(0f) : 0f, y0 = hasY ? cy.Evaluate(0f) : 0f, z0 = hasZ ? cz.Evaluate(0f) : 0f;
            for (int f = 1; f <= frames; f++)
            {
                float t = FrameMath.FrameToTime(f, fps);
                float dx = hasX ? cx.Evaluate(t) - x0 : 0f, dz = hasZ ? cz.Evaluate(t) - z0 : 0f;
                float dy = hasY ? Math.Abs(cy.Evaluate(t) - y0) : 0f;
                float h = (float)Math.Sqrt(dx * dx + dz * dz);
                if (h > report.HipsHorizontal) report.HipsHorizontal = h;
                if (dy > report.HipsVertical) report.HipsVertical = dy;
            }
        }

        private static void AnalyzeFeet(CompiledClip compiled, int frames, float fps, EmoteCheckOptions options, EmoteReport report)
        {
            // 足の IK ゴール（0 = 左足、1 = 右足）。位置は RootT と同じ空間なので、そのまま足の位置として読む
            bool any = false;
            for (int goal = 0; goal < 2; goal++)
            {
                bool hx = compiled.TryGetCurve(ChannelId.IkGoal(goal, PoseComponent.TX), out var cx);
                bool hy = compiled.TryGetCurve(ChannelId.IkGoal(goal, PoseComponent.TY), out var cy);
                bool hz = compiled.TryGetCurve(ChannelId.IkGoal(goal, PoseComponent.TZ), out var cz);
                if (!hx || !hy || !hz || cx.IsPassthrough || cy.IsPassthrough || cz.IsPassthrough) continue;
                any = true;
                var px = new float[frames + 1];
                var py = new float[frames + 1];
                var pz = new float[frames + 1];
                float minY = float.MaxValue;
                for (int f = 0; f <= frames; f++)
                {
                    float t = FrameMath.FrameToTime(f, fps);
                    px[f] = cx.Evaluate(t);
                    py[f] = cy.Evaluate(t);
                    pz[f] = cz.Evaluate(t);
                    if (py[f] < minY) minY = py[f];
                }
                int f0 = -1;
                float path = 0f;
                for (int f = 0; f <= frames + 1; f++)
                {
                    bool contact = f <= frames && py[f] <= minY + options.ContactHeight;
                    if (contact)
                    {
                        if (f0 < 0) { f0 = f; path = 0f; }
                        else
                        {
                            float dx = px[f] - px[f - 1], dz = pz[f] - pz[f - 1];
                            path += (float)Math.Sqrt(dx * dx + dz * dz);
                        }
                    }
                    else if (f0 >= 0)
                    {
                        if (f - 1 > f0 && path > options.SlideDistance) report.FootSlides.Add(new FootSlide(goal, f0, f - 1, path));
                        f0 = -1;
                    }
                }
            }
            report.FootChecked = any;
        }

        private static void AnalyzeEdges(CompiledClip compiled, EmoteCheckOptions options, EmoteReport report)
        {
            float end = compiled.LengthSeconds;
            var reference = options.ReferencePose;
            report.UsedReference = reference != null && reference.Count > 0;
            foreach (var ch in compiled.Channels)
            {
                if (!compiled.TryGetCurve(ch, out var curve) || curve.IsPassthrough || curve.Count == 0) continue;
                if (PoseDiff.IsRootPlane(ch) || PoseDiff.IsRootRotation(ch)) continue;
                if (ch.Kind != ChannelKind.Muscle && ch.Kind != ChannelKind.Root) continue;
                float first = curve.Evaluate(0f), last = curve.Evaluate(end);
                if (report.UsedReference)
                {
                    if (!reference.TryGetValue(ch, out float r)) continue;
                    var ds = new ChannelDelta(ch, r, first);
                    if (ds.Ratio > options.EdgeRatioLimit) report.StartMismatches.Add(ds);
                    var de = new ChannelDelta(ch, r, last);
                    if (de.Ratio > options.EdgeRatioLimit) report.EndMismatches.Add(de);
                }
                else if (!report.LoopTime)
                {
                    var d = new ChannelDelta(ch, first, last);
                    if (d.Ratio > options.EdgeRatioLimit) report.StartMismatches.Add(d);
                }
            }
            report.StartMismatches.Sort((a, b) => b.Ratio.CompareTo(a.Ratio));
            report.EndMismatches.Sort((a, b) => b.Ratio.CompareTo(a.Ratio));
        }
    }
}
