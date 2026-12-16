using System;
using System.IO;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Session;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.CameraWork
{
    /// <summary>撮影の設定（エディタの EditorPrefs に保存する）。</summary>
    public static class CameraCaptureSettings
    {
        private const string P = "Dennokoworks.DenAni.Camera.";

        public static string Folder
        {
            get => EditorPrefs.GetString(P + "Folder", "Assets/DenAniCaptures");
            set => EditorPrefs.SetString(P + "Folder", string.IsNullOrWhiteSpace(value) ? "Assets/DenAniCaptures" : value.Trim().Replace('\\', '/').TrimEnd('/'));
        }

        public static int Width { get => Mathf.Clamp(EditorPrefs.GetInt(P + "Width", 1920), 16, 8192); set => EditorPrefs.SetInt(P + "Width", Mathf.Clamp(value, 16, 8192)); }
        public static int Height { get => Mathf.Clamp(EditorPrefs.GetInt(P + "Height", 1080), 16, 8192); set => EditorPrefs.SetInt(P + "Height", Mathf.Clamp(value, 16, 8192)); }
        /// <summary>背景を透過にする（既定 ON）。</summary>
        public static bool Transparent { get => EditorPrefs.GetBool(P + "Transparent", true); set => EditorPrefs.SetBool(P + "Transparent", value); }
        /// <summary>アバターだけを撮る（既定 ON。OFF ならシーン全体）。</summary>
        public static bool AvatarOnly { get => EditorPrefs.GetBool(P + "AvatarOnly", true); set => EditorPrefs.SetBool(P + "AvatarOnly", value); }
        /// <summary>Unity Recorder があるとき、それで撮る。</summary>
        public static bool UseRecorder { get => EditorPrefs.GetBool(P + "UseRecorder", false); set => EditorPrefs.SetBool(P + "UseRecorder", value); }
        /// <summary>Recorder で連番画像でなく動画（MP4）にする。</summary>
        public static bool Movie { get => EditorPrefs.GetBool(P + "Movie", false); set => EditorPrefs.SetBool(P + "Movie", value); }
        public static int WarmupFrames { get => Mathf.Clamp(EditorPrefs.GetInt(P + "Warmup", 30), 0, 3600); set => EditorPrefs.SetInt(P + "Warmup", Mathf.Clamp(value, 0, 3600)); }
    }

    /// <summary>カメラの姿勢で 1 枚の画像を撮る（静止画の保存と連番の PNG の出力で共通。アバターだけを撮る場合は <see cref="AvatarSnapshot"/> を使う）。</summary>
    public static class CameraRender
    {
        /// <summary>
        /// pose（null なら <see cref="AvatarSnapshot"/> の自動の構図）で撮る。失敗したら null。返した Texture2D は呼び出し側が破棄する。
        /// avatarOnly が false のときはシーン全体を撮る（pose が必要）。
        /// </summary>
        public static Texture2D Render(GameObject avatarRoot, CameraPose? pose, int width, int height, bool avatarOnly, bool transparent)
        {
            if (avatarRoot == null) return null;
            if (avatarOnly || !pose.HasValue)
            {
                var options = new AvatarSnapshotOptions { Width = width, Height = height, Transparent = transparent, Margin = 1.2f };
                if (pose.HasValue)
                {
                    options.UseCameraPose = true;
                    options.CameraPosition = pose.Value.Position;
                    options.CameraRotation = pose.Value.Rotation;
                    options.FieldOfView = pose.Value.FieldOfView;
                }
                return AvatarSnapshot.Capture(avatarRoot, options);
            }
            return RenderScene(pose.Value, width, height, transparent);
        }

        private static Texture2D RenderScene(CameraPose pose, int width, int height, bool transparent)
        {
            GameObject go = null;
            RenderTexture rt = null;
            var previous = RenderTexture.active;
            try
            {
                go = new GameObject("DenAni Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
                var cam = go.AddComponent<UnityEngine.Camera>();
                cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = transparent ? new Color(0f, 0f, 0f, 0f) : new Color(0.2f, 0.2f, 0.2f, 1f);
                cam.allowHDR = false;
                cam.allowMSAA = false;
                cam.fieldOfView = pose.FieldOfView;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 1000f;
                go.transform.SetPositionAndRotation(pose.Position, pose.Rotation);
                rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(false);
                return tex;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DenAni] Camera capture failed: " + e.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>テクスチャを PNG として保存する（フォルダは作る）。成功したら true。texture は破棄しない。</summary>
        public static bool SavePng(Texture2D texture, string path)
        {
            if (texture == null || string.IsNullOrEmpty(path)) return false;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DenAni] Failed to save PNG: " + e.Message);
                return false;
            }
        }

        /// <summary>ファイル名に使えない文字を "_" にする。</summary>
        public static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "capture";
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }
    }

    /// <summary>静止画（今のフレーム）の保存（P3-REC-01 の入口。IM5 のサムネイルと同じ <see cref="AvatarSnapshot"/> を使う）。</summary>
    public static class CameraStill
    {
        /// <summary>
        /// 今のフレームの画像を PNG で保存する。カメラのキーがあればそのフレームのカメラで、無ければアバターに合わせた構図で撮る。
        /// 成功したら true（path に保存先）。
        /// </summary>
        public static bool Save(EditSession session, out string path)
        {
            path = null;
            var root = session?.Avatar?.Root;
            if (root == null) return false;
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            CameraPose? pose = null;
            var rig = session.Document.GetExtension<CameraRigExtension>();
            if (rig != null && rig.TryEvaluate(time, out var p)) pose = p;
            var tex = CameraRender.Render(root, pose, CameraCaptureSettings.Width, CameraCaptureSettings.Height,
                CameraCaptureSettings.AvatarOnly, CameraCaptureSettings.Transparent);
            if (tex == null) return false;
            try
            {
                string name = CameraRender.SafeName(session.TargetClip != null ? session.TargetClip.name : root.name);
                int frame = session.Viewport.Time.CurrentFrame;
                path = CameraCaptureSettings.Folder + "/" + name + "_f" + frame.ToString("D4") + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                bool ok = CameraRender.SavePng(tex, path);
                if (ok)
                {
                    AssetDatabase.Refresh();
                    var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
                    if (obj != null) EditorGUIUtility.PingObject(obj);
                }
                return ok;
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }
    }
}
