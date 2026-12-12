using System;
using System.Collections.Generic;
using System.Threading;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Bake
{
    /// <summary>フレームごとの評価済みの姿勢を返すもの（コンパイル結果 + 上書きバッファの評価。Editor.Core 側で実装する）。</summary>
    public interface IPoseSampler
    {
        /// <summary>フレームの姿勢を pose に書く（配列は再利用する）。</summary>
        void SamplePose(int frame, ref HumanPoseData pose);
    }

    /// <summary>任意オブジェクト基準のピン留め（P1-IK-07 / P1-IK-08）で、基準のオブジェクトのフレームごとのワールドの姿勢を返すもの。</summary>
    public interface IAnchorProvider
    {
        /// <summary>フレームでの基準の座標系。取れなければ false（そのフレームはワールドに固定する）。</summary>
        bool TryGetFrame(int frame, out Vector3 position, out Quaternion rotation);
    }

    /// <summary>区間ピン留めベイクの設定。</summary>
    public sealed class RangePinBakeSettings
    {
        /// <summary>範囲の最初のフレーム。</summary>
        public int StartFrame;
        /// <summary>範囲の最後のフレーム（含む）。</summary>
        public int EndFrame;
        /// <summary>基準のフレーム（ここでのエフェクタの姿勢を範囲全体で保つ）。</summary>
        public int ReferenceFrame;
        /// <summary>ベイク間隔（N フレームごと。最後のフレームは必ず含める）。</summary>
        public int Step = 1;
        /// <summary>固定するエフェクタ（手足の末端。FBIK のときは任意のエフェクタ）。</summary>
        public readonly List<IkEffector> PinnedEffectors = new List<IkEffector>();
        /// <summary>回転も固定するか。</summary>
        public bool PinRotation = true;
        /// <summary>任意オブジェクト基準にするときの基準（null ならワールドに固定）。</summary>
        public IAnchorProvider Anchor;
        /// <summary>スウィベルの決め方。</summary>
        public SwivelMode SwivelMode = SwivelMode.KeepCurrent;
        /// <summary>
        /// 各フレームの要求に固定のエフェクタ以外の目標を足す（FBIK で他のエフェクタを設定するときなど）。
        /// 引数はフレーム、そのフレームの評価済みの作業領域、要求。
        /// </summary>
        public Action<int, IPoseWorkspace, IkRequest> ConfigureRequest;
    }

    /// <summary>区間ピン留めベイクの 1 フレームの結果。</summary>
    public readonly struct FrameBakeResult
    {
        public FrameBakeResult(int frame, ChannelValues values, float positionError, bool converged)
        {
            Frame = frame;
            Values = values;
            PositionError = positionError;
            Converged = converged;
        }

        public int Frame { get; }
        /// <summary>そのフレームで変わったチャンネルの値。</summary>
        public ChannelValues Values { get; }
        public float PositionError { get; }
        public bool Converged { get; }
    }

    /// <summary>区間ピン留めベイクの結果。</summary>
    public sealed class RangePinBakeResult
    {
        private readonly List<FrameBakeResult> m_Frames = new List<FrameBakeResult>();
        private readonly HashSet<ChannelId> m_Channels = new HashSet<ChannelId>();

        /// <summary>フレームの順の結果。</summary>
        public IReadOnlyList<FrameBakeResult> Frames => m_Frames;
        /// <summary>いずれかのフレームで値を持つチャンネル。</summary>
        public IReadOnlyCollection<ChannelId> Channels => m_Channels;
        /// <summary>全フレームでの位置の誤差の最大値。</summary>
        public float MaxPositionError { get; private set; }
        /// <summary>許容値を超えたフレームの数。</summary>
        public int UnconvergedFrames { get; private set; }

        internal void Add(FrameBakeResult r)
        {
            m_Frames.Add(r);
            foreach (var kv in r.Values) m_Channels.Add(kv.Key);
            MaxPositionError = Math.Max(MaxPositionError, r.PositionError);
            if (!r.Converged) UnconvergedFrames++;
        }
    }

    /// <summary>
    /// 区間ピン留めベイク（ARCHITECTURE.md §10.5、P1-IK-08、P2-FBIK-09）。
    /// 基準のフレームのエフェクタのワールドの姿勢（または基準のオブジェクトに対する相対値）を記録し、
    /// 範囲の各フレーム（Step ごと）で評価 → <see cref="IkBaker"/> → チャンネル値を集める。
    /// キャンセルされたら <see cref="OperationCanceledException"/> を投げ、結果は返さない（呼び出し側は何も実行しない）。
    /// ソルバを差し替えれば FBIK 版（<see cref="Xpbd.XpbdBodySolver"/>）にもなる。
    /// </summary>
    public sealed class RangePinBakeAlgorithm
    {
        private readonly IkBaker m_Baker;
        private readonly IPoseSolver m_Solver;

        /// <param name="baker">補正ループ。</param>
        /// <param name="solver">ソルバ（null なら TwoBoneSolver）。</param>
        public RangePinBakeAlgorithm(IkBaker baker, IPoseSolver solver = null)
        {
            m_Baker = baker ?? throw new ArgumentNullException(nameof(baker));
            m_Solver = solver ?? new TwoBoneSolver(baker.Rig);
        }

        /// <summary>ベイクするフレームの一覧（Step ごと。最後のフレームを必ず含む）。</summary>
        public static List<int> EnumerateFrames(int start, int end, int step)
        {
            if (end < start) throw new ArgumentException("EndFrame must be >= StartFrame.");
            step = Math.Max(1, step);
            var frames = new List<int>();
            for (int f = start; f <= end; f += step) frames.Add(f);
            if (frames[frames.Count - 1] != end) frames.Add(end);
            return frames;
        }

        /// <summary>実行する。</summary>
        public RangePinBakeResult Run(RangePinBakeSettings settings, IPoseSampler sampler, IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));
            if (settings.PinnedEffectors.Count == 0) throw new ArgumentException("No pinned effectors.", nameof(settings));
            cancellationToken.ThrowIfCancellationRequested();

            var rig = m_Baker.Rig;
            var converter = m_Baker.Converter;
            var ws = new ArrayPoseWorkspace(converter.Topology);
            var pose = HumanPoseData.Create();

            // 基準のフレームのエフェクタの姿勢を記録する
            sampler.SamplePose(settings.ReferenceFrame, ref pose);
            converter.MusclesToWorkspace(pose, ws);
            int count = settings.PinnedEffectors.Count;
            var pinPos = new Vector3[count];
            var pinRot = new Quaternion[count];
            var anchors = new IkAnchor[count];
            bool refAnchor = false;
            Vector3 refFramePos = Vector3.zero;
            Quaternion refFrameRot = PoseMath.Identity;
            if (settings.Anchor != null) refAnchor = settings.Anchor.TryGetFrame(settings.ReferenceFrame, out refFramePos, out refFrameRot);
            for (int i = 0; i < count; i++)
            {
                int bone = IkRequest.BoneIndexOf(rig, settings.PinnedEffectors[i]);
                if (bone < 0) throw new ArgumentException($"Effector {settings.PinnedEffectors[i]} has no bone.", nameof(settings));
                pinPos[i] = ws.GetWorldPosition(bone);
                pinRot[i] = ws.GetWorldRotation(bone);
                if (refAnchor) anchors[i] = IkAnchor.FromWorld(pinPos[i], pinRot[i], refFramePos, refFrameRot);
            }

            var frames = EnumerateFrames(settings.StartFrame, settings.EndFrame, settings.Step);
            var result = new RangePinBakeResult();
            var request = new IkRequest();
            var bake = new IkBakeResult();
            for (int k = 0; k < frames.Count; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int frame = frames[k];
                sampler.SamplePose(frame, ref pose);
                converter.MusclesToWorkspace(pose, ws);

                request.Clear();
                request.SwivelMode = settings.SwivelMode;
                bool frameAnchor = false;
                Vector3 fp = Vector3.zero;
                Quaternion fr = PoseMath.Identity;
                if (refAnchor) frameAnchor = settings.Anchor.TryGetFrame(frame, out fp, out fr);
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = pinPos[i];
                    Quaternion q = pinRot[i];
                    if (frameAnchor) anchors[i].ToWorld(fp, fr, out p, out q);
                    request.Set(settings.PinnedEffectors[i], new EffectorGoal
                    {
                        Active = true,
                        Position = p,
                        Rotation = q,
                        UseRotation = settings.PinRotation,
                        PositionWeight = 1f,
                        RotationWeight = 1f,
                    });
                }
                settings.ConfigureRequest?.Invoke(frame, ws, request);

                m_Baker.Bake(pose, request, m_Solver, ws, bake);
                result.Add(new FrameBakeResult(frame, bake.Values.Clone(), bake.PositionError, bake.Converged));
                progress?.Report((k + 1) / (float)frames.Count);
            }
            return result;
        }
    }
}
