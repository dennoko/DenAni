using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Colliders;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Extensions;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEngine;
using Dennokoworks.DenAni.Editor.Features.Common.UI;

namespace Dennokoworks.DenAni.Editor.Features.Fbik.UI
{
    /// <summary>
    /// 全身 IK のツールの状態（WP5b）。セッションの <see cref="FbikController"/> を 1 つ持ち、ドキュメントの設定
    /// （<see cref="FbikSettingsExtension"/>、<see cref="ContactSettingsExtension"/>）が変わったら反映する。
    /// Core の HumanoidPoseService が作り直されたら（中断・再開）、コントローラーも作り直す。
    /// </summary>
    [InitializeOnLoad]
    public static class FbikToolState
    {
        private static FbikController s_Controller;
        private static EditSession s_Session;
        private static string s_SettingsKey;

        static FbikToolState()
        {
            SessionHost.CurrentChanged += _ => Release();
        }

        /// <summary>重心と床への投影を表示する。</summary>
        public static bool ShowCenterOfMass = true;
        /// <summary>選んでいるエフェクター。</summary>
        public static IkEffector Selected = IkEffector.LeftHand;

        /// <summary>今のコントローラー（無ければ null。作らない）。</summary>
        public static FbikController Current => s_Controller;

        /// <summary>セッションのコントローラー（無ければ作る。Humanoid でない、リグが無ければ null）。</summary>
        public static FbikController GetController(EditSession session)
        {
            if (session == null)
            {
                Release();
                return null;
            }
            var service = HumanoidPoseService.Get(session);
            bool reusable = s_Controller != null && ReferenceEquals(s_Session, session) &&
                            (s_Controller.Service == null ? service == null : s_Controller.UsesService(service));
            if (!reusable)
            {
                if (s_Controller != null && s_Controller.IsDragging) s_Controller.CancelDrag(s_Session?.Overrides);
                Release();
                try { s_Controller = FbikController.CreateForSession(session); }
                catch (Exception e)
                {
                    Debug.LogWarning("[DenAni] Full-body IK is unavailable: " + e.Message);
                    s_Controller = null;
                }
                s_Session = s_Controller != null ? session : null;
                s_SettingsKey = s_Controller != null ? SettingsKey(session) : null;
                return s_Controller;
            }
            if (!s_Controller.IsDragging)
            {
                string key = SettingsKey(session);
                if (key != s_SettingsKey)
                {
                    s_SettingsKey = key;
                    s_Controller.ApplySettings(session.Document.GetExtension<FbikSettingsExtension>(),
                        session.Document.GetExtension<ContactSettingsExtension>(), session.Avatar?.Root);
                }
            }
            return s_Controller;
        }

        /// <summary>コントローラーを破棄する。</summary>
        public static void Release()
        {
            s_Controller?.Dispose();
            s_Controller = null;
            s_Session = null;
            s_SettingsKey = null;
        }

        private static string SettingsKey(EditSession session)
        {
            var doc = session.Document;
            var f = doc.GetExtension<FbikSettingsExtension>();
            var c = doc.GetExtension<ContactSettingsExtension>();
            return (f != null ? f.ToJson() : "-") + "|" + (c != null ? c.ToJson() : "-");
        }
    }

    /// <summary>
    /// 全身 IK（XPBD）の Scene ツール（P2-FBIK。WP5b）。手足・腰・胸・頭のハンドルをクリックで選び、移動ハンドルで動かす。
    /// ドラッグ中は Interaction 層に書き（コマンドにしない）、離したら確定（Pending。オートキーならキー）。Esc で取り消す。
    /// 床・シーンの Collider・体のカプセルの接触は、ドキュメントの接触の設定に従う。
    /// </summary>
    [DenAniExtension(ToolId, Order = 100)]
    public sealed class FbikTool : ISceneTool
    {
        public const string ToolId = "denani.tool.fbik";

        /// <summary>ハンドルを出すエフェクター。</summary>
        public static readonly IReadOnlyList<IkEffector> Effectors = new[]
        {
            IkEffector.LeftHand, IkEffector.RightHand, IkEffector.LeftFoot, IkEffector.RightFoot,
            IkEffector.Hips, IkEffector.Chest, IkEffector.Head,
        };

