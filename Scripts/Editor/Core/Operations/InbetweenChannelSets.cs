using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>中割りの 1 回分の入力（<see cref="IInbetweenChannelSet"/> に渡す）。</summary>
    public sealed class InbetweenContext
    {
        public InbetweenContext(IReadOnlyClipDocument document, IChannelSampler sampler, float previousTime, float nextTime,
            HumanPoseData rest, IReadOnlyList<TrackId> tracks, PoseParts parts, bool humanoidAvatar)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
            PreviousTime = previousTime;
            NextTime = nextTime;
            Rest = rest;
            Tracks = tracks;
            Parts = parts;
            HumanoidAvatar = humanoidAvatar;
        }

        public IReadOnlyClipDocument Document { get; }
        /// <summary>カーブの評価器（キーの時刻なのでステップ評価でも同じ値）。</summary>
        public IChannelSampler Sampler { get; }
        public float PreviousTime { get; }
        public float NextTime { get; }
        /// <summary>カーブの無い Humanoid のチャンネルの値。</summary>
        public HumanPoseData Rest { get; }
        /// <summary>対象のトラック（null か空なら全トラック）。</summary>
        public IReadOnlyList<TrackId> Tracks { get; }
        /// <summary>対象の部位。</summary>
        public PoseParts Parts { get; }
        /// <summary>Humanoid のアバター（トラックの指定が無いとき、カーブの無い Muscle も含めて全身を対象にする）。</summary>
        public bool HumanoidAvatar { get; }

        public bool HasTrackFilter => Tracks != null && Tracks.Count > 0;

        /// <summary>対象のトラックのチャンネル（Passthrough を除く。指定が無ければ全トラック）を列挙する。</summary>
        public IEnumerable<ChannelId> CandidateChannels()
        {
            if (HasTrackFilter)
            {
                foreach (var id in Tracks)
                    if (Document.TryGetTrack(id, out var t) && !t.Passthrough) yield return t.Channel;
            }
            else
            {
                foreach (var t in Document.Tracks)
                    if (!t.Passthrough && t.Curve.Count > 0) yield return t.Channel;
            }
        }
    }

    /// <summary>
    /// 中割りの対象チャンネルの集合（IM6）。実装ごとに、対象の集め方（<see cref="Collect"/>）と前後のキーの値の取り方（<see cref="Capture"/>）、
    /// 補間（<see cref="Interpolate"/>）を持つ。実装は <see cref="HumanoidInbetweenSet"/>、<see cref="GenericInbetweenSet"/>、<see cref="BlendShapeInbetweenSet"/>。
    /// </summary>
    public interface IInbetweenChannelSet
    {
        string Id { get; }
        /// <summary>この集合に属する対象のチャンネルを into に足す（重複しない）。</summary>
        void Collect(InbetweenContext context, List<ChannelId> into);
        /// <summary>channels（この集合のもの）の前後のキーの値を previous と next に書く。</summary>
        void Capture(InbetweenContext context, IReadOnlyList<ChannelId> channels, ChannelValues previous, ChannelValues next);
        /// <summary>t での値を result に書く。</summary>
        void Interpolate(IReadOnlyList<ChannelId> channels, IReadOnlyChannelValues previous, IReadOnlyChannelValues next, float t, ChannelValues result);
        /// <summary>チャンネルがこの集合に属するか。</summary>
        bool Owns(ChannelId channel);
    }

    /// <summary>Humanoid（Muscle、RootT / RootQ、IK ゴール）。Muscle と RootT は線形、RootQ と IK ゴールの Q は slerp。</summary>
    public sealed class HumanoidInbetweenSet : IInbetweenChannelSet
    {
        public string Id => "humanoid";

        public bool Owns(ChannelId channel) => channel.IsHumanoid;

        public void Collect(InbetweenContext context, List<ChannelId> into)
        {
            var found = new HashSet<ChannelId>();
            if (context.HasTrackFilter)
            {
                foreach (var ch in context.CandidateChannels())
                    if (ch.IsHumanoid && PosePartsUtil.Includes(context.Parts, ch)) found.Add(ch);
            }
            else
            {
                if (context.HumanoidAvatar)
                {
                    var full = new List<ChannelId>();
                    PoseChannelSets.AddFullBodyChannels(full);
                    foreach (var ch in full) if (PosePartsUtil.Includes(context.Parts, ch)) found.Add(ch);
                }
                foreach (var ch in context.CandidateChannels())
                    if (ch.Kind == ChannelKind.IkGoal && PosePartsUtil.Includes(context.Parts, ch)) found.Add(ch);
            }
            foreach (var ch in found) if (!into.Contains(ch)) into.Add(ch);
        }

        /// <summary>全身のフォールバック（対象が空のとき）。</summary>
        public static void CollectFullBody(PoseParts parts, List<ChannelId> into)
        {
            var full = new List<ChannelId>();
            PoseChannelSets.AddFullBodyChannels(full);
            foreach (var ch in full) if (PosePartsUtil.Includes(parts, ch) && !into.Contains(ch)) into.Add(ch);
        }

        public void Capture(InbetweenContext context, IReadOnlyList<ChannelId> channels, ChannelValues previous, ChannelValues next)
        {
            var rest = context.Rest.IsValid ? context.Rest.Clone() : HumanPoseData.Create();
            rest.EnsureAllocated();
            var p = HumanoidPoseSampling.Sample(context.Sampler, context.PreviousTime, rest);
            var n = HumanoidPoseSampling.Sample(context.Sampler, context.NextTime, rest);
            foreach (var ch in channels)
            {
                if (ch.Kind == ChannelKind.Muscle)
                {
                    int i = ch.Index;
                    if (i < 0 || i >= MuscleMap.MuscleCount) continue;
                    previous.Set(ch, p.Muscles[i]);
                    next.Set(ch, n.Muscles[i]);
                }
                else if (ch.Kind == ChannelKind.Root)
                {
                    int c = ch.Index;
                    if (c >= 0 && c < 3) { previous.Set(ch, p.BodyPosition[c]); next.Set(ch, n.BodyPosition[c]); }
                    else if (c >= 3 && c < 7) { previous.Set(ch, p.BodyRotation[c - 3]); next.Set(ch, n.BodyRotation[c - 3]); }
                }
                else if (ch.Kind == ChannelKind.IkGoal)
                {
                    if (context.Sampler.TryEvaluate(ch, context.PreviousTime, out float a) && context.Sampler.TryEvaluate(ch, context.NextTime, out float b))
                    {
                        previous.Set(ch, a);
                        next.Set(ch, b);
                    }
                }
            }
        }

        public void Interpolate(IReadOnlyList<ChannelId> channels, IReadOnlyChannelValues previous, IReadOnlyChannelValues next, float t, ChannelValues result) =>
            ChannelBlend.Interpolate(channels, previous, next, t, result);
    }

    /// <summary>Generic の Transform（位置とスケールは線形、回転は slerp、Euler は成分ごとの線形）とそのほかのバインディング（BlendShape と m_IsActive を除く）。</summary>
    public sealed class GenericInbetweenSet : IInbetweenChannelSet
    {
        public string Id => "generic";

        public bool Owns(ChannelId channel) => channel.Kind == ChannelKind.Binding && !channel.Binding.IsBlendShape && !channel.Binding.IsActiveToggle;

        public void Collect(InbetweenContext context, List<ChannelId> into)
        {
            foreach (var ch in context.CandidateChannels())
                if (Owns(ch) && PosePartsUtil.Includes(context.Parts, ch) && !into.Contains(ch)) into.Add(ch);
        }

        public void Capture(InbetweenContext context, IReadOnlyList<ChannelId> channels, ChannelValues previous, ChannelValues next) =>
            InbetweenSampling.CaptureByEvaluation(context, channels, previous, next);

        public void Interpolate(IReadOnlyList<ChannelId> channels, IReadOnlyChannelValues previous, IReadOnlyChannelValues next, float t, ChannelValues result) =>
            ChannelBlend.Interpolate(channels, previous, next, t, result);
    }

    /// <summary>BlendShape（線形）。</summary>
    public sealed class BlendShapeInbetweenSet : IInbetweenChannelSet
    {
        public string Id => "blendShape";

        public bool Owns(ChannelId channel) => channel.Kind == ChannelKind.Binding && channel.Binding.IsBlendShape;

        public void Collect(InbetweenContext context, List<ChannelId> into)
        {
            foreach (var ch in context.CandidateChannels())
                if (Owns(ch) && PosePartsUtil.Includes(context.Parts, ch) && !into.Contains(ch)) into.Add(ch);
        }

        public void Capture(InbetweenContext context, IReadOnlyList<ChannelId> channels, ChannelValues previous, ChannelValues next) =>
            InbetweenSampling.CaptureByEvaluation(context, channels, previous, next);

        public void Interpolate(IReadOnlyList<ChannelId> channels, IReadOnlyChannelValues previous, IReadOnlyChannelValues next, float t, ChannelValues result)
        {
            foreach (var ch in channels)
                if (previous.TryGetValue(ch, out float a) && next.TryGetValue(ch, out float b)) result.Set(ch, a + (b - a) * t);
        }
    }

    internal static class InbetweenSampling
    {
        public static void CaptureByEvaluation(InbetweenContext context, IReadOnlyList<ChannelId> channels, ChannelValues previous, ChannelValues next)
        {
            foreach (var ch in channels)
            {
                if (context.Sampler.TryEvaluate(ch, context.PreviousTime, out float a) && context.Sampler.TryEvaluate(ch, context.NextTime, out float b))
                {
                    previous.Set(ch, a);
                    next.Set(ch, b);
                }
            }
        }
    }

    /// <summary>標準の集合（<see cref="InbetweenOperation"/> が使う）。</summary>
    public static class InbetweenChannelSets
    {
        private static readonly IInbetweenChannelSet[] s_Standard =
        {
            new HumanoidInbetweenSet(), new GenericInbetweenSet(), new BlendShapeInbetweenSet(),
        };

        public static IReadOnlyList<IInbetweenChannelSet> Standard => s_Standard;
    }
}
