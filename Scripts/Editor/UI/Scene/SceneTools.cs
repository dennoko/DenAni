using System;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Extensions;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>ボーンの選択ツール（P1-UI-06）。</summary>
    [DenAniExtension("denani.tool.select", Order = 0)]
    public sealed class SelectTool : ISceneTool
    {
        public const string ToolId = "denani.tool.select";
        public string Id => ToolId;
        public string TitleKey => "ui.tool.select";
        public int Order => 0;
        public void OnActivate(ToolContext context) { }
        public void OnDeactivate() { }

        public void OnSceneGUI(ToolContext context)
        {
            SceneBones.DrawPickButtons(context);
        }
    }

    /// <summary>
    /// FK の回転ギズモ（P1-POSE-05、06）。選んだボーンに回転ハンドルを出す（Humanoid の Hips は移動ハンドルも）。
    /// ドラッグ中は <see cref="FkRotateOperation"/> の結果を Interaction 層に書き、離したら <see cref="InteractionCommit"/> で確定する。
    /// Esc で取り消す。
    /// </summary>
    [DenAniExtension("denani.tool.fk", Order = 10)]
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
        private Vector3 m_HipsHandlePosition;

        public string Id => ToolId;
        public string TitleKey => "ui.tool.fk";
        public int Order => 10;

        public void OnActivate(ToolContext context) => m_Dragging = false;

        public void OnDeactivate()
        {
            if (!m_Dragging) return;
            m_Dragging = false;
            var session = SessionService.Current;
            session?.Overrides.ClearInteraction();
        }

        public void OnSceneGUI(ToolContext context)
        {
            if (!m_Dragging) SceneBones.DrawPickButtons(context);
            var bone = m_Dragging ? m_Bone : SceneBones.GetSelected(context.Session);
            if (bone == null || bone.Transform == null) return;
            var e = Event.current;
            if (m_Dragging && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                Cancel(context);
                e.Use();
                return;
            }

            var t = bone.Transform;
            var humanoid = context.Humanoid;
            bool isHuman = bone.HumanBone >= 0 && humanoid != null;
            Quaternion displayRotation = m_Dragging ? m_HandleRotation : (Tools.pivotRotation == PivotRotation.Local ? t.rotation : Quaternion.identity);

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
                    SetInteraction(context, FkRotateOperation.ComputeHipsTranslation(humanoid.Context, m_BasePose, deltaWs));
                }
            }

            if (m_Dragging && GUIUtility.hotControl == 0) Complete(context);
        }

        private void Begin(ToolContext context, SceneBone bone, Quaternion handleRotation)
        {
            m_Dragging = true;
            m_Bone = bone;
            m_StartWorld = handleRotation;
            m_HandleRotation = handleRotation;
            m_StartPosition = bone.Transform.position;
            m_HipsHandlePosition = m_StartPosition;
            m_StartParentRotation = bone.Transform.parent != null ? bone.Transform.parent.rotation : Quaternion.identity;
            var humanoid = context.Humanoid;
            if (humanoid != null)
            {
                m_BasePose = HumanoidPoseSampling.Sample(new DocumentChannelSampler(context.Document), context.CurrentTime,
                    humanoid.Context.RestPose, context.Overrides, OverrideLayers.Pending);
            }
            m_StartLocal = bone.Transform.localRotation;
        }

        private Quaternion m_StartLocal;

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
            SetInteraction(context, values);
        }

        private static void SetInteraction(ToolContext context, ChannelValues values)
        {
            if (values == null || values.Count == 0) return;
            context.Overrides.SetInteraction(values);
            context.RequestSample();
        }

        private void Complete(ToolContext context)
        {
            m_Dragging = false;
            m_Bone = null;
            context.CompleteInteraction();
        }

        private void Cancel(ToolContext context)
        {
            m_Dragging = false;
            m_Bone = null;
            InteractionCommit.Cancel(context.Overrides);
            GUIUtility.hotControl = 0;
        }
    }

    /// <summary>IK ツールの設定（セッション内だけで保持する）。</summary>
    public static class IkToolState
    {
        public static readonly IkDragSettings Settings = new IkDragSettings();
        /// <summary>選んでいるハンドル（無ければ null）。</summary>
        public static IkHandle? Selected;
    }

    /// <summary>
    /// IK のハンドル（P1-IK-04〜06）: 両手、両足、肘・膝のポール、注視点、腰。
    /// クリックで選び、選んだハンドルを移動ハンドルで動かす。ドラッグ中は <see cref="IkDragOperation"/> で Interaction 層に書き、
    /// 離したら確定（オートキーならキー、OFF なら仮ポーズ）。Esc で取り消す。
    /// </summary>
    [DenAniExtension("denani.tool.ik", Order = 20)]
    public sealed class IkTool : ISceneTool
    {
        public const string ToolId = "denani.tool.ik";
        private static readonly IkHandle[] s_Handles =
        {
            IkHandle.LeftHand, IkHandle.RightHand, IkHandle.LeftFoot, IkHandle.RightFoot,
            IkHandle.LeftElbow, IkHandle.RightElbow, IkHandle.LeftKnee, IkHandle.RightKnee,
            IkHandle.LookAt, IkHandle.Hips,
        };

        private IkDragOperation m_Drag;
        private Vector3 m_DragPosition;
        private readonly Vector3[] m_Positions = new Vector3[10];
        private readonly Quaternion[] m_Rotations = new Quaternion[10];
        private readonly bool[] m_Valid = new bool[10];

        public string Id => ToolId;
        public string TitleKey => "ui.tool.ik";
        public int Order => 20;

        public void OnActivate(ToolContext context) => m_Drag = null;

        public void OnDeactivate()
        {
            m_Drag?.Cancel();
            m_Drag = null;
        }

        public void OnSceneGUI(ToolContext context)
        {
            var humanoid = context.Humanoid;
            if (humanoid == null || humanoid.Rig == null) return;
            var e = Event.current;
            if (m_Drag != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                m_Drag.Cancel();
                m_Drag = null;
                GUIUtility.hotControl = 0;
                context.RequestSample();
                e.Use();
                return;
            }

            if (m_Drag == null) UpdateHandlePoses(context, humanoid.Context);

            var settings = IkToolState.Settings;
            for (int i = 0; i < s_Handles.Length; i++)
            {
                if (!m_Valid[i]) continue;
                var h = s_Handles[i];
                if (IkToolState.Selected == h) continue;
                var pos = m_Positions[i];
                float size = HandleUtility.GetHandleSize(pos) * (IsPole(h) ? 0.06f : 0.09f);
                Handles.color = ColorOf(h);
                var cap = IsPole(h) ? (Handles.CapFunction)Handles.SphereHandleCap : Handles.CubeHandleCap;
                if (Handles.Button(pos, m_Rotations[i], size, size, cap)) IkToolState.Selected = h;
            }

            if (IkToolState.Selected is IkHandle selected)
            {
                int i = Array.IndexOf(s_Handles, selected);
                if (i < 0 || !m_Valid[i]) return;
                var pos = m_Drag != null ? m_DragPosition : m_Positions[i];
                Handles.color = ColorOf(selected);
                float size = HandleUtility.GetHandleSize(pos) * 0.1f;
                Handles.SphereHandleCap(0, pos, Quaternion.identity, size, EventType.Repaint);
                EditorGUI.BeginChangeCheck();
                var rotation = Tools.pivotRotation == PivotRotation.Local ? m_Rotations[i] : Quaternion.identity;
                var newPos = Handles.PositionHandle(pos, rotation);
                if (EditorGUI.EndChangeCheck())
                {
                    if (m_Drag == null)
                    {
                        m_Drag = IkDragOperation.Begin(context.Session, selected, settings);
                        if (m_Drag == null) return;
                    }
                    m_DragPosition = newPos;
                    m_Drag.Update(context.WorldToWorkspace(newPos));
                    context.RequestSample();
                }
                if (m_Drag != null && GUIUtility.hotControl == 0)
                {
                    var session = context.Session;
                    m_Drag.Complete(context.AutoKey, cmd => session.Execute(cmd));
                    m_Drag = null;
                    context.RequestSample();
                }
            }
        }

        private void UpdateHandlePoses(ToolContext context, HumanoidPoseContext pose)
        {
            var current = HumanoidPoseSampling.Sample(new DocumentChannelSampler(context.Document), context.CurrentTime,
                pose.RestPose, context.Overrides, OverrideLayers.All);
            var ws = pose.CreateWorkspace(current);
            for (int i = 0; i < s_Handles.Length; i++)
            {
                m_Valid[i] = IkDragOperation.GetHandlePose(pose.Rig, ws, s_Handles[i], IkToolState.Settings, out var p, out var r);
                m_Positions[i] = context.WorkspaceToWorld(p);
                m_Rotations[i] = context.WorkspaceToWorld(r);
            }
        }

        private static bool IsPole(IkHandle h) => h == IkHandle.LeftElbow || h == IkHandle.RightElbow || h == IkHandle.LeftKnee || h == IkHandle.RightKnee;

        private static Color ColorOf(IkHandle h)
        {
            switch (h)
            {
                case IkHandle.LookAt: return new Color(1f, 0.85f, 0.2f);
                case IkHandle.Hips: return new Color(0.8f, 0.4f, 1f);
                default: return IsPole(h) ? new Color(0.4f, 1f, 0.6f) : new Color(1f, 0.45f, 0.3f);
            }
        }
    }
}
