using System;
using Dennokoworks.DenAni.Editor.Core.Settings;

namespace Dennokoworks.DenAni.Editor.Core.Persistence
{
    /// <summary>保存の状態（ツールバーの表示。P1-BAK-07）。</summary>
    public enum SaveStatus
    {
        /// <summary>保存済み。</summary>
        Saved = 0,
        /// <summary>未保存（自動保存が OFF）。</summary>
        Unsaved = 1,
        /// <summary>自動保存の待機中。</summary>
        Waiting = 2,
        /// <summary>保存に失敗して自動保存を一時停止している。</summary>
        Paused = 3,
    }

    /// <summary>自動保存の判定に使う状態。</summary>
    public readonly struct AutoSaveInputs
    {
        public AutoSaveInputs(bool enabled, bool sessionActive, bool isDirty, bool hasPending, bool hasInteraction)
        {
            Enabled = enabled;
            SessionActive = sessionActive;
            IsDirty = isDirty;
            HasPending = hasPending;
            HasInteraction = hasInteraction;
        }

        /// <summary>自動保存が ON か。</summary>
        public bool Enabled { get; }
        /// <summary>セッションが Active か（中断中は保存しない）。</summary>
        public bool SessionActive { get; }
        /// <summary>未保存の変更があるか。</summary>
        public bool IsDirty { get; }
        /// <summary>仮ポーズ（Pending）があるか。</summary>
        public bool HasPending { get; }
        /// <summary>ドラッグ中（Interaction）か。</summary>
        public bool HasInteraction { get; }
    }

    /// <summary>
    /// 自動上書き保存の判定（P1-BAK-06）。コマンドが確定するたびに <see cref="NotifyCommitted"/> を呼ぶと待機を始め、
    /// 待機時間が過ぎた後の最初の Tick で、ドラッグ中でも仮ポーズがある状態でもなければ保存する（true を返す）。
    /// 保存に失敗したら <see cref="NotifySaveFailed"/> で一時停止する（P1-BAK-12）。
    /// </summary>
    public sealed class AutoSaveScheduler
    {
        private readonly ITimeSource m_Time;
        private double m_Deadline = double.PositiveInfinity;
        private bool m_Paused;

        public AutoSaveScheduler(ITimeSource time = null) { m_Time = time ?? EditorTimeSource.Instance; }

        /// <summary>待機時間（null なら設定値。0.5〜30 秒）。</summary>
        public float? DelayOverride { get; set; }
        public double Delay => Math.Max(DenAniProjectSettings.MinAutoSaveDelay,
            Math.Min(DenAniProjectSettings.MaxAutoSaveDelay, DelayOverride ?? DenAniProjectSettings.instance.AutoSaveDelaySeconds));

        /// <summary>保存待ちか。</summary>
        public bool IsWaiting => !double.IsPositiveInfinity(m_Deadline);
        /// <summary>保存の失敗で一時停止しているか。</summary>
        public bool IsPaused => m_Paused;
        /// <summary>保存が実行された回数（定期スナップショットの判定に使う）。</summary>
        public int SaveCount { get; private set; }

        /// <summary>コマンドが確定した（実行、Undo、Redo）。待機をやり直す。</summary>
        public void NotifyCommitted() => m_Deadline = m_Time.Now + Delay;

        /// <summary>保存した（手動、自動とも）。待機を解除する。</summary>
        public void NotifySaved()
        {
            m_Deadline = double.PositiveInfinity;
            SaveCount++;
        }

        /// <summary>保存に失敗した。自動保存を一時停止する。</summary>
        public void NotifySaveFailed()
        {
            m_Paused = true;
            m_Deadline = double.PositiveInfinity;
        }

        /// <summary>一時停止を解除する（ユーザーの操作、または手動保存の成功）。</summary>
        public void Unpause() => m_Paused = false;

        /// <summary>待機を解除する。</summary>
        public void Cancel() => m_Deadline = double.PositiveInfinity;

        /// <summary>
        /// 今保存すべきか。待機時間が過ぎ、条件を満たせば true（呼び出し側が保存して NotifySaved / NotifySaveFailed を呼ぶ）。
        /// 条件を満たさなければ待機を続け、満たした最初の Tick で保存する。
        /// </summary>
        public bool ShouldSave(in AutoSaveInputs inputs)
        {
            if (!IsWaiting) return false;
            if (!inputs.Enabled || m_Paused) return false;
            if (!inputs.IsDirty)
            {
                m_Deadline = double.PositiveInfinity;
                return false;
            }
            if (m_Time.Now < m_Deadline) return false;
            if (!inputs.SessionActive || inputs.HasPending || inputs.HasInteraction) return false;
            return true;
        }

        /// <summary>
        /// 期限に関係なく、確定すべき保存があるか（中断・終了のポリシーの「自動保存の確定」）。
        /// 待機中で、自動保存が ON で、仮ポーズもドラッグも無ければ true。
        /// </summary>
        public bool ShouldCommitNow(in AutoSaveInputs inputs)
        {
            if (!IsWaiting || !inputs.Enabled || m_Paused || !inputs.IsDirty) return false;
            return !inputs.HasPending && !inputs.HasInteraction;
        }

        /// <summary>表示用の状態。</summary>
        public SaveStatus GetStatus(bool enabled, bool isDirty)
        {
            if (m_Paused && isDirty) return SaveStatus.Paused;
            if (!isDirty) return SaveStatus.Saved;
            if (enabled && IsWaiting) return SaveStatus.Waiting;
            return SaveStatus.Unsaved;
        }
    }

    /// <summary>
    /// セッション中の定期スナップショットの判定（P1-BAK-02）。未保存の変更があるか、自動保存で上書きが起きている間、
    /// 一定間隔（既定 10 分）ごとにバックアップする。
    /// </summary>
    public sealed class SnapshotTimer
    {
        private readonly ITimeSource m_Time;
        private double m_Last;
        private bool m_Started;
        private int m_SaveCountAtLast;

        public SnapshotTimer(ITimeSource time = null) { m_Time = time ?? EditorTimeSource.Instance; }

        /// <summary>間隔（分。null なら設定値）。</summary>
        public float? IntervalMinutesOverride { get; set; }
        private double IntervalSeconds => Math.Max(1.0, (IntervalMinutesOverride ?? DenAniProjectSettings.instance.SnapshotIntervalMinutes) * 60.0);

        /// <summary>計測を始める（セッションの開始・再開）。</summary>
        public void Start(int saveCount = 0)
        {
            m_Last = m_Time.Now;
            m_SaveCountAtLast = saveCount;
            m_Started = true;
        }

        /// <summary>止める。</summary>
        public void Stop() => m_Started = false;

        /// <summary>
        /// スナップショットを取るべきなら true を返し、次の間隔の計測を始める。
        /// isDirty: 未保存の変更がある。saveCount: 自動保存を含む保存の回数（前回から増えていれば上書きが起きている）。
        /// </summary>
        public bool Tick(bool isDirty, int saveCount)
        {
            if (!m_Started) return false;
            if (m_Time.Now - m_Last < IntervalSeconds) return false;
            bool changed = isDirty || saveCount != m_SaveCountAtLast;
            m_Last = m_Time.Now;
            m_SaveCountAtLast = saveCount;
            return changed;
        }
    }
}
