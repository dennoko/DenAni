using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>履歴に積んだ結果。</summary>
    public enum HistoryPushResult
    {
        /// <summary>新しい項目として積んだ。</summary>
        Pushed,
        /// <summary>直前の項目にまとめた。</summary>
        Merged,
    }

    /// <summary>
    /// 独自の Undo 履歴。項目はコマンドで、Cursor は「適用済みの項目の数」。
    /// <list type="bullet">
    /// <item>上限: 件数（既定 200）とメモリの見積もり（既定 128 MB）。超えたら古いものから捨てる（最新の 1 件は残す）</item>
    /// <item>マージ: 直前の項目の TryMerge が true なら 1 件にまとめる。ただし保存位置の直後ではまとめない（Dirty 判定が壊れるため）</item>
    /// <item>Dirty: 保存した時点の Cursor（SavedIndex）と現在の Cursor が違えば Dirty。保存した状態に戻れなくなったら常に Dirty</item>
    /// </list>
    /// 変更できるのは CommandBus だけ（変更メソッドは internal）。ドメインリロードをまたいで保持できる。
    /// </summary>
    [Serializable]
    public sealed class History
    {
        public const int DefaultMaxCount = 200;
        public const long DefaultMaxBytes = 128L * 1024 * 1024;
        /// <summary>保存した状態に戻れないことを表す SavedIndex。</summary>
        public const int Unreachable = -1;

        [SerializeReference] private List<IDocumentCommand> m_Commands = new List<IDocumentCommand>();
        [SerializeField] private List<long> m_Bytes = new List<long>();
        [SerializeField] private int m_Cursor;
        [SerializeField] private int m_SavedIndex;
        [SerializeField] private int m_MaxCount = DefaultMaxCount;
        [SerializeField] private long m_MaxBytes = DefaultMaxBytes;

        public History() { }

        public History(int maxCount, long maxBytes)
        {
            m_MaxCount = Math.Max(1, maxCount);
            m_MaxBytes = Math.Max(1, maxBytes);
        }

        /// <summary>履歴の状態（項目、Cursor、保存位置）が変わったとき。</summary>
        public event Action Changed;

        public int Count => Commands.Count;
        /// <summary>適用済みの項目の数（0..Count）。</summary>
        public int Cursor => m_Cursor;
        public bool CanUndo => m_Cursor > 0;
        public bool CanRedo => m_Cursor < Commands.Count;
        /// <summary>保存した時点の Cursor。戻れなければ <see cref="Unreachable"/>。</summary>
        public int SavedIndex => m_SavedIndex;
        /// <summary>
        /// 保存した状態と違うか。保存位置と Cursor の間が、ドキュメントを変えないコマンド（<see cref="IViewOnlyCommand"/>）だけなら Dirty にしない。
        /// </summary>
        public bool IsDirty
        {
            get
            {
                if (m_SavedIndex == m_Cursor) return false;
                if (m_SavedIndex == Unreachable) return true;
                var cmds = Commands;
                int lo = Math.Min(m_SavedIndex, m_Cursor);
                int hi = Math.Max(m_SavedIndex, m_Cursor);
                if (lo < 0 || hi > cmds.Count) return true;
                for (int i = lo; i < hi; i++)
                    if (!(cmds[i] is IViewOnlyCommand)) return true;
                return false;
            }
        }
        public IReadOnlyList<IDocumentCommand> Commands => CommandList;

        private List<IDocumentCommand> CommandList => m_Commands ?? (m_Commands = new List<IDocumentCommand>());

        /// <summary>件数の上限（1 以上）。小さくすると古いものから捨てる。</summary>
        public int MaxCount
        {
            get => m_MaxCount;
            set
            {
                m_MaxCount = Math.Max(1, value);
                if (Trim()) RaiseChanged();
            }
        }

        /// <summary>メモリの見積もりの上限（バイト）。小さくすると古いものから捨てる。</summary>
        public long MaxBytes
        {
            get => m_MaxBytes;
            set
            {
                m_MaxBytes = Math.Max(1, value);
                if (Trim()) RaiseChanged();
            }
        }

        /// <summary>全項目のメモリの見積もりの合計。</summary>
        public long TotalEstimatedBytes
        {
            get
            {
                long sum = 0;
                foreach (var b in BytesList) sum += b;
                return sum;
            }
        }

        private List<long> BytesList
        {
            get
            {
                if (m_Bytes == null) m_Bytes = new List<long>();
                // シリアライズの不整合に備えて長さを合わせる
                var cmds = Commands;
                while (m_Bytes.Count < cmds.Count) m_Bytes.Add(cmds[m_Bytes.Count]?.EstimatedBytes ?? 0);
                if (m_Bytes.Count > cmds.Count) m_Bytes.RemoveRange(cmds.Count, m_Bytes.Count - cmds.Count);
                return m_Bytes;
            }
        }

        /// <summary>次に Undo する項目（無ければ null）。</summary>
        public IDocumentCommand PeekUndo() => m_Cursor > 0 ? Commands[m_Cursor - 1] : null;

        /// <summary>次に Redo する項目（無ければ null）。</summary>
        public IDocumentCommand PeekRedo() => m_Cursor < Commands.Count ? Commands[m_Cursor] : null;

        /// <summary>現在の状態を保存した状態として記録する。</summary>
        public void MarkSaved()
        {
            if (m_SavedIndex == m_Cursor) return;
            m_SavedIndex = m_Cursor;
            RaiseChanged();
        }

        /// <summary>保存した状態に戻れないことを記録する（新規クリップ、外部での変更など）。</summary>
        public void MarkSavedStateUnreachable()
        {
            if (m_SavedIndex == Unreachable) return;
            m_SavedIndex = Unreachable;
            RaiseChanged();
        }

        /// <summary>すべての項目を捨てる。現在の状態を保存済みとみなすかを指定する。</summary>
        public void Clear(bool currentStateIsSaved = true)
        {
            CommandList.Clear();
            BytesList.Clear();
            m_Cursor = 0;
            m_SavedIndex = currentStateIsSaved ? 0 : Unreachable;
            RaiseChanged();
        }

        // ---- CommandBus 専用 ----

        /// <summary>適用済みのコマンドを積む。Redo の項目は捨てる。</summary>
        internal HistoryPushResult Push(IDocumentCommand command, bool allowMerge)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            var cmds = CommandList;
            var bytes = BytesList;

            // Redo の項目を捨てる
            if (m_Cursor < cmds.Count)
            {
                cmds.RemoveRange(m_Cursor, cmds.Count - m_Cursor);
                bytes.RemoveRange(m_Cursor, bytes.Count - m_Cursor);
                if (m_SavedIndex > m_Cursor) m_SavedIndex = Unreachable;
            }

            var result = HistoryPushResult.Pushed;
            if (allowMerge && m_Cursor > 0 && m_SavedIndex != m_Cursor && cmds[m_Cursor - 1].TryMerge(command))
            {
                bytes[m_Cursor - 1] = cmds[m_Cursor - 1].EstimatedBytes;
                result = HistoryPushResult.Merged;
            }
            else
            {
                cmds.Add(command);
                bytes.Add(command.EstimatedBytes);
                m_Cursor = cmds.Count;
            }

            Trim();
            RaiseChanged();
            return result;
        }

        /// <summary>Cursor を 1 つ戻す（Undo の適用に成功した後）。</summary>
        internal void StepBack()
        {
            if (m_Cursor <= 0) throw new InvalidOperationException("Nothing to undo.");
            m_Cursor--;
            RaiseChanged();
        }

        /// <summary>Cursor を 1 つ進める（Redo の適用に成功した後）。</summary>
        internal void StepForward()
        {
            if (m_Cursor >= Commands.Count) throw new InvalidOperationException("Nothing to redo.");
            m_Cursor++;
            RaiseChanged();
        }

        /// <summary>上限を超えた古い項目を捨てる。捨てたら true。</summary>
        private bool Trim()
        {
            var cmds = CommandList;
            var bytes = BytesList;
            bool changed = false;
            long total = TotalEstimatedBytes;
            while (cmds.Count > 1 && (cmds.Count > m_MaxCount || total > m_MaxBytes))
            {
                if (m_Cursor == 0)
                {
                    // 先頭が Redo の項目なら、Redo の項目をすべて捨てる（途中だけ捨てると再現できない）
                    cmds.Clear();
                    bytes.Clear();
                    if (m_SavedIndex != 0) m_SavedIndex = Unreachable;
                    changed = true;
                    break;
                }
                total -= bytes[0];
                cmds.RemoveAt(0);
                bytes.RemoveAt(0);
                m_Cursor--;
                m_SavedIndex = m_SavedIndex > 0 ? m_SavedIndex - 1 : Unreachable;
                changed = true;
            }
            return changed;
        }

        private void RaiseChanged() => Changed?.Invoke();
    }
}