        private readonly Vector3[] m_Positions = new Vector3[7];
        private readonly Quaternion[] m_Rotations = new Quaternion[7];
        private readonly bool[] m_Valid = new bool[7];
        private ChannelOverrideBuffer m_Overrides;
        private Vector3 m_DragPosition;
        // 回転ギズモ（IM7）。回したら、そのドラッグの間は回転の目標も渡す
        private bool m_RotTouched;
        private Quaternion m_RotStart = Quaternion.identity;
        private Quaternion m_RotDisplay = Quaternion.identity;
        private Quaternion m_RotTarget = Quaternion.identity;

        public string Id => ToolId;
        public string TitleKey => "features.tool.fbik";
        public int Order => 100;

        public void OnActivate(ToolContext context) => m_Overrides = context?.Overrides;

        public void OnDeactivate()
        {
            SceneDragState.End(this);
            var c = FbikToolState.Current;
            if (c != null && c.IsDragging) c.CancelDrag(m_Overrides);
            m_RotTouched = false;
            m_Overrides = null;
        }

        public void OnSceneGUI(ToolContext context)
        {
            var humanoid = context.Humanoid;
            if (humanoid == null || humanoid.Rig == null) return;
            var session = context.Session;
            m_Overrides = session.Overrides;
            var controller = FbikToolState.GetController(session);
            if (controller == null) return;
            var e = Event.current;

            if (controller.IsDragging && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                SceneDragState.End(this);
                controller.CancelDrag(session.Overrides);
                m_RotTouched = false;
                GUIUtility.hotControl = 0;
                context.RequestSample();
                e.Use();
                return;
            }

            if (!controller.IsDragging && (e.type == EventType.Layout || e.type == EventType.Repaint))
            {
                var pose = FbikController.SampleSessionPose(session);
                controller.GetEffectorPoses(pose, Effectors, m_Positions, m_Rotations, m_Valid);
                for (int i = 0; i < m_Positions.Length; i++)
                {
                    m_Positions[i] = context.WorkspaceToWorld(m_Positions[i]);
                    m_Rotations[i] = context.WorkspaceToWorld(m_Rotations[i]);
                }
            }

            for (int i = 0; i < Effectors.Count; i++)
            {
                if (!m_Valid[i] || Effectors[i] == FbikToolState.Selected) continue;
                var pos = m_Positions[i];
                float size = HandleUtility.GetHandleSize(pos) * 0.08f;
                Handles.color = FeatureColors.FbikChain;
                if (Handles.Button(pos, Quaternion.identity, size, size, Handles.SphereHandleCap)) FbikToolState.Selected = Effectors[i];
            }

            int sel = IndexOf(FbikToolState.Selected);
            if (sel < 0 || !m_Valid[sel]) return;
            var handlePos = controller.IsDragging ? m_DragPosition : m_Positions[sel];
            Handles.color = FeatureColors.FbikHandle;
            Handles.SphereHandleCap(0, handlePos, Quaternion.identity, HandleUtility.GetHandleSize(handlePos) * 0.1f, EventType.Repaint);
            // ハンドルの向き（Unity のピボットの向きに従う。回転のドラッグ中は開始時の向きに固定する）
            var frame = m_RotTouched ? m_RotDisplay : Tools.pivotRotation == PivotRotation.Local ? m_Rotations[sel] : Quaternion.identity;
            EditorGUI.BeginChangeCheck();
            var newPos = Handles.PositionHandle(handlePos, frame);
            if (EditorGUI.EndChangeCheck())
            {
                BeginIfNeeded(context, session, controller, handlePos);
                m_DragPosition = newPos;
                controller.UpdateDrag(context.WorldToWorkspace(newPos), m_RotTouched ? context.WorldToWorkspace(m_RotTarget) : (Quaternion?)null, session.Overrides);
                context.RequestSample();
            }

            // 回転ギズモ（IM7）: 目標の回転を XpbdBodySolver へ渡す
            EditorGUI.BeginChangeCheck();
            var newRot = Handles.RotationHandle(frame, controller.IsDragging ? m_DragPosition : handlePos);
            if (EditorGUI.EndChangeCheck())
            {
                BeginIfNeeded(context, session, controller, handlePos);
                if (!m_RotTouched)
                {
                    m_RotTouched = true;
                    m_RotStart = m_Rotations[sel];
                    m_RotDisplay = frame;
                }
                m_RotTarget = PoseToolMath.ResolveHandleRotationTarget(m_RotStart, m_RotDisplay, newRot);
                controller.UpdateDrag(context.WorldToWorkspace(controller.IsDragging ? m_DragPosition : handlePos), context.WorldToWorkspace(m_RotTarget), session.Overrides);
                context.RequestSample();
            }
            if (controller.IsDragging && GUIUtility.hotControl == 0)
            {
                SceneDragState.End(this);
                controller.EndDrag(session, context.WorldToWorkspace(m_DragPosition), m_RotTouched ? context.WorldToWorkspace(m_RotTarget) : (Quaternion?)null, context.AutoKey);
                m_Positions[sel] = m_DragPosition;
                if (m_RotTouched) m_Rotations[sel] = m_RotTarget;
                m_RotTouched = false;
                context.RequestSample();
            }
        }

