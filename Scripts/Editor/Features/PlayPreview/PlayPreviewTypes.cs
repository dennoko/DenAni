using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.PlayPreview
{
    /// <summary>Play Mode プレビューの状態（P2-PLAY-01）。</summary>
    public enum PlayPreviewState
    {
        /// <summary>何もしていない。</summary>
        Idle = 0,
        /// <summary>セッションを中断して Play Mode に入るところ。</summary>
        EnteringPlayMode = 1,
        /// <summary>Play Mode に入り、開始フレームの姿勢で PhysBone を落ち着かせている。</summary>
        WarmingUp = 2,
        /// <summary>再生中（スクラブ中も含む）。</summary>
        Playing = 3,
        /// <summary>Play Mode を出て、セッションを再開するところ。</summary>
        Stopping = 4,
    }

    /// <summary>Play Mode プレビューの設定（UI のプレビューパネルで編集）。</summary>
    [Serializable]
    public sealed class PlayPreviewSettings
    {
        /// <summary>開始前に開始フレームの姿勢を保つフレーム数（PhysBone を落ち着かせる）。</summary>
        public int WarmupFrames = 30;
        public bool Loop = true;
        /// <summary>再生の範囲（フレーム）。RangeEnd が負なら終端まで。</summary>
        public int RangeStart;
        public int RangeEnd = -1;
        /// <summary>再生速度の倍率。</summary>
        public float Speed = 1f;

        public PlayPreviewSettings Clone() => (PlayPreviewSettings)MemberwiseClone();
    }

    /// <summary>Play Mode プレビューの対象（ドメインリロードを越えて保持する）。</summary>
    [Serializable]
    public sealed class PlayPreviewRequest
    {
        /// <summary>アバターのルートの GlobalObjectId。</summary>
        public string AvatarGlobalId = string.Empty;
        /// <summary>アバターのルートの階層のパス（GlobalObjectId で見つからないときの予備）。</summary>
        public string AvatarHierarchyPath = string.Empty;
        public string AvatarScenePath = string.Empty;
        /// <summary>再生するクリップ（メモリ上の HideAndDontSave のクリップ）のインスタンス ID。</summary>
        public int ClipInstanceId;
        public float FrameRate = 60f;
        public int LengthFrames;

        public float LengthSeconds => FrameRate > 0f ? LengthFrames / FrameRate : 0f;
    }

    /// <summary>永続化する状態（SessionState。Play Mode に入るときのドメインリロードを越える）。</summary>
    [Serializable]
    public sealed class PlayPreviewPersistedState
    {
        public PlayPreviewState State;
        public PlayPreviewSettings Settings = new PlayPreviewSettings();
        public PlayPreviewRequest Request = new PlayPreviewRequest();
        public float CurrentTime;
        public string LastError = string.Empty;
    }

    /// <summary>Play Mode プレビューの状態の保存先。</summary>
    public interface IPlayPreviewStateStore
    {
        PlayPreviewPersistedState Load();
        void Save(PlayPreviewPersistedState state);
        void Clear();
    }

    /// <summary>メモリ上の保存先（テスト用）。</summary>
    public sealed class MemoryPlayPreviewStateStore : IPlayPreviewStateStore
    {
        private string m_Json;

        public PlayPreviewPersistedState Load() => string.IsNullOrEmpty(m_Json) ? null : JsonUtility.FromJson<PlayPreviewPersistedState>(m_Json);
        public void Save(PlayPreviewPersistedState state) => m_Json = state != null ? JsonUtility.ToJson(state) : null;
        public void Clear() => m_Json = null;
    }

    /// <summary>SessionState（エディタを閉じるまで残る）への保存。</summary>
    public sealed class SessionStatePlayPreviewStateStore : IPlayPreviewStateStore
    {
        public const string Key = "Dennokoworks.DenAni.PlayPreview.State";

        public PlayPreviewPersistedState Load()
        {
            var json = SessionState.GetString(Key, string.Empty);
            if (string.IsNullOrEmpty(json)) return null;
            try { return JsonUtility.FromJson<PlayPreviewPersistedState>(json); }
            catch (Exception) { return null; }
        }

        public void Save(PlayPreviewPersistedState state)
        {
            if (state == null) Clear();
            else SessionState.SetString(Key, JsonUtility.ToJson(state));
        }

        public void Clear() => SessionState.EraseString(Key);
    }

    /// <summary>Play Mode でクリップを再生するもの。</summary>
    public interface IPlayPreviewPlayer : IDisposable
    {
        /// <summary>時刻 time（秒）の姿勢にする。</summary>
        void Sample(float time);
    }

    /// <summary>コントローラーがエディタとやりとりするための環境（テストでは偽物に差し替える）。</summary>
    public interface IPlayPreviewEnvironment
    {
        bool IsPlaying { get; }
        void EnterPlayMode();
        void ExitPlayMode();
        /// <summary>編集セッションを中断する（SuspendReason.PlayPreview）。</summary>
        void SuspendSession();
        /// <summary>編集セッションを再開する。</summary>
        void ResumeSession();
        /// <summary>前後処理の拡張（IPlayPreviewHook）。</summary>
        IReadOnlyList<IPlayPreviewHook> Hooks { get; }
        /// <summary>要求のアバターのルート（見つからなければ null）。</summary>
        GameObject ResolveAvatarRoot(PlayPreviewRequest request);
        /// <summary>Play Mode でクリップを再生するものを作る（作れなければ null）。</summary>
        IPlayPreviewPlayer CreatePlayer(PlayPreviewRequest request);
        /// <summary>要求のために作った資源（クリップ）を破棄する。</summary>
        void ReleaseRequest(PlayPreviewRequest request);
    }
}
