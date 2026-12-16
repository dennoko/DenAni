using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Trail
{
    /// <summary>
    /// 軌跡の制御（IM4）。セッションごとに 1 つ。<see cref="Tick"/>（EditorApplication.update から）で、対象の線のキャッシュを
    /// 時間の予算内で少しずつ作り直す。ドキュメントの変更（<see cref="EditSession.DocumentChanged"/>、世代番号）で線を「古い」にして
    /// （値は残して描き続ける）、現在フレームに近いフレームから作り直す。現在フレームの点は、仮ポーズと Interaction（IK ドラッグ中）を
    /// 含めて、変わるたびにすぐ作り直す（ドラッグ中に線がついてくる）。
    /// Humanoid は姿勢を作業領域で計算するのでアバターに触れない。Generic はプレビューをサンプリングしてボーンの Transform を読む。
    /// </summary>
    public sealed class TrailController : IDisposable
    {
        private readonly SessionRuntime m_Runtime;
        private readonly TrailCache m_Cache = new TrailCache();
        private readonly TrailUpdater m_Updater;
        private readonly TrailFrameSampler m_Sampler;
        private readonly List<TrailTarget> m_Targets = new List<TrailTarget>();
        private readonly List<TrailLine> m_Lines = new List<TrailLine>();
        private readonly Dictionary<string, List<int>> m_KeyFrames = new Dictionary<string, List<int>>();
        private long m_KeyFramesRevision = long.MinValue;
        private TrailSettings m_Settings;
        private bool m_CurrentDirty = true;
        private int m_LastFrame = -1;
        private int m_RangeStart;
        private int m_RangeEnd = -1;
        private bool m_Subscribed;

        public TrailController(SessionRuntime runtime, TrailSettings settings = null)
        {
            m_Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            m_Settings = settings?.Clone() ?? new TrailSettings();
            m_Sampler = new TrailFrameSampler(runtime);
            m_Updater = new TrailUpdater(m_Sampler);
            Subscribe();
        }

        public TrailSettings Settings => m_Settings;
        public TrailCache Cache => m_Cache;
        public bool IsComplete => m_Updater.IsComplete;
        public IReadOnlyList<TrailTarget> Targets => m_Targets;
        public IReadOnlyList<TrailLine> Lines => m_Lines;
        public int RangeStart => m_RangeStart;
        public int RangeEnd => m_RangeEnd;

        /// <summary>設定を変える（キャッシュは使い回す。対象や範囲が変われば次の Tick で足りない分を作る）。</summary>
        public void SetSettings(TrailSettings settings)
        {
            m_Settings = settings?.Clone() ?? new TrailSettings();
            UnityEditor.SceneView.RepaintAll();
        }

        /// <summary>全部「古い」にして作り直す。</summary>
        public void Invalidate()
        {
            m_Cache.Invalidate();
            m_KeyFramesRevision = long.MinValue;
            m_CurrentDirty = true;
        }

        private void Subscribe()
        {
            var session = m_Runtime.Session;
            if (m_Subscribed || session == null) return;
            m_Subscribed = true;
            session.DocumentChanged += OnDocumentChanged;
            session.DocumentReplaced += Invalidate;
            session.Overrides.Changed += OnOverridesChanged;
        }

        private void Unsubscribe()
        {
            var session = m_Runtime.Session;
            if (!m_Subscribed || session == null) return;
            m_Subscribed = false;
            session.DocumentChanged -= OnDocumentChanged;
            session.DocumentReplaced -= Invalidate;
            session.Overrides.Changed -= OnOverridesChanged;
        }

        private void OnDocumentChanged(DocumentChangedEventArgs e) => Invalidate();

        private void OnOverridesChanged(OverrideChangedEventArgs e) => m_CurrentDirty = true;

        /// <summary>対象を決めて、足りない点を作る。無効のとき、セッションが有効でないときは何もしない。</summary>
        public void Tick()
        {
            var session = m_Runtime.Session;
            if (!m_Settings.Enabled || session == null || !m_Runtime.Lifecycle.IsActive || !m_Runtime.IsAvatarAlive)
            {
                m_Targets.Clear();
                m_Lines.Clear();
                return;
            }
            var doc = session.Document;
            var time = session.Viewport.Time;
            m_Cache.Validate(doc.Revision);
            ResolveTargets(session);
            TrailPlanning.GetRange(m_Settings, time.CurrentFrame, doc.LengthFrames, out m_RangeStart, out m_RangeEnd);

            m_Lines.Clear();
            var keep = new HashSet<string>();
            foreach (var t in m_Targets)
            {
                keep.Add(t.Key);
                m_Lines.Add(m_Cache.GetOrCreate(t, doc.LengthFrames + 1));
            }
            m_Cache.Retain(keep);
            if (m_Lines.Count == 0) return;

            // 現在フレームが動いたら、前のフレームの点は仮ポーズ抜きに戻す（作り直す印）
            int current = time.CurrentFrame;
            if (current != m_LastFrame)
            {
                foreach (var line in m_Lines) line.MarkStale(m_LastFrame);
                m_LastFrame = current;
                m_CurrentDirty = true;
            }

            int made = 0;
            if (m_CurrentDirty)
            {
                m_CurrentDirty = false;
                m_Sampler.SampleCurrent(current, m_Lines, m_Cache);
                made++;
            }
            // Generic の作り直しはプレビューを動かすので、再生中とプレビュー OFF のときは待つ
            bool needsPreview = false;
            foreach (var t in m_Targets) if (!t.IsHumanoid) needsPreview = true;
            if (!(needsPreview && (time.IsPlaying || !time.PreviewEnabled)))
                made += m_Updater.Update(m_Cache, m_Lines, m_RangeStart, m_RangeEnd, current, m_Settings.TimeBudgetMilliseconds);
            if (made > 0) UnityEditor.SceneView.RepaintAll();
        }

        /// <summary>対象の線（まだ作っていなければ false）。</summary>
        public bool TryGetLine(TrailTarget target, out TrailLine line) => m_Cache.TryGet(target, out line);

        /// <summary>対象のキーのフレーム（昇順、重複なし。ドキュメントの世代が変わるまで使い回す）。</summary>
        public IReadOnlyList<int> GetKeyFrames(TrailTarget target)
        {
            var doc = m_Runtime.Session?.Document;
            if (doc == null) return Array.Empty<int>();
            if (m_KeyFramesRevision != doc.Revision)
            {
                m_KeyFrames.Clear();
                m_KeyFramesRevision = doc.Revision;
            }
            if (m_KeyFrames.TryGetValue(target.Key, out var cached)) return cached;
            var frames = CollectKeyFrames(doc, target);
            m_KeyFrames[target.Key] = frames;
            return frames;
        }

        /// <summary>対象の位置に効くトラックのキーのフレーム。</summary>
        public static List<int> CollectKeyFrames(IReadOnlyClipDocument doc, TrailTarget target)
        {
            var set = new SortedSet<int>();
            void AddKeys(IReadOnlyTrack track)
            {
                foreach (var k in track.Curve.Keys)
                {
                    int f = (int)Math.Round(FrameMath.TimeToFrame(k.Time, doc.FrameRate));
                    if (f >= 0 && f <= doc.LengthFrames) set.Add(f);
                }
            }
            if (target.IsHumanoid)
            {
                for (int c = 0; c < 7; c++)
                    if (doc.TryGetTrackByChannel(ChannelId.Root(c), out var t)) AddKeys(t);
                foreach (var bone in TrailPlanning.RelevantBones(target.Bone))
                    foreach (int m in MuscleMap.GetMusclesOfBone(bone))
                        if (doc.TryGetTrackByChannel(ChannelId.Muscle(m), out var t)) AddKeys(t);
            }
            else
            {
                foreach (var t in doc.Tracks)
                {
                    if (t.Channel.Kind != ChannelKind.Binding || !t.Channel.Binding.IsTransform) continue;
                    if (TrailPlanning.AffectsPath(t.Channel.Binding.Path, target.Path)) AddKeys(t);
                }
            }
            return new List<int>(set);
        }

        // ---- 対象の決定 ----

        private void ResolveTargets(EditSession session)
        {
            m_Targets.Clear();
            var service = HumanoidPoseService.Get(session);
            bool humanoid = service != null && service.Rig != null;
            if (m_Settings.Targets == TrailTargetMode.AllLimbs && humanoid)
            {
                foreach (var b in TrailPlanning.AllLimbs) m_Targets.Add(TrailTarget.ForHumanoid(b));
                return;
            }
            var sel = session.Viewport.Selection;
            if (humanoid)
            {
                // IK のエフェクタを選んでいればそれ、無ければ選んだボーン
                if (TrailSelection.Handle.HasValue && TrailPlanning.TryGetBone(TrailSelection.Handle.Value, out var hb))
                {
                    m_Targets.Add(TrailTarget.ForHumanoid(hb));
                    return;
                }
                if (sel.ActiveHumanBone >= 0 && TrailPlanning.TryGetBone(sel.ActiveHumanBone, out var b))
                    m_Targets.Add(TrailTarget.ForHumanoid(b));
                return;
            }
            if (sel.BonePaths.Count > 0) m_Targets.Add(TrailTarget.ForGeneric(sel.BonePaths[sel.BonePaths.Count - 1]));
        }

        public void Dispose()
        {
            Unsubscribe();
            m_Cache.Clear();
        }
    }

    /// <summary>軌跡の対象を決めるための、選んでいる IK ハンドル（UI の層が毎フレーム設定する）。</summary>
    public static class TrailSelection
    {
        /// <summary>選んでいる IK ハンドル（無ければ null）。</summary>
        public static IkHandle? Handle;
    }

    /// <summary>フレームごとの位置を計算する（<see cref="ITrailFrameSampler"/>）。</summary>
    internal sealed class TrailFrameSampler : ITrailFrameSampler
    {
        private readonly SessionRuntime m_Runtime;
        private HumanPoseData m_Pose;
        private ArrayPoseWorkspace m_Workspace;
        private bool m_UsedPreview;

        public TrailFrameSampler(SessionRuntime runtime) { m_Runtime = runtime; }

        /// <summary>現在フレームの点（仮ポーズと Interaction を含む。最新かどうかに関わらず書く）。</summary>
        public void SampleCurrent(int frame, IReadOnlyList<TrailLine> lines, TrailCache cache) =>
            SampleCore(frame, lines, cache, forceAll: true);

        public void SampleFrame(int frame, IReadOnlyList<TrailLine> lines, TrailCache cache) =>
            SampleCore(frame, lines, cache, forceAll: false);

        public void EndBatch()
        {
            if (m_UsedPreview)
            {
                m_UsedPreview = false;
                m_Runtime.SampleNow();
            }
        }

        private void SampleCore(int frame, IReadOnlyList<TrailLine> lines, TrailCache cache, bool forceAll)
        {
            var session = m_Runtime.Session;
            if (session == null) return;
            var tool = new ToolContext(session, m_Runtime, null);
            // 現在フレームだけ仮ポーズと Interaction を重ねる（ほかのフレームは評価のまま）
            bool useOverrides = frame == session.Viewport.Time.CurrentFrame;
            bool anyHumanoid = false, anyGeneric = false;
            foreach (var l in lines)
            {
                if (!forceAll && !cache.NeedsFrame(l, frame)) continue;
                if (l.Target.IsHumanoid) anyHumanoid = true; else anyGeneric = true;
            }
            if (anyHumanoid) SampleHumanoid(tool, frame, lines, cache, forceAll, useOverrides);
            if (anyGeneric) SampleGeneric(tool, frame, lines, cache, forceAll, useOverrides);
        }

        private void SampleHumanoid(ToolContext tool, int frame, IReadOnlyList<TrailLine> lines, TrailCache cache, bool forceAll, bool useOverrides)
        {
            var service = tool.Humanoid;
            if (service == null || service.Rig == null) return;
            var ctx = service.Context;
            if (!m_Pose.IsValid) m_Pose = ctx.RestPose.Clone();
            m_Pose.EnsureAllocated();
            HumanoidPoseSampling.SampleInto(tool.CreateSampler(), FrameMath.FrameToTime(frame, tool.Document.FrameRate), ref m_Pose, ctx.RestPose,
                useOverrides ? tool.Overrides : null, OverrideLayers.All);
            if (m_Workspace == null) m_Workspace = ctx.CreateWorkspace(m_Pose);
            else ctx.Converter.MusclesToWorkspace(m_Pose, m_Workspace);
            var rig = ctx.Rig;
            foreach (var l in lines)
            {
                if (!l.Target.IsHumanoid) continue;
                if (!forceAll && !cache.NeedsFrame(l, frame)) continue;
                int bone = BoneIndex(rig, l.Target.Bone);
                if (bone < 0) continue;
                l.Set(frame, tool.WorkspaceToWorld(m_Workspace.GetWorldPosition(bone)), cache.Generation);
            }
        }

        private static int BoneIndex(RigDescriptor rig, TrailBone bone)
        {
            switch (bone)
            {
                case TrailBone.Hips: return rig.Hips;
                case TrailBone.Head: return rig.Head;
                case TrailBone.LeftHand: return IkRequest.BoneIndexOf(rig, IkEffector.LeftHand);
                case TrailBone.RightHand: return IkRequest.BoneIndexOf(rig, IkEffector.RightHand);
                case TrailBone.LeftFoot: return IkRequest.BoneIndexOf(rig, IkEffector.LeftFoot);
                default: return IkRequest.BoneIndexOf(rig, IkEffector.RightFoot);
            }
        }

        private void SampleGeneric(ToolContext tool, int frame, IReadOnlyList<TrailLine> lines, TrailCache cache, bool forceAll, bool useOverrides)
        {
            var session = tool.Session;
            // 現在フレームは、プレビューが今の姿勢（仮ポーズを含む）なのでそのまま読む。ほかのフレームはプレビューを動かして読む
            if (!useOverrides)
            {
                var preview = m_Runtime.Preview;
                if (preview == null) return;
                var compiled = session.Compiler.Compile(CompileMode.Preview);
                preview.Sample(compiled, null, FrameMath.FrameToTime(frame, session.Document.FrameRate));
                m_UsedPreview = true;
            }
            foreach (var l in lines)
            {
                if (l.Target.IsHumanoid) continue;
                if (!forceAll && !cache.NeedsFrame(l, frame)) continue;
                var t = tool.FindBone(l.Target.Path);
                if (t == null) continue;
                l.Set(frame, t.position, cache.Generation);
            }
        }
    }
}
