using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>チャンネルの値を時刻で評価するもの（ドキュメントかコンパイル結果）。</summary>
    public interface IChannelSampler
    {
        /// <summary>チャンネルの time での値。カーブが無ければ false。</summary>
        bool TryEvaluate(ChannelId channel, float time, out float value);
    }

    /// <summary>
    /// ドキュメントのトラックを評価する（Passthrough と空のトラックは評価しない）。
    /// step が true なら、キーの間は前のキーの値を保つ（ブロッキングのステップ評価。UI_UX_PLAN.md §4.5。
    /// プレビューの階段カーブ <see cref="CompiledClip.WithStepInterpolation"/> と同じ値になる）。
    /// セッションの作業モードに従ったものは <see cref="EditSession.CreateSampler()"/> で作る。
    /// </summary>
    public sealed class DocumentChannelSampler : IChannelSampler
    {
        private readonly IReadOnlyClipDocument m_Document;

        public DocumentChannelSampler(IReadOnlyClipDocument document, bool step = false)
        {
            m_Document = document ?? throw new ArgumentNullException(nameof(document));
            Step = step;
        }

        /// <summary>ステップ評価するか。</summary>
        public bool Step { get; }

        public bool TryEvaluate(ChannelId channel, float time, out float value)
        {
            if (m_Document.TryGetTrackByChannel(channel, out var track) && !track.Passthrough && track.Curve.Count > 0)
            {
                value = Step ? CurveEvaluator.EvaluateStep(track.Curve, time) : track.Curve.Evaluate(time);
                return true;
            }
            value = 0f;
            return false;
        }
    }

    /// <summary>コンパイル結果を評価する（Passthrough は評価しない）。step が true ならステップ評価（<see cref="DocumentChannelSampler"/> と同じ）。</summary>
    public sealed class CompiledChannelSampler : IChannelSampler
    {
        private readonly CompiledClip m_Clip;

        public CompiledChannelSampler(CompiledClip clip, bool step = false)
        {
            m_Clip = clip ?? throw new ArgumentNullException(nameof(clip));
            Step = step;
        }

        /// <summary>ステップ評価するか。</summary>
        public bool Step { get; }

        public bool TryEvaluate(ChannelId channel, float time, out float value)
        {
            if (m_Clip.TryGetCurve(channel, out var curve) && !curve.IsPassthrough && curve.Count > 0)
            {
                value = Step ? curve.EvaluateStep(time) : curve.Evaluate(time);
                return true;
            }
            value = 0f;
            return false;
        }
    }

    /// <summary>
    /// Humanoid の姿勢の計算に必要なもの一式（変換器、RigDescriptor、休止姿勢）。オペレーションはこれだけを受け取るので、
    /// テストでは <c>TestRig</c>（FakeHumanoidConverter）から作れる。セッションでは <see cref="Session.HumanoidPoseService"/> が持つ。
    /// </summary>
    public sealed class HumanoidPoseContext
    {
        /// <param name="converter">Muscle とボーンの変換器。</param>
        /// <param name="rig">RigDescriptor（IK を使わないオペレーションだけなら null でもよい）。</param>
        /// <param name="restPose">
        /// カーブの無いチャンネルの既定値（Muscle は通常 0、BodyPosition / BodyRotation はバインドポーズの値）。
        /// 省略すると、変換器のバインドポーズを Muscle に変換し、Muscle だけを 0 にしたものを使う。
        /// </param>
        public HumanoidPoseContext(IHumanoidPoseConverter converter, RigDescriptor rig, HumanPoseData? restPose = null)
        {
            Converter = converter ?? throw new ArgumentNullException(nameof(converter));
            Rig = rig;
            if (restPose.HasValue && restPose.Value.IsValid) RestPose = restPose.Value.Clone();
            else RestPose = ComputeRestPose(converter);
        }

        public IHumanoidPoseConverter Converter { get; }
        public RigDescriptor Rig { get; }
        /// <summary>カーブの無いチャンネルの既定値（読み取り専用として扱うこと。書き換えるなら Clone する）。</summary>
        public HumanPoseData RestPose { get; }
        public BoneTopology Topology => Converter.Topology;

        /// <summary>変換器のバインドポーズの BodyPosition / BodyRotation と、全 Muscle 0 の姿勢。</summary>
        public static HumanPoseData ComputeRestPose(IHumanoidPoseConverter converter)
        {
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            var ws = converter.CreateWorkspace();
            var pose = converter.ToMuscles(ws);
            Array.Clear(pose.Muscles, 0, pose.Muscles.Length);
            return pose;
        }

        /// <summary>姿勢を反映した新しい作業領域。</summary>
        public ArrayPoseWorkspace CreateWorkspace(in HumanPoseData pose)
        {
            var ws = Converter.CreateWorkspace();
            Converter.MusclesToWorkspace(pose, ws);
            return ws;
        }
    }

    /// <summary>Humanoid の姿勢の評価（ARCHITECTURE.md §10.4 の「現在の評価ポーズ」）。</summary>
    public static class HumanoidPoseSampling
    {
        /// <summary>
        /// time の姿勢を評価する。カーブの無い Muscle は fallback の値（通常 0）、RootT / RootQ は fallback の値を使う。
        /// overrides を渡すと最後に重ねる（Pending と Interaction。layers で選ぶ）。
        /// </summary>
        public static HumanPoseData Sample(IChannelSampler sampler, float time, in HumanPoseData fallback,
            ChannelOverrideBuffer overrides = null, OverrideLayers layers = OverrideLayers.All)
        {
            var pose = fallback.Clone();
            pose.EnsureAllocated();
            SampleInto(sampler, time, ref pose, fallback, overrides, layers);
            return pose;
        }

        /// <summary><see cref="Sample"/> の配列を再利用する版。</summary>
        public static void SampleInto(IChannelSampler sampler, float time, ref HumanPoseData pose, in HumanPoseData fallback,
            ChannelOverrideBuffer overrides = null, OverrideLayers layers = OverrideLayers.All)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            pose.CopyFrom(fallback);
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
            {
                if (sampler.TryEvaluate(ChannelId.Muscle(i), time, out float v)) pose.Muscles[i] = v;
            }
            var values = new ChannelValues();
            for (int c = 0; c < 7; c++)
            {
                var ch = ChannelId.Root(c);
                if (sampler.TryEvaluate(ch, time, out float v)) values.Set(ch, v);
            }
            if (overrides != null)
            {
                if ((layers & OverrideLayers.Pending) != 0) values.SetAll(overrides.Pending);
                if ((layers & OverrideLayers.Interaction) != 0) values.SetAll(overrides.Interaction);
            }
            pose.ApplyChannels(values);
        }
    }

    /// <summary>区間ピン留めベイクの <see cref="IPoseSampler"/>（チャンネルの評価をフレームごとの姿勢にする）。</summary>
    public sealed class ChannelPoseSampler : IPoseSampler
    {
        private readonly IChannelSampler m_Sampler;
        private readonly float m_FrameRate;
        private readonly HumanPoseData m_Fallback;

        public ChannelPoseSampler(IChannelSampler sampler, float frameRate, in HumanPoseData fallback)
        {
            m_Sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
            m_FrameRate = frameRate > 0f ? frameRate : ClipDocument.DefaultFrameRate;
            m_Fallback = fallback.Clone();
        }

        public void SamplePose(int frame, ref HumanPoseData pose)
        {
            pose.EnsureAllocated();
            HumanoidPoseSampling.SampleInto(m_Sampler, FrameMath.FrameToTime(frame, m_FrameRate), ref pose, m_Fallback);
        }
    }
}
