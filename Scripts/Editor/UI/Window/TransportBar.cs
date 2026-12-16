using System;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// トランスポート（P1-UI-05。UI_UX_PLAN.md §4.4、§4.7）。
    /// 先頭・前のキー・前のフレーム・再生/停止・次のフレーム・次のキー・末尾・中間へ、ループ、フレームの入力欄。
    /// キー登録は 1 つの主ボタン（未登録の変更があればアクセント色と件数）＋ ▼（全身キー、選択トラックにキー、未登録の変更を破棄）。
    /// 作業モードはツールバーに出すので、ここには置かない。
    /// </summary>
    public sealed class TransportBar : Toolbar
    {
        /// <summary>キー登録の主ボタンの名前（テスト用）。</summary>
        public const string KeyButtonName = "transport-key";
        /// <summary>長さの入力欄の名前（テスト用）。</summary>
        public const string LengthFieldName = "transport-length";

        private static readonly Color s_KeyAccent = UiColors.WithAlpha(UiColors.Accent, 0.9f);

        private readonly PanelContext m_Context;
        private readonly ToolbarButton m_Play;
        private readonly ToolbarToggle m_Loop;
        private readonly IntegerField m_Frame;
        private readonly IntegerField m_Length;
        private readonly ToolbarButton m_Key;
        private readonly ToolbarMenu m_KeyMenu;
        private bool m_ShowingPlay = true;

        public TransportBar(PanelContext context)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            name = "denani-transport";
            Add(UiIcons.ToolbarButton(UiIcons.FirstFrame, "|◀", UiText.Get("ui.transport.first.tooltip"), () => SetFrame(0)));
            Add(UiIcons.ToolbarButton(UiIcons.PreviousKey, "◀◆", UiText.Get("ui.transport.prevKey.tooltip"), () => TimelineCommands.JumpToKey(m_Context, -1)));
            Add(new ToolbarButton(() => TimelineCommands.StepFrame(m_Context, -1)) { text = "◀", tooltip = UiText.Get("ui.transport.prevFrame.tooltip") });
            m_Play = new ToolbarButton(TogglePlay) { tooltip = UiText.Get("ui.transport.play.tooltip") };
            UiIcons.SetIcon(m_Play, UiIcons.Play, "▶");
            m_Play.style.minWidth = 28;
            Add(m_Play);
            Add(new ToolbarButton(() => TimelineCommands.StepFrame(m_Context, 1)) { text = "▶", tooltip = UiText.Get("ui.transport.nextFrame.tooltip") });
            Add(UiIcons.ToolbarButton(UiIcons.NextKey, "◆▶", UiText.Get("ui.transport.nextKey.tooltip"), () => TimelineCommands.JumpToKey(m_Context, 1)));
            Add(UiIcons.ToolbarButton(UiIcons.LastFrame, "▶|", UiText.Get("ui.transport.last.tooltip"),
                () => SetFrame(m_Context.Document != null ? m_Context.Document.LengthFrames : 0)));
            Add(new ToolbarButton(() => TimelineCommands.JumpToMiddle(m_Context)) { text = "◆/◆", tooltip = UiText.Get("ui.transport.middle.tooltip") });
            m_Loop = new ToolbarToggle { text = UiText.Get("ui.transport.loop"), tooltip = UiText.Get("ui.transport.loop.tooltip") };
            m_Loop.RegisterValueChangedCallback(e => m_Context.Session?.Viewport.Time.SetLoop(e.newValue));
            Add(m_Loop);
            m_Frame = new IntegerField { isDelayed = true, tooltip = UiText.Get("ui.transport.frame.tooltip") };
            m_Frame.style.width = 56;
            m_Frame.RegisterValueChangedCallback(e => SetFrame(e.newValue));
            Add(m_Frame);
            Add(UnitLabel("/"));
            m_Length = new IntegerField { name = LengthFieldName, isDelayed = true, tooltip = UiText.Get("ui.transport.length.tooltip") };
            m_Length.style.width = 56;
            m_Length.RegisterValueChangedCallback(e => SetLength(e.newValue));
            Add(m_Length);
            Add(UnitLabel("f"));
            Add(new ToolbarSpacer { flex = true });

            m_Key = new ToolbarButton(() => TimelineCommands.Key(m_Context)) { name = KeyButtonName, tooltip = UiText.Get("ui.transport.key.tooltip") };
            m_Key.style.unityFontStyleAndWeight = FontStyle.Bold;
            m_Key.style.minWidth = 84;
            Add(m_Key);
            m_KeyMenu = new ToolbarMenu { tooltip = UiText.Get("ui.transport.keyMenu.tooltip") };
            m_KeyMenu.menu.AppendAction(UiText.Get("ui.transport.keyFullBody"), _ => TimelineCommands.Key(m_Context, KeyScope.FullBody));
            m_KeyMenu.menu.AppendAction(UiText.Get("ui.transport.keySelection"), _ => TimelineCommands.Key(m_Context, KeyScope.Selection),
                _ => HasSelection() ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            m_KeyMenu.menu.AppendSeparator();
            m_KeyMenu.menu.AppendAction(UiText.Get("ui.transport.copyFrame"), _ => KeyEditCommands.CopyFrame(m_Context, m_Context.CurrentFrame));
            m_KeyMenu.menu.AppendAction(UiText.Get("ui.transport.pasteFrame"), _ => KeyEditCommands.PasteAtPlayhead(m_Context),
                _ => m_Context.Clipboard.Data != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            m_KeyMenu.menu.AppendSeparator();
            m_KeyMenu.menu.AppendAction(UiText.Get("ui.transport.discardPending"), _ => TimelineCommands.DiscardPending(m_Context),
                _ => m_Context.Session != null && m_Context.Session.Overrides.HasPending ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            Add(m_KeyMenu);

            context.Changed += c =>
            {
                if ((c & (PanelChange.Time | PanelChange.Document | PanelChange.Overrides | PanelChange.Selection)) != 0) UpdateState();
            };
            UpdateState();
        }

        /// <summary>キー登録のボタン（テスト用）。</summary>
        public Button KeyButton => m_Key;

        private bool HasSelection()
        {
            var sel = m_Context.Session?.Viewport.Selection;
            return sel != null && (sel.Tracks.Count > 0 || sel.BonePaths.Count > 0 || sel.ActiveHumanBone >= 0);
        }

        private void SetFrame(int frame)
        {
            m_Context.Session?.Viewport.Time.SetFrame(Mathf.Max(0, frame));
        }

        private static Label UnitLabel(string text)
        {
            var label = new Label(text);
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            return label;
        }

        /// <summary>アニメーションの長さ（フレーム）を変える。範囲外にキーがあれば、削除してよいか尋ねる（やめたら元の値に戻す）。</summary>
        public void SetLength(int frames)
        {
            var session = m_Context.Session;
            if (session == null) return;
            var result = SetClipLengthOperation.Build(session.Document, frames);
            var prompt = m_Context.Runtime?.Prompt;
            if (result.NeedsConfirmation && prompt != null && prompt.Confirm(SetClipLengthOperation.LabelKey, result.ConfirmationKey, result.ConfirmationArgs))
                result = SetClipLengthOperation.Build(session.Document, frames, confirmed: true, trimKeys: true);
            if (!result.NeedsConfirmation) m_Context.Run(result);
            UpdateState();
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
            if (!has)
            {
                m_Key.text = UiText.Get("ui.transport.key");
                return;
            }
            var time = session.Viewport.Time;
            bool showPlay = !time.IsPlaying;
            if (showPlay != m_ShowingPlay)
            {
                m_ShowingPlay = showPlay;
                UiIcons.SetIcon(m_Play, showPlay ? UiIcons.Play : UiIcons.Pause, showPlay ? "▶" : "■");
            }
            m_Loop.SetValueWithoutNotify(time.Loop);
            m_Frame.SetValueWithoutNotify(time.CurrentFrame);
            m_Length.SetValueWithoutNotify(session.Document.LengthFrames);

            int pending = BoneStateQuery.For(session).PendingChannelCount;
            if (pending > 0)
            {
                m_Key.text = UiText.Format("ui.transport.keyWithCount", pending);
                m_Key.style.backgroundColor = s_KeyAccent;
                m_Key.style.color = Color.white;
            }
            else
            {
                m_Key.text = UiText.Get("ui.transport.key");
                m_Key.style.backgroundColor = new StyleColor(StyleKeyword.Null);
                m_Key.style.color = new StyleColor(StyleKeyword.Null);
            }
        }
    }
}
