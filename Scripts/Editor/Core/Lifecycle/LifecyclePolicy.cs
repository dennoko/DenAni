using System;
using System.Collections.Generic;

namespace Dennokoworks.DenAni.Editor.Core.Lifecycle
{
    /// <summary>中断の理由（入れ子にできる）。</summary>
    public enum SuspendReason
    {
        /// <summary>アセンブリリロード（スクリプトの再コンパイル）。</summary>
        AssemblyReload = 0,
        /// <summary>Play Mode に入る。</summary>
        PlayMode = 1,
        /// <summary>P2 の Play Mode プレビュー。</summary>
        PlayPreview = 2,
        /// <summary>シーンの保存（プレビュー値をシーンに書かないため）。</summary>
        SceneSave = 3,
        /// <summary>Prefab の操作（Apply / Revert など）。</summary>
        PrefabOperation = 4,
        /// <summary>ほかのツールが AnimationMode に入った（NFR-REL-03）。</summary>
        ExternalAnimationMode = 5,
    }

    /// <summary>終了の理由。</summary>
    public enum CloseReason
    {
        /// <summary>ユーザーが閉じた。</summary>
        User = 0,
        /// <summary>別のアバターやクリップへ切り替える。</summary>
        SwitchTarget = 1,
        /// <summary>アバターが失われた（削除、無効化、シーンの切替）。</summary>
        AvatarLost = 2,
        /// <summary>エディタの終了。</summary>
        EditorQuit = 3,
    }

    /// <summary>セッションの状態（ARCHITECTURE.md §5.1 の Active / Suspended と、その前後）。</summary>
    public enum SessionPhase
    {
        /// <summary>まだ開始していない（Building）。</summary>
        Idle = 0,
        Active = 1,
        Suspended = 2,
        Closed = 3,
    }

    /// <summary>中断の理由ごとの処理（ポリシー表の 1 行）。</summary>
    public readonly struct SuspendPolicy
    {
        public SuspendPolicy(bool commitAutoSave, bool writeJournal, bool stopAnimationMode, bool ownDriverOnly,
            bool disposePreview, bool disposeAvatarServices, string resumeTrigger)
        {
            CommitAutoSave = commitAutoSave;
            WriteJournal = writeJournal;
            StopAnimationMode = stopAnimationMode;
            OwnDriverOnly = ownDriverOnly;
            DisposePreview = disposePreview;
            DisposeAvatarServices = disposeAvatarServices;
            ResumeTrigger = resumeTrigger;
        }

        /// <summary>保存待ちの自動保存を確定する。</summary>
        public bool CommitAutoSave { get; }
        /// <summary>復旧ジャーナルを書く。</summary>
        public bool WriteJournal { get; }
        /// <summary>AnimationMode を止める（アバターを元に戻す）。</summary>
        public bool StopAnimationMode { get; }
        /// <summary>自分のドライバだけを止める（ほかのツールの AnimationMode には触れない）。</summary>
        public bool OwnDriverOnly { get; }
        /// <summary>プレイアブルグラフとプレビュー用クリップを破棄する。</summary>
        public bool DisposePreview { get; }
        /// <summary>姿勢変換器・プロキシなどの付随サービスを破棄する。</summary>
        public bool DisposeAvatarServices { get; }
        /// <summary>再開のきっかけ（説明）。</summary>
        public string ResumeTrigger { get; }
    }

    /// <summary>終了の理由ごとの処理。</summary>
    public readonly struct ClosePolicy
    {
        public ClosePolicy(bool confirmUnsaved, bool commitAutoSave, bool keepJournal)
        {
            ConfirmUnsaved = confirmUnsaved;
            CommitAutoSave = commitAutoSave;
            KeepJournal = keepJournal;
        }

        /// <summary>未保存なら「保存 / 破棄 / キャンセル」を確認する。</summary>
        public bool ConfirmUnsaved { get; }
        /// <summary>保存待ちの自動保存を確定する。</summary>
        public bool CommitAutoSave { get; }
        /// <summary>復旧ジャーナルを残す（false なら削除する）。</summary>
        public bool KeepJournal { get; }
    }

    /// <summary>
    /// ライフサイクルのポリシー表（ARCHITECTURE.md §5.2）。理由ごとの処理を宣言的に定義する。
    /// 資源は終了時には常にすべて破棄する。
    /// </summary>
    public static class LifecyclePolicyTable
    {
        private static readonly Dictionary<SuspendReason, SuspendPolicy> s_Suspend = new Dictionary<SuspendReason, SuspendPolicy>
        {
            //                                         autosave journal  stopAM ownOnly disposePv disposeSvc trigger
            [SuspendReason.AssemblyReload] = new SuspendPolicy(true, true, true, true, true, true, "afterAssemblyReload"),
            [SuspendReason.PlayMode] = new SuspendPolicy(true, true, true, true, true, true, "EnteredEditMode"),
            [SuspendReason.PlayPreview] = new SuspendPolicy(true, true, true, true, true, true, "EnteredEditMode"),
            [SuspendReason.SceneSave] = new SuspendPolicy(false, false, true, true, false, false, "sceneSaved"),
            [SuspendReason.PrefabOperation] = new SuspendPolicy(false, false, true, true, false, false, "PrefabOperationCompleted"),
            [SuspendReason.ExternalAnimationMode] = new SuspendPolicy(true, true, true, true, false, false, "UserResume"),
        };

        private static readonly Dictionary<CloseReason, ClosePolicy> s_Close = new Dictionary<CloseReason, ClosePolicy>
        {
            [CloseReason.User] = new ClosePolicy(true, false, false),
            [CloseReason.SwitchTarget] = new ClosePolicy(true, false, false),
            [CloseReason.AvatarLost] = new ClosePolicy(false, false, true),
            [CloseReason.EditorQuit] = new ClosePolicy(false, true, true),
        };

        /// <summary>中断の理由のポリシー。</summary>
        public static SuspendPolicy Get(SuspendReason reason)
        {
            if (!s_Suspend.TryGetValue(reason, out var p)) throw new ArgumentOutOfRangeException(nameof(reason));
            return p;
        }

        /// <summary>終了の理由のポリシー。</summary>
        public static ClosePolicy Get(CloseReason reason)
        {
            if (!s_Close.TryGetValue(reason, out var p)) throw new ArgumentOutOfRangeException(nameof(reason));
            return p;
        }
    }
}
