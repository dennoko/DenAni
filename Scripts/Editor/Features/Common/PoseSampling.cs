using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Common
{
    /// <summary>コンパイル結果やドキュメントから、ある時刻の値（姿勢）を取り出す補助。</summary>
    public static class PoseSampling
    {
        /// <summary>
        /// コンパイル結果の時刻 time の値。channels を省略すると全チャンネル（Passthrough を除く）。
        /// step が true ならステップ評価（ブロッキングの作業モード。セッションの値は <c>session.Viewport.IsStepEvaluation</c>）。
        /// </summary>
        public static ChannelValues Sample(CompiledClip clip, float time, IEnumerable<ChannelId> channels = null, bool step = false)
        {
            var result = new ChannelValues();
            if (clip == null) return result;
            if (channels == null)
            {
                foreach (var kv in clip.Curves)
                    if (!kv.Value.IsPassthrough && kv.Value.Count > 0) result.Set(kv.Key, step ? kv.Value.EvaluateStep(time) : kv.Value.Evaluate(time));
            }
            else
            {
                foreach (var ch in channels)
                    if (clip.TryGetCurve(ch, out var c) && !c.IsPassthrough && c.Count > 0) result.Set(ch, step ? c.EvaluateStep(time) : c.Evaluate(time));
            }
            return result;
        }

        /// <summary>ドキュメントのトラックの時刻 time の値（Passthrough を除く。レイヤーなどのステージは通らない）。</summary>
        public static ChannelValues Sample(IReadOnlyClipDocument document, float time, IEnumerable<ChannelId> channels = null)
        {
            var result = new ChannelValues();
            if (document == null) return result;
            HashSet<ChannelId> filter = channels != null ? new HashSet<ChannelId>(channels) : null;
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough || t.Curve.Count == 0) continue;
                if (filter != null && !filter.Contains(t.Channel)) continue;
                result.Set(t.Channel, t.Curve.Evaluate(time));
            }
            return result;
        }

        /// <summary>上書きバッファを値に重ねる（Interaction &gt; Pending &gt; 元の値）。</summary>
        public static ChannelValues WithOverrides(IReadOnlyChannelValues values, ChannelOverrideBuffer overrides)
        {
            var result = values != null ? new ChannelValues(values) : new ChannelValues();
            overrides?.ApplyTo(result);
            return result;
        }

        /// <summary>
        /// チャンネルの値から Humanoid の姿勢を作る。無い Muscle は 0、Root が無ければ fallback（既定は原点・単位回転）。
        /// </summary>
        public static HumanPoseData ToHumanPose(IReadOnlyChannelValues values, HumanPoseData? fallback = null)
        {
            var pose = fallback.HasValue ? fallback.Value.Clone() : HumanPoseData.Create();
            pose.EnsureAllocated();
            if (values != null) pose.ApplyChannels(values);
            if (!PoseMathIsFinite(pose.BodyRotation) || IsZero(pose.BodyRotation)) pose.BodyRotation = Quaternion.identity;
            else pose.BodyRotation = Humanoid.Workspace.PoseMath.Normalize(pose.BodyRotation);
            return pose;
        }

        /// <summary>
        /// curves（チャンネル → 評価関数）から時刻 time の Humanoid の姿勢を作る（FootIk の生成などで使う）。
        /// </summary>
        public static void FillHumanPose(Func<ChannelId, float, float?> evaluate, float time, ref HumanPoseData pose)
        {
            if (evaluate == null) throw new ArgumentNullException(nameof(evaluate));
            pose.EnsureAllocated();
            for (int i = 0; i < MuscleMap.MuscleCount; i++) pose.Muscles[i] = evaluate(ChannelId.Muscle(i), time) ?? 0f;
            var p = new Vector3(
                evaluate(ChannelId.Root(PoseComponent.TX), time) ?? 0f,
                evaluate(ChannelId.Root(PoseComponent.TY), time) ?? 0f,
                evaluate(ChannelId.Root(PoseComponent.TZ), time) ?? 0f);
            var q = new Quaternion(
                evaluate(ChannelId.Root(PoseComponent.QX), time) ?? 0f,
                evaluate(ChannelId.Root(PoseComponent.QY), time) ?? 0f,
                evaluate(ChannelId.Root(PoseComponent.QZ), time) ?? 0f,
                evaluate(ChannelId.Root(PoseComponent.QW), time) ?? 1f);
            pose.BodyPosition = p;
            pose.BodyRotation = IsZero(q) || !PoseMathIsFinite(q) ? Quaternion.identity : Humanoid.Workspace.PoseMath.Normalize(q);
        }

        private static bool IsZero(Quaternion q) => q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f;

        private static bool PoseMathIsFinite(Quaternion q) => Humanoid.Workspace.PoseMath.IsFinite(q);
    }
}
