using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Model.Document;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Dennokoworks.DenAni.Editor.Features.Common.UI;

namespace Dennokoworks.DenAni.Editor.Features.Trail.UI
{
    /// <summary>
    /// 軌跡の描画と、キーの点のドラッグ編集（IM4）。<see cref="TrailState"/> が持つ。
    /// <list type="bullet">
    /// <item>描画: 折れ線、フレームごとの小さな点（等間隔なので間隔で速さが分かる）、キーのフレームの大きな点と番号、速度の色（任意）</item>
    /// <item>キーの点を押してドラッグ → そのフレームへ移動し、<see cref="IkDragOperation"/> で IK 移動する。離すとキーを更新する（1 ドラッグ 1 Undo、Esc で取り消し）。
    /// クリックだけならそのフレームへ移動する。現在フレームの点は IK のエフェクタ（立方体）と重なるので、掴めない</item>
    /// </list>
    /// 手首、足首、Hips は IK で動かせる。頭と Generic のボーンは表示と、クリックでのフレーム移動だけ。
    /// </summary>
    internal sealed class TrailTool
    {
        /// <summary>キーの点の当たりの半径（ピクセル）。</summary>
        public const float PickRadius = 9f;

        private static readonly int s_Hash = "DenAni.TrailTool".GetHashCode();

        private readonly List<Vector2> m_Screen = new List<Vector2>();
        private readonly List<bool> m_Pickable = new List<bool>();
        private readonly List<(TrailTarget target, int frame, Vector3 point)> m_Candidates = new List<(TrailTarget, int, Vector3)>();
        private int m_ControlId;
        private bool m_Pressed;
        private bool m_Dragging;
        private TrailTarget m_Target;
        private int m_Frame;
        private Vector3 m_DownPoint;
        private Vector2 m_DownMouse;
        private Ray m_DownRay;
        private Vector3 m_CameraForward;
        private IkDragOperation m_Drag;
        private IkHandle m_Handle;
        private GUIStyle m_LabelStyle;

        /// <summary>ドラッグ中か。</summary>
        public bool IsDragging => m_Dragging;

        // ---------------- 入力 ----------------

        public void OnSceneGui(SceneView view, EditSession session, SessionRuntime runtime, TrailController controller)
        {
            var e = Event.current;
            if (e == null || controller == null) return;
            m_ControlId = GUIUtility.GetControlID(s_Hash, FocusType.Passive);
            var type = e.GetTypeForControl(m_ControlId);
            if (m_Pressed && type != EventType.Layout && type != EventType.Repaint && GUIUtility.hotControl != m_ControlId) ResetPress();
            var context = new ToolContext(session, runtime, view);

            switch (type)
            {
                case EventType.MouseDown:
                {
                    if (e.button != 0 || e.alt || GUIUtility.hotControl != 0 || SceneDragState.IsDragging) break;
                    if (!controller.Settings.Editable) break;
                    if (!TryPick(controller, session, e.mousePosition, out m_Target, out m_Frame, out m_DownPoint)) break;
                    m_Pressed = true;
                    m_Dragging = false;
                    m_DownMouse = e.mousePosition;
                    m_DownRay = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                    GUIUtility.hotControl = m_ControlId;
                    e.Use();
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (!m_Pressed || GUIUtility.hotControl != m_ControlId) break;
                    if (!m_Dragging && PoseToolMath.IsDrag(m_DownMouse, e.mousePosition)) StartDrag(context, view);
                    if (m_Dragging) UpdateDrag(context, e);
                    e.Use();
                    break;
                }
                case EventType.MouseUp:
                {
                    if (!m_Pressed || GUIUtility.hotControl != m_ControlId || e.button != 0) break;
                    GUIUtility.hotControl = 0;
                    if (m_Dragging) CompleteDrag(context);
                    else session.Viewport.Time.SetFrame(m_Frame, session.Document.LengthFrames); // クリック = そのフレームへ
                    ResetPress();
                    e.Use();
                    context.Repaint();
                    break;
                }
                case EventType.KeyDown:
                    if (e.keyCode == KeyCode.Escape && m_Pressed)
                    {
                        // ショートカットに取られなかった Esc
                        if (m_Dragging) SceneDragState.CancelActive();
                        else if (GUIUtility.hotControl == m_ControlId) GUIUtility.hotControl = 0;
                        ResetPress();
                        runtime.RequestSample();
                        e.Use();
                    }
                    break;
            }
        }

