using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;

namespace Dennokoworks.DenAni.Model.Commands
{
    /// <summary>ドキュメントの変更の起点。</summary>
    public enum DocumentChangeOrigin
    {
        /// <summary>新しいコマンドの実行（履歴に積んだ）。</summary>
        Execute,
        /// <summary>新しいコマンドの実行（直前の履歴にまとめた）。</summary>
        ExecuteMerged,
        Undo,
        Redo,
    }

    /// <summary>DocumentChanged の引数。</summary>
    public sealed class DocumentChangedEventArgs : EventArgs
    {
        public DocumentChangedEventArgs(ChangeSet changes, DocumentChangeOrigin origin, IDocumentCommand command, ViewHint hint, long revision)
        {
            Changes = changes;
            Origin = origin;
            Command = command;
            Hint = hint;
            Revision = revision;
        }

        /// <summary>変わった内容。</summary>
        public ChangeSet Changes { get; }
        public DocumentChangeOrigin Origin { get; }
        /// <summary>実行・取り消し・やり直しをしたコマンド。</summary>
        public IDocumentCommand Command { get; }
        /// <summary>UI へのヒント（Execute/Redo は AfterApply、Undo は AfterRevert。null 可）。</summary>
        public ViewHint Hint { get; }
        /// <summary>変更後のドキュメントの世代番号。</summary>
        public long Revision { get; }
    }

    /// <summary>
    /// コマンドの実行、Undo、Redo の唯一の窓口。変更のたびに <see cref="DocumentChanged"/> を発行する。
    /// コマンドの適用中に例外が起きたら、ドキュメントを元に戻して例外を投げ直す（履歴は変えない）。
    /// DocumentChanged の処理中に、さらにコマンドを実行することはできない（InvalidOperationException）。
    /// </summary>
    public sealed class CommandBus
    {
        private readonly ClipDocument m_Document;
        private bool m_Busy;
        private ViewportState m_Viewport;
        private bool m_Recording;
        private int m_Pushes;

        public CommandBus(ClipDocument document, History history)
        {
            m_Document = document ?? throw new ArgumentNullException(nameof(document));
            History = history ?? throw new ArgumentNullException(nameof(history));
        }

        public IReadOnlyClipDocument Document => m_Document;
        public History History { get; }

        /// <summary>
        /// <see cref="IViewOnlyCommand"/> が変えるビューの状態（EditSession が設定する）。null ならビューだけのコマンドは何もしない。
        /// </summary>
        public ViewportState Viewport
        {
            get => m_Viewport;
            set
            {
                m_Viewport = value;
                if (value != null) value.Overrides.Recorder = RecordPending;
            }
        }

        /// <summary>ドキュメントが変わったとき（実行、Undo、Redo）。</summary>
        public event Action<DocumentChangedEventArgs> DocumentChanged;

        /// <summary>コマンドの処理中か。</summary>
        public bool IsBusy => m_Busy;

        public bool CanUndo => History.CanUndo;
        public bool CanRedo => History.CanRedo;
        public bool IsDirty => History.IsDirty;

        /// <summary>
        /// コマンドを実行して履歴に積む。何も変わらなかったら履歴に積まず false を返す。
        /// allowMerge が true なら、直前の項目へのマージを試みる。
        /// </summary>
        public bool Execute(IDocumentCommand command, bool allowMerge = true)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            var view = command as IViewOnlyCommand;
            bool viewChanged = false;
            var changes = Run(ctx => command.Apply(ctx), view != null ? () => viewChanged = view.ApplyView(Viewport) : (Action)null);
            if (changes.IsEmpty && !viewChanged) return false;
            var result = History.Push(command, allowMerge);
            m_Pushes++;
            if (!changes.IsEmpty)
                Raise(changes, result == HistoryPushResult.Merged ? DocumentChangeOrigin.ExecuteMerged : DocumentChangeOrigin.Execute, command, command.AfterApply);
            return true;
        }

        /// <summary>1 つ取り消す。取り消せなければ false。</summary>
        public bool Undo()
        {
            var command = History.PeekUndo();
            if (command == null) return false;
            var view = command as IViewOnlyCommand;
            var pending = (command as DocumentCommandBase)?.PendingChange;
            var changes = Run(ctx => command.Revert(ctx), () =>
            {
                view?.RevertView(Viewport);
                pending?.Apply(Viewport, true);
            });
            History.StepBack();
            if (!changes.IsEmpty || view == null) Raise(changes, DocumentChangeOrigin.Undo, command, command.AfterRevert);
            return true;
        }

