using System;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>.denpose に埋め込むサムネイル（PNG の Base64）とテクスチャの変換。</summary>
    public static class PoseThumbnails
    {
        /// <summary>サムネイルを設定する（PNG にして Base64 で持つ）。texture が null なら外す。</summary>
        public static void Set(DenPoseFile file, Texture2D texture)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));
            if (texture == null) { file.thumbnailPng = string.Empty; return; }
            try { file.thumbnailPng = Convert.ToBase64String(texture.EncodeToPNG()); }
            catch (Exception) { file.thumbnailPng = string.Empty; }
        }

        /// <summary>サムネイルのテクスチャを作る（呼び出し側が破棄する）。無い、または壊れていれば null。</summary>
        public static Texture2D CreateTexture(DenPoseFile file)
        {
            if (file == null || !file.HasThumbnail) return null;
            try
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                if (tex.LoadImage(Convert.FromBase64String(file.thumbnailPng))) return tex;
                UnityEngine.Object.DestroyImmediate(tex);
            }
            catch (Exception) { /* 壊れたサムネイルは無いものとする */ }
            return null;
        }
    }
}