        /// <summary>マウスの近くのキーの点（現在フレームの点は除く）。</summary>
        private bool TryPick(TrailController controller, EditSession session, Vector2 mouse, out TrailTarget target, out int frame, out Vector3 point)
        {
            target = default;
            frame = 0;
            point = default;
            m_Candidates.Clear();
            m_Screen.Clear();
            m_Pickable.Clear();
            int current = session.Viewport.Time.CurrentFrame;
            foreach (var line in controller.Lines)
            {
                foreach (int f in controller.GetKeyFrames(line.Target))
                {
                    if (f == current || f < controller.RangeStart || f > controller.RangeEnd || !line.HasValue(f)) continue;
                    m_Candidates.Add((line.Target, f, line.Points[f]));
                    m_Screen.Add(HandleUtility.WorldToGUIPoint(line.Points[f]));
                    m_Pickable.Add(true);
                }
            }
            int hit = TrailPlanning.PickNearest(m_Screen, m_Pickable, mouse, PickRadius);
            if (hit < 0) return false;
            (target, frame, point) = m_Candidates[hit];
            return true;
        }

        private void StartDrag(ToolContext context, SceneView view)
        {
            if (!m_Target.IsHumanoid || !TrailPlanning.TryGetHandle(m_Target.Bone, out m_Handle)) return;
            var session = context.Session;
            var cam = view != null ? view.camera : Camera.current;
            if (cam == null) return;
            // そのフレームへ移動してから IK 移動を始める
            session.Viewport.Time.SetFrame(m_Frame, session.Document.LengthFrames);
            context.Runtime?.SampleNow();
            var drag = IkDragOperation.Begin(session, m_Handle, IkToolState.Settings);
            if (drag == null) return;
            m_Drag = drag;
            m_CameraForward = cam.transform.forward;
            m_Dragging = true;
            SceneDragState.Begin(this, () =>
            {
                m_Drag?.Cancel();
                m_Drag = null;
                ResetPress();
                context.RequestSample();
            });
        }

        private void UpdateDrag(ToolContext context, Event e)
        {
            if (m_Drag == null) return;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (!PoseToolMath.DragOnCameraPlane(m_DownPoint, m_CameraForward, m_DownRay.origin, m_DownRay.direction, ray.origin, ray.direction, out var target)) return;
            m_Drag.Update(context.WorldToWorkspace(target));
            context.RequestSample();
        }

        private void CompleteDrag(ToolContext context)
        {
            if (m_Drag == null) return;
            var session = context.Session;
            SceneDragState.End(this);
            // 軌跡の点は「そのフレームのキー」なので、オートキーの設定に関わらずキーを打つ（IK のドラッグと同じ 1 ドラッグ 1 Undo）
            var result = m_Drag.Complete(true, cmd => session.Execute(cmd));
            m_Drag = null;
            EditActions.Report(context.Runtime, result);
            context.RequestSample();
        }

        private void ResetPress()
        {
            m_Pressed = false;
            m_Dragging = false;
            m_Drag = null;
        }

        /// <summary>セッションの終了、ツールの無効化。</summary>
        public void Release()
        {
            if (m_Pressed && m_ControlId != 0 && GUIUtility.hotControl == m_ControlId) GUIUtility.hotControl = 0;
            if (m_Drag != null)
            {
                SceneDragState.End(this);
                m_Drag.Cancel();
            }
            ResetPress();
        }

