using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>撮影の指定（<see cref="AvatarSnapshot.Capture"/>）。</summary>
    public sealed class AvatarSnapshotOptions
    {
        /// <summary>画像の幅（ピクセル）。</summary>
        public int Width = 128;
        /// <summary>画像の高さ（ピクセル）。</summary>
        public int Height = 128;
        /// <summary>背景を透過にするか（false なら <see cref="Background"/> で塗る）。</summary>
        public bool Transparent = true;
        public Color Background = new Color(0.2f, 0.2f, 0.2f, 1f);
        /// <summary>アバターの正面からの水平の回転（度）。0 = 正面、90 = アバターの右側から。</summary>
        public float YawDegrees;
        /// <summary>見切れないための余白（1 = ぴったり、1.1 = 10% の余白）。</summary>
        public float Margin = 1.15f;
        /// <summary>カメラの垂直の画角（度）。</summary>
        public float FieldOfView = 30f;
        /// <summary>撮影に使う一時のレイヤー（撮影の間だけアバターを移す。0〜31）。</summary>
        public int TemporaryLayer = 31;
        /// <summary>true なら、アバターに合わせた自動の構図の代わりに <see cref="CameraPosition"/> / <see cref="CameraRotation"/> / <see cref="FieldOfView"/> で撮る（IM12 のカメラ）。</summary>
        public bool UseCameraPose;
        public Vector3 CameraPosition;
        public Quaternion CameraRotation = Quaternion.identity;
    }

    /// <summary>
    /// アバターの今の見た目を、背景透過の小さな画像として撮る（IM5 のポーズのサムネイル。IM12 の静止画の保存でも使える）。
    /// Scene の他のオブジェクトが写らないよう、撮影の間だけアバターを一時のレイヤーに移して、そのレイヤーだけを撮る
    /// （撮影のあとで元のレイヤーに戻す）。失敗しても例外を投げず null を返す（呼び出し側は保存を続けられる）。
    /// </summary>
    public static class AvatarSnapshot
    {
        /// <summary>
        /// root（アバターのルート）を撮る。レンダーパイプラインや環境で撮れなければ null。
        /// 返した <see cref="Texture2D"/> は呼び出し側が <see cref="UnityEngine.Object.DestroyImmediate(UnityEngine.Object)"/> で破棄する。
        /// </summary>
        public static Texture2D Capture(GameObject root, AvatarSnapshotOptions options = null)
        {
            options = options ?? new AvatarSnapshotOptions();
            if (root == null || options.Width < 1 || options.Height < 1) return null;
            var layers = new List<KeyValuePair<GameObject, int>>();
            GameObject cameraObject = null;
            RenderTexture rt = null;
            var previousActive = RenderTexture.active;
            try
            {
                if (!TryGetBounds(root, out Bounds bounds)) return null;
                int layer = Mathf.Clamp(options.TemporaryLayer, 0, 31);
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    layers.Add(new KeyValuePair<GameObject, int>(t.gameObject, t.gameObject.layer));
                    t.gameObject.layer = layer;
                }

                cameraObject = new GameObject("DenAni Snapshot Camera") { hideFlags = HideFlags.HideAndDontSave };
                var cam = cameraObject.AddComponent<Camera>();
                cam.enabled = false;
                cam.cullingMask = 1 << layer;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = options.Transparent ? new Color(0f, 0f, 0f, 0f) : options.Background;
                cam.allowHDR = false;
                cam.allowMSAA = false;
                cam.fieldOfView = Mathf.Clamp(options.FieldOfView, 5f, 90f);
                cam.nearClipPlane = 0.01f;

                float half = Mathf.Max(bounds.size.y, bounds.size.x, bounds.size.z) * 0.5f * Mathf.Max(1f, options.Margin);
                float aspect = options.Width / (float)options.Height;
                float vFit = half / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float hFit = (half / Mathf.Max(0.1f, aspect)) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float distance = Mathf.Max(vFit, hFit) + bounds.extents.z;
                var forward = Quaternion.AngleAxis(options.YawDegrees, Vector3.up) * root.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
                forward.Normalize();
                cam.farClipPlane = distance + bounds.size.magnitude * 2f + 1f;
                cameraObject.transform.position = bounds.center + forward * distance;
                cameraObject.transform.rotation = Quaternion.LookRotation(-forward, Vector3.up);
                if (options.UseCameraPose)
                {
                    cameraObject.transform.SetPositionAndRotation(options.CameraPosition, options.CameraRotation);
                    cam.farClipPlane = Vector3.Distance(options.CameraPosition, bounds.center) + bounds.size.magnitude * 2f + 1f;
                }

                rt = RenderTexture.GetTemporary(options.Width, options.Height, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(options.Width, options.Height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, options.Width, options.Height), 0, 0);
                tex.Apply(false);
                return tex;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DenAni] Snapshot failed: " + e.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (cameraObject != null) UnityEngine.Object.DestroyImmediate(cameraObject);
                foreach (var kv in layers) if (kv.Key != null) kv.Key.layer = kv.Value;
            }
        }

        /// <summary>アバターの描画物をすべて含む範囲（描画物が無ければ false）。</summary>
        public static bool TryGetBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any && bounds.size.sqrMagnitude > 1e-8f;
        }
    }
}
