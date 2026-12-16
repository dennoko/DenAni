using System;
using System.Collections.Generic;
using System.IO;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>.denpose の 1 つのチャンネルの値。</summary>
    [Serializable]
    public sealed class DenPoseEntry
    {
        /// <summary>チャンネルの安定した文字列（<see cref="ChannelId.ToStableString"/>）。</summary>
        public string c;
        /// <summary>値。</summary>
        public float v;
    }

    /// <summary>
    /// ポーズライブラリのファイル（.denpose。JSON）の中身（IM5）。Humanoid は Muscle と RootT / RootQ、Generic は Transform のパス付きの値、
    /// BlendShape は名前付きの値を持つ。サムネイルは小さな PNG を Base64 で持つ（無くてもよい）。
    /// </summary>
    [Serializable]
    public sealed class DenPoseFile
    {
        public const int CurrentVersion = 1;
        public const string Extension = ".denpose";

        public int version = CurrentVersion;
        public string name = string.Empty;
        public List<string> tags = new List<string>();
        public bool favorite;
        /// <summary>保存したアバターが Humanoid だったか。</summary>
        public bool humanoid;
        /// <summary>保存した部位（<see cref="PoseParts"/>）。</summary>
        public int parts = (int)PoseParts.All;
        /// <summary>保存した日時（ISO 8601）。</summary>
        public string created = string.Empty;
        /// <summary>保存したアバターの名前（参考）。</summary>
        public string sourceAvatar = string.Empty;
        public List<DenPoseEntry> entries = new List<DenPoseEntry>();
        /// <summary>サムネイルの PNG（Base64。空ならサムネイル無し）。</summary>
        public string thumbnailPng = string.Empty;

        public PoseParts Parts => (PoseParts)parts;

        public bool HasThumbnail => !string.IsNullOrEmpty(thumbnailPng);
    }

    /// <summary>ライブラリの 1 件（ファイルのパスと中身）。</summary>
    public sealed class PoseLibraryEntry
    {
        public PoseLibraryEntry(string assetPath, DenPoseFile file)
        {
            AssetPath = assetPath;
            File = file;
        }

        /// <summary>プロジェクトからのパス（"Assets/…/x.denpose"）。</summary>
        public string AssetPath { get; }
        public DenPoseFile File { get; }
        public string DisplayName => string.IsNullOrEmpty(File.name) ? Path.GetFileNameWithoutExtension(AssetPath) : File.name;
    }

    /// <summary>ポーズを適用するときの指定。</summary>
    public sealed class PoseApplyOptions
    {
        /// <summary>適用する部位。</summary>
        public PoseParts Parts = PoseParts.All;
        /// <summary>左右反転して適用するか。</summary>
        public bool Mirror;
    }

    /// <summary>適用の準備の結果: アバターに合わせたチャンネル値と、飛ばしたものの一覧。</summary>
    public sealed class PoseApplyPlan
    {
        /// <summary>適用するチャンネル値（ブレンド前の「ポーズ」そのもの。PoseBlend などにそのまま渡せる）。</summary>
        public ChannelValues Values { get; } = new ChannelValues();
        /// <summary>このアバターに無くて飛ばした対象（パスや BlendShape の名前。重複なし）。</summary>
        public List<string> Missing { get; } = new List<string>();
        /// <summary>飛ばしたチャンネルの数。</summary>
        public int MissingChannelCount { get; internal set; }
        /// <summary>Humanoid のポーズを Humanoid でないアバターに適用しようとして飛ばしたチャンネルの数。</summary>
        public int SkippedHumanoidCount { get; internal set; }
        /// <summary>Generic のボーンを反転できなかったか（反転を求めたがミラーの文脈が作れなかった）。</summary>
        public bool GenericMirrorSkipped { get; internal set; }
    }
}
