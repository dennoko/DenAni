using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>IK のハンドル（P1-IK-04〜06）。</summary>
    public enum IkHandle
    {
        LeftHand = 0,
        RightHand = 1,
        LeftFoot = 2,
        RightFoot = 3,
        /// <summary>左肘のポール（スウィベル）。</summary>
        LeftElbow = 4,
        RightElbow = 5,
        /// <summary>左膝のポール。</summary>
        LeftKnee = 6,
        RightKnee = 7,
        /// <summary>注視点（Head Look-At）。</summary>
        LookAt = 8,
        /// <summary>腰（骨盤の追従）。</summary>
        Hips = 9,
    }

    /// <summary>IK ドラッグの設定（セッション内だけで保持する。ツールが持つ）。</summary>
    public sealed class IkDragSettings
    {
        /// <summary>手足のハンドルで回転も合わせるか（false なら位置だけ）。</summary>
        public bool UseRotation = true;
        /// <summary>
        /// 手足の回転ギズモで回すとき、前腕・下腿の軸まわりのねじれを前腕・下腿の Twist へ分配するか（IM7）。
        /// false なら手首・足首の Muscle で表せる回転だけが反映される（表せない成分は誤差になる）。
        /// </summary>
        public bool DistributeTwist = true;
        /// <summary>腰を動かすとき両足を固定するか（P1-IK-06）。</summary>
        public bool PinFeet = true;
        /// <summary>腰を動かすとき両手も固定するか。</summary>
        public bool PinHands;
        /// <summary>注視で目も向けるか。</summary>
        public bool LookAtEyes;
        /// <summary>スウィベルの決め方。</summary>
        public SwivelMode Swivel = SwivelMode.KeepCurrent;
        /// <summary>注視点のハンドルの、頭からの既定の距離（メートル）。</summary>
        public float LookAtDistance = 1f;
    }

    /// <summary>
    /// IK ハンドルのドラッグ（ARCHITECTURE.md §7.1、§10、P1-IK-01）。
    /// <code>
    /// var drag = IkDragOperation.Begin(poseContext, document, overrides, frame, IkHandle.LeftHand);
    /// drag.Update(position, rotation);   // 毎回: 基準の姿勢から IkBaker で解き直し、結果を Interaction 層へ（コマンドにしない）
    /// drag.Complete(autoKey, execute);   // 確定: オートキーならキーのコマンド、OFF なら仮ポーズ（InteractionCommit）
    /// drag.Cancel();                     // 取り消し: Interaction を捨てる
    /// </code>
    /// 基準の姿勢は Begin のときのもの（ドキュメントの評価に Pending を重ねたもの）。ドラッグ中に変わっても追従しない。
    /// TwoBone（手足とポール）、LookAt、PelvisFollow（腰）のソルバを使う。IK のターゲットはファイルに保存しない。
    /// </summary>
    public sealed class IkDragOperation
    {
        private readonly HumanoidPoseContext m_Pose;
        private readonly IReadOnlyClipDocument m_Document;
        private readonly ChannelOverrideBuffer m_Overrides;
        private readonly int m_Frame;
        private readonly IkDragSettings m_Settings;
        private readonly HumanPoseData m_BasePose;
        private readonly ArrayPoseWorkspace m_BaseWorkspace;
        private readonly IkBaker m_Baker;
        private readonly IPoseSolver m_Solver;
        private readonly IkRequest m_Request = new IkRequest();
        private readonly IkBakeResult m_Result = new IkBakeResult();
        private readonly string m_InteractionId = "ik-" + Guid.NewGuid().ToString("N");
        private bool m_Finished;

        private IkDragOperation(HumanoidPoseContext pose, IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame,
            IkHandle handle, IkDragSettings settings, in HumanPoseData basePose)
        {
            m_Pose = pose;
            m_Document = document;
            m_Overrides = overrides;
            m_Frame = frame;
            Handle = handle;
            m_Settings = settings ?? new IkDragSettings();
            m_BasePose = basePose.Clone();
            m_BaseWorkspace = pose.CreateWorkspace(m_BasePose);
            m_Baker = new IkBaker(pose.Converter, pose.Rig);
            m_Solver = CreateSolver(pose.Rig, handle);
            GetHandlePose(pose.Rig, m_BaseWorkspace, handle, m_Settings, out var p, out var r);
            StartPosition = p;
            StartRotation = r;
        }

        /// <summary>ドラッグしているハンドル。</summary>
        public IkHandle Handle { get; }
        /// <summary>ドラッグ開始時のハンドルの位置（ワールド）。</summary>
        public Vector3 StartPosition { get; }
        /// <summary>ドラッグ開始時のハンドルの回転（ワールド）。</summary>
        public Quaternion StartRotation { get; }
        /// <summary>最後の Update の結果（無ければ null）。</summary>
        public IkBakeResult LastResult { get; private set; }
        /// <summary>確定か取り消しをしたか。</summary>
        public bool IsFinished => m_Finished;
        /// <summary>ピン止めした関節（null なら使わない。セッションで始めると入る）。</summary>
        public PinState Pins { get; set; }

        /// <summary>このドラッグの interactionId（キーのコマンドに付ける）。</summary>
        public string InteractionId => m_InteractionId;

        /// <summary>
        /// ドラッグを始める。document と overrides の Pending から frame の姿勢を評価して基準にする。
        /// sampler を省略するとドキュメントのトラックを評価する。RigDescriptor が無ければ InvalidOperationException。
        /// </summary>
        public static IkDragOperation Begin(HumanoidPoseContext pose, IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame,
            IkHandle handle, IkDragSettings settings = null, IChannelSampler sampler = null)
        {
            if (pose == null) throw new ArgumentNullException(nameof(pose));
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (overrides == null) throw new ArgumentNullException(nameof(overrides));
            if (pose.Rig == null) throw new InvalidOperationException("IK requires a RigDescriptor.");
            var basePose = HumanoidPoseSampling.Sample(sampler ?? new DocumentChannelSampler(document),
                FrameMath.FrameToTime(frame, document.FrameRate), pose.RestPose, overrides, OverrideLayers.Pending);
            return new IkDragOperation(pose, document, overrides, frame, handle, settings, basePose);
        }

        /// <summary>セッションで始める（Humanoid でない、または IK が使えなければ null）。</summary>
        public static IkDragOperation Begin(EditSession session, IkHandle handle, IkDragSettings settings = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var service = HumanoidPoseService.Get(session);
            if (service == null || service.Rig == null) return null;
            var drag = Begin(service.Context, session.Document, session.Overrides, session.Viewport.Time.CurrentFrame, handle, settings, session.CreateSampler());
            drag.Pins = session.Viewport.Pins;
            return drag;
        }

        /// <summary>
        /// ハンドルを targetPosition（と targetRotation。null なら開始時の回転を保つ）へ動かす。
        /// targetRotation を渡した手足のハンドルは、<see cref="IkDragSettings.DistributeTwist"/> なら末端のねじれを前腕・下腿へ分配する。
        /// 基準の姿勢から解き直し、変わったチャンネルを Interaction 層に書く。
        /// </summary>
        public IkBakeResult Update(Vector3 targetPosition, Quaternion? targetRotation = null)
        {
            if (m_Finished) throw new InvalidOperationException("The drag has already finished.");
            BuildRequest(targetPosition, targetRotation ?? StartRotation, targetRotation.HasValue);
            m_Baker.Bake(m_BasePose, m_Request, m_Solver, m_BaseWorkspace, m_Result);
            if (Pins != null && Pins.Count > 0)
            {
                var pinned = JointPinOperation.Apply(m_Pose.Converter, m_Pose.Rig, m_BasePose, m_Result.Values, Pins, Manipulated());
                m_Result.Values.Clear();
                m_Result.Values.SetAll(pinned);
            }
            // 前回の結果に含まれ今回は含まれないチャンネルを残さない（通知は 1 回にまとめる）
            using (m_Overrides.BeginBatch())
            {
                m_Overrides.ClearInteraction();
                m_Overrides.SetInteraction(m_Result.Values);
            }
            LastResult = m_Result;
            return m_Result;
        }

        /// <summary>
        /// ドラッグを確定する（<see cref="InteractionCommit.Complete(IReadOnlyClipDocument, ChannelOverrideBuffer, int, bool, Func{IDocumentCommand, bool}, string)"/>）。
        /// </summary>
        public OperationResult Complete(bool autoKey, Func<IDocumentCommand, bool> execute)
        {
            if (m_Finished) return OperationResult.Empty();
            m_Finished = true;
            // ピンの移動も同じ Undo の単位にする
            using var record = m_Overrides.Record(null, m_Frame);
            JointPinOperation.Follow(m_Pose.Converter, m_Pose.Rig, m_BasePose, m_Overrides.Interaction, Pins, Manipulated());
            return InteractionCommit.Complete(m_Document, m_Overrides, m_Frame, autoKey, execute, m_InteractionId);
        }

        /// <summary>CommandBus で確定する。</summary>
        public OperationResult Complete(bool autoKey, CommandBus bus)
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            return Complete(autoKey, cmd => bus.Execute(cmd));
        }

        /// <summary>ドラッグを取り消す（Interaction を捨てる）。</summary>
        public void Cancel()
        {
            if (m_Finished) return;
            m_Finished = true;
            m_Overrides.ClearInteraction();
        }

        // ハンドルで直接動かしている関節（そのピンは守らず、動かした先へ移す）
        private PinJoint[] Manipulated()
        {
            switch (Handle)
            {
                case IkHandle.LookAt: return Array.Empty<PinJoint>();
                case IkHandle.Hips: return new[] { PinJoint.Hips };
                case IkHandle.LeftElbow:
                case IkHandle.RightElbow:
                case IkHandle.LeftKnee:
                case IkHandle.RightKnee: return new[] { (PinJoint)((int)PinJoint.LeftElbow + (int)LimbOf(Handle)) };
                default: return new[] { (PinJoint)(int)Handle };
            }
        }

        private void BuildRequest(Vector3 position, Quaternion rotation, bool rotationDriven)
        {
            var rig = m_Pose.Rig;
            m_Request.Clear();
            m_Request.SwivelMode = m_Settings.Swivel;
            switch (Handle)
            {
                case IkHandle.LeftHand:
                case IkHandle.RightHand:
                case IkHandle.LeftFoot:
                case IkHandle.RightFoot:
                {
                    var effector = (IkEffector)(int)Handle;
                    // ねじれの分配は、回転を操作しているときだけ（位置だけのドラッグでは、今のねじれをそのまま保つ）
                    float twist = rotationDriven && m_Settings.DistributeTwist ? 1f : 0f;
                    m_Request.Set(effector, m_Settings.UseRotation ? EffectorGoal.AtPose(position, rotation, twist) : EffectorGoal.AtPosition(position));
                    break;
                }
                case IkHandle.LeftElbow:
                case IkHandle.RightElbow:
                case IkHandle.LeftKnee:
                case IkHandle.RightKnee:
                {
                    var limb = LimbOf(Handle);
                    // 末端は今の位置と回転に固定し、ポールで曲げる向きだけを変える
                    m_Request.PinToCurrent(m_BaseWorkspace, rig, IkRequest.EndEffectorOf(limb), useRotation: true);
                    m_Request.Set(IkRequest.PoleEffectorOf(limb), EffectorGoal.AtPosition(position));
                    break;
                }
                case IkHandle.LookAt:
                {
                    var goal = LookAtGoal.At(position, m_Settings.LookAtEyes);
                    m_Request.LookAt = goal;
                    break;
                }
                case IkHandle.Hips:
                {
                    PelvisFollow.PinLimbs(m_Request, m_BaseWorkspace, rig, m_Settings.PinFeet, m_Settings.PinHands);
                    m_Request.Set(IkEffector.Hips, m_Settings.UseRotation ? EffectorGoal.AtPose(position, rotation) : EffectorGoal.AtPosition(position));
                    break;
                }
            }
        }

        /// <summary>ポールのハンドルの手足。</summary>
        public static LimbId LimbOf(IkHandle handle)
        {
            switch (handle)
            {
                case IkHandle.LeftHand:
                case IkHandle.LeftElbow: return LimbId.LeftArm;
                case IkHandle.RightHand:
                case IkHandle.RightElbow: return LimbId.RightArm;
                case IkHandle.LeftFoot:
                case IkHandle.LeftKnee: return LimbId.LeftLeg;
                case IkHandle.RightFoot:
                case IkHandle.RightKnee: return LimbId.RightLeg;
                default: throw new ArgumentOutOfRangeException(nameof(handle));
            }
        }

        private static IPoseSolver CreateSolver(RigDescriptor rig, IkHandle handle)
        {
            switch (handle)
            {
                case IkHandle.LookAt: return new LookAtSolver(rig);
                case IkHandle.Hips: return new PelvisFollow(rig);
                default: return new TwoBoneSolver(rig);
            }
        }

        /// <summary>
        /// 作業領域の姿勢でのハンドルの位置と回転（ハンドルの表示用）。
        /// 手足は末端のボーン、ポールは中間の関節（肘・膝）を曲げる側へ少し出した位置、注視点は頭の前方、腰は Hips。
        /// </summary>
        public static bool GetHandlePose(RigDescriptor rig, IPoseWorkspace ws, IkHandle handle, IkDragSettings settings, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = PoseMath.Identity;
            if (rig == null || ws == null) return false;
            switch (handle)
            {
                case IkHandle.LookAt:
                {
                    int head = rig.Head;
                    if (head < 0) return false;
                    var headRot = ws.GetWorldRotation(head);
                    var origin = ws.GetWorldMatrix(head).MultiplyPoint(rig.LookOriginHeadLocal);
                    var forward = PoseMath.Normalize(PoseMath.Rotate(headRot, rig.HeadForwardLocal), new Vector3(0f, 0f, 1f));
                    float distance = settings != null && settings.LookAtDistance > 0f ? settings.LookAtDistance : 1f;
                    position = origin + forward * distance;
                    rotation = headRot;
                    return true;
                }
                case IkHandle.Hips:
                {
                    int hips = rig.Hips;
                    if (hips < 0) return false;
                    position = ws.GetWorldPosition(hips);
                    rotation = ws.GetWorldRotation(hips);
                    return true;
                }
                case IkHandle.LeftElbow:
                case IkHandle.RightElbow:
                case IkHandle.LeftKnee:
                case IkHandle.RightKnee:
                {
                    var chain = rig.GetLimb(LimbOf(handle));
                    var upper = ws.GetWorldPosition(chain.UpperIndex);
                    var mid = ws.GetWorldPosition(chain.MidIndex);
                    var end = ws.GetWorldPosition(chain.EndIndex);
                    // 根元と末端を結ぶ線から中間の関節への向き（まっすぐなら自然な曲げ方向）に、手足の長さの半分だけ出す
                    var axis = end - upper;
                    float t = PoseMath.Dot(mid - upper, axis) / Math.Max(1e-8f, PoseMath.Dot(axis, axis));
                    var foot = upper + axis * t;
                    var dir = mid - foot;
                    if (PoseMath.Length(dir) < 1e-5f)
                    {
                        var parentRot = ws.GetWorldRotation(chain.ParentIndex);
                        dir = PoseMath.Rotate(parentRot, chain.PoleParentLocal);
                    }
                    dir = PoseMath.Normalize(dir, new Vector3(0f, 0f, 1f));
                    position = mid + dir * (chain.TotalLength * 0.5f);
                    rotation = PoseMath.Identity;
                    return true;
                }
                default:
                {
                    int bone = IkRequest.BoneIndexOf(rig, (IkEffector)(int)handle);
                    if (bone < 0) return false;
                    position = ws.GetWorldPosition(bone);
                    rotation = ws.GetWorldRotation(bone);
                    return true;
                }
            }
        }

        /// <summary>姿勢でのハンドルの位置と回転。</summary>
        public static bool GetHandlePose(HumanoidPoseContext pose, in HumanPoseData current, IkHandle handle, IkDragSettings settings, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = PoseMath.Identity;
            if (pose == null || pose.Rig == null) return false;
            return GetHandlePose(pose.Rig, pose.CreateWorkspace(current), handle, settings, out position, out rotation);
        }
    }
}
