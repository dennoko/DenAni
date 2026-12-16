using System;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using Dennokoworks.DenAni.Editor.Core.Preview;
using UnityEngine;
using Dennokoworks.DenAni.Editor.Features.Common.UI;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork
{
    /// <summary>
    /// カメラのプレビュー（P3-CAM-01 の入口）。Scene ビューのギズモの ON/OFF と、Game ビューへ映すカメラ（Edit Mode 中だけ。
    /// 今のフレームのカメラの姿勢を毎回当てる）を持つ。状態は SessionState に置き、ドメインリロードを越える。
    /// </summary>
    [InitializeOnLoad]
    public static class CameraPreview
    {
        private const string GizmoKey = "Dennokoworks.DenAni.Camera.Gizmo";
        private const string GameKey = "Dennokoworks.DenAni.Camera.GamePreview";
        private static GameObject s_Object;
        private static UnityEngine.Camera s_Camera;

        static CameraPreview()
        {
            EditorApplication.update += OnUpdate;
            EditorApplication.playModeStateChanged += _ => Release();
            AssemblyReloadEvents.beforeAssemblyReload += Release;
        }

        /// <summary>状態が変わったとき。</summary>
        public static event Action Changed;

        /// <summary>Scene ビューにカメラのギズモを描くか。</summary>
        public static bool GizmoEnabled
        {
            get => SessionState.GetBool(GizmoKey, true);
            set
            {
                if (GizmoEnabled == value) return;
                SessionState.SetBool(GizmoKey, value);
                SceneView.RepaintAll();
                Changed?.Invoke();
            }
        }

        /// <summary>Game ビューにカメラの映像を映すか。</summary>
        public static bool GamePreviewEnabled
        {
            get => SessionState.GetBool(GameKey, false);
            set
            {
                if (GamePreviewEnabled == value) return;
                SessionState.SetBool(GameKey, value);
                if (value) FocusGameView(); else Release();
                Changed?.Invoke();
            }
        }

        /// <summary>今のセッションのカメラの拡張（無ければ null）。</summary>
        public static CameraRigExtension CurrentRig => SessionService.CurrentRuntime?.Session?.Document?.GetExtension<CameraRigExtension>();

        /// <summary>今の時刻のカメラの姿勢。キーが無ければ false。</summary>
        public static bool TryGetCurrentPose(EditSession session, out CameraPose pose)
        {
            pose = default;
            var rig = session?.Document?.GetExtension<CameraRigExtension>();
            if (rig == null) return false;
            return rig.TryEvaluate(session.Viewport.Time.GetCurrentTime(session.Document.FrameRate), out pose);
        }

        /// <summary>Game ビューを開いて前面に出す。</summary>
        public static void FocusGameView()
        {
            try
            {
                var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                if (type != null) EditorWindow.GetWindow(type);
            }
            catch (Exception) { /* Game ビューが開けなくても続ける */ }
        }

        /// <summary>Scene ビューの視点を、カメラの姿勢に合わせる。</summary>
        public static bool AlignSceneView(CameraPose pose)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return false;
            float size = pose.Distance * Mathf.Tan(sv.cameraSettings.fieldOfView * 0.5f * Mathf.Deg2Rad);
            sv.LookAt(pose.Focus, pose.Rotation, Mathf.Max(0.01f, size), false, true);
            return true;
        }

        /// <summary>Scene ビューの今の視点からカメラの姿勢を作る（注視点 = ピボット、距離、回転、視野角）。</summary>
        public static bool TryFromSceneView(out CameraPose pose)
        {
            pose = default;
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return false;
            pose = CameraPose.Sanitize(new CameraPose(sv.pivot, sv.cameraDistance, sv.rotation.eulerAngles, sv.cameraSettings.fieldOfView));
            return true;
        }

        private static void OnUpdate()
        {
            if (!GamePreviewEnabled || EditorApplication.isPlayingOrWillChangePlaymode) { if (s_Object != null) Release(); return; }
            var session = SessionService.CurrentRuntime?.Session;
            if (session == null || !TryGetCurrentPose(session, out var pose)) { if (s_Object != null) Release(); return; }
            if (s_Object == null)
            {
                s_Object = new GameObject("DenAni Camera Preview") { hideFlags = HideFlags.HideAndDontSave };
                s_Camera = s_Object.AddComponent<UnityEngine.Camera>();
                s_Camera.depth = 1000f;
                s_Camera.clearFlags = CameraClearFlags.SolidColor;
                s_Camera.backgroundColor = PreviewBackground.DefaultColor;
                s_Camera.nearClipPlane = 0.01f;
                s_Camera.farClipPlane = 1000f;
            }
            s_Object.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            s_Camera.fieldOfView = pose.FieldOfView;
        }

        private static void Release()
        {
            if (s_Object != null) UnityEngine.Object.DestroyImmediate(s_Object);
            s_Object = null;
            s_Camera = null;
        }
    }

    /// <summary>カメラのギズモ（Scene ビューの補助描画）: 錐台、注視点、カメラの経路、キーの位置。</summary>
    [DenAniExtension(OverlayId, Order = 60)]
    public sealed class CameraRigOverlay : ISceneOverlay
    {
        public const string OverlayId = "denani.scene.cameraRig";

        public string Id => OverlayId;
        public int Order => 60;
        public bool Enabled => CameraPreview.GizmoEnabled && CameraPreview.CurrentRig != null && CameraPreview.CurrentRig.HasKeys;

        public void Draw(SceneOverlayContext context)
        {
            var session = context?.Session;
            var rig = session?.Document?.GetExtension<CameraRigExtension>();
            if (rig == null || !rig.HasKeys) return;
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            if (!rig.TryEvaluate(time, out var pose)) return;
            var old = Handles.color;
            try
            {
                // 経路（キーの範囲を細かく評価して結ぶ）
                float start = rig.StartTime, end = rig.EndTime;
                if (end > start)
                {
                    Handles.color = new Color(FeatureColors.CameraGizmo.r, FeatureColors.CameraGizmo.g, FeatureColors.CameraGizmo.b, 0.5f);
                    const int steps = 48;
                    Vector3 prev = default;
                    for (int i = 0; i <= steps; i++)
                    {
                        rig.TryEvaluate(Mathf.Lerp(start, end, i / (float)steps), out var q);
                        var pos = q.Position;
                        if (i > 0) Handles.DrawLine(prev, pos);
                        prev = pos;
                    }
                }
                foreach (var kt in rig.KeyTimes)
                {
                    rig.TryEvaluate(kt, out var kp);
                    Handles.color = FeatureColors.CameraGizmo;
                    Handles.SphereHandleCap(0, kp.Position, Quaternion.identity, HandleUtility.GetHandleSize(kp.Position) * 0.06f, EventType.Repaint);
                }

                // 今のカメラ: 錐台と注視点への線
                Handles.color = FeatureColors.CameraGizmo;
                var rot = pose.Rotation;
                var origin = pose.Position;
                float d = Mathf.Min(0.4f, pose.Distance * 0.5f);
                float halfH = Mathf.Tan(pose.FieldOfView * 0.5f * Mathf.Deg2Rad) * d;
                float halfW = halfH * (16f / 9f);
                var c = origin + rot * Vector3.forward * d;
                var right = rot * Vector3.right;
                var up = rot * Vector3.up;
                var p0 = c - right * halfW - up * halfH;
                var p1 = c + right * halfW - up * halfH;
                var p2 = c + right * halfW + up * halfH;
                var p3 = c - right * halfW + up * halfH;
                Handles.DrawLine(origin, p0); Handles.DrawLine(origin, p1); Handles.DrawLine(origin, p2); Handles.DrawLine(origin, p3);
                Handles.DrawLine(p0, p1); Handles.DrawLine(p1, p2); Handles.DrawLine(p2, p3); Handles.DrawLine(p3, p0);
                Handles.DrawDottedLine(origin, pose.Focus, 4f);
                Handles.DrawWireDisc(pose.Focus, rot * Vector3.forward, HandleUtility.GetHandleSize(pose.Focus) * 0.05f);
            }
            finally { Handles.color = old; }
        }
    }
}
