using System;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.PlayPreview;
using UnityEditor;
using Dennokoworks.DenAni.Editor.Core.Preview;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork
{
    /// <summary>撮影の状態。</summary>
    public enum CameraRecordState
    {
        Idle = 0,
        /// <summary>Play Mode に入り、ウォームアップが終わるのを待っている。</summary>
        WaitingPlay = 1,
        /// <summary>フレームごとに撮っている。</summary>
        Recording = 2,
    }

    /// <summary>撮影の依頼と進み具合（SessionState に JSON で保存する。Play Mode に入るときのドメインリロードを越える）。</summary>
    [Serializable]
    public sealed class CameraRecordJob
    {
        public CameraRecordState State;
        public string RigJson = string.Empty;
        public string Folder = string.Empty;
        public string Prefix = "capture";
        public int Width = 1920;
        public int Height = 1080;
        public int StartFrame;
        public int EndFrame;
        public float Fps = 60f;
        public bool AvatarOnly = true;
        public bool Transparent = true;
        public bool UseRecorder;
        public bool Movie;
        /// <summary>次に撮るフレーム。</summary>
        public int NextFrame;
        /// <summary>送り済み（Scrub 済み）で、まだ撮っていないフレームがあるか。</summary>
        public bool Pending;
        public int Written;
        /// <summary>最後の結果（L10n のキー）と、その引数。</summary>
        public string ResultKey = string.Empty;
        public string ResultArg = string.Empty;
        /// <summary>出力したファイルをアセットとして読み込み直す必要があるか（Edit Mode に戻ってから行う）。</summary>
        public bool NeedsRefresh;
    }

    /// <summary>
    /// Play Mode での撮影（P3-REC-01 の入口）。Play プレビュー（<see cref="PlayPreviewService"/>。ウォームアップで PhysBone を落ち着かせる）を土台に、
    /// <c>Time.captureFramerate</c> で時間を固定し、フレームごとに <see cref="PlayPreviewController.Scrub"/> で時刻を決めて撮る。
    /// 出力は Unity Recorder（あれば。<see cref="RecorderBridge"/>）か、自前の連番 PNG（Recorder が無い、または失敗したとき）。
    /// </summary>
    [InitializeOnLoad]
    public static class CameraRecorder
    {
        private const string JobKey = "Dennokoworks.DenAni.Camera.Job";
        private static CameraRigExtension s_Rig;
        private static string s_RigJson;
        private static GameObject s_Camera;
        private static bool s_UsingRecorder;

        static CameraRecorder() => EditorApplication.update += OnUpdate;

        /// <summary>撮影の状態を変えたとき（パネルが読み直す）。</summary>
        public static event Action Changed;

        public static CameraRecordJob Job
        {
            get
            {
                var json = SessionState.GetString(JobKey, string.Empty);
                if (string.IsNullOrEmpty(json)) return new CameraRecordJob();
                try { return JsonUtility.FromJson<CameraRecordJob>(json) ?? new CameraRecordJob(); }
                catch (Exception) { return new CameraRecordJob(); }
            }
        }

        private static void Save(CameraRecordJob job)
        {
            SessionState.SetString(JobKey, JsonUtility.ToJson(job));
            Changed?.Invoke();
        }

        public static bool IsActive => Job.State != CameraRecordState.Idle;

        /// <summary>開始できない理由の L10n キー（開始できれば null）。</summary>
        public static string CheckCanStart(EditSession session)
        {
            if (session?.Avatar?.Root == null) return "camera.err.noAvatar";
            var rig = session.Document.GetExtension<CameraRigExtension>();
            if (rig == null || !rig.HasKeys) return "camera.err.noKeys";
            if (IsActive || PlayPreviewService.Controller.IsActive) return "playPreview.busy";
            if (EditorApplication.isPlaying) return "playPreview.alreadyPlaying";
            return null;
        }

        /// <summary>
        /// 撮影を始める（Play Mode に入り、クリップの全範囲を 1 フレームずつ撮る）。始められなければ false（理由は L10n キーで error）。
        /// 設定は <see cref="CameraCaptureSettings"/> から読む。
        /// </summary>
        public static bool Start(EditSession session, out string error)
        {
            error = CheckCanStart(session);
            if (error != null) return false;
            var doc = session.Document;
            var rig = doc.GetExtension<CameraRigExtension>();
            string clipName = CameraRender.SafeName(session.TargetClip != null ? session.TargetClip.name : session.Avatar.Root.name);
            var job = new CameraRecordJob
            {
                State = CameraRecordState.WaitingPlay,
                RigJson = rig.ToJson(),
                Folder = CameraCaptureSettings.Folder + "/" + clipName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"),
                Prefix = clipName,
                Width = CameraCaptureSettings.Width,
                Height = CameraCaptureSettings.Height,
                StartFrame = 0,
                EndFrame = Math.Max(0, doc.LengthFrames),
                Fps = doc.FrameRate,
                AvatarOnly = CameraCaptureSettings.AvatarOnly,
                Transparent = CameraCaptureSettings.Transparent,
                UseRecorder = CameraCaptureSettings.UseRecorder && RecorderBridge.IsAvailable,
                Movie = CameraCaptureSettings.Movie,
            };
            job.NextFrame = job.StartFrame;
            var settings = new PlayPreviewSettings
            {
                WarmupFrames = CameraCaptureSettings.WarmupFrames,
                Loop = false,
                RangeStart = job.StartFrame,
                RangeEnd = job.EndFrame,
                Speed = 1f,
            };
            Save(job);
            if (!PlayPreviewService.Start(settings))
            {
                error = string.IsNullOrEmpty(PlayPreviewService.Controller.LastError) ? "playPreview.noPlayer" : PlayPreviewService.Controller.LastError;
                SessionState.EraseString(JobKey);
                Changed?.Invoke();
                return false;
            }
            return true;
        }

        /// <summary>撮影を中止する（Play Mode を出る）。</summary>
        public static void Cancel()
        {
            var job = Job;
            if (job.State == CameraRecordState.Idle) return;
            job.ResultKey = "features.camera.rec.cancelled";
            Finish(job, stopPreview: true);
        }

        private static void OnUpdate()
        {
            var job = Job;
            if (job.State == CameraRecordState.Idle)
            {
                if (job.NeedsRefresh && !EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    job.NeedsRefresh = false;
                    SessionState.SetString(JobKey, JsonUtility.ToJson(job));
                    AssetDatabase.Refresh();
                }
                return;
            }
            try
            {
                if (!EditorApplication.isPlaying)
                {
                    // Play Mode に入る前か、出た後。Play プレビューが終わっていたら撮影も終わり
                    if (PlayPreviewService.State == PlayPreviewState.Idle)
                    {
                        if (string.IsNullOrEmpty(job.ResultKey)) job.ResultKey = job.Written > 0 ? "features.camera.rec.interrupted" : "features.camera.rec.failed";
                        Finish(job, stopPreview: false);
                    }
                    return;
                }
                var controller = PlayPreviewService.Controller;
                if (controller.State != PlayPreviewState.Playing) return;
                if (job.State == CameraRecordState.WaitingPlay)
                {
                    if (!Begin(job)) return;
                }
                Step(job, controller);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                job.ResultKey = "features.camera.rec.failed";
                job.ResultArg = e.Message;
                Finish(job, stopPreview: true);
            }
        }

        private static bool Begin(CameraRecordJob job)
        {
            s_RigJson = null;
            Time.captureFramerate = Mathf.Max(1, Mathf.RoundToInt(job.Fps));
            CameraPreview.FocusGameView();
            string fullFolder = job.Folder;
            Directory.CreateDirectory(fullFolder);
            s_UsingRecorder = false;
            if (job.UseRecorder)
            {
                CreateGameCamera(job);
                s_UsingRecorder = RecorderBridge.TryStart(fullFolder + "/" + job.Prefix, job.Width, job.Height, job.Fps, job.Movie, out var error);
                if (!s_UsingRecorder)
                {
                    Debug.LogWarning("[DenAni] Unity Recorder could not be started; falling back to PNG sequence. " + error);
                    DestroyGameCamera();
                }
            }
            job.State = CameraRecordState.Recording;
            job.Pending = false;
            job.NextFrame = job.StartFrame;
            Save(job);
            return true;
        }

        private static void Step(CameraRecordJob job, PlayPreviewController controller)
        {
            // 1) 前のフレームを撮る（Scrub の後にプレイヤーループが 1 回回り、PhysBone などが反応している）
            if (job.Pending)
            {
                if (!s_UsingRecorder && !CaptureFrame(job, controller)) { job.ResultKey = "features.camera.rec.failed"; Finish(job, stopPreview: true); return; }
                job.Written++;
                job.NextFrame++;
                job.Pending = false;
            }
            // 2) 終わりなら閉じる
            if (job.NextFrame > job.EndFrame)
            {
                job.ResultKey = "features.camera.rec.done";
                job.ResultArg = job.Written + "|" + job.Folder;
                Finish(job, stopPreview: true);
                return;
            }
            // 3) 次のフレームの時刻に送る
            float time = job.NextFrame / job.Fps;
            controller.Scrub(time);
            if (s_Camera != null && TryGetPose(job, time, out var pose)) ApplyPose(s_Camera, pose);
            job.Pending = true;
            Save(job);
        }

        private static bool CaptureFrame(CameraRecordJob job, PlayPreviewController controller)
        {
            var root = new UnityPlayPreviewEnvironment().ResolveAvatarRoot(controller.Request);
            if (root == null) return false;
            float time = job.NextFrame / job.Fps;
            if (!TryGetPose(job, time, out var pose)) return false;
            var tex = CameraRender.Render(root, pose, job.Width, job.Height, job.AvatarOnly, job.Transparent);
            if (tex == null) return false;
            try
            {
                string path = job.Folder + "/" + job.Prefix + "_" + job.NextFrame.ToString("D5") + ".png";
                return CameraRender.SavePng(tex, path);
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }

        private static bool TryGetPose(CameraRecordJob job, float time, out CameraPose pose)
        {
            if (s_Rig == null || s_RigJson != job.RigJson)
            {
                s_Rig = new CameraRigExtension();
                s_Rig.RestoreFromJson(job.RigJson, CameraRigExtension.CurrentSchemaVersion);
                s_RigJson = job.RigJson;
            }
            return s_Rig.TryEvaluate(time, out pose);
        }

        private static void CreateGameCamera(CameraRecordJob job)
        {
            DestroyGameCamera();
            s_Camera = new GameObject("DenAni Recording Camera");
            var cam = s_Camera.AddComponent<UnityEngine.Camera>();
            cam.depth = 1000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = PreviewBackground.For(job.Transparent);
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 1000f;
            cam.allowHDR = false;
        }

        private static void ApplyPose(GameObject cameraObject, CameraPose pose)
        {
            cameraObject.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            var cam = cameraObject.GetComponent<UnityEngine.Camera>();
            if (cam != null) cam.fieldOfView = pose.FieldOfView;
        }

        private static void DestroyGameCamera()
        {
            if (s_Camera != null) UnityEngine.Object.DestroyImmediate(s_Camera);
            s_Camera = null;
        }

        private static void Finish(CameraRecordJob job, bool stopPreview)
        {
            if (s_UsingRecorder) RecorderBridge.Stop();
            s_UsingRecorder = false;
            DestroyGameCamera();
            Time.captureFramerate = 0;
            s_Rig = null;
            s_RigJson = null;
            bool wrote = job.Written > 0 || job.UseRecorder;
            var done = new CameraRecordJob { State = CameraRecordState.Idle, ResultKey = job.ResultKey, ResultArg = job.ResultArg, NeedsRefresh = wrote };
            Save(done);
            if (stopPreview) PlayPreviewService.Stop();
        }
    }
}
