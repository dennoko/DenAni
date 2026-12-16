using System;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// ボーンの選択ツール（P1-UI-06）。R2a から標準のツールは <see cref="PoseTool"/> 1 つになったので、UiRegistry には出さない（互換のために型だけ残す）。
    /// </summary>
    public sealed class SelectTool : ISceneTool
    {
        public const string ToolId = "denani.tool.select";
        public string Id => ToolId;
        public string TitleKey => "ui.scene.tool.pose"; // 内部部品なので表示されない（ポーズツールの名前を返す）
        public int Order => 0;
        public void OnActivate(ToolContext context) { }
        public void OnDeactivate() { }

        public void OnSceneGUI(ToolContext context)
        {
            SceneBones.DrawPickButtons(context);
        }
    }

    /// <summary>
    /// FK の回転ギズモ（P1-POSE-05、06）。<see cref="PoseTool"/> の内部部品（UiRegistry には出さない）。
    /// 選んだボーンに回転ハンドルを出す（Humanoid の Hips は移動ハンドルも）。トラックボール（<see cref="BeginTrackball"/>）も同じ流れで回す。
    /// ドラッグ中は <see cref="FkRotateOperation"/> の結果を Interaction 層に書き、離したら <see cref="InteractionCommit"/> で確定する。
    /// ドラッグは <see cref="SceneDragState"/> に登録する（Esc で取り消す）。
    /// </summary>
    public sealed class FkTool : ISceneTool
    {
        public const string ToolId = "denani.tool.fk";
        private bool m_Dragging;
        private Quaternion m_StartWorld;
        private Quaternion m_HandleRotation;
        private Vector3 m_StartPosition;
        private HumanPoseData m_BasePose;
        private SceneBone m_Bone;
        private Quaternion m_StartParentRotation;
        private Quaternion m_StartLocal;
        private Vector3 m_HipsHandlePosition;

        public string Id => ToolId;
        public string TitleKey => "ui.scene.tool.pose"; // 内部部品（ポーズツールの名前）
        public int Order => 10;

        /// <summary>ドラッグ中か（回転リング、移動ハンドル、トラックボール）。</summary>
        public bool IsDragging => m_Dragging;

        /// <summary>ドラッグ中のボーン（無ければ null）。</summary>
        public SceneBone DraggingBone => m_Dragging ? m_Bone : null;

        public void OnActivate(ToolContext context) => m_Dragging = false;

        public void OnDeactivate()
        {
            SceneDragState.End(this);
            if (!m_Dragging) return;
            m_Dragging = false;
            m_Bone = null;
            var session = SessionService.Current;
            session?.Overrides.ClearInteraction();
        }

        /// <summary>単独のツールとしての描画（旧 FK ツール）。</summary>
        public void OnSceneGUI(ToolContext context)
        {
            if (!m_Dragging) SceneBones.DrawPickButtons(context);
            var e = Event.current;
            if (m_Dragging && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                Cancel(context);
                e.Use();
                return;
            }
            DrawHandles(context, m_Dragging ? m_Bone : SceneBones.GetSelected(context.Session));
        }

        /// <summary>
        /// 回転リング（Hips は移動ハンドルも）を描き、ドラッグを処理する。ドラッグ中は bone の代わりにドラッグ中のボーンを使う。
        /// ハンドルのドラッグが終わったら（hotControl が 0 になったら）確定する。
        /// </summary>
        public void DrawHandles(ToolContext context, SceneBone bone)
        {
            if (m_Dragging) bone = m_Bone;
            if (bone == null || bone.Transform == null) return;

            var t = bone.Transform;
            var humanoid = context.Humanoid;
            bool isHuman = bone.HumanBone >= 0 && humanoid != null;
            Quaternion displayRotation = m_Dragging ? m_HandleRotation : DisplayRotation(t);

            EditorGUI.BeginChangeCheck();
            var newRotation = Handles.RotationHandle(displayRotation, t.position);
            if (EditorGUI.EndChangeCheck())
            {
                if (!m_Dragging) Begin(context, bone, displayRotation);
                m_HandleRotation = newRotation;
                var worldDelta = newRotation * Quaternion.Inverse(m_StartWorld);
                ApplyRotation(context, bone, worldDelta, isHuman);
            }

            if (isHuman && bone.HumanBone == (int)HumanBodyBones.Hips)
            {
                EditorGUI.BeginChangeCheck();
                var pos = Handles.PositionHandle(m_Dragging ? m_HipsHandlePosition : t.position, displayRotation);
                if (EditorGUI.EndChangeCheck())
                {
                    if (!m_Dragging) Begin(context, bone, displayRotation);
                    m_HipsHandlePosition = pos;
                    // 開始時の姿勢からの総移動量で毎回計算し直す
                    var deltaWs = context.WorldToWorkspace(pos) - context.WorldToWorkspace(m_StartPosition);
                    SetPoseInteraction(context, bone, FkRotateOperation.ComputeHipsTranslation(humanoid.Context, m_BasePose, deltaWs));
                }
            }

            if (m_Dragging && GUIUtility.hotControl == 0) Complete(context);
        }

        /// <summary>
        /// トラックボールの回転を始める（ボーンの点からのドラッグ）。確定は <see cref="Complete"/>、取り消しは <see cref="Cancel"/>
        /// （呼び出し側が hotControl を持つので、<see cref="DrawHandles"/> は自動で確定しない）。
        /// </summary>
        public void BeginTrackball(ToolContext context, SceneBone bone)
        {
            if (bone == null || bone.Transform == null) return;
            if (m_Dragging) Cancel(context);
            Begin(context, bone, DisplayRotation(bone.Transform));
        }

        /// <summary>トラックボールの回転（ワールド。開始からの合計）を当てる。</summary>
        public void UpdateTrackball(ToolContext context, Quaternion totalWorldDelta)
        {
            if (!m_Dragging || m_Bone == null) return;
            m_HandleRotation = totalWorldDelta * m_StartWorld;
            ApplyRotation(context, m_Bone, totalWorldDelta, m_Bone.HumanBone >= 0 && context.Humanoid != null);
        }

        private static Quaternion DisplayRotation(Transform t) => Tools.pivotRotation == PivotRotation.Local ? t.rotation : Quaternion.identity;

        private void Begin(ToolContext context, SceneBone bone, Quaternion handleRotation)
        {
            m_Dragging = true;
            var overrides = context.Overrides;
            SceneDragState.Begin(this, () =>
            {
                m_Dragging = false;
                m_Bone = null;
                InteractionCommit.Cancel(overrides);
                context.RequestSample();
            });
            m_Bone = bone;
            m_StartWorld = handleRotation;
            m_HandleRotation = handleRotation;
            m_StartPosition = bone.Transform.position;
            m_HipsHandlePosition = m_StartPosition;
            m_StartParentRotation = bone.Transform.parent != null ? bone.Transform.parent.rotation : Quaternion.identity;
            var humanoid = context.Humanoid;
            if (humanoid != null)
            {
                m_BasePose = HumanoidPoseSampling.Sample(context.CreateSampler(), context.CurrentTime,
                    humanoid.Context.RestPose, context.Overrides, OverrideLayers.Pending);
            }
            m_StartLocal = bone.Transform.localRotation;
        }

        private void ApplyRotation(ToolContext context, SceneBone bone, Quaternion worldDelta, bool isHuman)
        {
            ChannelValues values;
            if (isHuman)
            {
                var wsDelta = context.WorldToWorkspace(worldDelta * context.WorkspaceToWorld(Quaternion.identity));
                values = FkRotateOperation.ComputeHumanoidRotationDelta(context.Humanoid.Context, m_BasePose, (HumanBodyBones)bone.HumanBone, wsDelta);
            }
            else
            {
                // ローカル = 親の逆 × (差分 × 開始時のワールド)
                var startWorld = m_StartParentRotation * m_StartLocal;
                var newLocal = Quaternion.Inverse(m_StartParentRotation) * (worldDelta * startWorld);
                values = FkRotateOperation.ComputeGenericRotation(context.Document, context.CurrentTime, context.Overrides, bone.Path, newLocal);
            }
            if (isHuman) SetPoseInteraction(context, bone, values);
            else SetInteraction(context, values);
        }

        // ピン止めした関節を戻す値を足して置く。直接回しているボーンのピンは守らない（確定のときに移す）
        private void SetPoseInteraction(ToolContext context, SceneBone bone, ChannelValues values)
        {
            var pins = context.Session.Viewport.Pins;
            var humanoid = context.Humanoid;
            if (pins.Count == 0 || humanoid?.Rig == null || values == null || values.Count == 0)
            {
                SetInteraction(context, values);
                return;
            }
            var pinned = JointPinOperation.Apply(humanoid.Context.Converter, humanoid.Rig, m_BasePose, values, pins, Manipulated(bone));
            using (context.Overrides.BeginBatch())
            {
                context.Overrides.ClearInteraction();
                context.Overrides.SetInteraction(pinned);
            }
            context.RequestSample();
        }

        private static PinJoint[] Manipulated(SceneBone bone) =>
            bone.HumanBone >= 0 && JointPinOperation.TryGetManipulated((HumanBodyBones)bone.HumanBone, out var joint)
                ? new[] { joint }
                : Array.Empty<PinJoint>();

        private static void SetInteraction(ToolContext context, ChannelValues values)
        {
            if (values == null || values.Count == 0) return;
            context.Overrides.SetInteraction(values);
            context.RequestSample();
        }

        /// <summary>ドラッグを確定する（オートキーならキー、OFF なら仮ポーズ）。</summary>
        public void Complete(ToolContext context)
        {
            if (!m_Dragging) return;
            SceneDragState.End(this);
            m_Dragging = false;
            var bone = m_Bone;
            m_Bone = null;
            // ピンの移動も同じ Undo の単位にする
            using var record = context.Session.Overrides.Record();
            var humanoid = context.Humanoid;
            if (bone != null && bone.HumanBone >= 0 && humanoid?.Rig != null)
                JointPinOperation.Follow(humanoid.Context.Converter, humanoid.Rig, m_BasePose, context.Overrides.Interaction,
                    context.Session.Viewport.Pins, Manipulated(bone));
            var result = context.CompleteInteraction();
            EditActions.Report(context.Runtime, result);
            context.RequestSample();
        }

        /// <summary>ドラッグを取り消す（Interaction を捨てる）。</summary>
        public void Cancel(ToolContext context)
        {
            SceneDragState.End(this);
            bool was = m_Dragging;
            m_Dragging = false;
            m_Bone = null;
            if (!was) return;
            InteractionCommit.Cancel(context.Overrides);
            if (GUIUtility.hotControl != 0) GUIUtility.hotControl = 0;
            context.RequestSample();
        }
    }

    /// <summary>IK のハンドルの設定と選択（セッション内だけで保持する）。</summary>
    public static class IkToolState
    {
        public static readonly IkDragSettings Settings = new IkDragSettings();
        /// <summary>選んでいるハンドル（無ければ null）。</summary>
        public static IkHandle? Selected;

        private static readonly IkHandleSpace?[] s_Spaces = new IkHandleSpace?[IkTool.AllHandles.Length];
        private static readonly Transform[] s_Objects = new Transform[IkTool.AllHandles.Length];

        /// <summary>
        /// ハンドルの空間（P1-IK-07。セッション内だけで保持する）。null は Unity のピボットの向きに従う（既定）。
        /// ギズモ（移動と回転）の向きを決める: World = ワールドの軸、Local = ボーンの向き、Object = 基準オブジェクトの向き。
        /// </summary>
        public static IkHandleSpace? GetSpace(IkHandle handle) => InRange(handle) ? s_Spaces[(int)handle] : null;

        /// <summary>Object 空間の基準オブジェクト（無い、破棄されたら null）。</summary>
        public static Transform GetReferenceObject(IkHandle handle) => InRange(handle) ? s_Objects[(int)handle] : null;

        /// <summary>ハンドルの空間を設定する。Object のときは reference を渡す（reference が無ければ Object は設定しない）。</summary>
        public static void SetSpace(IkHandle handle, IkHandleSpace? space, Transform reference = null)
        {
            if (!InRange(handle)) return;
            if (space == IkHandleSpace.Object && reference == null) return;
            s_Spaces[(int)handle] = space;
            s_Objects[(int)handle] = space == IkHandleSpace.Object ? reference : null;
        }

        /// <summary>ギズモの向き（ワールド）。handleRotation はハンドルのボーンの回転（ワールド）。</summary>
        public static Quaternion ResolveFrame(IkHandle handle, Quaternion handleRotation)
        {
            var space = GetSpace(handle);
            var reference = GetReferenceObject(handle);
            if (space == IkHandleSpace.Object && reference == null) space = null; // 基準が破棄された
            return PoseToolMath.ResolveHandleFrame(space, Tools.pivotRotation == PivotRotation.Local, handleRotation,
                reference != null ? reference.rotation : (Quaternion?)null);
        }

        private static bool InRange(IkHandle handle) => (int)handle >= 0 && (int)handle < s_Spaces.Length;
    }

    /// <summary>
    /// IK のハンドル（P1-IK-04〜06）: 両手、両足、肘・膝のポール、注視点、腰。<see cref="PoseTool"/> の内部部品（UiRegistry には出さない）。
    /// <list type="bullet">
    /// <item>手足のエフェクタ（立方体）は常に、詳細のハンドル（ポール、注視点、腰）は <c>showDetails</c> のときだけ描く（<see cref="DrawMarkers"/>）</item>
    /// <item>押してそのままのドラッグ（カメラの平面上）は <see cref="BeginDrag"/> / <see cref="UpdateDrag"/> / <see cref="CompleteDrag"/></item>
    /// <item>選んだハンドルには軸付きの移動ハンドルを出す（<see cref="DrawSelectedHandle"/>）</item>
    /// </list>
    /// ドラッグ中は <see cref="IkDragOperation"/> で Interaction 層に書き、離したら確定（オートキーならキー、OFF なら仮ポーズ）。
    /// ドラッグは <see cref="SceneDragState"/> に登録する（Esc で取り消す）。
    /// </summary>
    public sealed class IkTool : ISceneTool
    {
        /// <summary>
        /// 互換の ID: 標準の IK は <see cref="PoseTool"/> に統合したので、旧 IK ツールの ID はポーズツールを指す
        /// （IK パネルの「IK ツール」のトグルがポーズツールを有効にする）。
        /// </summary>
        public const string ToolId = PoseTool.ToolId;

        /// <summary>ハンドルの一覧（<see cref="IkHandle"/> の値の順）。</summary>
        public static readonly IkHandle[] AllHandles =
        {
            IkHandle.LeftHand, IkHandle.RightHand, IkHandle.LeftFoot, IkHandle.RightFoot,
            IkHandle.LeftElbow, IkHandle.RightElbow, IkHandle.LeftKnee, IkHandle.RightKnee,
            IkHandle.LookAt, IkHandle.Hips,
        };

        private IkDragOperation m_Drag;
        private IkHandle m_DragHandle;
        private Vector3 m_DragPosition;
        private readonly Vector3[] m_Positions = new Vector3[10];
        private readonly Quaternion[] m_Rotations = new Quaternion[10];
        private readonly bool[] m_Valid = new bool[10];

        public string Id => "denani.tool.ik";
        public string TitleKey => "ui.scene.tool.pose"; // 内部部品（ポーズツールの名前）
        public int Order => 20;

        /// <summary>ドラッグ中か。</summary>
        public bool IsDragging => m_Drag != null;

        /// <summary>ドラッグ中のハンドル。</summary>
        public IkHandle DraggingHandle => m_DragHandle;

        /// <summary>手首・足首のエフェクタか（常に表示する。それ以外は詳細のハンドル）。</summary>
        public static bool IsEffector(IkHandle h) => h == IkHandle.LeftHand || h == IkHandle.RightHand || h == IkHandle.LeftFoot || h == IkHandle.RightFoot;

        /// <summary>肘・膝のポールか。</summary>
        public static bool IsPole(IkHandle h) => h == IkHandle.LeftElbow || h == IkHandle.RightElbow || h == IkHandle.LeftKnee || h == IkHandle.RightKnee;

        /// <summary>エフェクタのボーン（手首・足首。エフェクタでなければ null）。</summary>
        public static HumanBodyBones? EffectorBone(IkHandle h)
        {
            switch (h)
            {
                case IkHandle.LeftHand: return HumanBodyBones.LeftHand;
                case IkHandle.RightHand: return HumanBodyBones.RightHand;
                case IkHandle.LeftFoot: return HumanBodyBones.LeftFoot;
                case IkHandle.RightFoot: return HumanBodyBones.RightFoot;
                default: return null;
            }
        }

        public void OnActivate(ToolContext context) => m_Drag = null;

        public void OnDeactivate()
        {
            SceneDragState.End(this);
            m_Drag?.Cancel();
            m_Drag = null;
        }

        /// <summary>単独のツールとしての描画（旧 IK ツール。ハンドルはクリックで選ぶ）。</summary>
        public void OnSceneGUI(ToolContext context)
        {
            var humanoid = context.Humanoid;
            if (humanoid == null || humanoid.Rig == null) return;
            var e = Event.current;
            if (m_Drag != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                CancelDrag(context);
                e.Use();
                return;
            }
            if (m_Drag == null) UpdateHandlePoses(context);
            for (int i = 0; i < AllHandles.Length; i++)
            {
                if (!m_Valid[i]) continue;
                var h = AllHandles[i];
                if (IkToolState.Selected == h) continue;
                var pos = m_Positions[i];
                float size = HandleUtility.GetHandleSize(pos) * (IsPole(h) ? 0.06f : 0.09f);
                Handles.color = ColorOf(h);
                var cap = IsPole(h) ? (Handles.CapFunction)Handles.SphereHandleCap : Handles.CubeHandleCap;
                if (Handles.Button(pos, m_Rotations[i], size, size, cap)) IkToolState.Selected = h;
            }
            DrawSelectedHandle(context);
        }

        /// <summary>ハンドルの位置を今の姿勢（仮ポーズを含む）から計算し直す（ドラッグ中は何もしない）。IK が使えなければ false。</summary>
        public bool UpdateHandlePoses(ToolContext context)
        {
            if (m_Drag != null) return true;
            var humanoid = context.Humanoid;
            if (humanoid == null || humanoid.Rig == null)
            {
                for (int i = 0; i < m_Valid.Length; i++) m_Valid[i] = false;
                return false;
            }
            var pose = humanoid.Context;
            var current = HumanoidPoseSampling.Sample(context.CreateSampler(), context.CurrentTime,
                pose.RestPose, context.Overrides, OverrideLayers.All);
            var ws = pose.CreateWorkspace(current);
            for (int i = 0; i < AllHandles.Length; i++)
            {
                m_Valid[i] = IkDragOperation.GetHandlePose(pose.Rig, ws, AllHandles[i], IkToolState.Settings, out var p, out var r);
                m_Positions[i] = context.WorkspaceToWorld(p);
                m_Rotations[i] = context.WorkspaceToWorld(r);
            }
            return true;
        }

        /// <summary>ハンドルのワールドの位置と回転（ドラッグ中のハンドルはドラッグ先）。</summary>
        public bool TryGetHandle(IkHandle handle, out Vector3 position, out Quaternion rotation)
        {
            int i = (int)handle;
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (i < 0 || i >= m_Valid.Length || !m_Valid[i]) return false;
            position = m_Drag != null && m_DragHandle == handle ? m_DragPosition : m_Positions[i];
            rotation = m_Rotations[i];
            return true;
        }

        /// <summary>
        /// ハンドルの印を描く（Repaint のときだけ）。エフェクタは立方体、ポールは球、注視点は菱形、腰の IK は輪（Hips の点と重ならないように）。
        /// showDetails が false なら詳細のハンドルは描かない（選んでいる詳細のハンドルは描く）。
        /// </summary>
        public void DrawMarkers(ToolContext context, bool showDetails, IkHandle? hover)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var old = Handles.color;
            var cam = Camera.current;
            var normal = cam != null ? -cam.transform.forward : Vector3.forward;
            for (int i = 0; i < AllHandles.Length; i++)
            {
                var h = AllHandles[i];
                if (!TryGetHandle(h, out var pos, out var rot)) continue;
                if (!IsEffector(h) && !showDetails && IkToolState.Selected != h) continue;
                bool selected = IkToolState.Selected == h;
                float scale = (hover == h ? 1.25f : 1f) * (selected ? 1.15f : 1f);
                float size = HandleUtility.GetHandleSize(pos) * scale;
                Handles.color = selected ? UiColors.Selected : ColorOf(h);
                switch (h)
                {
                    case IkHandle.Hips:
                        Handles.DrawWireDisc(pos, normal, size * HipsRingRadius, 2.5f);
                        break;
                    case IkHandle.LookAt:
                        Handles.SphereHandleCap(0, pos, Quaternion.identity, size * 0.08f, EventType.Repaint);
                        break;
                    default:
                        if (IsPole(h)) Handles.SphereHandleCap(0, pos, Quaternion.identity, size * 0.07f, EventType.Repaint);
                        else Handles.CubeHandleCap(0, pos, rot, size * 0.11f, EventType.Repaint);
                        break;
                }
            }
            Handles.color = old;
        }

        /// <summary>腰の IK の輪の半径（HandleUtility.GetHandleSize に対する比）。</summary>
        public const float HipsRingRadius = 0.2f;

        /// <summary>
        /// 選んでいるハンドルに軸付きの移動ハンドルを出し、そのドラッグを処理する（離したら確定）。
        /// 押してそのままのドラッグ（<see cref="BeginDrag"/>）の途中は何もしない。
        /// </summary>
        public void DrawSelectedHandle(ToolContext context)
        {
            if (!(IkToolState.Selected is IkHandle selected)) return;
            if (!TryGetHandle(selected, out var pos, out var rot)) return;
            if (m_Drag != null && m_FreeDrag) return;
            // ギズモの向き（ハンドルの空間。回転のドラッグ中は開始時の向きに固定する）
            var frame = m_RotTouched ? m_RotDisplay : IkToolState.ResolveFrame(selected, rot);

            EditorGUI.BeginChangeCheck();
            var newPos = Handles.PositionHandle(pos, frame);
            if (EditorGUI.EndChangeCheck())
            {
                if (m_Drag == null && !BeginDrag(context, selected, false)) return;
                UpdateDrag(context, newPos, m_RotTouched ? m_RotTarget : (Quaternion?)null);
            }

            // 手足の回転ギズモ（IM7）。回転は IkDragOperation に渡し、前腕・下腿のねじれへ分配する
            if (IsEffector(selected) && IkToolState.Settings.UseRotation)
            {
                EditorGUI.BeginChangeCheck();
                var newRot = Handles.RotationHandle(frame, m_Drag != null ? m_DragPosition : pos);
                if (EditorGUI.EndChangeCheck())
                {
                    if (m_Drag == null && !BeginDrag(context, selected, false)) return;
                    if (!m_RotTouched)
                    {
                        m_RotTouched = true;
                        m_RotStart = rot;
                        m_RotDisplay = frame;
                    }
                    m_RotTarget = PoseToolMath.ResolveHandleRotationTarget(m_RotStart, m_RotDisplay, newRot);
                    UpdateDrag(context, m_DragPosition, m_RotTarget);
                }
            }
            if (m_Drag != null && !m_FreeDrag && GUIUtility.hotControl == 0) CompleteDrag(context);
        }

        // 回転ギズモのドラッグ（IM7）
        private bool m_RotTouched;
        private Quaternion m_RotStart = Quaternion.identity;
        private Quaternion m_RotDisplay = Quaternion.identity;
        private Quaternion m_RotTarget = Quaternion.identity;

        private bool m_FreeDrag;

        /// <summary>
        /// ドラッグを始める（IK が使えなければ false）。freeDrag が true なら呼び出し側が hotControl を持ち、確定も呼び出し側が行う
        /// （<see cref="DrawSelectedHandle"/> は自動で確定しない）。
        /// </summary>
        public bool BeginDrag(ToolContext context, IkHandle handle, bool freeDrag)
        {
            if (m_Drag != null) CancelDrag(context);
            var drag = IkDragOperation.Begin(context.Session, handle, IkToolState.Settings);
            if (drag == null) return false;
            m_Drag = drag;
            m_DragHandle = handle;
            m_FreeDrag = freeDrag;
            m_RotTouched = false;
            int i = (int)handle;
            m_DragPosition = i >= 0 && i < m_Positions.Length ? m_Positions[i] : Vector3.zero;
            SceneDragState.Begin(this, () =>
            {
                m_Drag?.Cancel();
                m_Drag = null;
                m_FreeDrag = false;
                m_RotTouched = false;
                context.RequestSample();
            });
            return true;
        }

        /// <summary>ドラッグ中のハンドルを worldPosition へ動かす。</summary>
        public void UpdateDrag(ToolContext context, Vector3 worldPosition) => UpdateDrag(context, worldPosition, null);

        /// <summary>ドラッグ中のハンドルを worldPosition へ動かし、worldRotation（ワールド。null なら開始時の回転を保つ）に回す。</summary>
        public void UpdateDrag(ToolContext context, Vector3 worldPosition, Quaternion? worldRotation)
        {
            if (m_Drag == null) return;
            m_DragPosition = worldPosition;
            m_Drag.Update(context.WorldToWorkspace(worldPosition), worldRotation.HasValue ? context.WorldToWorkspace(worldRotation.Value) : (Quaternion?)null);
            context.RequestSample();
        }

        /// <summary>ドラッグを確定する。</summary>
        public void CompleteDrag(ToolContext context)
        {
            if (m_Drag == null) return;
            var session = context.Session;
            SceneDragState.End(this);
            var result = m_Drag.Complete(context.AutoKey, cmd => session.Execute(cmd));
            int i = (int)m_DragHandle;
            if (i >= 0 && i < m_Positions.Length) m_Positions[i] = m_DragPosition;
            m_Drag = null;
            m_FreeDrag = false;
            m_RotTouched = false;
            EditActions.Report(context.Runtime, result);
            context.RequestSample();
        }

        /// <summary>ドラッグを取り消す。</summary>
        public void CancelDrag(ToolContext context)
        {
            SceneDragState.End(this);
            if (m_Drag == null) return;
            m_Drag.Cancel();
            m_Drag = null;
            m_FreeDrag = false;
            m_RotTouched = false;
            if (GUIUtility.hotControl != 0) GUIUtility.hotControl = 0;
            context.RequestSample();
        }

        /// <summary>ハンドルの色（エフェクタ = 赤橙、ポール = 緑、注視点 = 黄、腰 = 紫）。</summary>
        public static Color ColorOf(IkHandle h)
        {
            switch (h)
            {
                case IkHandle.LookAt: return UiColors.IkLookAt;
                case IkHandle.Hips: return UiColors.IkHips;
                default: return IsPole(h) ? UiColors.IkPole : UiColors.IkEffectorColor;
            }
        }
    }
}
