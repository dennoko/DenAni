using System;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// トランスポート（P1-UI-05 の最小版）: 先頭・前・再生/停止・次・末尾、ループ、フレームの入力欄、
    /// 選択トラックへのキー、仮ポーズのキー化と破棄。
    /// </summary>
    public sealed class TransportBar : Toolbar
    {
        private readonly PanelContext m_Context;
        private readonly ToolbarButton m_Play;
        private readonly ToolbarToggle m_Loop;
        private readonly IntegerField m_Frame;
        private readonly Label m_Length;
        private readonly ToolbarButton m_KeyPending;
        private readonly ToolbarButton m_DiscardPending;

        public TransportBar(PanelContext context)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            Add(new ToolbarButton(() => SetFrame(0)) { text = "|<" });
            Add(new ToolbarButton(() => TimelineCommands.StepFrame(m_Context, -1)) { text = "<" });
            m_Play = new ToolbarButton(TogglePlay);
            m_Play.style.minWidth = 48;
            Add(m_Play);
            Add(new ToolbarButton(() => TimelineCommands.StepFrame(m_Context, 1)) { text = ">" });
            Add(new ToolbarButton(() => SetFrame(m_Context.Document != null ? m_Context.Document.LengthFrames : 0)) { text = ">|" });
            m_Loop = new ToolbarToggle { text = UiText.Get("ui.transport.loop") };
            m_Loop.RegisterValueChangedCallback(e => m_Context.Session?.Viewport.Time.SetLoop(e.newValue));
            Add(m_Loop);
            m_Frame = new IntegerField { isDelayed = true };
            m_Frame.style.width = 60;
            m_Frame.RegisterValueChangedCallback(e => SetFrame(e.newValue));
            Add(m_Frame);
            m_Length = new Label();
            m_Length.style.unityTextAlign = TextAnchor.MiddleLeft;
            Add(m_Length);
            Add(new ToolbarSpacer { flex = true });
            Add(new ToolbarButton(() => TimelineCommands.KeySelectedTracks(m_Context))
            {
                text = UiText.Get("ui.transport.key"),
                tooltip = UiText.Get("ui.transport.key.tooltip"),
            });
            m_KeyPending = new ToolbarButton(() => TimelineCommands.KeyPending(m_Context)) { text = UiText.Get("ui.transport.keyPending") };
            Add(m_KeyPending);
            m_DiscardPending = new ToolbarButton(() => m_Context.Session?.Overrides.ClearPending()) { text = UiText.Get("ui.transport.discardPending") };
            Add(m_DiscardPending);
            context.Changed += c =>
            {
                if ((c & (PanelChange.Time | PanelChange.Document | PanelChange.Overrides)) != 0) UpdateState();
            };
            UpdateState();
        }

        private void SetFrame(int frame)
        {
            m_Context.Session?.Viewport.Time.SetFrame(Mathf.Max(0, frame));
        }

        private void TogglePlay()
        {
            var time = m_Context.Session?.Viewport.Time;
            if (time == null) return;
            time.SetPlaying(!time.IsPlaying);
        }

        /// <summary>表示を状態に合わせる。</summary>
        public void UpdateState()
        {
            var session = m_Context.Session;
            bool has = session != null;
            SetEnabled(has);
            if (!has) return;
            var time = session.Viewport.Time;
            m_Play.text = UiText.Get(time.IsPlaying ? "ui.transport.stop" : "ui.transport.play");
            m_Loop.SetValueWithoutNotify(time.Loop);
            m_Frame.SetValueWithoutNotify(time.CurrentFrame);
            m_Length.text = UiText.Format("ui.transport.length", session.Document.LengthFrames);
            m_KeyPending.SetEnabled(!session.Overrides.IsEmpty);
            m_DiscardPending.SetEnabled(session.Overrides.HasPending);
        }
    }
}
