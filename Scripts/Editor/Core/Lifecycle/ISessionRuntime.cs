using System.Collections.Generic;

namespace Dennokoworks.DenAni.Editor.Core.Lifecycle
{
    /// <summary>未保存の変更があるときの選択（P1-SES-15）。</summary>
    public enum UnsavedChangesChoice
    {
        Save = 0,
        Discard = 1,
        Cancel = 2,
    }

    /// <summary>
    /// ライフサイクルのポリシーが操作する、セッションの資源の窓口。実装は SessionRuntime。
    /// テストでは呼び出しを記録する偽の実装に差し替える。どのメソッドも冪等であること。
    /// </summary>
    public interface ISessionRuntime
    {
        /// <summary>アバターが存在するか（再開の前に確かめる）。</summary>
        bool IsAvatarAlive { get; }
        /// <summary>未保存の変更があるか。</summary>
        bool IsDirty { get; }

        /// <summary>保存待ちの自動保存を確定する（自動保存が有効で、条件を満たすときだけ保存する）。</summary>
        void CommitAutoSave();
        /// <summary>復旧ジャーナルを書く（未保存の変更も仮ポーズも無ければ削除する）。</summary>
        void WriteJournal();
        /// <summary>復旧ジャーナルを削除する。</summary>
        void DeleteJournal();
        /// <summary>AnimationMode を止めてアバターを元に戻す。</summary>
        void StopAnimationMode(bool ownDriverOnly);
        /// <summary>プレイアブルグラフとプレビュー用クリップを破棄する。</summary>
        void DisposePreview();
        /// <summary>姿勢変換器などの付随サービスを破棄する。</summary>
        void DisposeAvatarServices();
        /// <summary>付随サービスを作る（既にあれば何もしない）。</summary>
        void BuildAvatarServices();
        /// <summary>プレビューを始める（グラフが無ければ作り、AnimationMode を始め、現在のフレームをサンプリングする）。</summary>
        void StartPreview();
        /// <summary>未保存の変更をどうするかをユーザーに尋ねる。</summary>
        UnsavedChangesChoice ConfirmUnsaved();
        /// <summary>上書き保存する。成功したら true。</summary>
        bool Save();
        /// <summary>すべての資源を破棄する（終了）。</summary>
        void ReleaseAll();
    }

    /// <summary>ライフサイクルの状態の保存先（EditSession が実装し、ドメインリロードをまたいで保つ）。</summary>
    public interface ILifecycleState
    {
        SessionPhase Phase { get; set; }
        /// <summary>現在の中断の理由。</summary>
        List<SuspendReason> SuspendReasons { get; }
    }

    /// <summary>ILifecycleState の単純な実装（テスト用）。</summary>
    public sealed class LifecycleState : ILifecycleState
    {
        public SessionPhase Phase { get; set; }
        public List<SuspendReason> SuspendReasons { get; } = new List<SuspendReason>();
    }
}
