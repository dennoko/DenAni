using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Window
{
    /// <summary>
    /// トラックリストと簡易ドープシート（P1-UI-02、03。UI_UX_PLAN.md §4.5、§4.6）。
    /// 行: 先頭のまとめ行、グループの見出し、トラック。各行の右側にキー（ひし形）を描く。
    /// <list type="bullet">
    /// <item>キーのクリックで選択（Shift で追加）、ドラッグで移動。まとめ行・グループの行で 1 つの列（その時刻のキー全部）だけを
    ///   選んでドラッグしたときは、ポーズの列の移動（<see cref="MovePoseColumnOperation"/>）。それ以外は <see cref="KeyOperations.Move"/></item>
    /// <item>空いたところのクリックでフレームを移動、Delete で選択したキーの削除、← → でフレームを移動</item>
    /// <item>右クリック（ルーラー・行）: ここにフレームを挿入、ここからフレームを削除、ここへキー登録、前後のキーへ、選択範囲を伸縮</item>
    /// <item>ルーラー: キーの間のフレーム数、選んだキーの範囲の両端のハンドル（ドラッグで伸縮）</item>
    /// <item>作業モード: ブロッキングはトラックを畳み、仕上げは開く（切り替えたときに既定に戻す。<see cref="WorkModeViewRules"/>）</item>
    /// <item>キーが 1 つも無いときは中央にガイドを出す</item>
    /// <item>Ctrl + ホイールで拡大縮小、Shift + ホイールで横スクロール</item>
    /// </list>
    /// </summary>
    public sealed class TimelineView : VisualElement
    {
        public const float LabelWidth = 220f;
        public const float RowHeight = 18f;
        public const float RulerHeight = 26f;
        /// <summary>空の状態のガイドの名前（テスト用）。</summary>
        public const string EmptyGuideName = "timeline-empty-guide";
        /// <summary>矩形選択の枠の要素の名前（テスト用）。</summary>
        public const string MarqueeName = "timeline-marquee";
        private readonly PanelContext m_Context;
        private readonly TimelineScale m_Scale;
        private readonly TrackListModel m_Model = new TrackListModel { ShowSummary = true };
        private readonly List<TrackRow> m_Items = new List<TrackRow>();
        private readonly ListView m_List;
        private readonly TimelineRuler m_Ruler;
        private readonly List<TimelineKeyStrip> m_Strips = new List<TimelineKeyStrip>();
        private readonly InlinePrompt m_Prompt;
        private readonly Label m_EmptyGuide;
        private readonly VisualElement m_ListHost;
        private readonly TimelineMarquee m_Marquee;
        private readonly TimelineKeyDrag m_KeyDrag;
        private readonly TimelineLayerBar m_LayerBar;

        public TimelineView(PanelContext context, TimelineScale scale)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            m_Scale = scale ?? throw new ArgumentNullException(nameof(scale));
            m_KeyDrag = new TimelineKeyDrag(context, RepaintStrips);
            focusable = true;
            style.flexGrow = 1;
            style.flexDirection = FlexDirection.Column;

            // 絞り込み
            var filterBar = new Toolbar();
            var search = new ToolbarSearchField { tooltip = UiText.Get("ui.filter.search.tooltip") };
            search.style.width = 160;
            var filter = context.Session?.Viewport.Filter;
            if (filter != null) search.value = filter.SearchText;
            search.RegisterValueChangedCallback(e => { if (filter != null) filter.SearchText = e.newValue; });
            filterBar.Add(search);
            if (filter != null)
            {
                filterBar.Add(FilterToggle("ui.filter.humanoid", filter.ShowHumanoid, v => filter.ShowHumanoid = v));
                filterBar.Add(FilterToggle("ui.filter.generic", filter.ShowGeneric, v => filter.ShowGeneric = v));
                filterBar.Add(FilterToggle("ui.filter.selected", filter.OnlySelected, v => filter.OnlySelected = v));
            }
            m_Model.OnlyKeyed = DenAniUserPrefs.OnlyKeyedTracks;
            filterBar.Add(FilterToggle("ui.filter.keyed", m_Model.OnlyKeyed, v =>
            {
                m_Model.OnlyKeyed = v;
                DenAniUserPrefs.OnlyKeyedTracks = v;
                Refresh();
            }));
            Add(filterBar);

            // レイヤーの切り替え（IM11。レイヤーが無いときは出さない）
            m_LayerBar = new TimelineLayerBar(context);
            Add(m_LayerBar);

            // 数の入力（右クリックのメニューから出す）
            m_Prompt = new InlinePrompt();
            Add(m_Prompt);

            // ルーラー
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.height = RulerHeight;
            var corner = new Label(context.Document != null ? context.Document.Name : string.Empty);
            corner.style.width = LabelWidth;
            corner.style.unityTextAlign = TextAnchor.MiddleLeft;
            corner.style.overflow = Overflow.Hidden;
            header.Add(corner);
            m_Ruler = new TimelineRuler(this);
            m_Ruler.tooltip = UiText.Get("ui.timeline.ruler.tooltip");
            m_Ruler.AddManipulator(new ContextualMenuManipulator(e => PopulateMenu(e, e.localMousePosition.x)));
            header.Add(m_Ruler);
            Add(header);

            var listHost = new VisualElement();
            listHost.style.flexGrow = 1;
            m_List = new ListView(m_Items, RowHeight, MakeRow, BindRow)
            {
                selectionType = SelectionType.None,
            };
            m_List.style.flexGrow = 1;
            listHost.Add(m_List);
            m_EmptyGuide = new Label(UiText.Get("ui.timeline.emptyGuide")) { name = EmptyGuideName, pickingMode = PickingMode.Ignore };
            m_EmptyGuide.style.position = Position.Absolute;
            m_EmptyGuide.style.left = 0;
            m_EmptyGuide.style.right = 0;
            m_EmptyGuide.style.top = 0;
            m_EmptyGuide.style.bottom = 0;
            m_EmptyGuide.style.unityTextAlign = TextAnchor.MiddleCenter;
            m_EmptyGuide.style.whiteSpace = WhiteSpace.Normal;
            m_EmptyGuide.style.opacity = 0.75f;
            m_EmptyGuide.style.fontSize = 13;
            listHost.Add(m_EmptyGuide);
            m_Marquee = new TimelineMarquee(this);
            listHost.Add(m_Marquee);
            m_ListHost = listHost;
            Add(listHost);

            RegisterCallback<KeyDownEvent>(OnKeyDown);
            KeyEditShortcuts.Attach(this, m_Context, RequestDuplicate);
            RegisterCallback<WheelEvent>(OnWheel, TrickleDown.TrickleDown);
            m_Scale.Changed += RepaintStrips;
            if (filter != null) filter.Changed += Refresh;
            context.Changed += OnChanged;
            context.RegisterCleanup(() =>
            {
                m_Scale.Changed -= RepaintStrips;
                if (filter != null) filter.Changed -= Refresh;
            });
            m_Model.SetAllExpanded(WorkModeViewRules.DefaultTracksExpanded(context.WorkMode));
            Refresh();
        }

        public PanelContext Context => m_Context;
        public TimelineScale Scale => m_Scale;
        public TrackListModel Model => m_Model;
        public IReadOnlyList<TrackRow> Items => m_Items;
        /// <summary>数の入力欄（テスト用）。</summary>
        public InlinePrompt Prompt => m_Prompt;
        /// <summary>空の状態のガイドを出しているか。</summary>
        public bool IsEmptyGuideVisible => m_EmptyGuide.style.display != DisplayStyle.None;

        private Toggle FilterToggle(string key, bool value, Action<bool> set)
        {
            var t = new ToolbarToggle { text = UiText.Get(key), value = value, tooltip = UiText.Get(key + ".tooltip") };
            t.RegisterValueChangedCallback(e => set(e.newValue));
            return t;
        }

        private void OnChanged(PanelChange change)
        {
            if ((change & PanelChange.WorkMode) != 0)
            {
                ApplyWorkModeLayout();
                return;
            }
            if ((change & (PanelChange.Document | PanelChange.Selection)) != 0)
            {
                if ((change & PanelChange.Document) != 0 || (m_Context.Session?.Viewport.Filter.OnlySelected ?? false)) Refresh();
                else RepaintStrips();
            }
            else if ((change & PanelChange.Time) != 0) RepaintStrips();
        }

        /// <summary>作業モードの既定の開閉に戻す（ブロッキングは畳む、仕上げは開く）。</summary>
        public void ApplyWorkModeLayout()
        {
            m_Model.SetAllExpanded(WorkModeViewRules.DefaultTracksExpanded(m_Context.WorkMode));
            Refresh();
        }

        /// <summary>行を作り直す。</summary>
        public void Refresh()
        {
            var session = m_Context.Session;
            m_LayerBar.Refresh();
            m_Model.Rebuild(m_Context.EditDocument, session?.Viewport.Filter, session?.Viewport.Selection);
            m_Items.Clear();
            m_Items.AddRange(m_Model.Rows);
            m_List.RefreshItems();
            bool empty = session == null || !StatusHints.HasAnyKey(session);
            m_EmptyGuide.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;
            RepaintStrips();
        }

        /// <summary>レイヤーの切り替えの表示（テスト用）。レイヤーが無いときは非表示。</summary>
        public VisualElement LayerBar => m_LayerBar;

        internal ListView List => m_List;
        internal VisualElement ListHost => m_ListHost;
        internal TimelineMarquee Marquee => m_Marquee;
        internal TimelineKeyDrag KeyDrag => m_KeyDrag;

        private void RepaintStrips()
        {
            m_Ruler.MarkDirtyRepaint();
            m_Ruler.UpdateLabels();
            foreach (var s in m_Strips) s.MarkDirtyRepaint();
        }

        private VisualElement MakeRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.height = RowHeight;
            var label = new Label();
            label.name = "label";
            label.style.width = LabelWidth;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.overflow = Overflow.Hidden;
            label.RegisterCallback<PointerDownEvent>(e => OnLabelPointerDown(label, e));
            row.Add(label);
            var strip = new TimelineKeyStrip(this);
            strip.AddManipulator(new ContextualMenuManipulator(e => PopulateMenu(e, e.localMousePosition.x)));
            row.Add(strip);
            m_Strips.Add(strip);
            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            var row = index >= 0 && index < m_Items.Count ? m_Items[index] : null;
            var label = element.Q<Label>("label");
            var strip = element.Q<TimelineKeyStrip>();
            label.userData = row;
            strip.Row = row;
            if (row == null)
            {
                label.text = string.Empty;
                return;
            }
            string prefix, suffix;
            switch (row.Kind)
            {
                case TrackRowKind.Summary:
                    prefix = "◆ ";
                    suffix = string.Empty;
                    break;
                case TrackRowKind.Group:
                    prefix = row.Expanded ? "▾ " : "▸ ";
                    suffix = $" ({row.Members.Count})";
                    break;
                default:
                    prefix = "    ";
                    suffix = row.Locked ? " [L]" : string.Empty;
                    break;
            }
            label.text = prefix + row.Title + suffix;
            label.style.unityFontStyleAndWeight = row.Kind == TrackRowKind.Track ? FontStyle.Normal : FontStyle.Bold;
            label.style.color = row.Style?.LabelColor is Color c ? new StyleColor(c) : new StyleColor(StyleKeyword.Null);
            label.tooltip = row.Kind == TrackRowKind.Summary ? UiText.Get("ui.timeline.summary.tooltip")
                : row.Kind == TrackRowKind.Group ? UiText.Format("ui.timeline.group.tooltip", row.Title)
                : row.Locked ? Core.Localization.L10n.WithTerms(row.Style?.Tooltip ?? row.Title, Core.Localization.L10n.Current, "keyLock")
                : row.Style?.Tooltip ?? row.Title;
            bool selected = row.Kind != TrackRowKind.Summary && IsRowSelected(row);
            element.style.backgroundColor = selected ? UiColors.TimelineSelectedRow
                : row.Kind == TrackRowKind.Summary ? UiColors.TimelineSummaryRow
                : (index % 2 == 0 ? UiColors.TimelineRow : Color.clear);
            strip.MarkDirtyRepaint();
        }

        private bool IsRowSelected(TrackRow row)
        {
            var sel = m_Context.Session?.Viewport.Selection;
            if (sel == null || row == null) return false;
            foreach (var id in row.Members) if (!sel.IsTrackSelected(id)) return false;
            return row.Members.Count > 0;
        }

        private void OnLabelPointerDown(Label label, PointerDownEvent e)
        {
            if (e.button != 0 || !(label.userData is TrackRow row)) return;
            if (row.Kind == TrackRowKind.Summary)
            {
                e.StopPropagation();
                return;
            }
            if (row.Kind == TrackRowKind.Group && e.localPosition.x < 16f + row.Depth * 10f)
            {
                m_Model.Toggle(row.GroupKey);
                Refresh();
                e.StopPropagation();
                return;
            }
            SelectRow(row, e.shiftKey || e.actionKey);
            e.StopPropagation();
        }

        /// <summary>行のトラックを選択する（additive なら追加・解除）。まとめ行では何もしない。</summary>
        public void SelectRow(TrackRow row, bool additive)
        {
            var sel = m_Context.Session?.Viewport.Selection;
            if (sel == null || row == null || row.Kind == TrackRowKind.Summary) return;
            if (!additive) sel.SetTracks(row.Members);
            else if (IsRowSelected(row)) foreach (var id in row.Members) sel.RemoveTrack(id);
            else foreach (var id in row.Members) sel.AddTrack(id);
            m_List.RefreshItems();
        }

        private void OnKeyDown(KeyDownEvent e)
        {
            var session = m_Context.Session;
            if (session == null) return;
            switch (e.keyCode)
            {
                case KeyCode.Delete:
                case KeyCode.Backspace:
                    DeleteSelectedKeys();
                    e.StopPropagation();
                    break;
                // K は DenAniShortcuts（"DenAni/Window/Key"）が扱う（ここでも扱うと二重に実行される）
                case KeyCode.LeftArrow:
                    TimelineCommands.StepFrame(m_Context, -1);
                    e.StopPropagation();
                    break;
                case KeyCode.RightArrow:
                    TimelineCommands.StepFrame(m_Context, 1);
                    e.StopPropagation();
                    break;
            }
        }

        /// <summary>選択したキーを削除する。</summary>
        public void DeleteSelectedKeys()
        {
            var session = m_Context.Session;
            if (session == null || session.Viewport.Selection.Keys.Count == 0) return;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (m_Context.RunEdit(KeyOperations.Delete(m_Context.EditDocument, keys))) session.Viewport.Selection.ClearKeys();
        }

        private void OnWheel(WheelEvent e)
        {
            if (e.actionKey || e.ctrlKey)
            {
                float x = this.ChangeCoordinatesTo(m_Ruler, e.localMousePosition).x;
                m_Scale.Zoom(e.delta.y > 0 ? 1f / 1.2f : 1.2f, x);
                e.StopPropagation();
            }
            else if (e.shiftKey)
            {
                m_Scale.FirstFrame += (e.delta.y > 0 ? 1f : -1f) * 40f / m_Scale.PixelsPerFrame;
                e.StopPropagation();
            }
        }

        // ---------------- 右クリックのメニュー ----------------

        private int DefaultCount(string titleKey)
        {
            if (titleKey == "ui.keys.duplicate.prompt") return KeyEditCommands.DefaultDuplicateOffset(m_Context);
            if (titleKey == "ui.keys.repeat.prompt") return 2;
            return 5;
        }

        /// <summary>複製のずらし量を尋ねてから複製する（Ctrl+D、メニュー）。</summary>
        public void RequestDuplicate()
        {
            if (KeyEditCommands.SelectedCount(m_Context) == 0) return;
            m_Prompt.ShowInt(UiText.Get("ui.keys.duplicate.prompt"), DefaultCount("ui.keys.duplicate.prompt"), 1,
                v => KeyEditCommands.DuplicateSelected(m_Context, v));
        }

        private void PopulateMenu(ContextualMenuPopulateEvent e, float localX)
        {
            if (m_Context.Session == null) return;
            int frame = m_Scale.XToNearestFrame(localX);
            var items = TimelineMenu.Build(m_Context, frame,
                (titleKey, run) => m_Prompt.ShowInt(UiText.Format(titleKey, frame), DefaultCount(titleKey), 1, run),
                (titleKey, run) => m_Prompt.ShowFloat(UiText.Get(titleKey), 2f, run));
            foreach (var item in items)
            {
                if (item.Separator)
                {
                    e.menu.AppendSeparator();
                    continue;
                }
                var it = item;
                e.menu.AppendAction(it.Label, _ => it.Invoke(), _ => it.Enabled ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
            }
            e.StopPropagation();
        }

        internal void SetFrameFromX(float x)
        {
            var session = m_Context.Session;
            if (session == null) return;
            session.Viewport.Time.SetFrame(m_Scale.XToNearestFrame(x));
        }
    }
}
