using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Lifecycle
{
    /// <summary>
    /// セッションの中断・再開・終了を 1 か所に集約するコントローラ（ARCHITECTURE.md §5.2）。
    /// Unity の各イベントのハンドラ（LifecycleEventHub）は理由を渡して呼ぶだけにする。
    /// <list type="bullet">
    /// <item>Suspend(reason): 理由を集合に積み（入れ子を許す）、その理由のポリシーを実行する</item>
    /// <item>Resume(reason): 集合から外し、空になったら再開する（付随サービスとプレビューを作り直す）</item>
    /// <item>Close(reason): 終了のポリシー（確認、自動保存の確定、ジャーナル）を実行し、すべての資源を破棄する</item>
    /// </list>
    /// 状態（Phase と理由の集合）は <see cref="ILifecycleState"/>（EditSession）に置き、ドメインリロードをまたいで保つ。
    /// 資源の操作で例外が出ても、ログに出して続行する（NFR-REL-01）。
    /// </summary>
    public sealed class SessionLifecycleController
    {
        private readonly ISessionRuntime m_Runtime;
        private readonly ILifecycleState m_State;

        public SessionLifecycleController(ISessionRuntime runtime, ILifecycleState state)
        {
            m_Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            m_State = state ?? throw new ArgumentNullException(nameof(state));
        }

        /// <summary>状態が変わったとき。</summary>
        public event Action<SessionPhase> PhaseChanged;
        /// <summary>中断したとき（理由）。</summary>
        public event Action<SuspendReason> Suspended;
        /// <summary>理由が 1 つ解消したとき（理由、再開したか）。</summary>
        public event Action<SuspendReason, bool> Resumed;
        /// <summary>終了したとき。</summary>
        public event Action<CloseReason> Closed;

        public SessionPhase Phase => m_State.Phase;
        public bool IsActive => m_State.Phase == SessionPhase.Active;
        public bool IsSuspended => m_State.Phase == SessionPhase.Suspended;
        public bool IsClosed => m_State.Phase == SessionPhase.Closed;
        /// <summary>現在の中断の理由。</summary>
        public IReadOnlyList<SuspendReason> SuspendReasons => m_State.SuspendReasons;
        public bool IsSuspendedFor(SuspendReason reason) => m_State.SuspendReasons.Contains(reason);

        /// <summary>
        /// セッションを開始する（Building → Active）。付随サービスを作り、プレビューを始める。
        /// 開始の時点で中断の理由が積まれていれば（Play Mode 中など）、Suspended のままにする。
        /// </summary>
        public void Start()
        {
            if (m_State.Phase != SessionPhase.Idle) throw new InvalidOperationException($"Cannot start a session in phase {m_State.Phase}.");
            if (m_State.SuspendReasons.Count > 0)
            {
                SetPhase(SessionPhase.Suspended);
                return;
            }
            try
            {
                m_Runtime.BuildAvatarServices();
                m_Runtime.StartPreview();
            }
            catch
            {
                Safe(m_Runtime.ReleaseAll);
                SetPhase(SessionPhase.Closed);
                throw;
            }
            SetPhase(SessionPhase.Active);
        }

        /// <summary>
        /// 中断する。理由を集合に積み、その理由のポリシーを実行する。既に同じ理由で中断していれば false
        /// （ポリシーは再度実行する。各処理は冪等）。開始前・終了後は何もしない（false）。
        /// </summary>
        public bool Suspend(SuspendReason reason)
        {
            if (m_State.Phase == SessionPhase.Idle || m_State.Phase == SessionPhase.Closed) return false;
            bool added = !m_State.SuspendReasons.Contains(reason);
            if (added) m_State.SuspendReasons.Add(reason);
            ApplySuspendPolicy(LifecyclePolicyTable.Get(reason));
            SetPhase(SessionPhase.Suspended);
            if (added) Raise(() => Suspended?.Invoke(reason));
            return added;
        }

        /// <summary>
        /// 理由を集合から外す。集合が空になったら再開する（アバターが失われていれば AvatarLost で終了する）。
        /// その理由で中断していなければ false。
        /// </summary>
        public bool Resume(SuspendReason reason)
        {
            if (m_State.Phase == SessionPhase.Closed) return false;
            if (!m_State.SuspendReasons.Remove(reason)) return false;
            bool resumed = false;
            if (m_State.SuspendReasons.Count == 0 && m_State.Phase == SessionPhase.Suspended)
            {
                if (!m_Runtime.IsAvatarAlive)
                {
                    Close(CloseReason.AvatarLost);
                    Raise(() => Resumed?.Invoke(reason, false));
                    return true;
                }
                Safe(m_Runtime.BuildAvatarServices);
                Safe(m_Runtime.StartPreview);
                SetPhase(SessionPhase.Active);
                resumed = true;
            }
            Raise(() => Resumed?.Invoke(reason, resumed));
            return true;
        }

        /// <summary>
        /// 終了する。ユーザーがキャンセルしたとき、または保存に失敗したときは false を返し、セッションを続ける。
        /// </summary>
        public bool Close(CloseReason reason)
        {
            if (m_State.Phase == SessionPhase.Closed) return true;
            var policy = LifecyclePolicyTable.Get(reason);
            if (policy.ConfirmUnsaved && m_Runtime.IsDirty)
            {
                var choice = m_Runtime.ConfirmUnsaved();
                if (choice == UnsavedChangesChoice.Cancel) return false;
                if (choice == UnsavedChangesChoice.Save)
                {
                    bool saved;
                    try { saved = m_Runtime.Save(); }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                        saved = false;
                    }
                    if (!saved) return false;
                }
            }
            if (policy.CommitAutoSave) Safe(m_Runtime.CommitAutoSave);
            if (policy.KeepJournal) Safe(m_Runtime.WriteJournal);
            else Safe(m_Runtime.DeleteJournal);
            Safe(m_Runtime.ReleaseAll);
            m_State.SuspendReasons.Clear();
            SetPhase(SessionPhase.Closed);
            Raise(() => Closed?.Invoke(reason));
            return true;
        }

        private void ApplySuspendPolicy(SuspendPolicy policy)
        {
            // 自動保存とジャーナルは、資源を破棄する前に行う
            if (policy.CommitAutoSave) Safe(m_Runtime.CommitAutoSave);
            if (policy.WriteJournal) Safe(m_Runtime.WriteJournal);
            if (policy.StopAnimationMode) Safe(() => m_Runtime.StopAnimationMode(policy.OwnDriverOnly));
            if (policy.DisposePreview) Safe(m_Runtime.DisposePreview);
            if (policy.DisposeAvatarServices) Safe(m_Runtime.DisposeAvatarServices);
        }

        private void SetPhase(SessionPhase phase)
        {
            if (m_State.Phase == phase) return;
            m_State.Phase = phase;
            Raise(() => PhaseChanged?.Invoke(phase));
        }

        private static void Safe(Action action)
        {
            try { action(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static void Raise(Action action)
        {
            try { action(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
