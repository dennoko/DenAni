using System;
using System.Collections.Generic;
using System.Diagnostics;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Colliders;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.IK.Xpbd;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Extensions;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Fbik
{
    /// <summary>全身 IK の硬さの簡易プリセット（P2-FBIK-05）。</summary>
    public enum FbikStiffness
    {
        Default = 0,
        /// <summary>柔らかい（体幹がよく曲がる）。</summary>
        Soft = 1,
        /// <summary>硬い（元の姿勢を保とうとする）。</summary>
        Stiff = 2,
    }

    /// <summary>全身 IK の設定のドキュメント拡張（typeId "fbik"。変更は SetExtensionCommand。UI は IK の設定パネル）。</summary>
    [Serializable]
    [DenAniTypeId(TypeIdValue)]
    public sealed class FbikSettingsExtension : IDocumentExtension
    {
        public const string TypeIdValue = "fbik";

        /// <summary>確定時の反復回数。</summary>
        [SerializeField] public int Iterations = 20;
        /// <summary>腰の先行（0..1。大きいほど腰がついてくる）。</summary>
        [SerializeField] public float RootLead = 0.5f;
        /// <summary>手足の末端を Two-Bone で最後に合わせる。</summary>
        [SerializeField] public bool TwoBoneSnap = true;
        [SerializeField] public FbikStiffness Stiffness = FbikStiffness.Default;
        /// <summary>ドラッグ中に足を今の位置に固定する。</summary>
        [SerializeField] public bool PinFeet = true;
        /// <summary>ドラッグ中に（ドラッグしていない）手を今の位置に固定する。</summary>
        [SerializeField] public bool PinHands;
        /// <summary>ドラッグ中の 1 回の解の時間の予算（ミリ秒。超えたら反復回数を減らす）。</summary>
        [SerializeField] public float DragBudgetMilliseconds = 10f;

        public FbikSettingsExtension() { }

        public string TypeId => TypeIdValue;
        public int SchemaVersion => 1;
        public string ToJson() => JsonUtility.ToJson(this);
        public IDocumentExtension CloneDeep() => Clone();
        public FbikSettingsExtension Clone() => (FbikSettingsExtension)MemberwiseClone();

        /// <summary>XPBD の設定に反映する（反復回数、腰の先行、スナップ、硬さ）。</summary>
        public void ApplyTo(XpbdSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            settings.Iterations = Math.Max(1, Iterations);
            settings.RootLead = Mathf.Clamp01(RootLead);
            settings.TwoBoneSnap = TwoBoneSnap;
            settings.StiffnessCompliance = Stiffness == FbikStiffness.Soft ? 0.08f : Stiffness == FbikStiffness.Stiff ? 0.005f : 0.02f;
        }
    }

    /// <summary>
    /// 全身 IK（XPBD）とセッションをつなぐ（P2-FBIK）。ドラッグ中の結果は上書きバッファの Interaction 層に書き（コマンドにしない）、
    /// 確定で Pending に移す（自動キーならさらに CommitOverridesOperation でキーにする）。UI（SceneView の全身 IK ツール）は
    /// <see cref="BeginDrag"/> → <see cref="UpdateDrag"/>（毎回）→ <see cref="EndDrag"/> または <see cref="CancelDrag"/> を呼ぶ。
    /// 位置はすべてシーンのワールド座標（作業領域 = シーン）。
    /// </summary>
    public sealed class FbikController : IDisposable
    {
        private readonly IHumanoidPoseConverter m_Converter;
        private readonly bool m_OwnsConverter;
        private readonly RigDescriptor m_Rig;
        private readonly XpbdBodySolver m_Solver;
        private readonly IkBaker m_Baker;
        private readonly XpbdIterationBudget m_Budget;
        private readonly IkRequest m_Request = new IkRequest();
        private readonly IkBakeResult m_Result = new IkBakeResult();
        private readonly ArrayPoseWorkspace m_BaseWorkspace;
        private readonly ArrayPoseWorkspace m_MeasureWorkspace;
        private FbikSettingsExtension m_Settings = new FbikSettingsExtension();
        private SceneColliderContactProvider m_SceneContacts;
        private HumanPoseData m_BasePose;
        private IkEffector m_DragEffector;
        private bool m_Dragging;
        // ドラッグ中の間引き（IM10）: 直前の UpdateDrag の目標と、所要時間（変換を含む）、終了時刻
        private static readonly double s_TicksToMs = 1000.0 / Stopwatch.Frequency;
        private bool m_HasLastTarget;
        private Vector3 m_LastPosition;
        private Quaternion? m_LastRotation;
        private double m_LastCostMs;
        private long m_LastEndTicks;
        /// <summary>ドラッグ中に、目標が同じ、または解が追いつかないために解を省いた回数（診断用）。</summary>
        public int SkippedUpdates { get; private set; }

        public FbikController(IHumanoidPoseConverter converter, RigDescriptor rig, bool ownsConverter = false)
        {
            m_Converter = converter ?? throw new ArgumentNullException(nameof(converter));
            m_Rig = rig ?? throw new ArgumentNullException(nameof(rig));
            m_OwnsConverter = ownsConverter;
            var xs = new XpbdSettings();
            m_Settings.ApplyTo(xs);
            m_Solver = new XpbdBodySolver(rig, xs);
            m_Baker = new IkBaker(converter, rig);
            m_Budget = new XpbdIterationBudget(xs.Iterations, 4, m_Settings.DragBudgetMilliseconds);
            m_BaseWorkspace = converter.CreateWorkspace();
            m_MeasureWorkspace = converter.CreateWorkspace();
        }

        /// <summary>
        /// セッションのアバターから作る（Humanoid でなければ null）。Core の <see cref="HumanoidPoseService"/> があれば、
        /// その変換器と RigDescriptor を共有する（WP5b。サービスが中断で破棄されたら作り直すこと: <see cref="UsesService"/>）。
        /// 無ければ自分で変換器を作る。
        /// </summary>
        public static FbikController CreateForSession(EditSession session)
        {
            var avatar = session?.Avatar;
            if (avatar == null || !avatar.IsHumanoid || avatar.Animator == null || avatar.AvatarAsset == null) return null;
            var service = HumanoidPoseService.Get(session);
            if (service != null && service.Rig != null)
            {
                var shared = new FbikController(service.Converter, service.Rig, ownsConverter: false) { Service = service };
                shared.ApplySettings(session.Document.GetExtension<FbikSettingsExtension>(), session.Document.GetExtension<ContactSettingsExtension>(), avatar.Root);
                return shared;
            }
            var converter = ProxyPoseConverter.Create(avatar.Animator);
            try
            {
                var rig = RigAnalyzer.Analyze(converter, avatar.AvatarAsset, avatar.HumanScale);
                var c = new FbikController(converter, rig, ownsConverter: true);
                c.ApplySettings(session.Document.GetExtension<FbikSettingsExtension>(), session.Document.GetExtension<ContactSettingsExtension>(), avatar.Root);
                return c;
            }
            catch
            {
                converter.Dispose();
                throw;
            }
        }

        /// <summary>共有している Core のサービス（自分で変換器を作ったなら null）。</summary>
        public HumanoidPoseService Service { get; private set; }

        /// <summary>このサービスの変換器を使っているか（サービスが作り直されたら false になるので、コントローラーも作り直す）。</summary>
        public bool UsesService(HumanoidPoseService service) => Service != null && ReferenceEquals(Service, service) && !service.IsDisposed;

        public RigDescriptor Rig => m_Rig;
        public XpbdBodySolver Solver => m_Solver;
        public XpbdIterationBudget Budget => m_Budget;
        public FbikSettingsExtension Settings => m_Settings;
        public bool IsDragging => m_Dragging;
        public IkEffector DragEffector => m_DragEffector;
        /// <summary>最後の解の結果。</summary>
        public IkBakeResult LastResult { get; private set; }
        /// <summary>ピン止めした関節（null なら使わない）。</summary>
        public PinState Pins { get; set; }

        /// <summary>設定を反映する（null なら既定）。シーンの Collider を使うなら提供者を作り直す。</summary>
        public void ApplySettings(FbikSettingsExtension settings, ContactSettingsExtension contacts, GameObject avatarRoot)
        {
            m_Settings = settings?.Clone() ?? new FbikSettingsExtension();
            var xs = m_Solver.Settings.Clone();
            m_Settings.ApplyTo(xs);
            m_Solver.Settings = xs;
            m_Budget.BudgetMilliseconds = m_Settings.DragBudgetMilliseconds;
            m_SceneContacts = ContactSetup.Configure(m_Solver, contacts, avatarRoot);
        }

        /// <summary>
        /// ドラッグを始める。currentPose は今の姿勢のチャンネルの値（プレビューのコンパイル結果 + 上書き。<see cref="SampleSessionPose"/>）。
        /// </summary>
        public void BeginDrag(IReadOnlyChannelValues currentPose, IkEffector effector)
        {
            if (currentPose == null) throw new ArgumentNullException(nameof(currentPose));
            m_BasePose = PoseSampling.ToHumanPose(currentPose);
            m_Converter.MusclesToWorkspace(m_BasePose, m_BaseWorkspace);
            m_DragEffector = effector;
            m_Dragging = true;
            m_Budget.Reset();
            m_HasLastTarget = false;
            m_LastCostMs = 0;
            SkippedUpdates = 0;
            m_SceneContacts?.Prepare();
        }

        /// <summary>ドラッグ中のエフェクターの今の位置（開始時の姿勢での位置。ハンドルの初期位置に使う）。</summary>
        public Vector3 GetEffectorStartPosition()
        {
            int bone = IkRequest.BoneIndexOf(m_Rig, m_DragEffector);
            return bone >= 0 ? m_BaseWorkspace.GetWorldPosition(bone) : Vector3.zero;
        }

        /// <summary>
        /// エフェクターを position（rotation が null なら位置だけ）へ動かした姿勢を解き、overrides の Interaction 層に書く。
        /// 反復回数は時間の予算で自動調整する。
        /// </summary>
        public IkBakeResult UpdateDrag(Vector3 position, Quaternion? rotation, ChannelOverrideBuffer overrides)
        {
            if (!m_Dragging) throw new InvalidOperationException("BeginDrag has not been called.");
            // 間引き: 目標が前回と同じなら解き直さない。変換を含む 1 回が予算の 3 倍を超える重さで、前回から
            // その所要時間が経っていなければ、この更新は省く（確定の EndDrag が最後の目標で解き直す）
            long now = Stopwatch.GetTimestamp();
            if (m_HasLastTarget && LastResult != null)
            {
                bool same = position == m_LastPosition && Nullable.Equals(rotation, m_LastRotation);
                bool behind = m_LastCostMs > m_Budget.BudgetMilliseconds * 3.0 && (now - m_LastEndTicks) * s_TicksToMs < m_LastCostMs;
                if (same || behind)
                {
                    SkippedUpdates++;
                    return m_Result;
                }
            }
            BuildRequest(position, rotation);
            m_Solver.IterationsOverride = m_Budget.Current;
            m_Baker.Bake(m_BasePose, m_Request, m_Solver, m_BaseWorkspace, m_Result);
            m_Budget.Report(m_Solver.LastSolveMilliseconds);
            ApplyPins();
            overrides?.SetInteraction(m_Result.Values);
            LastResult = m_Result;
            m_HasLastTarget = true;
            m_LastPosition = position;
            m_LastRotation = rotation;
            m_LastEndTicks = Stopwatch.GetTimestamp();
            m_LastCostMs = (m_LastEndTicks - now) * s_TicksToMs;
            return m_Result;
        }

        /// <summary>
        /// ドラッグを確定する: 設定の反復回数で解き直して Interaction に書き、Pending に移す。最後の目標の位置を渡す。
        /// </summary>
        public IkBakeResult EndDrag(Vector3 position, Quaternion? rotation, ChannelOverrideBuffer overrides)
        {
            if (!m_Dragging) throw new InvalidOperationException("BeginDrag has not been called.");
            BuildRequest(position, rotation);
            m_Solver.IterationsOverride = 0;
            m_Baker.Bake(m_BasePose, m_Request, m_Solver, m_BaseWorkspace, m_Result);
            ApplyPins();
            m_Dragging = false;
            LastResult = m_Result;
            if (overrides != null)
            {
                using var record = overrides.Record();
                JointPinOperation.Follow(m_Converter, m_Rig, m_BasePose, m_Result.Values, Pins, new[] { (PinJoint)(int)m_DragEffector });
                overrides.SetInteraction(m_Result.Values);
                overrides.CommitInteractionToPending();
            }
            return m_Result;
        }

        /// <summary>セッションで確定する。autoKey なら Pending をキーにする（CommitOverridesOperation）。</summary>
        public IkBakeResult EndDrag(EditSession session, Vector3 position, Quaternion? rotation, bool autoKey)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            using var record = session.Overrides.Record();
            var r = EndDrag(position, rotation, session.Overrides);
            if (autoKey) CommitOverridesOperation.Run(session, new List<ChannelId>(r.Values.Channels));
            return r;
        }

        // 解の後で、ピンした関節（XPBD で守りきれないものと肘・膝）を目標へ戻す
        private void ApplyPins()
        {
            if (Pins == null || Pins.Count == 0) return;
            var pinned = JointPinOperation.Apply(m_Converter, m_Rig, m_BasePose, m_Result.Values, Pins, new[] { (PinJoint)(int)m_DragEffector });
            m_Result.Values.Clear();
            m_Result.Values.SetAll(pinned);
        }

        /// <summary>ドラッグを取り消す（Interaction を捨てる）。</summary>
        public void CancelDrag(ChannelOverrideBuffer overrides)
        {
            m_Dragging = false;
            m_Solver.IterationsOverride = 0;
            overrides?.ClearInteraction();
        }

        /// <summary>セッションの今の姿勢（プレビューのコンパイル結果 + 上書きバッファ）。</summary>
        public static ChannelValues SampleSessionPose(EditSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var compiled = session.Compiler.Compile(CompileMode.Preview);
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            return PoseSampling.WithOverrides(PoseSampling.Sample(compiled, time, null, session.Viewport.IsStepEvaluation), session.Overrides);
        }

        /// <summary>
        /// 姿勢での各エフェクターの位置（ハンドルの表示用。WP5b）。positions と valid は effectors と同じ長さ以上。
        /// リグにボーンが無いエフェクターは valid が false。
        /// </summary>
        public void GetEffectorPositions(IReadOnlyChannelValues pose, IReadOnlyList<IkEffector> effectors, Vector3[] positions, bool[] valid)
        {
            if (pose == null) throw new ArgumentNullException(nameof(pose));
            if (effectors == null) throw new ArgumentNullException(nameof(effectors));
            m_Converter.MusclesToWorkspace(PoseSampling.ToHumanPose(pose), m_MeasureWorkspace);
            for (int i = 0; i < effectors.Count; i++)
            {
                int bone = IkRequest.BoneIndexOf(m_Rig, effectors[i]);
                valid[i] = bone >= 0;
                positions[i] = bone >= 0 ? m_MeasureWorkspace.GetWorldPosition(bone) : Vector3.zero;
            }
        }

        /// <summary>
        /// 姿勢での各エフェクターの位置と回転（回転ギズモの表示用。IM7）。positions、rotations、valid は effectors と同じ長さ以上。
        /// リグにボーンが無いエフェクターは valid が false。
        /// </summary>
        public void GetEffectorPoses(IReadOnlyChannelValues pose, IReadOnlyList<IkEffector> effectors, Vector3[] positions, Quaternion[] rotations, bool[] valid)
        {
            if (pose == null) throw new ArgumentNullException(nameof(pose));
            if (effectors == null) throw new ArgumentNullException(nameof(effectors));
            m_Converter.MusclesToWorkspace(PoseSampling.ToHumanPose(pose), m_MeasureWorkspace);
            for (int i = 0; i < effectors.Count; i++)
            {
                int bone = IkRequest.BoneIndexOf(m_Rig, effectors[i]);
                valid[i] = bone >= 0;
                positions[i] = bone >= 0 ? m_MeasureWorkspace.GetWorldPosition(bone) : Vector3.zero;
                rotations[i] = bone >= 0 ? m_MeasureWorkspace.GetWorldRotation(bone) : Quaternion.identity;
            }
        }

        /// <summary>姿勢の重心（ワールド座標。P2-FBIK-06）。</summary>
        public Vector3 ComputeCenterOfMass(IReadOnlyChannelValues pose)
        {
            m_Converter.MusclesToWorkspace(PoseSampling.ToHumanPose(pose), m_MeasureWorkspace);
            return CenterOfMass.Compute(m_Rig, m_MeasureWorkspace);
        }

        private void BuildRequest(Vector3 position, Quaternion? rotation)
        {
            m_Request.Clear();
            m_Request.SwivelMode = SwivelMode.KeepCurrent;
            if (m_Settings.PinFeet)
            {
                PinIfOther(IkEffector.LeftFoot);
                PinIfOther(IkEffector.RightFoot);
            }
            if (m_Settings.PinHands)
            {
                PinIfOther(IkEffector.LeftHand);
                PinIfOther(IkEffector.RightHand);
            }
            if (Pins != null)
            {
                foreach (var pin in Pins.All)
                {
                    var pinned = (IkEffector)(int)pin.Joint;
                    if (pinned == m_DragEffector || !JointPinOperation.PinsRotation(pin.Joint) || IkRequest.BoneIndexOf(m_Rig, pinned) < 0) continue;
                    m_Request.Set(pinned, EffectorGoal.AtPose(pin.Position, pin.Rotation));
                }
            }
            // 回転の目標は XpbdBodySolver が受ける（手足・Hips・Chest・Head）。手足はねじれを前腕・下腿へ分配する（IM7）
            var goal = rotation.HasValue ? EffectorGoal.AtPose(position, rotation.Value, 1f) : EffectorGoal.AtPosition(position);
            m_Request.Set(m_DragEffector, goal);
        }

        private void PinIfOther(IkEffector effector)
        {
            if (effector == m_DragEffector || IkRequest.BoneIndexOf(m_Rig, effector) < 0) return;
            m_Request.PinToCurrent(m_BaseWorkspace, m_Rig, effector, useRotation: true);
        }

        public void Dispose()
        {
            m_SceneContacts?.Dispose();
            m_SceneContacts = null;
            if (m_OwnsConverter) m_Converter.Dispose();
        }
    }

    /// <summary>重心の計算（P2-FBIK-06。UI は SceneView に重心と床への投影を描く）。</summary>
    public static class CenterOfMass
    {
        /// <summary>作業領域の姿勢の重心（ワールド座標）。</summary>
        public static Vector3 Compute(RigDescriptor rig, IPoseWorkspace workspace)
        {
            if (rig == null) throw new ArgumentNullException(nameof(rig));
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            return rig.Mass != null ? rig.Mass.ComputeCenterOfMass(workspace) : workspace.GetWorldPosition(Math.Max(0, rig.Hips));
        }

        /// <summary>重心を床（高さ floorHeight、上方向 up）に投影した点。</summary>
        public static Vector3 ProjectToGround(Vector3 centerOfMass, float floorHeight, Vector3? up = null) =>
            BodyMassModel.ProjectToGround(centerOfMass, floorHeight, up ?? Vector3.up);
    }
}