        // ---------------- 描画 ----------------

        /// <summary>軌跡を描く（Repaint のときだけ）。</summary>
        public void Draw(SceneOverlayContext context, TrailController controller)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint || controller == null) return;
            var session = context.Session;
            if (session == null) return;
            var s = controller.Settings;
            int current = session.Viewport.Time.CurrentFrame;
            float rate = session.Document.FrameRate;
            var cam = Camera.current;
            var normal = cam != null ? -cam.transform.forward : Vector3.forward;
            var oldColor = Handles.color;
            var oldZ = Handles.zTest;
            Handles.zTest = CompareFunction.Always;
            foreach (var line in controller.Lines) DrawLine(controller, line, s, current, rate, normal);
            Handles.zTest = oldZ;
            Handles.color = oldColor;
        }

        private void DrawLine(TrailController controller, TrailLine line, TrailSettings s, int current, float rate, Vector3 normal)
        {
            int start = Mathf.Max(0, controller.RangeStart);
            int end = Mathf.Min(line.Length - 1, controller.RangeEnd);
            if (end < start) return;
            float[] speeds = null;
            float maxSpeed = 1f;
            if (s.SpeedColor)
            {
                speeds = TrailPlanning.Speeds(line.Points, start, end, rate);
                maxSpeed = TrailPlanning.MaxSpeed(speeds, start, end);
            }

            // 折れ線（値のないフレームで区切る）
            var run = new List<Vector3>();
            var runColors = new List<Color>();
            void Flush()
            {
                if (run.Count >= 2)
                {
                    if (s.SpeedColor) Handles.DrawAAPolyLine(4f, runColors.ToArray(), run.ToArray());
                    else
                    {
                        Handles.color = s.LineColor;
                        Handles.DrawAAPolyLine(4f, run.ToArray());
                    }
                }
                run.Clear();
                runColors.Clear();
            }
            for (int f = start; f <= end; f++)
            {
                if (!line.HasValue(f))
                {
                    Flush();
                    continue;
                }
                run.Add(line.Points[f]);
                if (s.SpeedColor) runColors.Add(TrailPlanning.SpeedColor(speeds[f], maxSpeed, s.SlowColor, s.FastColor));
            }
            Flush();

            // 点
            var keyFrames = controller.GetKeyFrames(line.Target);
            var keySet = new HashSet<int>(keyFrames);
            bool dots = s.ShowFrameDots && end - start <= 400;
            for (int f = start; f <= end; f++)
            {
                if (!line.HasValue(f)) continue;
                var p = line.Points[f];
                float size = HandleUtility.GetHandleSize(p);
                bool isKey = keySet.Contains(f);
                if (f == current)
                {
                    Handles.color = UiColors.Selected;
                    Handles.DrawWireDisc(p, normal, size * 0.05f, 2.5f);
                }
                else if (isKey)
                {
                    Handles.color = UiColors.Keyed;
                    Handles.DrawSolidDisc(p, normal, size * 0.03f);
                    Handles.color = FeatureColors.TrailKeyOutline;
                    Handles.DrawWireDisc(p, normal, size * 0.03f, 1.5f);
                }
                else if (dots)
                {
                    Handles.color = s.SpeedColor ? TrailPlanning.SpeedColor(speeds[f], maxSpeed, s.SlowColor, s.FastColor) : s.LineColor;
                    Handles.DrawSolidDisc(p, normal, size * 0.012f);
                }
                if (s.ShowLabels && (isKey || f == current)) Handles.Label(p + Vector3.up * size * 0.05f, f.ToString(), LabelStyle());
            }
        }

        private GUIStyle LabelStyle()
        {
            if (m_LabelStyle == null)
            {
                m_LabelStyle = new GUIStyle(EditorStyles.miniLabel) { fontSize = 10, normal = { textColor = Color.white } };
            }
            return m_LabelStyle;
        }
    }
}