        /// <summary>1 つやり直す。やり直せなければ false。</summary>
        public bool Redo()
        {
            var command = History.PeekRedo();
            if (command == null) return false;
            var view = command as IViewOnlyCommand;
            var pending = (command as DocumentCommandBase)?.PendingChange;
            var changes = Run(ctx => command.Apply(ctx), () =>
            {
                view?.ApplyView(Viewport);
                pending?.Apply(Viewport, false);
            });
            History.StepForward();
            if (!changes.IsEmpty || view == null) Raise(changes, DocumentChangeOrigin.Redo, command, command.AfterApply);
            return true;
        }

        /// <summary>
        /// この後、戻り値を Dispose するまでの仮ポーズの変化を Undo できるようにする。
        /// その間にコマンドを実行していれば、そのコマンドの Undo / Redo で仮ポーズも戻る。実行していなければ
        /// <see cref="EditPendingCommand"/> を積む。入れ子にした場合は外側だけが記録する。
        /// frame は仮ポーズを作っていたフレーム（省略すると今のフレーム）。
        /// </summary>
        public IDisposable RecordPending(string labelKey = null, int? frame = null)
        {
            if (m_Recording || m_Busy || Viewport == null) return NoRecording.Instance;
            m_Recording = true;
            return new Recording(this, labelKey, frame ?? Viewport.Time.CurrentFrame);
        }

        private sealed class Recording : IDisposable
        {
            private CommandBus m_Bus;
            private readonly string m_LabelKey;
            private readonly int m_Frame;
            private readonly int m_Pushes;
            private readonly ChannelValues m_Before;
            private readonly List<JointPin> m_PinsBefore;

            public Recording(CommandBus bus, string labelKey, int frame)
            {
                m_Bus = bus;
                m_LabelKey = labelKey;
                m_Frame = frame;
                m_Pushes = bus.m_Pushes;
                m_Before = new ChannelValues(bus.Viewport.Overrides.Pending);
                m_PinsBefore = new List<JointPin>(bus.Viewport.Pins.All);
            }

            public void Dispose()
            {
                var bus = m_Bus;
                if (bus == null) return;
                m_Bus = null;
                bus.m_Recording = false;
                var delta = PendingDelta.Between(m_Before, bus.Viewport.Overrides.Pending, m_Frame, m_PinsBefore, bus.Viewport.Pins);
                if (delta == null) return;
                if (bus.m_Pushes != m_Pushes && bus.History.PeekUndo() is DocumentCommandBase command) command.AttachPending(delta);
                else bus.History.Push(new EditPendingCommand(delta, m_LabelKey), false);
            }
        }

        private sealed class NoRecording : IDisposable
        {
            public static readonly NoRecording Instance = new NoRecording();
            public void Dispose() { }
        }

        /// <summary>履歴の任意の位置（Cursor）へ移る（P1-UNDO-06）。移動した項目の数を返す。</summary>
        public int MoveTo(int cursor)
        {
            if (cursor < 0 || cursor > History.Count) throw new ArgumentOutOfRangeException(nameof(cursor));
            int steps = 0;
            while (History.Cursor > cursor && Undo()) steps++;
            while (History.Cursor < cursor && Redo()) steps++;
            return steps;
        }

        /// <summary>現在の状態を保存済みとして記録する（保存は Undo の対象外。P1-UNDO-07）。</summary>
        public void MarkSaved() => History.MarkSaved();

        private ChangeSet Run(Action<IDocumentMutationContext> action, Action viewAction = null)
        {
            if (m_Busy) throw new InvalidOperationException("CommandBus is busy. Commands cannot be executed re-entrantly (e.g. from DocumentChanged handlers).");
            m_Busy = true;
            var ctx = new DocumentMutationContext(m_Document);
            try
            {
                action(ctx);
                // ビューの変更も処理中（IsBusy）として行う（時刻の変更などから再入しないように）
                viewAction?.Invoke();
                ctx.Commit();
                return ctx.Changes;
            }
            catch
            {
                ctx.Rollback();
                throw;
            }
            finally
            {
                m_Busy = false;
            }
        }

        private void Raise(ChangeSet changes, DocumentChangeOrigin origin, IDocumentCommand command, ViewHint hint)
        {
            var handler = DocumentChanged;
            if (handler == null) return;
            var args = new DocumentChangedEventArgs(changes, origin, command, hint, m_Document.Revision);
            m_Busy = true;
            try
            {
                // 購読者の 1 つが例外を出しても、ほかの購読者には通知する
                foreach (Action<DocumentChangedEventArgs> h in handler.GetInvocationList())
                {
                    try { h(args); }
                    catch (Exception e) { UnityEngine.Debug.LogException(e); }
                }
            }
            finally
            {
                m_Busy = false;
            }
        }
    }
}
