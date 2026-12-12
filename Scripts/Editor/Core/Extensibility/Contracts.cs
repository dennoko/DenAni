using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Extensibility
{
    // ---- 書き出し ----

    /// <summary>書き出しの 1 ファイル分の計画。</summary>
    public sealed class ExportTarget
    {
        public ExportTarget(string role, string suffix, IEnumerable<ChannelId> channels, bool includeEvents, bool includeObjectReferences)
        {
            Role = role ?? string.Empty;
            Suffix = suffix ?? string.Empty;
            Channels = channels != null ? new List<ChannelId>(channels) : new List<ChannelId>();
            IncludeEvents = includeEvents;
            IncludeObjectReferences = includeObjectReferences;
        }

        /// <summary>用途（"action"、"fx"、"gesture"）。</summary>
        public string Role { get; }
        /// <summary>ファイル名の接尾辞（"_Action" など）。</summary>
        public string Suffix { get; }
        /// <summary>このファイルに含める float チャンネル（決定的な順序）。</summary>
        public IReadOnlyList<ChannelId> Channels { get; }
        /// <summary>アニメーションイベントを含めるか。</summary>
        public bool IncludeEvents { get; }
        /// <summary>ObjectReference カーブを含めるか。</summary>
        public bool IncludeObjectReferences { get; }

        public override string ToString() => $"ExportTarget({Role}{Suffix}, {Channels.Count} channels)";
    }

    /// <summary>書き出しの設定。</summary>
    public sealed class ExportOptions
    {
        /// <summary>プロファイルに合わないチャンネルを除外して続行するか（false なら検査でエラーにする）。</summary>
        public bool ExcludeForeign { get; set; }
        /// <summary>アバターの情報（Missing パスや Humanoid ボーンの検査に使う。無ければその検査をしない）。</summary>
        public AvatarContext Avatar { get; set; }
        public string ActionSuffix { get; set; } = "_Action";
        public string FxSuffix { get; set; } = "_FX";
        public string GestureSuffix { get; set; } = "_Gesture";
    }

    /// <summary>
    /// 書き出しのプロファイル（拡張ポイント）。入力は ClipDocument ではなく CompiledClip（Export モード）なので、
    /// 検査の対象と書き出される内容が必ず一致する。書き込みは ExportService が CompiledClipApplier で行う。
    /// </summary>
    public interface IExportProfile
    {
        /// <summary>"vrc.action"、"vrc.fx"、"vrc.gesture"、"vrc.split" など。</summary>
        string Id { get; }
        /// <summary>表示名のローカライズキー。</summary>
        string DisplayNameKey { get; }
        /// <summary>出力ファイルと含めるチャンネル。</summary>
        IEnumerable<ExportTarget> Plan(CompiledClip clip, ExportOptions options);
        /// <summary>実際に書き出す内容を検査する。</summary>
        IEnumerable<ValidationIssue> Validate(CompiledClip clip, ExportOptions options);
    }

    // ---- アバターとクリップの候補 ----

    /// <summary>
    /// アバターのルートの解決（拡張ポイント。P1-SES-02）。Priority の大きいものから試す。
    /// 既定（Animator を持つ最も近い祖先）は Core にあり、VRC モジュールが VRCAvatarDescriptor を優先する実装を足す。
    /// </summary>
    public interface IAvatarRootResolver
    {
        int Priority { get; }
        /// <summary>candidate（選択中のオブジェクトなど）からアバターのルートを求める。</summary>
        bool TryResolve(GameObject candidate, out GameObject root);
        /// <summary>シーン上のアバターの候補を列挙する（候補の一覧表示用）。</summary>
        IEnumerable<GameObject> EnumerateCandidates();
    }

    /// <summary>クリップの候補。</summary>
    public sealed class ClipSource
    {
        public ClipSource(AnimationClip clip, string label, string layerName = null)
        {
            Clip = clip;
            Label = label ?? (clip != null ? clip.name : string.Empty);
            LayerName = layerName ?? string.Empty;
        }

        public AnimationClip Clip { get; }
        /// <summary>表示名。</summary>
        public string Label { get; }
        /// <summary>レイヤー名（Playable Layers の "FX" など。無ければ空）。</summary>
        public string LayerName { get; }
    }

    /// <summary>アバターからクリップの候補を列挙する（拡張ポイント。P1-SES-03、P1-VRC-06）。</summary>
    public interface IClipSourceProvider
    {
        int Priority { get; }
        IEnumerable<ClipSource> GetClips(GameObject avatarRoot);
    }

    /// <summary>Play Mode プレビューの前後処理（拡張ポイント。P2 の PlayPreview が呼ぶ）。</summary>
    public interface IPlayPreviewHook
    {
        /// <summary>Play Mode プレビューを始める直前。</summary>
        void OnPlayPreviewStart(GameObject avatarRoot);
        /// <summary>Play Mode プレビューを終えた直後。</summary>
        void OnPlayPreviewStop(GameObject avatarRoot);
    }

    // ---- アバターに付随するサービス（姿勢変換器、RigDescriptor など） ----

    /// <summary>
    /// AvatarContext に付随するネイティブ資源を持つサービス（姿勢変換器、プロキシ骨格、RigDescriptor など）。
    /// シリアライズしない。SessionLifecycleController のポリシーに従って破棄・再構築される。
    /// WP4 以降で、IHumanoidPoseConverter や RigDescriptor を包む実装を足す。
    /// </summary>
    public interface IAvatarService : IDisposable
    {
    }

    /// <summary>
    /// IAvatarService を作るファクトリ（拡張ポイント）。セッションの開始時と再開時に、
    /// [DenAniExtension] 付きの実装が Order の順に呼ばれる。
    /// </summary>
    public interface IAvatarServiceFactory
    {
        /// <summary>作るサービスの型（AvatarContext.GetService&lt;T&gt; のキー）。</summary>
        Type ServiceType { get; }
        /// <summary>このアバターで作れるか（例: Humanoid でなければ変換器は作らない）。</summary>
        bool IsSupported(AvatarContext avatar);
        /// <summary>サービスを作る。失敗したら例外を投げてよい（ログに出して続行する）。</summary>
        IAvatarService Create(AvatarContext avatar);
    }
}
