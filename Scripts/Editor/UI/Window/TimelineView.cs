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
    /// <summary>タイムラインの横方向の目盛り（ドープシートとカーブビューで共有）。</summary>
    public sealed class TimelineScale
    {
        public const float MinPixelsPerFrame = 1f;
        public const float MaxPixelsPerFrame = 60f;

        private float m_PixelsPerFrame = 8f;
        private float m_FirstFrame;

        public float LeftPadding { get; set; } = 6f;

        public float PixelsPerFrame
        {
            get => m_PixelsPerFrame;
            set
            {
                float v = Mathf.Clamp(value, MinPixelsPerFrame, MaxPixelsPerFrame);
                if (Mathf.Approximately(v, m_PixelsPerFrame)) return;
                m_PixelsPerFrame = v;
                Changed?.Invoke();
            }
        }

        /// <summary>左端のフレーム（負にはしない）。</summary>
        public float FirstFrame
        {
            get => m_FirstFrame;
            set
            {
                float v = Mathf.Max(0f, value);
                if (Mathf.Approximately(v, m_FirstFrame)) return;
                m_FirstFrame = v;
                Changed?.Invoke();
            }
        }

        public event Action Changed;

        public float FrameToX(float frame) => LeftPadding + (frame - m_FirstFrame) * m_PixelsPerFrame;
        public float XToFrame(float x) => (x - LeftPadding) / m_PixelsPerFrame + m_FirstFrame;
        public int XToNearestFrame(float x) => Mathf.Max(0, Mathf.RoundToInt(XToFrame(x)));

        /// <summary>pivotX を中心に拡大・縮小する。</summary>
        public void Zoom(float factor, float pivotX)
        {
            float pivotFrame = XToFrame(pivotX);
            float ppf = Mathf.Clamp(m_PixelsPerFrame * factor, MinPixelsPerFrame, MaxPixelsPerFrame);
            m_PixelsPerFrame = ppf;
            m_FirstFrame = Mathf.Max(0f, pivotFrame - (pivotX - LeftPadding) / ppf);
            Changed?.Invoke();
        }

        /// <summary>目盛りの間隔（フレーム）。ラベルが詰まりすぎない値。</summary>
        public int TickStep(float minPixels = 50f)
        {
            int[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1200 };
            foreach (var s in steps) if (s * m_PixelsPerFrame >= minPixels) return s;
            return steps[steps.Length - 1];
        }
    }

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

        private static readonly Color s_KeyColor = new Color(0.85f, 0.85f, 0.85f);
        private static readonly Color s_KeySelectedColor = new Color(1f, 0.6f, 0.15f);
        private static readonly Color s_GroupKeyColor = new Color(0.6f, 0.65f, 0.75f);
        private static readonly Color s_SummaryKeyColor = new Color(0.95f, 0.85f, 0.45f);
        private static readonly Color s_PlayheadColor = new Color(1f, 0.25f, 0.25f);
        private static readonly Color s_RowBackground = new Color(0f, 0f, 0f, 0.08f);
        private static readonly Color s_SummaryBackground = new Color(1f, 1f, 1f, 0.06f);
        private static readonly Color s_SelectedRowBackground = new Color(0.25f, 0.45f, 0.8f, 0.25f);
        private static readonly Color s_LengthShade = new Color(0f, 0f, 0f, 0.18f);
        private static readonly Color s_IntervalColor = new Color(1f, 0.85f, 0.4f, 0.9f);

        private readonly PanelContext m_Context;
        private readonly TimelineScale m_Scale;
        private readonly TrackListModel m_Model = new TrackListModel { ShowSummary = true };
        private readonly List<TrackRow> m_Items = new List<TrackRow>();
        private readonly ListView m_List;
        private readonly RulerElement m_Ruler;
        private readonly List<KeyStrip> m_Strips = new List<KeyStrip>();
        private readonly InlinePrompt m_Prompt;
        private readonly Label m_EmptyGuide;
        private readonly VisualElement m_MarqueeOverlay;
        private readonly VisualElement m_ListHost;
        private Rect m_MarqueeRect;
        private bool m_MarqueeVisible;
        private readonly VisualElement m_LayerBar;
        private string m_LayerBarSignature;
        private readonly Dictionary<int, Button> m_LayerButtons = new Dictionary<int, Button>();
        private Slider m_LayerWeight;
        private string m_LayerWeightInteraction;

        // ドラッグ中のキーの移動（フレーム）
        private int m_DragDelta;
        private bool m_DraggingKeys;
        private TrackRow m_DragRow;
        private float m_DragTime;

        public TimelineView(PanelContext context, TimelineScale scale)
        {
            m_Context = context ?? throw new ArgumentNullException(nameof(context));
            m_Scale = scale ?? throw new ArgumentNullException(nameof(scale));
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
            m_LayerBar = new VisualElement();
            m_LayerBar.style.flexDirection = FlexDirection.Row;
            m_LayerBar.style.flexWrap = Wrap.Wrap;
            m_LayerBar.style.alignItems = Align.Center;
            m_LayerBar.style.display = DisplayStyle.None;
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
            m_Ruler = new RulerElement(this);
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
            m_MarqueeOverlay = new VisualElement { pickingMode = PickingMode.Ignore, name = MarqueeName };
            m_MarqueeOverlay.style.position = Position.Absolute;
            m_MarqueeOverlay.style.left = 0;
            m_MarqueeOverlay.style.right = 0;
            m_MarqueeOverlay.style.top = 0;
            m_MarqueeOverlay.style.bottom = 0;
            m_MarqueeOverlay.generateVisualContent += DrawMarquee;
            listHost.Add(m_MarqueeOverlay);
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
            RefreshLayerBar();
            m_Model.Rebuild(m_Context.EditDocument, session?.Viewport.Filter, session?.Viewport.Selection);
            m_Items.Clear();
            m_Items.AddRange(m_Model.Rows);
            m_List.RefreshItems();
            bool empty = session == null || !StatusHints.HasAnyKey(session);
            m_EmptyGuide.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;
            RepaintStrips();
        }

        // ---------------- レイヤーの切り替え（IM11） ----------------

        /// <summary>レイヤーの切り替えの表示（テスト用）。レイヤーが無いときは非表示。</summary>
        public VisualElement LayerBar => m_LayerBar;

        private static readonly Color s_ChipActive = new Color(0.25f, 0.45f, 0.8f, 0.55f);
        private static readonly Color s_ChipOn = new Color(0.85f, 0.55f, 0.15f, 0.7f);

        private void RefreshLayerBar()
        {
            var session = m_Context.Session;
            var target = session != null ? LayerEditView.TargetOf(session) : null;
            if (target == null || target.Layers.Count == 0)
            {
                if (m_LayerBarSignature != string.Empty)
                {
                    m_LayerBarSignature = string.Empty;
                    m_LayerBar.Clear();
                    m_LayerButtons.Clear();
                    m_LayerBar.style.display = DisplayStyle.None;
                }
                return;
            }
            // 重みの数値だけが変わったときは作り直さない（スライダーのドラッグを途切れさせない）
            var sb = new System.Text.StringBuilder();
            sb.Append(target.ActiveLayerId).Append('|');
            foreach (var l in target.Layers)
                sb.Append(l.Id).Append(':').Append(l.Name).Append(l.Muted ? 'm' : '-').Append(l.Solo ? 's' : '-').Append(l.Effective ? 'e' : '-')
                    .Append(l.Additive ? 'a' : '-').Append(l.HasWeightCurve ? 'c' : '-').Append(';');
            string signature = sb.ToString();
            if (signature != m_LayerBarSignature)
            {
                m_LayerBarSignature = signature;
                BuildLayerBar(target);
            }
            UpdateLayerBarValues(target);
        }

        private void BuildLayerBar(IEditLayerTarget target)
        {
            m_LayerBar.Clear();
            m_LayerButtons.Clear();
            m_LayerWeight = null;
            m_LayerBar.style.display = DisplayStyle.Flex;
            var caption = new Label(UiText.Get("ui.timeline.layer.label")) { tooltip = UiText.Get("ui.timeline.layer.label.tooltip") };
            caption.style.marginLeft = 4;
            caption.style.marginRight = 4;
            m_LayerBar.Add(caption);

            var baseButton = new Button(() => target.SetActiveLayer(EditLayerTargets.BaseLayerId))
            {
                text = UiText.Get("ui.timeline.layer.base"),
                tooltip = UiText.Get("ui.timeline.layer.base.tooltip"),
            };
            baseButton.style.backgroundColor = target.IsBase ? s_ChipActive : new StyleColor(StyleKeyword.Null);
            m_LayerBar.Add(baseButton);

            foreach (var info in target.Layers)
            {
                var layer = info;
                var group = new VisualElement();
                group.style.flexDirection = FlexDirection.Row;
                group.style.marginLeft = 6;
                var chip = new Button(() => target.SetActiveLayer(layer.Id)) { tooltip = UiText.Get("ui.timeline.layer.chip.tooltip") };
                bool active = target.ActiveLayerId == layer.Id;
                chip.style.backgroundColor = active ? s_ChipActive : new StyleColor(StyleKeyword.Null);
                chip.style.opacity = layer.Effective ? 1f : 0.55f;
                m_LayerButtons[layer.Id] = chip;
                group.Add(chip);
                var mute = new Button(() => m_Context.Run(target.SetMuted(layer.Id, !layer.Muted)))
                {
                    text = UiText.Get("ui.timeline.layer.mute"),
                    tooltip = UiText.Get("ui.timeline.layer.mute.tooltip"),
                };
                mute.style.backgroundColor = layer.Muted ? s_ChipOn : new StyleColor(StyleKeyword.Null);
                group.Add(mute);
                var solo = new Button(() => m_Context.Run(target.SetSolo(layer.Id, !layer.Solo)))
                {
                    text = UiText.Get("ui.timeline.layer.solo"),
                    tooltip = UiText.Get("ui.timeline.layer.solo.tooltip"),
                };
                solo.style.backgroundColor = layer.Solo ? s_ChipOn : new StyleColor(StyleKeyword.Null);
                group.Add(solo);
                m_LayerBar.Add(group);
            }

            if (target.IsBase) return;
            EditLayerInfo activeInfo = null;
            foreach (var l in target.Layers) if (l.Id == target.ActiveLayerId) activeInfo = l;
            if (activeInfo == null) return;
            int activeId = activeInfo.Id;
            var weightLabel = new Label(UiText.Get("ui.timeline.layer.weight")) { tooltip = UiText.Get("ui.timeline.layer.weight.tooltip") };
            weightLabel.style.marginLeft = 10;
            weightLabel.style.marginRight = 4;
            m_LayerBar.Add(weightLabel);
            m_LayerWeight = new Slider(0f, 1f) { tooltip = UiText.Get("ui.timeline.layer.weight.tooltip") };
            m_LayerWeight.style.width = 110;
            m_LayerWeight.SetEnabled(!activeInfo.HasWeightCurve);
            m_LayerWeight.RegisterCallback<PointerDownEvent>(_ => m_LayerWeightInteraction = "tl-weight:" + activeId + ":" + Guid.NewGuid().ToString("N"), TrickleDown.TrickleDown);
            m_LayerWeight.RegisterValueChangedCallback(e =>
            {
                string interaction = m_LayerWeightInteraction ?? ("tl-weight:" + activeId);
                if (m_Context.Run(target.SetWeight(activeId, e.newValue, interaction))) m_Context.RequestSample();
            });
            m_LayerBar.Add(m_LayerWeight);
            var key = new Button(() =>
            {
                var values = new ChannelValues();
                values.Set(EditLayerTargets.WeightChannel, target.GetWeightAt(activeId, m_Context.CurrentTime));
                if (m_Context.Run(target.SetKeys(values, m_Context.CurrentTime))) m_Context.RequestSample();
            })
            {
                text = UiText.Get("ui.timeline.layer.weightKey"),
                tooltip = UiText.Get("ui.timeline.layer.weightKey.tooltip"),
            };
            m_LayerBar.Add(key);
            if (activeInfo.HasWeightCurve)
            {
                var clear = new Button(() =>
                {
                    if (m_Context.Run(target.SetCurve(EditLayerTargets.WeightChannel, new Curve()))) m_Context.RequestSample();
                })
                {
                    text = UiText.Get("ui.timeline.layer.weightClear"),
                    tooltip = UiText.Get("ui.timeline.layer.weightClear.tooltip"),
                };
                m_LayerBar.Add(clear);
            }
            if (activeInfo.Additive || activeInfo.Weight < 1f || activeInfo.HasWeightCurve)
            {
                var note = new Label(UiText.Format("ui.timeline.layer.note", activeInfo.Name));
                note.style.marginLeft = 8;
                note.style.opacity = 0.7f;
                note.style.fontSize = 10;
                note.style.whiteSpace = WhiteSpace.Normal;
                m_LayerBar.Add(note);
            }
        }

        private void UpdateLayerBarValues(IEditLayerTarget target)
        {
            foreach (var l in target.Layers)
            {
                if (!m_LayerButtons.TryGetValue(l.Id, out var chip)) continue;
                chip.text = l.HasWeightCurve ? l.Name + " ~" : l.Weight < 1f ? l.Name + " " + l.Weight.ToString("0.##") : l.Name;
            }
            if (m_LayerWeight != null)
            {
                float w = target.GetWeightAt(target.ActiveLayerId, m_Context.CurrentTime);
                if (!Mathf.Approximately(m_LayerWeight.value, w)) m_LayerWeight.SetValueWithoutNotify(w);
            }
        }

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
            var strip = new KeyStrip(this);
            strip.AddManipulator(new ContextualMenuManipulator(e => PopulateMenu(e, e.localMousePosition.x)));
            row.Add(strip);
            m_Strips.Add(strip);
            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            var row = index >= 0 && index < m_Items.Count ? m_Items[index] : null;
            var label = element.Q<Label>("label");
            var strip = element.Q<KeyStrip>();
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
            element.style.backgroundColor = selected ? s_SelectedRowBackground
                : row.Kind == TrackRowKind.Summary ? s_SummaryBackground
                : (index % 2 == 0 ? s_RowBackground : Color.clear);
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

        // ---------------- 矩形選択（IM2） ----------------

        private void DrawMarquee(MeshGenerationContext mgc)
        {
            if (!m_MarqueeVisible || m_MarqueeRect.width <= 0f) return;
            var p = mgc.painter2D;
            FillRect(p, m_MarqueeRect, UiColors.WithAlpha(UiColors.Accent, 0.18f));
            p.strokeColor = UiColors.Accent;
            p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(new Vector2(m_MarqueeRect.xMin, m_MarqueeRect.yMin));
            p.LineTo(new Vector2(m_MarqueeRect.xMax, m_MarqueeRect.yMin));
            p.LineTo(new Vector2(m_MarqueeRect.xMax, m_MarqueeRect.yMax));
            p.LineTo(new Vector2(m_MarqueeRect.xMin, m_MarqueeRect.yMax));
            p.ClosePath();
            p.Stroke();
        }

        /// <summary>リストの中身（スクロールで動く）の座標。</summary>
        private VisualElement ListContent => m_List.Q<ScrollView>()?.contentContainer;

        /// <summary>矩形選択を更新する。from / to は strip の座標。選択はドラッグ中も更新する。</summary>
        internal void UpdateMarquee(VisualElement strip, Vector2 from, Vector2 to, IReadOnlyList<KeyRef> baseSelection, int mode)
        {
            var session = m_Context.Session;
            if (session == null) return;
            var content = ListContent ?? m_List;
            var c0 = strip.ChangeCoordinatesTo(content, from);
            var c1 = strip.ChangeCoordinatesTo(content, to);
            var h0 = strip.ChangeCoordinatesTo(m_ListHost, from);
            var h1 = strip.ChangeCoordinatesTo(m_ListHost, to);
            m_MarqueeRect = Rect.MinMaxRect(Mathf.Min(h0.x, h1.x), Mathf.Min(h0.y, h1.y), Mathf.Max(h0.x, h1.x), Mathf.Max(h0.y, h1.y));
            m_MarqueeVisible = true;
            m_MarqueeOverlay.MarkDirtyRepaint();
            int r0 = Mathf.FloorToInt(Mathf.Min(c0.y, c1.y) / RowHeight);
            int r1 = Mathf.FloorToInt(Mathf.Max(c0.y, c1.y) / RowHeight);
            var inside = new List<KeyRef>();
            DopeSheetMath.KeysInRect(m_Context.EditDocument, m_Items, r0, r1, m_Scale.XToFrame(Mathf.Min(from.x, to.x)), m_Scale.XToFrame(Mathf.Max(from.x, to.x)), inside);
            session.Viewport.Selection.SetKeys(DopeSheetMath.Combine(baseSelection, inside, mode));
        }

        internal void EndMarquee()
        {
            m_MarqueeVisible = false;
            m_MarqueeOverlay.MarkDirtyRepaint();
        }

        // ---------------- キーのドラッグ ----------------

        internal int DragDelta => m_DraggingKeys ? m_DragDelta : 0;

        internal void BeginKeyDrag(TrackRow row, float time)
        {
            m_DraggingKeys = true;
            m_DragDelta = 0;
            m_DragRow = row;
            m_DragTime = time;
        }

        internal void UpdateKeyDrag(int delta)
        {
            if (!m_DraggingKeys || delta == m_DragDelta) return;
            m_DragDelta = delta;
            RepaintStrips();
        }

        internal void EndKeyDrag()
        {
            if (!m_DraggingKeys) return;
            int delta = m_DragDelta;
            var row = m_DragRow;
            float time = m_DragTime;
            m_DraggingKeys = false;
            m_DragDelta = 0;
            m_DragRow = null;
            var session = m_Context.Session;
            if (session == null || delta == 0)
            {
                RepaintStrips();
                return;
            }
            var doc = m_Context.EditDocument;
            if (row != null && row.Kind != TrackRowKind.Track
                && TimelineCommands.IsWholeColumnSelected(doc, row.Members, time, session.Viewport.Selection))
            {
                int from = FrameMath.TimeToNearestFrame(time, doc.FrameRate);
                TimelineCommands.MovePoseColumn(m_Context, from, from + delta, row.Members);
                RepaintStrips();
                return;
            }
            TimelineCommands.MoveSelectedKeys(m_Context, delta);
            RepaintStrips();
        }

        internal void SetFrameFromX(float x)
        {
            var session = m_Context.Session;
            if (session == null) return;
            session.Viewport.Time.SetFrame(m_Scale.XToNearestFrame(x));
        }

        /// <summary>行の時刻ごとのキー（Group・Summary はメンバーの時刻をまとめる）。</summary>
        internal static void CollectKeyTimes(IReadOnlyClipDocument doc, TrackRow row, List<float> times)
        {
            times.Clear();
            if (doc == null || row == null) return;
            foreach (var id in row.Members)
            {
                if (!doc.TryGetTrack(id, out var track)) continue;
                foreach (var k in track.Curve.Keys) times.Add(k.Time);
            }
            if (row.Members.Count > 1)
            {
                times.Sort();
                int w = 0;
                for (int i = 0; i < times.Count; i++)
                    if (w == 0 || times[i] - times[w - 1] > Curve.DefaultTimeTolerance) times[w++] = times[i];
                times.RemoveRange(w, times.Count - w);
            }
        }

        /// <summary>行の中で time にあるキー（メンバーのトラックごと）。</summary>
        internal static void CollectKeysAt(IReadOnlyClipDocument doc, IReadOnlyList<TrackId> members, float time, float tolerance, List<KeyRef> result)
        {
            foreach (var id in members)
            {
                if (!doc.TryGetTrack(id, out var track)) continue;
                int i = track.Curve.FindKeyIndex(time, tolerance);
                if (i >= 0) result.Add(new KeyRef(id, track.Curve[i].Time));
            }
        }

        // ---------------- 行のキーの帯 ----------------

        private sealed class KeyStrip : VisualElement
        {
            private readonly TimelineView m_Owner;
            private readonly List<float> m_Times = new List<float>();
            private readonly List<KeyRef> m_Tmp = new List<KeyRef>();
            private bool m_PointerDown;
            private float m_DownX;
            private bool m_MarqueeActive, m_MarqueeMoved;
            private int m_MarqueeMode;
            private Vector2 m_MarqueeDown;
            private List<KeyRef> m_MarqueeBase;

            public KeyStrip(TimelineView owner)
            {
                m_Owner = owner;
                style.flexGrow = 1;
                style.overflow = Overflow.Hidden;
                generateVisualContent += Draw;
                RegisterCallback<PointerDownEvent>(OnPointerDown);
                RegisterCallback<PointerMoveEvent>(OnPointerMove);
                RegisterCallback<PointerUpEvent>(OnPointerUp);
                RegisterCallback<PointerCaptureOutEvent>(_ =>
                {
                    if (m_PointerDown) { m_PointerDown = false; m_Owner.EndKeyDrag(); }
                    if (m_MarqueeActive) { m_MarqueeActive = false; m_Owner.EndMarquee(); }
                });
            }

            public TrackRow Row { get; set; }

            private void Draw(MeshGenerationContext mgc)
            {
                var ctx = m_Owner.m_Context;
                var doc = ctx.EditDocument;
                var rect = contentRect;
                if (doc == null || rect.width <= 0f) return;
                var p = mgc.painter2D;
                var scale = m_Owner.m_Scale;
                // クリップの長さの外を暗く
                float endX = scale.FrameToX(doc.LengthFrames);
                if (endX < rect.width) FillRect(p, new Rect(Mathf.Max(0f, endX), 0f, rect.width - Mathf.Max(0f, endX), rect.height), s_LengthShade);

                if (Row != null)
                {
                    CollectKeyTimes(doc, Row, m_Times);
                    var sel = ctx.Session.Viewport.Selection;
                    float fps = doc.FrameRate;
                    int delta = m_Owner.DragDelta;
                    var keyColor = Row.Style?.KeyColor ?? (Row.Kind == TrackRowKind.Summary ? s_SummaryKeyColor
                        : Row.Kind == TrackRowKind.Group ? s_GroupKeyColor : s_KeyColor);
                    float radius = Row.Kind == TrackRowKind.Summary ? 5.5f : 4.5f;
                    foreach (float t in m_Times)
                    {
                        // 表示範囲の外のキーは選択の判定もしない（ドラッグ中の移動量を含めて範囲の外なら飛ばす。IM10）
                        float baseX = scale.FrameToX((float)FrameMath.TimeToFrame(t, fps));
                        float shiftedX = baseX + delta * scale.PixelsPerFrame;
                        if ((baseX < -6f || baseX > rect.width + 6f) && (shiftedX < -6f || shiftedX > rect.width + 6f)) continue;
                        m_Tmp.Clear();
                        CollectKeysAt(doc, Row.Members, t, Curve.DefaultTimeTolerance, m_Tmp);
                        bool selected = m_Tmp.Count > 0;
                        foreach (var k in m_Tmp) if (!sel.IsKeySelected(k)) { selected = false; break; }
                        float frame = (float)FrameMath.TimeToFrame(t, fps) + (selected ? delta : 0);
                        float x = scale.FrameToX(frame);
                        if (x < -6f || x > rect.width + 6f) continue;
                        DrawDiamond(p, new Vector2(x, rect.height * 0.5f), radius, selected ? s_KeySelectedColor : keyColor);
                    }
                }

                float px = scale.FrameToX(ctx.CurrentFrame);
                if (px >= 0f && px <= rect.width)
                {
                    p.strokeColor = s_PlayheadColor;
                    p.lineWidth = 1f;
                    p.BeginPath();
                    p.MoveTo(new Vector2(px, 0f));
                    p.LineTo(new Vector2(px, rect.height));
                    p.Stroke();
                }
            }

            private void OnPointerDown(PointerDownEvent e)
            {
                if (e.button != 0 || Row == null) return;
                var ctx = m_Owner.m_Context;
                var session = ctx.Session;
                if (session == null) return;
                m_Owner.Focus();
                var doc = ctx.EditDocument;
                float fps = doc.FrameRate;
                var scale = m_Owner.m_Scale;
                CollectKeyTimes(doc, Row, m_Times);
                float hitTime = float.NaN;
                float best = 6f;
                foreach (float t in m_Times)
                {
                    float d = Mathf.Abs(scale.FrameToX((float)FrameMath.TimeToFrame(t, fps)) - e.localPosition.x);
                    if (d <= best) { best = d; hitTime = t; }
                }
                var sel = session.Viewport.Selection;
                bool additive = e.shiftKey || e.actionKey;
                if (float.IsNaN(hitTime))
                {
                    // 空き地: クリックならフレームの移動と行の選択、ドラッグなら矩形選択（Shift で追加、Ctrl で反転）
                    m_MarqueeMode = e.shiftKey ? 1 : (e.actionKey || e.ctrlKey) ? 2 : 0;
                    m_MarqueeBase = new List<KeyRef>(sel.Keys);
                    m_MarqueeDown = e.localPosition;
                    m_MarqueeMoved = false;
                    m_MarqueeActive = true;
                    if (!additive)
                    {
                        sel.ClearKeys();
                        m_Owner.SelectRow(Row, false);
                        m_Owner.SetFrameFromX(e.localPosition.x);
                    }
                    this.CapturePointer(e.pointerId);
                    e.StopPropagation();
                    return;
                }
                var keys = new List<KeyRef>();
                CollectKeysAt(doc, Row.Members, hitTime, Curve.DefaultTimeTolerance, keys);
                bool allSelected = keys.Count > 0;
                foreach (var k in keys) if (!sel.IsKeySelected(k)) { allSelected = false; break; }
                if (additive)
                {
                    if (allSelected) foreach (var k in keys) sel.RemoveKey(k);
                    else foreach (var k in keys) sel.AddKey(k);
                }
                else if (!allSelected) sel.SetKeys(keys);
                if (!additive && Row.Kind != TrackRowKind.Summary && !Row.Members.TrueForAll(sel.IsTrackSelected)) sel.SetTracks(Row.Members);

                m_PointerDown = true;
                m_DownX = e.localPosition.x;
                m_Owner.BeginKeyDrag(Row, hitTime);
                this.CapturePointer(e.pointerId);
                e.StopPropagation();
            }

            private void OnPointerMove(PointerMoveEvent e)
            {
                if (m_MarqueeActive && this.HasPointerCapture(e.pointerId))
                {
                    if (!m_MarqueeMoved && Vector2.Distance(e.localPosition, m_MarqueeDown) >= 4f) m_MarqueeMoved = true;
                    if (m_MarqueeMoved) m_Owner.UpdateMarquee(this, m_MarqueeDown, e.localPosition, m_MarqueeBase, m_MarqueeMode);
                    return;
                }
                if (!m_PointerDown || !this.HasPointerCapture(e.pointerId)) return;
                int delta = Mathf.RoundToInt((e.localPosition.x - m_DownX) / m_Owner.m_Scale.PixelsPerFrame);
                m_Owner.UpdateKeyDrag(delta);
            }

            private void OnPointerUp(PointerUpEvent e)
            {
                if (m_MarqueeActive)
                {
                    m_MarqueeActive = false;
                    if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                    m_Owner.EndMarquee();
                    if (!m_MarqueeMoved && m_MarqueeMode != 0 && Row != null)
                    {
                        m_Owner.SelectRow(Row, true);
                        m_Owner.SetFrameFromX(e.localPosition.x);
                    }
                    m_MarqueeBase = null;
                    return;
                }
                if (!m_PointerDown) return;
                m_PointerDown = false;
                if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                m_Owner.EndKeyDrag();
            }
        }

        // ---------------- ルーラー ----------------

        private sealed class RulerElement : VisualElement
        {
            private const float HandleHalfWidth = 4f;
            private const float HandleHeight = 9f;

            private readonly TimelineView m_Owner;
            private readonly List<Label> m_Labels = new List<Label>();
            private readonly List<Label> m_Intervals = new List<Label>();
            private readonly List<int> m_Frames = new List<int>();
            private bool m_Scrubbing;
            // 伸縮のハンドルのドラッグ（0 = なし、-1 = 始まりの端、1 = 終わりの端）
            private int m_StretchEdge;
            private int m_StretchStart, m_StretchEnd, m_StretchFrame;

            public RulerElement(TimelineView owner)
            {
                m_Owner = owner;
                style.flexGrow = 1;
                style.overflow = Overflow.Hidden;
                style.backgroundColor = new Color(0f, 0f, 0f, 0.15f);
                generateVisualContent += Draw;
                RegisterCallback<GeometryChangedEvent>(_ => UpdateLabels());
                RegisterCallback<PointerDownEvent>(OnPointerDown);
                RegisterCallback<PointerMoveEvent>(OnPointerMove);
                RegisterCallback<PointerUpEvent>(OnPointerUp);
            }

            private bool TryGetSelectionRange(out int start, out int end)
            {
                var session = m_Owner.m_Context.Session;
                start = end = 0;
                if (session == null) return false;
                return TimelineCommands.TryGetSelectedKeyRange(m_Owner.m_Context.EditDocument, session.Viewport.Selection, out start, out end);
            }

            private void OnPointerDown(PointerDownEvent e)
            {
                if (e.button != 0) return;
                var scale = m_Owner.m_Scale;
                float h = contentRect.height;
                if (TryGetSelectionRange(out int start, out int end) && e.localPosition.y >= h - HandleHeight - 3f)
                {
                    float xs = scale.FrameToX(start), xe = scale.FrameToX(end);
                    int edge = 0;
                    if (Mathf.Abs(e.localPosition.x - xe) <= HandleHalfWidth + 2f) edge = 1;
                    else if (Mathf.Abs(e.localPosition.x - xs) <= HandleHalfWidth + 2f) edge = -1;
                    if (edge != 0)
                    {
                        m_StretchEdge = edge;
                        m_StretchStart = start;
                        m_StretchEnd = end;
                        m_StretchFrame = edge > 0 ? end : start;
                        this.CapturePointer(e.pointerId);
                        e.StopPropagation();
                        return;
                    }
                }
                m_Scrubbing = true;
                this.CapturePointer(e.pointerId);
                m_Owner.SetFrameFromX(e.localPosition.x);
                e.StopPropagation();
            }

            private void OnPointerMove(PointerMoveEvent e)
            {
                if (!this.HasPointerCapture(e.pointerId)) return;
                if (m_StretchEdge != 0)
                {
                    int f = m_Owner.m_Scale.XToNearestFrame(e.localPosition.x);
                    f = m_StretchEdge > 0 ? Mathf.Max(m_StretchStart + 1, f) : Mathf.Min(m_StretchEnd - 1, f);
                    if (f != m_StretchFrame)
                    {
                        m_StretchFrame = f;
                        MarkDirtyRepaint();
                    }
                    return;
                }
                if (m_Scrubbing) m_Owner.SetFrameFromX(e.localPosition.x);
            }

            private void OnPointerUp(PointerUpEvent e)
            {
                if (this.HasPointerCapture(e.pointerId)) this.ReleasePointer(e.pointerId);
                m_Scrubbing = false;
                if (m_StretchEdge == 0) return;
                bool dragEnd = m_StretchEdge > 0;
                m_StretchEdge = 0;
                float factor = TimelineCommands.ComputeStretchFactor(m_StretchStart, m_StretchEnd, dragEnd, m_StretchFrame);
                if (!Mathf.Approximately(factor, 1f))
                    TimelineCommands.ScaleSelectedKeys(m_Owner.m_Context, dragEnd ? m_StretchStart : m_StretchEnd, factor);
                MarkDirtyRepaint();
            }

            // 直前にラベルを作った入力（時刻だけが変わったときは作り直さない。IM10）
            private bool m_LabelKeyValid;
            private float m_LabelFirst, m_LabelPpf, m_LabelWidth;
            private long m_LabelRevision;
            private int m_LabelSelHash;
            private int m_LabelLayer;

            public void UpdateLabels()
            {
                var scale = m_Owner.m_Scale;
                float width = contentRect.width;
                var sess = m_Owner.m_Context.Session;
                long rev = sess?.Document != null ? sess.Document.Revision : -1;
                int layer = LayerEditView.CacheSalt(sess);
                int selHash = 17;
                if (sess != null)
                {
                    var selTracks = sess.Viewport.Selection.Tracks;
                    selHash = selTracks.Count;
                    for (int i = 0; i < selTracks.Count; i++) selHash = selHash * 31 + selTracks[i].GetHashCode();
                }
                if (m_LabelKeyValid && m_LabelFirst == scale.FirstFrame && m_LabelPpf == scale.PixelsPerFrame &&
                    m_LabelWidth == width && m_LabelRevision == rev && m_LabelSelHash == selHash && m_LabelLayer == layer) return;
                m_LabelKeyValid = true;
                m_LabelFirst = scale.FirstFrame; m_LabelPpf = scale.PixelsPerFrame; m_LabelWidth = width;
                m_LabelRevision = rev; m_LabelSelHash = selHash; m_LabelLayer = layer;
                int step = scale.TickStep();
                int first = Mathf.Max(0, Mathf.FloorToInt(scale.FirstFrame / step) * step);
                int n = 0;
                if (!float.IsNaN(width) && width > 0f)
                {
                    for (int f = first; scale.FrameToX(f) <= width && n < 64; f += step, n++)
                    {
                        var label = GetLabel(m_Labels, n, 9, 0f, Color.clear);
                        label.text = f.ToString();
                        label.style.left = scale.FrameToX(f) + 2f;
                        label.style.display = DisplayStyle.Flex;
                    }
                }
                for (int i = n; i < m_Labels.Count; i++) m_Labels[i].style.display = DisplayStyle.None;

                // キーの間のフレーム数（選んだトラック、無ければ全体）
                int m = 0;
                var session = m_Owner.m_Context.Session;
                if (session != null && !float.IsNaN(width) && width > 0f)
                {
                    var sel = session.Viewport.Selection;
                    KeyNavigation.CollectKeyFrames(m_Owner.m_Context.EditDocument, sel.Tracks.Count > 0 ? sel.Tracks : null, m_Frames);
                    foreach (var (a, b) in RulerIntervals.Compute(m_Frames, scale.PixelsPerFrame))
                    {
                        float x = scale.FrameToX((a + b) * 0.5f);
                        if (x < -20f || x > width + 20f) continue;
                        if (m >= 128) break;
                        var label = GetLabel(m_Intervals, m, 8, 13f, s_IntervalColor);
                        label.text = (b - a).ToString();
                        label.style.left = x - 6f;
                        label.style.display = DisplayStyle.Flex;
                        m++;
                    }
                }
                for (int i = m; i < m_Intervals.Count; i++) m_Intervals[i].style.display = DisplayStyle.None;
            }

            private Label GetLabel(List<Label> pool, int index, int fontSize, float top, Color color)
            {
                while (index >= pool.Count)
                {
                    var l = new Label();
                    l.style.position = Position.Absolute;
                    l.style.fontSize = fontSize;
                    l.style.top = top;
                    if (color.a > 0f) l.style.color = color;
                    l.pickingMode = PickingMode.Ignore;
                    pool.Add(l);
                    Add(l);
                }
                return pool[index];
            }

            private void Draw(MeshGenerationContext mgc)
            {
                var rect = contentRect;
                if (rect.width <= 0f) return;
                var p = mgc.painter2D;
                var scale = m_Owner.m_Scale;
                int step = scale.TickStep();
                int minor = Mathf.Max(1, step / 5);
                int first = Mathf.Max(0, Mathf.FloorToInt(scale.FirstFrame / minor) * minor);
                p.strokeColor = new Color(0.6f, 0.6f, 0.6f);
                p.lineWidth = 1f;
                p.BeginPath();
                for (int f = first; ; f += minor)
                {
                    float x = scale.FrameToX(f);
                    if (x > rect.width) break;
                    float h = f % step == 0 ? rect.height * 0.5f : rect.height * 0.2f;
                    p.MoveTo(new Vector2(x, rect.height));
                    p.LineTo(new Vector2(x, rect.height - h));
                }
                p.Stroke();

                // 選んだキーの範囲と、伸縮のハンドル
                if (TryGetSelectionRange(out int start, out int end))
                {
                    if (m_StretchEdge > 0) end = m_StretchFrame;
                    else if (m_StretchEdge < 0) start = m_StretchFrame;
                    float xs = scale.FrameToX(start), xe = scale.FrameToX(end);
                    FillRect(p, new Rect(xs, rect.height - 3f, xe - xs, 3f), UiColors.WithAlpha(UiColors.Accent, 0.5f));
                    FillRect(p, new Rect(xs - HandleHalfWidth, rect.height - HandleHeight, HandleHalfWidth * 2f, HandleHeight), UiColors.Accent);
                    FillRect(p, new Rect(xe - HandleHalfWidth, rect.height - HandleHeight, HandleHalfWidth * 2f, HandleHeight), UiColors.Accent);
                }

                var ctx = m_Owner.m_Context;
                float px = scale.FrameToX(ctx.CurrentFrame);
                if (px >= 0f && px <= rect.width)
                {
                    p.strokeColor = s_PlayheadColor;
                    p.lineWidth = 2f;
                    p.BeginPath();
                    p.MoveTo(new Vector2(px, 0f));
                    p.LineTo(new Vector2(px, rect.height));
                    p.Stroke();
                }
            }
        }

        // ---------------- 描画の補助 ----------------

        internal static void FillRect(Painter2D p, Rect r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMin));
            p.LineTo(new Vector2(r.xMax, r.yMax));
            p.LineTo(new Vector2(r.xMin, r.yMax));
            p.ClosePath();
            p.Fill();
        }

        internal static void DrawDiamond(Painter2D p, Vector2 c, float r, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(c.x, c.y - r));
            p.LineTo(new Vector2(c.x + r, c.y));
            p.LineTo(new Vector2(c.x, c.y + r));
            p.LineTo(new Vector2(c.x - r, c.y));
            p.ClosePath();
            p.Fill();
        }
    }

    /// <summary>
    /// タイムラインの上に一時的に出す、数の入力欄（右クリックのメニューの「フレームを挿入…」などから）。
    /// Enter か「OK」で確定、Esc か「キャンセル」で閉じる。
    /// </summary>
    public sealed class InlinePrompt : VisualElement
    {
        private readonly Label m_Label;
        private readonly IntegerField m_Int;
        private readonly FloatField m_Float;
        private Action<int> m_OnInt;
        private Action<float> m_OnFloat;
        private int m_MinInt = int.MinValue;

        public InlinePrompt()
        {
            name = "timeline-prompt";
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.paddingLeft = 4;
            style.paddingTop = 2;
            style.paddingBottom = 2;
            style.backgroundColor = new Color(0.3f, 0.5f, 0.85f, 0.25f);
            style.display = DisplayStyle.None;
            m_Label = new Label();
            m_Label.style.marginRight = 6;
            Add(m_Label);
            m_Int = new IntegerField { tooltip = UiText.Get("ui.prompt.value.tooltip") };
            m_Int.style.width = 60;
            Add(m_Int);
            m_Float = new FloatField { tooltip = UiText.Get("ui.prompt.value.tooltip") };
            m_Float.style.width = 60;
            Add(m_Float);
            Add(new Button(Confirm) { text = UiText.Get("ui.prompt.ok"), tooltip = UiText.Get("ui.prompt.ok.tooltip") });
            Add(new Button(Hide) { text = UiText.Get("ui.prompt.cancel"), tooltip = UiText.Get("ui.prompt.cancel.tooltip") });
            RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    Confirm();
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    Hide();
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);
        }

        /// <summary>表示中か。</summary>
        public bool IsOpen => style.display == DisplayStyle.Flex;

        /// <summary>整数を尋ねる（min 未満は min にする）。</summary>
        public void ShowInt(string label, int defaultValue, int min, Action<int> onOk)
        {
            m_Label.text = label;
            m_OnInt = onOk;
            m_OnFloat = null;
            m_MinInt = min;
            m_Int.style.display = DisplayStyle.Flex;
            m_Float.style.display = DisplayStyle.None;
            m_Int.SetValueWithoutNotify(defaultValue);
            style.display = DisplayStyle.Flex;
            m_Int.schedule.Execute(() => m_Int.Focus());
        }

        /// <summary>実数を尋ねる。</summary>
        public void ShowFloat(string label, float defaultValue, Action<float> onOk)
        {
            m_Label.text = label;
            m_OnFloat = onOk;
            m_OnInt = null;
            m_Int.style.display = DisplayStyle.None;
            m_Float.style.display = DisplayStyle.Flex;
            m_Float.SetValueWithoutNotify(defaultValue);
            style.display = DisplayStyle.Flex;
            m_Float.schedule.Execute(() => m_Float.Focus());
        }

        /// <summary>確定する（テストからも呼ぶ）。</summary>
        public void Confirm()
        {
            var onInt = m_OnInt;
            var onFloat = m_OnFloat;
            int iv = Math.Max(m_MinInt, m_Int.value);
            float fv = m_Float.value;
            Hide();
            onInt?.Invoke(iv);
            onFloat?.Invoke(fv);
        }

        public void Hide()
        {
            m_OnInt = null;
            m_OnFloat = null;
            style.display = DisplayStyle.None;
        }
    }

    /// <summary>タイムラインの右クリックのメニューの項目。</summary>
    public sealed class TimelineMenuItem
    {
        /// <summary>ローカライズのキー（テスト用）。</summary>
        public string Key;
        /// <summary>表示名。</summary>
        public string Label;
        public bool Enabled = true;
        public bool Separator;
        /// <summary>選んだときの処理（数を尋ねる項目は、尋ねたあとに実行する）。</summary>
        public Action Invoke;
    }

    /// <summary>
    /// タイムラインの右クリックのメニュー（UI_UX_PLAN.md §4.6）。ロジックは <see cref="TimelineCommands"/> にあり、ここは項目を並べるだけ。
    /// 数の要る項目（挿入、削除、伸縮）は askCount / askFactor で尋ねてから実行する（テストではすぐ値を返すものを渡す）。
    /// </summary>
    public static class TimelineMenu
    {
        public const string InsertKey = "ui.timeline.insertFrames";
        public const string DeleteKey = "ui.timeline.deleteFrames";
        public const string KeyHereKey = "ui.timeline.keyHere";
        public const string PrevKeyKey = "ui.timeline.prevKey";
        public const string NextKeyKey = "ui.timeline.nextKey";
        public const string ScaleKey = "ui.timeline.scaleSelection";
        public const string ScalePlayheadKey = "ui.timeline.scalePlayhead";
        public const string CopyKey = "ui.keys.copy";
        public const string PasteKey = "ui.keys.paste";
        public const string DuplicateKey = "ui.keys.duplicate";
        public const string SnapKey = "ui.keys.snap";
        public const string ReverseKey = "ui.keys.reverse";
        public const string RepeatKey = "ui.keys.repeat";

        public const string EaseKey = "ui.ease.menu";

        private static void AddEaseItems(List<TimelineMenuItem> items, PanelContext context, bool enabled)
        {
            string root = UiText.Get(EaseKey) + "/";
            items.Add(new TimelineMenuItem
            {
                Key = EaseKey + ".none", Label = root + UiTextEase.PresetName(EasePresets.IdNone), Enabled = enabled,
                Invoke = () => KeyEditCommands.SetEaseSelected(context, KeyEase.None),
            });
            foreach (var preset in EasePresets.All)
            {
                var ease = preset.Ease;
                items.Add(new TimelineMenuItem
                {
                    Key = EaseKey + "." + preset.Id, Label = root + UiTextEase.PresetName(preset.Id), Enabled = enabled,
                    Invoke = () => KeyEditCommands.SetEaseSelected(context, ease),
                });
            }
        }

        /// <summary>frame（右クリックした位置）のメニューの項目。</summary>
        public static List<TimelineMenuItem> Build(PanelContext context, int frame,
            Action<string, Action<int>> askCount, Action<string, Action<float>> askFactor)
        {
            var items = new List<TimelineMenuItem>();
            var session = context?.Session;
            if (session == null) return items;
            frame = Math.Max(0, frame);
            items.Add(new TimelineMenuItem
            {
                Key = InsertKey,
                Label = UiText.Format(InsertKey, frame),
                Enabled = !context.IsEditingLayer,
                Invoke = () => askCount(InsertKey + ".prompt", n => TimelineCommands.InsertFrames(context, frame, n)),
            });
            items.Add(new TimelineMenuItem
            {
                Key = DeleteKey,
                Label = UiText.Format(DeleteKey, frame),
                Enabled = !context.IsEditingLayer,
                Invoke = () => askCount(DeleteKey + ".prompt", n => TimelineCommands.DeleteFrames(context, frame, n)),
            });
            items.Add(new TimelineMenuItem { Separator = true });
            items.Add(new TimelineMenuItem
            {
                Key = KeyHereKey,
                Label = UiText.Format(KeyHereKey, frame),
                Invoke = () => TimelineCommands.KeyAtFrame(context, frame),
            });
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            items.Add(new TimelineMenuItem
            {
                Key = PrevKeyKey,
                Label = UiText.Get(PrevKeyKey),
                Enabled = KeyNavigation.FindPreviousKeyFrame(context.EditDocument, session.Viewport.Time.CurrentFrame, tracks).HasValue,
                Invoke = () => TimelineCommands.JumpToKey(context, -1),
            });
            items.Add(new TimelineMenuItem
            {
                Key = NextKeyKey,
                Label = UiText.Get(NextKeyKey),
                Enabled = KeyNavigation.FindNextKeyFrame(context.EditDocument, session.Viewport.Time.CurrentFrame, tracks).HasValue,
                Invoke = () => TimelineCommands.JumpToKey(context, 1),
            });
            items.Add(new TimelineMenuItem { Separator = true });
            bool hasRange = TimelineCommands.TryGetSelectedKeyRange(context.EditDocument, session.Viewport.Selection, out int start, out _);
            items.Add(new TimelineMenuItem
            {
                Key = ScaleKey,
                Label = UiText.Get(ScaleKey),
                Enabled = hasRange,
                Invoke = () => askFactor(ScaleKey + ".prompt", f => TimelineCommands.ScaleSelectedKeys(context, start, f)),
            });
            int selected = KeyEditCommands.SelectedCount(context);
            items.Add(new TimelineMenuItem
            {
                Key = ScalePlayheadKey,
                Label = UiText.Get(ScalePlayheadKey),
                Enabled = selected > 0,
                Invoke = () => askFactor(ScalePlayheadKey + ".prompt", f => KeyEditCommands.ScaleAboutPlayhead(context, f)),
            });
            items.Add(new TimelineMenuItem { Separator = true });
            items.Add(new TimelineMenuItem { Key = CopyKey, Label = UiText.Get(CopyKey), Enabled = selected > 0, Invoke = () => KeyEditCommands.CopySelected(context) });
            items.Add(new TimelineMenuItem
            {
                Key = PasteKey, Label = UiText.Get(PasteKey), Enabled = KeyOperations.Clipboard != null,
                Invoke = () => KeyEditCommands.PasteAtPlayhead(context),
            });
            items.Add(new TimelineMenuItem
            {
                Key = DuplicateKey, Label = UiText.Get(DuplicateKey), Enabled = selected > 0,
                Invoke = () => askCount(DuplicateKey + ".prompt", n => KeyEditCommands.DuplicateSelected(context, n)),
            });
            items.Add(new TimelineMenuItem { Key = SnapKey, Label = UiText.Get(SnapKey), Enabled = selected > 0, Invoke = () => KeyEditCommands.SnapSelected(context) });
            items.Add(new TimelineMenuItem { Key = ReverseKey, Label = UiText.Get(ReverseKey), Enabled = selected >= 2, Invoke = () => KeyEditCommands.ReverseSelected(context) });
            items.Add(new TimelineMenuItem
            {
                Key = RepeatKey, Label = UiText.Get(RepeatKey), Enabled = selected >= 2,
                Invoke = () => askCount(RepeatKey + ".prompt", n => KeyEditCommands.RepeatSelected(context, n)),
            });
            // 緩急（イーズ。IM3）: 選んだキーの右の区間にプリセットを付ける。メニューの階層は "/" で表す
            items.Add(new TimelineMenuItem { Separator = true });
            AddEaseItems(items, context, selected > 0);
            return items;
        }
    }

    /// <summary>タイムラインとトランスポートの共通の操作。</summary>
    public static class TimelineCommands
    {
        /// <summary>
        /// キー登録の入口（K / Shift+K / HUD の「キー登録」。<see cref="KeyPoseOperation.Run"/>）。
        /// scope が <see cref="KeyScope.Default"/> なら作業モードで範囲を決める（ブロッキングは全身、仕上げは変更したチャンネル → 選択 → 全身）。
        /// 1 回で Undo 1 件。キーを打った（または同じ値のキーが既にあった）ら true。エラーと警告は通知する。
        /// </summary>
        public static bool Key(PanelContext context, KeyScope scope = KeyScope.Default)
        {
            var session = context?.Session;
            if (session == null) return false;
            if (context.IsEditingLayer) return KeyToLayer(context);
            var result = KeyPoseOperation.Run(session, scope);
            context.Report(result);
            context.RequestSample();
            return result.Success && result.Command != null;
        }

        /// <summary>
        /// レイヤー編集中のキー登録（IM11）。仮ポーズがあればそれを、無ければ選んだトラックの今の値を、編集中のレイヤーの現在フレームのキーにする。
        /// 値はレイヤー自身の値としてそのまま書く（Additive やウェイト 1 未満では合成後の見た目と一致しないので注意を通知する）。
        /// </summary>
        private static bool KeyToLayer(PanelContext context)
        {
            var session = context.Session;
            var target = LayerEditView.TargetOf(session);
            if (target == null || target.IsBase) return false;
            float time = context.CurrentTime;
            var values = new ChannelValues();
            foreach (var kv in session.Overrides.GetEffectiveOverrides()) values.Set(kv.Key, kv.Value);
            if (values.Count == 0)
            {
                var doc = context.EditDocument;
                foreach (var id in session.Viewport.Selection.Tracks)
                    if (doc.TryGetTrack(id, out var t) && t.Curve.Count > 0 && !EditLayerTargets.IsWeightChannel(t.Channel)) values.Set(t.Channel, t.Curve.Evaluate(time));
            }
            if (values.Count == 0) return false;
            bool ok = context.Run(target.SetKeys(values, time), removePending: true);
            if (ok)
            {
                foreach (var l in target.Layers)
                    if (l.Id == target.ActiveLayerId && (l.Additive || l.Weight < 1f || l.HasWeightCurve)) context.Notify(UiText.Get("ui.timeline.layer.nonOverrideWarning"));
            }
            context.RequestSample();
            return ok;
        }

        /// <summary>
        /// frame へ移ってからキーを登録する（右クリックの「ここへキー登録」）。
        /// フレームの移動で仮ポーズは設定に従って破棄されることがある（P1-POSE-03。Undo で戻せる）。
        /// </summary>
        public static bool KeyAtFrame(PanelContext context, int frame)
        {
            var session = context?.Session;
            if (session == null) return false;
            session.Viewport.Time.SetFrame(Mathf.Max(0, frame));
            return Key(context);
        }

        /// <summary>
        /// 未登録の変更（Pending）を破棄する（Undo 1 件で戻せる）。「未登録の変更を破棄しました（Ctrl+Z で戻せます）」を通知する。破棄したら true。
        /// </summary>
        public static bool DiscardPending(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            OperationResult result;
            if (context.Runtime != null && ReferenceEquals(context.Runtime.Session, session)) result = context.Runtime.DiscardPending();
            else
            {
                result = DiscardPendingOperation.Run(session);
                if (result.Executed) context.Report(result);
            }
            context.RequestSample();
            return result.Executed;
        }

        /// <summary>
        /// 選択したトラックの今の値（仮ポーズを含む。評価は作業モードに従う）を現在フレームにキーとして登録する。
        /// 新しい入口は <see cref="Key"/>（範囲 <see cref="KeyScope.Selection"/> がこれに近い）。互換のために残す。
        /// </summary>
        public static bool KeySelectedTracks(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            var values = new ChannelValues();
            float time = context.CurrentTime;
            var sampler = session.CreateSampler();
            foreach (var id in session.Viewport.Selection.Tracks)
            {
                if (!session.Document.TryGetTrack(id, out var track) || track.Passthrough) continue;
                if (session.Overrides.TryGetOverride(track.Channel, out float v)) values.Set(track.Channel, v);
                else if (sampler.TryEvaluate(track.Channel, time, out v)) values.Set(track.Channel, v);
            }
            if (values.Count == 0) return false;
            return context.Run(CommitOverridesOperation.Build(session.Document, values, context.CurrentFrame), removePending: true);
        }

        /// <summary>仮ポーズを現在フレームにキーとして登録する（<see cref="Key"/> の <see cref="KeyScope.Changed"/> と同じ範囲。互換のために残す）。</summary>
        public static bool KeyPending(PanelContext context)
        {
            var session = context?.Session;
            if (session == null || session.Overrides.IsEmpty) return false;
            var result = CommitOverridesOperation.Run(session);
            context.Report(result);
            return result.Executed;
        }

        /// <summary>現在フレームを delta だけ動かす。</summary>
        public static void StepFrame(PanelContext context, int delta)
        {
            var session = context?.Session;
            if (session == null) return;
            session.Viewport.Time.SetFrame(Mathf.Max(0, session.Viewport.Time.CurrentFrame + delta));
        }

        /// <summary>前（direction &lt; 0）/ 次のキーへ（対象は <see cref="KeyNavigation.ResolveTargetTracks(ViewportState)"/>）。移動したら true。</summary>
        public static bool JumpToKey(PanelContext context, int direction)
        {
            var session = context?.Session;
            if (session == null || direction == 0) return false;
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            int frame = session.Viewport.Time.CurrentFrame;
            var target = direction < 0
                ? KeyNavigation.FindPreviousKeyFrame(context.EditDocument, frame, tracks)
                : KeyNavigation.FindNextKeyFrame(context.EditDocument, frame, tracks);
            if (!target.HasValue) return false;
            session.Viewport.Time.SetFrame(target.Value);
            return true;
        }

        /// <summary>前後のキーの中間フレームへ（/）。移動したら true。</summary>
        public static bool JumpToMiddle(PanelContext context)
        {
            var session = context?.Session;
            if (session == null) return false;
            var tracks = KeyNavigation.ResolveTargetTracks(session.Viewport);
            var target = KeyNavigation.FindMiddleFrame(context.EditDocument, session.Viewport.Time.CurrentFrame, tracks);
            if (!target.HasValue) return false;
            session.Viewport.Time.SetFrame(target.Value);
            return true;
        }

        /// <summary>atFrame（含む）以降のキーを count フレーム後ろへずらす（<see cref="InsertFramesOperation"/>。Undo 1 件）。</summary>
        public static bool InsertFrames(PanelContext context, int atFrame, int count)
        {
            var session = context?.Session;
            if (session == null || count <= 0 || context.IsEditingLayer) return false;
            bool ok = context.Run(InsertFramesOperation.Build(session.Document, Mathf.Max(0, atFrame), count));
            context.RequestSample();
            return ok;
        }

        /// <summary>[startFrame, startFrame + count) のキーを消して後ろを詰める（<see cref="DeleteFramesOperation"/>。Undo 1 件）。</summary>
        public static bool DeleteFrames(PanelContext context, int startFrame, int count)
        {
            var session = context?.Session;
            if (session == null || count <= 0 || context.IsEditingLayer) return false;
            bool ok = context.Run(DeleteFramesOperation.Build(session.Document, Mathf.Max(0, startFrame), count));
            session.Viewport.Selection.PruneMissing(session.Document);
            context.RequestSample();
            return ok;
        }

        /// <summary>
        /// ポーズの列を動かす（まとめ行・グループの行のドラッグ。<see cref="MovePoseColumnOperation"/>。Undo 1 件）。
        /// 動かしたあとは、移動先の列のキーを選ぶ。
        /// </summary>
        public static bool MovePoseColumn(PanelContext context, int fromFrame, int toFrame, IReadOnlyList<TrackId> tracks = null)
        {
            var session = context?.Session;
            if (session == null) return false;
            var doc = context.EditDocument;
            bool ok = context.RunEdit(MovePoseColumnOperation.Build(doc, fromFrame, toFrame, tracks));
            doc = context.EditDocument;
            if (ok)
            {
                var keys = new List<KeyRef>();
                var members = new List<TrackId>();
                if (tracks != null && tracks.Count > 0) members.AddRange(tracks);
                else foreach (var t in doc.Tracks) members.Add(t.Id);
                TimelineView.CollectKeysAt(doc, members, FrameMath.FrameToTime(toFrame, doc.FrameRate), 0.5f / doc.FrameRate, keys);
                session.Viewport.Selection.SetKeys(keys);
            }
            else session.Viewport.Selection.PruneMissing(doc);
            context.RequestSample();
            return ok;
        }

        /// <summary>選んだキーを delta フレーム動かす（<see cref="KeyOperations.Move"/>）。動かしたキーを選び直す。</summary>
        public static bool MoveSelectedKeys(PanelContext context, int delta)
        {
            var session = context?.Session;
            if (session == null || delta == 0) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (keys.Count == 0) return false;
            var result = KeyOperations.Move(context.EditDocument, keys, delta);
            if (!context.RunEdit(result)) return false;
            var doc = context.EditDocument;
            float fps = doc.FrameRate;
            var moved = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                int i = track.Curve.FindKeyIndex(k.Time + delta / fps, 0.5f / fps);
                if (i >= 0) moved.Add(new KeyRef(k.Track, track.Curve[i].Time));
            }
            session.Viewport.Selection.SetKeys(moved);
            context.RequestSample();
            return true;
        }

        /// <summary>
        /// members の time の列のキーが全部選ばれていて、選択にそれ以外のキーが無いか
        /// （まとめ行・グループの行のドラッグをポーズの列の移動として扱う条件）。
        /// </summary>
        public static bool IsWholeColumnSelected(IReadOnlyClipDocument document, IReadOnlyList<TrackId> members, float time, SelectionState selection)
        {
            if (document == null || members == null || selection == null) return false;
            var column = new List<KeyRef>();
            TimelineView.CollectKeysAt(document, members, time, Curve.DefaultTimeTolerance, column);
            if (column.Count == 0 || column.Count != selection.Keys.Count) return false;
            foreach (var k in column) if (!selection.IsKeySelected(k)) return false;
            return true;
        }

        /// <summary>選んだキーのフレームの範囲（2 フレーム以上に広がっているときだけ true）。</summary>
        public static bool TryGetSelectedKeyRange(IReadOnlyClipDocument document, SelectionState selection, out int start, out int end)
        {
            start = int.MaxValue;
            end = int.MinValue;
            if (document == null || selection == null || selection.Keys.Count < 2) return false;
            float fps = document.FrameRate;
            foreach (var k in selection.Keys)
            {
                int f = FrameMath.TimeToNearestFrame(k.Time, fps);
                if (f < start) start = f;
                if (f > end) end = f;
            }
            return end > start;
        }

        /// <summary>
        /// 範囲 [start, end] の端をドラッグして newFrame に動かしたときの倍率（dragEnd なら終わりの端を、そうでなければ始まりの端を動かす。
        /// 支点は反対の端）。範囲が潰れるなら 0。
        /// </summary>
        public static float ComputeStretchFactor(int start, int end, bool dragEnd, int newFrame)
        {
            int oldSpan = end - start;
            if (oldSpan <= 0) return 1f;
            int newSpan = dragEnd ? newFrame - start : end - newFrame;
            if (newSpan <= 0) return 0f;
            return newSpan / (float)oldSpan;
        }

        /// <summary>選んだキーを pivotFrame を支点に factor 倍に伸縮する（<see cref="KeyOperations.Scale"/>。Undo 1 件）。伸縮したキーを選び直す。</summary>
        public static bool ScaleSelectedKeys(PanelContext context, int pivotFrame, float factor)
        {
            var session = context?.Session;
            if (session == null) return false;
            var keys = new List<KeyRef>(session.Viewport.Selection.Keys);
            if (keys.Count == 0) return false;
            var doc = context.EditDocument;
            if (!context.RunEdit(KeyOperations.Scale(doc, keys, pivotFrame, factor))) return false;
            doc = context.EditDocument;
            float fps = doc.FrameRate;
            float pivot = FrameMath.FrameToTime(pivotFrame, fps);
            var scaled = new List<KeyRef>();
            foreach (var k in keys)
            {
                if (!doc.TryGetTrack(k.Track, out var track)) continue;
                float t = FrameMath.SnapToFrame(pivot + (k.Time - pivot) * factor, fps);
                int i = track.Curve.FindKeyIndex(t, 0.5f / fps);
                if (i >= 0)
                {
                    var r = new KeyRef(k.Track, track.Curve[i].Time);
                    if (!scaled.Contains(r)) scaled.Add(r);
                }
            }
            session.Viewport.Selection.SetKeys(scaled);
            context.RequestSample();
            return true;
        }
    }
}