        private void BeginIfNeeded(ToolContext context, EditSession session, FbikController controller, Vector3 startPosition)
        {
            if (controller.IsDragging) return;
            m_RotTouched = false;
            m_DragPosition = startPosition;
            controller.Pins = session.Viewport.Pins;
            controller.BeginDrag(FbikController.SampleSessionPose(session), FbikToolState.Selected);
            var overrides = session.Overrides;
            SceneDragState.Begin(this, () =>
            {
                controller.CancelDrag(overrides);
                m_RotTouched = false;
                context.RequestSample();
            });
        }

        private static int IndexOf(IkEffector effector)
        {
            for (int i = 0; i < Effectors.Count; i++) if (Effectors[i] == effector) return i;
            return -1;
        }
    }

    /// <summary>重心と床への投影、体のカプセル（P2-FBIK-06、P2-COL。全身 IK のツールが有効なときだけ）。</summary>
    [DenAniExtension(OverlayId, Order = 60)]
    public sealed class FbikCenterOfMassOverlay : ISceneOverlay
    {
        public const string OverlayId = "denani.scene.fbikCenterOfMass";
        private readonly List<CapsuleGizmo> m_Capsules = new List<CapsuleGizmo>();

        public string Id => OverlayId;
        public int Order => 60;
        public bool Enabled => FbikToolState.ShowCenterOfMass && SceneToolHost.ActiveToolId == FbikTool.ToolId;

        public void Draw(SceneOverlayContext context)
        {
            var session = context?.Session;
            var tool = context?.Tool;
            if (session == null || tool == null) return;
            var controller = FbikToolState.GetController(session);
            if (controller == null) return;
            var com = tool.WorkspaceToWorld(controller.ComputeCenterOfMass(FbikController.SampleSessionPose(session)));
            var contacts = session.Document.GetExtension<ContactSettingsExtension>() ?? new ContactSettingsExtension();
            var root = session.Avatar?.Root;
            float floorY = (root != null ? root.transform.position.y : 0f) + contacts.FloorHeight;
            var ground = CenterOfMass.ProjectToGround(com, floorY);
            float size = HandleUtility.GetHandleSize(com) * 0.06f;
            Handles.color = FeatureColors.FbikActive;
            Handles.SphereHandleCap(0, com, Quaternion.identity, size, EventType.Repaint);
            Handles.DrawDottedLine(com, ground, 3f);
            Handles.DrawWireDisc(ground, Vector3.up, size * 1.5f);

            if (!contacts.UseBodyCapsules) return;
            m_Capsules.Clear();
            ContactSetup.GetCapsuleGizmos(controller.Solver, m_Capsules);
            Handles.color = FeatureColors.FbikPinned;
            foreach (var c in m_Capsules)
            {
                var a = tool.WorkspaceToWorld(c.A);
                var b = tool.WorkspaceToWorld(c.B);
                Handles.DrawLine(a, b);
                var axis = (b - a).sqrMagnitude > 1e-8f ? (b - a).normalized : Vector3.up;
                Handles.DrawWireDisc(a, axis, c.OuterRadius);
                Handles.DrawWireDisc(b, axis, c.OuterRadius);
            }
        }
    }
}
