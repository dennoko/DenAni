using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene ビューのタイムライン HUD（UI_UX_PLAN.md §4.2。C-05、C-06）。既定で Scene ビューの下端（下のツールバーの領域）に置く。
    /// 中身は <see cref="SceneHudView"/>（パネルの表示でも、横長のツールバーの表示でも同じもの）。
    /// </summary>
    [Overlay(typeof(SceneView), OverlayId, "DenAni Timeline", true,
        defaultDockZone = DockZone.BottomToolbar, defaultDockPosition = DockPosition.Bottom, defaultLayout = Layout.HorizontalToolbar)]
    public sealed class SceneTimelineHud : Overlay, ICreateHorizontalToolbar
    {
        public const string OverlayId = "denani-timeline";

        public override VisualElement CreatePanelContent() => new SceneHudView();

        public OverlayToolbar CreateHorizontalToolbarContent()
        {
            var toolbar = new OverlayToolbar();
            toolbar.Add(new SceneHudView());
            return toolbar;
        }
    }

    /// <summary>
    /// タイムライン HUD の中身。左から: 先頭へ、前のキーへ、1 フレーム前、再生/停止、1 フレーム後、次のキーへ、末尾へ、中間へ /
    /// スクラブバー（◆ と再生ヘッド）/ 「24 / 120F」/ 主ボタン「キー登録 (K)」と「未登録 N」/ 作業モードの切り替え。
    /// 2 段目に中割りスライダー（仕上げモードで、キーとキーの間にいるときだけ）。
    /// 表示の更新はセッションのイベント（時刻、ドキュメント、仮ポーズ、選択、作業モード）で行う。パネルに付いているときは
    /// 1 回の更新にまとめ（schedule）、セッションの差し替え（ドメインリロードなど）は低頻度の確認で拾う。
    /// </summary>
    public sealed class SceneHudView : VisualElement
    {
        private const long SessionCheckIntervalMs = 500;

        private readonly Label m_NoSession;
        private readonly VisualElement m_Content;
        private readonly VisualElement m_Row;
        private readonly Button m_First;
        private readonly Button m_PrevKey;
        private readonly Button m_PrevFrame;
        private readonly Button m_Play;
        private readonly Button m_NextFrame;
        private readonly Button m_NextKey;
        private readonly Button m_Last;
        private readonly Button m_Middle;
        private readonly SceneHudScrubBar m_Scrub;
        private readonly Label m_Frame;
        private readonly Button m_Key;
        private readonly Label m_Pending;
        private readonly Button m_Blocking;
        private readonly Button m_Refine;
        private readonly Button m_Step;
        private readonly VisualElement m_InbetweenRow;
        private readonly Slider m_InbetweenSlider;
        private readonly Label m_InbetweenValue;
        private readonly Label m_InbetweenRange;
        private readonly VisualElement m_InbetweenOptions;
        private readonly Button m_InbetweenParts;
        private readonly Button m_InbetweenEase;

        private EditSession m_Session;
        private SessionRuntime m_Runtime;
        private List<int> m_KeyFrames = new List<int>();
        private bool m_KeysDirty = true;
        private bool m_RefreshScheduled;
        private IVisualElementScheduledItem m_SessionCheck;
        private VisualElement m_SizeSource;
        private InbetweenOperation m_Inbetween;
        private bool m_InbetweenPointer;
        private int m_SliderFrame = int.MinValue;
        private float m_SliderValue;
        private StyleColor m_KeyDefaultBackground;

        public SceneHudView()
        {
            SceneUiText.EnsureRegistered();
            name = "denani-scene-hud";
            style.flexDirection = FlexDirection.Column;
            style.minWidth = SceneHudMath.MinHudWidth;

            m_NoSession = new Label();
            m_NoSession.style.unityTextAlign = TextAnchor.MiddleLeft;
            m_NoSession.style.opacity = 0.75f;
            m_NoSession.style.paddingLeft = 4;
            Add(m_NoSession);

            m_Content = new VisualElement();
            m_Content.style.flexDirection = FlexDirection.Column;
            Add(m_Content);

            m_Row = new VisualElement();
            m_Row.style.flexDirection = FlexDirection.Row;
            m_Row.style.alignItems = Align.Center;
            m_Row.style.flexWrap = Wrap.NoWrap;
            m_Content.Add(m_Row);

            m_First = SmallButton("|◀", () => SetFrame(0));
            m_PrevKey = SmallButton("◀◆", () => EditActions.JumpToKey(m_Session, m_Runtime, -1));
            m_PrevFrame = SmallButton("◁", () => EditActions.StepFrame(m_Session, m_Runtime, -1));
            m_Play = SmallButton("▶", () => EditActions.TogglePlay(m_Session, m_Runtime));
            m_Play.style.minWidth = 26;
            m_NextFrame = SmallButton("▷", () => EditActions.StepFrame(m_Session, m_Runtime, 1));
            m_NextKey = SmallButton("◆▶", () => EditActions.JumpToKey(m_Session, m_Runtime, 1));
            m_Last = SmallButton("▶|", () => SetFrame(m_Session != null ? m_Session.Document.LengthFrames : 0));
            m_Middle = SmallButton(string.Empty, () => EditActions.JumpToMiddle(m_Session, m_Runtime));
            foreach (var b in new[] { m_First, m_PrevKey, m_PrevFrame, m_Play, m_NextFrame, m_NextKey, m_Last, m_Middle }) m_Row.Add(b);

            m_Scrub = new SceneHudScrubBar(OnScrub);
            m_Scrub.style.flexGrow = 1;
            m_Scrub.style.flexShrink = 1;
            m_Scrub.style.minWidth = 60;
            m_Scrub.style.marginLeft = 4;
            m_Scrub.style.marginRight = 4;
            m_Row.Add(m_Scrub);

            m_Frame = new Label();
            m_Frame.style.minWidth = 64;
            m_Frame.style.unityTextAlign = TextAnchor.MiddleCenter;
            m_Frame.style.flexShrink = 0;
            m_Row.Add(m_Frame);

            m_Key = new Button { name = "denani-hud-key" };
            m_Key.clickable = new Clickable(OnKeyClicked);
            m_Key.style.unityFontStyleAndWeight = FontStyle.Bold;
            m_Key.style.flexShrink = 0;
            m_Key.style.marginLeft = 4;
            m_KeyDefaultBackground = m_Key.style.backgroundColor;
            m_Row.Add(m_Key);

            m_Pending = new Label();
            m_Pending.style.color = UiColors.Pending;
            m_Pending.style.unityFontStyleAndWeight = FontStyle.Bold;
            m_Pending.style.unityTextAlign = TextAnchor.MiddleLeft;
            m_Pending.style.minWidth = 56;
            m_Pending.style.flexShrink = 0;
            m_Row.Add(m_Pending);

            var segment = new VisualElement();
            segment.style.flexDirection = FlexDirection.Row;
            segment.style.flexShrink = 0;
            segment.style.marginLeft = 4;
            m_Blocking = new Button(() => SetMode(WorkMode.Blocking));
            m_Refine = new Button(() => SetMode(WorkMode.Refine));
            m_Blocking.style.marginRight = 0;
            m_Blocking.style.borderTopRightRadius = 0;
            m_Blocking.style.borderBottomRightRadius = 0;
            m_Refine.style.marginLeft = 0;
            m_Refine.style.borderTopLeftRadius = 0;
            m_Refine.style.borderBottomLeftRadius = 0;
            segment.Add(m_Blocking);
            segment.Add(m_Refine);
            m_Row.Add(segment);

            // ブロッキングの階段表示（既定 OFF = 補間して表示）。ブロッキングのときだけ出す
            m_Step = new Button(ToggleStep) { name = "denani-hud-step" };
            m_Step.style.flexShrink = 0;
            m_Step.style.marginLeft = 2;
            m_Row.Add(m_Step);

            // 2 段目: 中割り
            m_InbetweenRow = new VisualElement();
            m_InbetweenRow.style.flexDirection = FlexDirection.Row;
            m_InbetweenRow.style.alignItems = Align.Center;
            m_InbetweenRow.style.marginTop = 2;
            m_InbetweenSlider = new Slider(0f, 100f);
            m_InbetweenSlider.style.flexGrow = 1;
            m_InbetweenSlider.style.minWidth = 120;
            m_InbetweenSlider.style.maxWidth = 480;
            m_InbetweenSlider.RegisterCallback<PointerDownEvent>(_ => BeginInbetween(), TrickleDown.TrickleDown);
            m_InbetweenSlider.RegisterCallback<PointerUpEvent>(_ => FinishInbetween(), TrickleDown.TrickleDown);
            m_InbetweenSlider.RegisterCallback<PointerCaptureOutEvent>(_ => FinishInbetween(), TrickleDown.TrickleDown);
            m_InbetweenSlider.RegisterValueChangedCallback(e => OnInbetweenValue(e.newValue));
            m_InbetweenValue = new Label();
            m_InbetweenValue.style.minWidth = 40;
            m_InbetweenValue.style.unityTextAlign = TextAnchor.MiddleRight;
            m_InbetweenRange = new Label();
            m_InbetweenRange.style.opacity = 0.7f;
            m_InbetweenRange.style.marginLeft = 6;
            m_InbetweenRow.Add(m_InbetweenSlider);
            m_InbetweenRow.Add(m_InbetweenValue);
            m_InbetweenRow.Add(m_InbetweenRange);
            // 中割りの設定の入れ物（スライダーの右。IM6 の「対象の部位」。IM3 の「緩急」のドロップダウンもここに足す）
            m_InbetweenOptions = new VisualElement { name = "denani-hud-inbetween-options" };
            m_InbetweenOptions.style.flexDirection = FlexDirection.Row;
            m_InbetweenOptions.style.alignItems = Align.Center;
            m_InbetweenOptions.style.flexShrink = 0;
            m_InbetweenParts = new Button(OpenInbetweenPartsMenu) { name = "denani-hud-inbetween-parts" };
            m_InbetweenParts.style.marginLeft = 4;
            m_InbetweenOptions.Add(m_InbetweenParts);
            // 緩急（IM3）: 中割りの進み方（スライダーの t を ease で変換して中割りに渡す）
            m_InbetweenEase = new Button(OpenInbetweenEaseMenu) { name = "denani-hud-inbetween-ease" };
            m_InbetweenEase.style.marginLeft = 4;
            m_InbetweenOptions.Add(m_InbetweenEase);
            m_InbetweenRow.Add(m_InbetweenOptions);
            m_Content.Add(m_InbetweenRow);

            ApplyTexts();
            RegisterCallback<AttachToPanelEvent>(OnAttach);
            RegisterCallback<DetachFromPanelEvent>(OnDetach);
            Bind(SessionService.Current, SessionService.CurrentRuntime);
        }

        // ---------------- テスト用の公開 ----------------

        /// <summary>結び付いているセッション（無ければ null）。</summary>
        public EditSession Session => m_Session;
        /// <summary>中身（セッションがあるときに表示）。</summary>
        public VisualElement Content => m_Content;
        /// <summary>セッションが無いときの案内。</summary>
        public Label NoSessionLabel => m_NoSession;
        /// <summary>キー登録のボタン。</summary>
        public Button KeyButton => m_Key;
        /// <summary>「未登録 N」。</summary>
        public Label PendingLabel => m_Pending;
        /// <summary>「24 / 120F」。</summary>
        public Label FrameLabel => m_Frame;
        /// <summary>中割りの段。</summary>
        public VisualElement InbetweenRow => m_InbetweenRow;
        /// <summary>中割りの段の設定の入れ物（対象の部位のボタンなど。ほかの設定の項目もここに足す）。</summary>
        public VisualElement InbetweenOptions => m_InbetweenOptions;
        /// <summary>中割りの対象の部位のボタン。</summary>
        public Button InbetweenPartsButton => m_InbetweenParts;
        /// <summary>中割りの緩急のボタン。</summary>
        public Button InbetweenEaseButton => m_InbetweenEase;
        /// <summary>ブロッキングの階段表示の切り替え。</summary>
        public Button StepButton => m_Step;
        /// <summary>スクラブバー。</summary>
        public SceneHudScrubBar ScrubBar => m_Scrub;
        /// <summary>◆ のフレーム（最後に更新したもの）。</summary>
        public IReadOnlyList<int> KeyFrames => m_KeyFrames;

        /// <summary>セッションに結び付ける（null で外す）。runtime は通知と再サンプリングに使う（null 可）。</summary>
        public void Bind(EditSession session, SessionRuntime runtime)
        {
            if (ReferenceEquals(session, m_Session))
            {
                m_Runtime = runtime;
                Refresh();
                return;
            }
            Unbind();
            m_Session = session;
            m_Runtime = runtime;
            if (session != null)
            {
                session.DocumentChanged += OnDocumentChanged;
                session.DocumentReplaced += OnDocumentReplaced;
                session.Viewport.Time.Changed += OnTimeChanged;
                session.Viewport.Selection.Changed += OnSelectionChanged;
                session.Overrides.Changed += OnOverridesChanged;
                session.Viewport.WorkModeChanged += OnWorkModeChanged;
                session.Viewport.StepInBlockingChanged += OnWorkModeChanged;
            }
            m_KeysDirty = true;
            Refresh();
        }

        private void Unbind()
        {
            CancelInbetween();
            var s = m_Session;
            if (s != null)
            {
                s.DocumentChanged -= OnDocumentChanged;
                s.DocumentReplaced -= OnDocumentReplaced;
                s.Viewport.Time.Changed -= OnTimeChanged;
                s.Viewport.Selection.Changed -= OnSelectionChanged;
                s.Overrides.Changed -= OnOverridesChanged;
                s.Viewport.WorkModeChanged -= OnWorkModeChanged;
                s.Viewport.StepInBlockingChanged -= OnWorkModeChanged;
            }
            m_Session = null;
            m_Runtime = null;
        }

        // ---------------- パネルへの出入り ----------------

        private void OnAttach(AttachToPanelEvent e)
        {
            SessionHost.CurrentChanged += OnCurrentSessionChanged;
            L10n.Changed += OnLanguageChanged;
            Bind(SessionService.Current, SessionService.CurrentRuntime);
            m_SessionCheck = schedule.Execute(CheckSession).Every(SessionCheckIntervalMs);
            m_SizeSource = panel?.visualTree;
            m_SizeSource?.RegisterCallback<GeometryChangedEvent>(OnSizeChanged);
            UpdateWidth();
        }

        private void OnDetach(DetachFromPanelEvent e)
        {
            SessionHost.CurrentChanged -= OnCurrentSessionChanged;
            L10n.Changed -= OnLanguageChanged;
            m_SessionCheck?.Pause();
            m_SessionCheck = null;
            m_SizeSource?.UnregisterCallback<GeometryChangedEvent>(OnSizeChanged);
            m_SizeSource = null;
            Unbind();
        }

        private void OnCurrentSessionChanged(EditSession session) => Bind(SessionService.Current, SessionService.CurrentRuntime);

        private void CheckSession()
        {
            var current = SessionService.Current;
            if (!ReferenceEquals(current, m_Session) || (current != null && !ReferenceEquals(SessionService.CurrentRuntime, m_Runtime)))
                Bind(current, SessionService.CurrentRuntime);
        }

        private void OnLanguageChanged()
        {
            ApplyTexts();
            Refresh();
        }

        private void OnSizeChanged(GeometryChangedEvent e) => UpdateWidth();

        private void UpdateWidth()
        {
            if (m_SizeSource == null) return;
            float w = m_SizeSource.layout.width;
            if (float.IsNaN(w) || w <= 0f) return;
            float target = SceneHudMath.ComputeHudWidth(w);
            if (Mathf.Abs(resolvedStyle.width - target) > 0.5f) style.width = target;
        }

        // ---------------- セッションのイベント ----------------

        private void OnDocumentChanged(DocumentChangedEventArgs e)
        {
            m_KeysDirty = true;
            RequestRefresh();
        }

        private void OnDocumentReplaced()
        {
            m_KeysDirty = true;
            RequestRefresh();
        }

        private void OnTimeChanged() => RequestRefresh();

        private void OnSelectionChanged()
        {
            m_KeysDirty = true;
            RequestRefresh();
        }

        private void OnOverridesChanged(OverrideChangedEventArgs e)
        {
            // BoneStateQuery も同じイベントで印を付けるが、こちらが先に呼ばれることがあるので明示的に捨てる
            if (m_Session != null) BoneStateQuery.For(m_Session).Invalidate();
            RequestRefresh();
        }

        private void OnWorkModeChanged()
        {
            m_KeysDirty = true;
            RequestRefresh();
        }

        /// <summary>表示の更新を頼む（パネルに付いていれば次の更新でまとめて 1 回。付いていなければすぐ）。</summary>
        private void RequestRefresh()
        {
            if (panel == null)
            {
                Refresh();
                return;
            }
            if (m_RefreshScheduled) return;
            m_RefreshScheduled = true;
            schedule.Execute(() =>
            {
                m_RefreshScheduled = false;
                Refresh();
            });
        }

        // ---------------- 表示 ----------------

        private void ApplyTexts()
        {
            m_NoSession.text = SceneUiText.Get("ui.scene.hud.noSession");
            m_First.tooltip = SceneUiText.Get("ui.scene.hud.first.tooltip");
            m_PrevKey.tooltip = SceneUiText.Get("ui.scene.hud.prevKey.tooltip");
            m_PrevFrame.tooltip = SceneUiText.Get("ui.scene.hud.prevFrame.tooltip");
            m_NextFrame.tooltip = SceneUiText.Get("ui.scene.hud.nextFrame.tooltip");
            m_NextKey.tooltip = SceneUiText.Get("ui.scene.hud.nextKey.tooltip");
            m_Last.tooltip = SceneUiText.Get("ui.scene.hud.last.tooltip");
            m_Middle.text = SceneUiText.Get("ui.scene.hud.middle");
            m_Middle.tooltip = SceneUiText.Get("ui.scene.hud.middle.tooltip");
            m_Scrub.tooltip = SceneUiText.Get("ui.scene.hud.scrub.tooltip");
            m_Frame.tooltip = SceneUiText.Get("ui.scene.hud.frame.tooltip");
            m_Key.text = SceneUiText.Get("ui.scene.hud.key");
            m_Key.tooltip = SceneUiText.Get("ui.scene.hud.key.tooltip");
            m_Pending.tooltip = SceneUiText.Get("ui.scene.hud.pending.tooltip");
            m_Blocking.text = SceneUiText.Get("ui.scene.hud.blocking");
            m_Blocking.tooltip = SceneUiText.Get("ui.scene.hud.blocking.tooltip");
            m_Refine.text = SceneUiText.Get("ui.scene.hud.refine");
            m_Refine.tooltip = SceneUiText.Get("ui.scene.hud.refine.tooltip");
            m_Step.text = SceneUiText.Get("ui.scene.hud.step");
            m_Step.tooltip = SceneUiText.Get("ui.scene.hud.step.tooltip");
            m_InbetweenSlider.label = SceneUiText.Get("ui.scene.hud.inbetween");
            m_InbetweenSlider.tooltip = SceneUiText.Get("ui.scene.hud.inbetween.tooltip");
            UpdateInbetweenPartsButton();
            UpdateInbetweenEaseButton();
        }

        /// <summary>今の状態で表示を作り直す。</summary>
        public void Refresh()
        {
            var session = m_Session;
            bool has = session != null && session.Phase != Core.Lifecycle.SessionPhase.Closed;
            m_NoSession.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
            m_Content.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            m_Content.SetEnabled(has);
            if (!has)
            {
                m_KeyFrames.Clear();
                return;
            }

            var doc = session.Document;
            var time = session.Viewport.Time;
            int frame = time.CurrentFrame;
            if (m_KeysDirty)
            {
                m_KeysDirty = false;
                m_KeyFrames = SceneHudMath.CollectDiamonds(doc, session.Viewport);
            }

            // トランスポート
            bool playing = time.IsPlaying;
            m_Play.text = playing ? "■" : "▶";
            m_Play.tooltip = SceneUiText.Get(playing ? "ui.scene.hud.stop.tooltip" : "ui.scene.hud.play.tooltip");
            m_PrevKey.SetEnabled(KeyNavigation.FindPrevious(m_KeyFrames, frame).HasValue);
            m_NextKey.SetEnabled(KeyNavigation.FindNext(m_KeyFrames, frame).HasValue);
            m_Middle.SetEnabled(KeyNavigation.FindMiddle(m_KeyFrames, frame).HasValue);

            // スクラブバーとフレーム
            m_Scrub.SetState(doc.LengthFrames, frame, m_KeyFrames);
            m_Frame.text = SceneUiText.Format("ui.scene.hud.frame", frame, doc.LengthFrames);

            // キー登録と未登録の件数
            var query = BoneStateQuery.For(session);
            int pending = SceneHudMath.DisplayPendingCount(query.PendingBoneCount, query.PendingChannelCount);
            bool hasPending = pending > 0;
            m_Key.style.backgroundColor = hasPending ? new StyleColor(UiColors.Accent) : m_KeyDefaultBackground;
            m_Key.style.color = hasPending ? new StyleColor(Color.white) : new StyleColor(StyleKeyword.Null);
            m_Pending.text = hasPending ? SceneUiText.Format("ui.scene.hud.pending", pending) : string.Empty;
            m_Pending.style.display = hasPending ? DisplayStyle.Flex : DisplayStyle.None;

            // 作業モード
            var mode = session.Viewport.WorkMode;
            StyleSegment(m_Blocking, mode == WorkMode.Blocking);
            StyleSegment(m_Refine, mode == WorkMode.Refine);
            m_Step.style.display = mode == WorkMode.Blocking ? DisplayStyle.Flex : DisplayStyle.None;
            StyleSegment(m_Step, session.Viewport.StepInBlocking);

            // 中割り
            // Humanoid のほか、Generic の Transform や BlendShape のトラックがあるクリップでも中割りできる（IM6）
            bool humanoid = PoseChannelSets.IsHumanoid(session) || HasNonHumanoidTracks(session);
            bool showInbetween = m_Inbetween != null || SceneHudMath.ShouldShowInbetween(mode, humanoid, m_KeyFrames, frame);
            m_InbetweenRow.style.display = showInbetween ? DisplayStyle.Flex : DisplayStyle.None;
            if (showInbetween && m_Inbetween == null && KeyNavigation.TryGetSurroundingKeys(m_KeyFrames, frame, out int prev, out int next))
            {
                float value = frame == m_SliderFrame ? m_SliderValue : SceneHudMath.LinearT(prev, next, frame) * 100f;
                m_InbetweenSlider.SetValueWithoutNotify(value);
                m_InbetweenValue.text = Mathf.RoundToInt(value) + "%";
                m_InbetweenRange.text = SceneUiText.Format("ui.scene.hud.inbetween.range", prev, next);
            }
        }

        private static void StyleSegment(Button button, bool selected)
        {
            button.style.backgroundColor = selected ? new StyleColor(UiColors.WithAlpha(UiColors.Accent, 0.85f)) : new StyleColor(StyleKeyword.Null);
            button.style.color = selected ? new StyleColor(Color.white) : new StyleColor(StyleKeyword.Null);
            button.style.unityFontStyleAndWeight = selected ? FontStyle.Bold : FontStyle.Normal;
        }

        private static Button SmallButton(string text, Action action)
        {
            var b = new Button(action) { text = text };
            b.style.minWidth = 22;
            b.style.paddingLeft = 3;
            b.style.paddingRight = 3;
            b.style.marginLeft = 1;
            b.style.marginRight = 1;
            b.style.flexShrink = 0;
            return b;
        }

        // ---------------- 操作 ----------------

        private bool CanRun => EditActions.CanRun(m_Session, m_Runtime);

        private void SetFrame(int frame)
        {
            if (!CanRun) return;
            m_Session.Viewport.Time.SetFrame(Math.Max(0, frame));
        }

        private void OnScrub(int frame, bool begin)
        {
            if (!CanRun) return;
            var time = m_Session.Viewport.Time;
            if (begin && time.IsPlaying) time.SetPlaying(false);
            time.SetFrame(Math.Max(0, frame));
        }

        private void OnKeyClicked(EventBase evt)
        {
            bool shift = false;
            if (evt is IPointerEvent pe) shift = pe.shiftKey;
            else if (evt is IMouseEvent me) shift = me.shiftKey;
            else if (evt?.imguiEvent != null) shift = evt.imguiEvent.shift;
            EditActions.Key(m_Session, m_Runtime, shift ? KeyScope.FullBody : KeyScope.Default);
        }

        private void SetMode(WorkMode mode)
        {
            if (!CanRun) return;
            if (m_Session.Viewport.SetWorkMode(mode)) m_Runtime?.RequestSample();
        }

        private void ToggleStep()
        {
            if (!CanRun) return;
            EditActions.ToggleStepInBlocking(m_Session, m_Runtime);
        }

        // ---------------- 中割り ----------------

        private void BeginInbetween()
        {
            m_InbetweenPointer = true;
            if (m_Inbetween != null || !CanRun) return;
            var result = InbetweenOperation.TryBegin(m_Session, (PoseParts)DenAniUserPrefs.InbetweenParts, out var op);
            if (op == null)
            {
                EditActions.Report(m_Runtime, result);
                return;
            }
            m_Inbetween = op;
            m_SliderFrame = op.Frame;
            SceneDragState.Begin(this, () =>
            {
                // ポインタは押したままなので m_InbetweenPointer は離すまで保つ（残りのドラッグで確定しないように）
                m_Inbetween?.Cancel();
                m_Inbetween = null;
                m_SliderFrame = int.MinValue;
                m_Runtime?.RequestSample();
                RequestRefresh();
            });
        }

        private void OnInbetweenValue(float value)
        {
            m_SliderValue = value;
            m_InbetweenValue.text = Mathf.RoundToInt(value) + "%";
            float t = InbetweenEaseT(value / 100f);
            if (m_Inbetween != null)
            {
                m_Inbetween.Update(t);
                m_Runtime?.RequestSample();
                return;
            }
            if (m_InbetweenPointer || !CanRun) return;
            // キーボードなどポインタ以外の変更はすぐに確定する
            m_SliderFrame = m_Session.Viewport.Time.CurrentFrame;
            EditActions.Report(m_Runtime, InbetweenOperation.Apply(m_Session, t, DenAniUserPrefs.AutoKey, (PoseParts)DenAniUserPrefs.InbetweenParts));
            m_Runtime?.RequestSample();
        }

        private void FinishInbetween()
        {
            m_InbetweenPointer = false;
            var op = m_Inbetween;
            if (op == null) return;
            m_Inbetween = null;
            SceneDragState.End(this);
            if (m_Session != null)
            {
                var result = op.Complete(m_Session, DenAniUserPrefs.AutoKey);
                EditActions.Report(m_Runtime, result);
            }
            else op.Cancel();
            m_Runtime?.RequestSample();
            RequestRefresh();
        }

        private static readonly PoseParts[] s_PartGroups =
        {
            PoseParts.Root | PoseParts.Torso, PoseParts.Arms, PoseParts.Legs, PoseParts.Fingers, PoseParts.Expression, PoseParts.Other,
        };
        private static readonly string[] s_PartKeys = { "torso", "arms", "legs", "fingers", "expression", "other" };

        private static bool HasNonHumanoidTracks(EditSession session)
        {
            foreach (var t in session.Document.Tracks)
                if (!t.Passthrough && t.Channel.Kind == Dennokoworks.DenAni.Model.Channels.ChannelKind.Binding && !t.Channel.Binding.IsActiveToggle) return true;
            return false;
        }

        private void OpenInbetweenPartsMenu()
        {
            var menu = new GenericMenu();
            for (int i = 0; i < s_PartGroups.Length; i++)
            {
                var group = s_PartGroups[i];
                bool on = (DenAniUserPrefs.InbetweenParts & (int)group) != 0;
                menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.hud.inbetween.part." + s_PartKeys[i])), on, () =>
                {
                    int bits = DenAniUserPrefs.InbetweenParts;
                    bits = on ? bits & ~(int)group : bits | (int)group;
                    if ((bits & (int)PoseParts.All) == 0) return; // 1 つは残す
                    DenAniUserPrefs.InbetweenParts = bits;
                    UpdateInbetweenPartsButton();
                });
            }
            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent(SceneUiText.Get("ui.scene.hud.inbetween.part.all")), DenAniUserPrefs.InbetweenParts == (int)PoseParts.All, () =>
            {
                DenAniUserPrefs.InbetweenParts = (int)PoseParts.All;
                UpdateInbetweenPartsButton();
            });
            menu.DropDown(m_InbetweenParts.worldBound);
        }

        /// <summary>スライダーの位置（0..1）に、選んだ緩急を掛けた中割りの t。「なし」ならそのまま。</summary>
        internal static float InbetweenEaseT(float t)
        {
            int index = DenAniUserPrefs.InbetweenEase;
            if (index <= 0 || index > EasePresets.All.Count) return t;
            return EaseMath.Remap(EasePresets.All[index - 1].Ease, t);
        }

        private void OpenInbetweenEaseMenu()
        {
            var menu = new GenericMenu();
            int current = DenAniUserPrefs.InbetweenEase;
            menu.AddItem(new GUIContent(SceneUiText.Get("ease.preset.none")), current == 0, () => SetInbetweenEase(0));
            for (int i = 0; i < EasePresets.All.Count; i++)
            {
                int index = i + 1;
                menu.AddItem(new GUIContent(SceneUiText.Get("ease.preset." + EasePresets.All[i].Id)), current == index, () => SetInbetweenEase(index));
            }
            menu.DropDown(m_InbetweenEase.worldBound);
        }

        private void SetInbetweenEase(int index)
        {
            DenAniUserPrefs.InbetweenEase = index;
            UpdateInbetweenEaseButton();
        }

        private void UpdateInbetweenEaseButton()
        {
            int index = DenAniUserPrefs.InbetweenEase;
            string name = index <= 0 ? SceneUiText.Get("ease.preset.none") : SceneUiText.Get("ease.preset." + EasePresets.All[index - 1].Id);
            m_InbetweenEase.text = SceneUiText.Get("ui.scene.hud.inbetween.ease") + ": " + name + " ▾";
            m_InbetweenEase.tooltip = SceneUiText.Get("ui.scene.hud.inbetween.ease.tooltip");
        }

        private void UpdateInbetweenPartsButton()
        {
            int bits = DenAniUserPrefs.InbetweenParts;
            bool all = bits == (int)PoseParts.All;
            m_InbetweenParts.text = SceneUiText.Get("ui.scene.hud.inbetween.parts") + (all ? string.Empty : "*") + " ▾";
            m_InbetweenParts.tooltip = SceneUiText.Get("ui.scene.hud.inbetween.parts.tooltip");
        }

        private void CancelInbetween()
        {
            m_InbetweenPointer = false;
            if (m_Inbetween == null) return;
            SceneDragState.End(this);
            m_Inbetween.Cancel();
            m_Inbetween = null;
        }
    }

    /// <summary>
    /// HUD のスクラブバー: キーの位置の ◆ と再生ヘッドを描き、クリックかドラッグでフレームを動かす。◆ を押すとそのキーへ移動する。
    /// 座標の計算は <see cref="SceneHudMath"/>。
    /// </summary>
    public sealed class SceneHudScrubBar : VisualElement
    {
        private static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.18f);
        private static readonly Color RangeColor = new Color(1f, 1f, 1f, 0.08f);

        private readonly Action<int, bool> m_OnScrub;
        private int m_Length = 1;
        private int m_Frame;
        private IReadOnlyList<int> m_Keys = Array.Empty<int>();

        /// <summary>onScrub(フレーム, 押した瞬間か)。</summary>
        public SceneHudScrubBar(Action<int, bool> onScrub)
        {
            m_OnScrub = onScrub;
            style.height = 20;
            style.minHeight = 20;
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
        }

        /// <summary>長さ（フレーム）。</summary>
        public int LengthFrames => m_Length;
        /// <summary>再生ヘッドのフレーム。</summary>
        public int CurrentFrame => m_Frame;

        /// <summary>表示の状態を変える（変わったら描き直す）。</summary>
        public void SetState(int lengthFrames, int frame, IReadOnlyList<int> keyFrames)
        {
            m_Length = lengthFrames;
            m_Frame = frame;
            m_Keys = keyFrames ?? Array.Empty<int>();
            MarkDirtyRepaint();
        }

        private float Width => float.IsNaN(contentRect.width) ? 0f : contentRect.width;

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 0) return;
            float x = e.localPosition.x;
            var hit = SceneHudMath.HitDiamond(m_Keys, x, m_Length, Width);
            int frame = hit ?? SceneHudMath.XToFrame(x, m_Length, Width);
            this.CapturePointer(e.pointerId);
            m_OnScrub?.Invoke(frame, true);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            m_OnScrub?.Invoke(SceneHudMath.XToFrame(e.localPosition.x, m_Length, Width), false);
            e.StopPropagation();
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) return;
            this.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        private void Draw(MeshGenerationContext mgc)
        {
            var rect = contentRect;
            float w = rect.width, h = rect.height;
            if (float.IsNaN(w) || w <= 0f || h <= 0f) return;
            var p = mgc.painter2D;
            float mid = h * 0.5f;
            float left = SceneHudMath.FrameToX(0, m_Length, w);
            float right = SceneHudMath.FrameToX(m_Length, m_Length, w);

            // 範囲の帯と線
            p.fillColor = RangeColor;
            p.BeginPath();
            p.MoveTo(new Vector2(left, 2f));
            p.LineTo(new Vector2(right, 2f));
            p.LineTo(new Vector2(right, h - 2f));
            p.LineTo(new Vector2(left, h - 2f));
            p.ClosePath();
            p.Fill();
            p.strokeColor = TrackColor;
            p.lineWidth = 2f;
            p.BeginPath();
            p.MoveTo(new Vector2(left, mid));
            p.LineTo(new Vector2(right, mid));
            p.Stroke();

            // ◆
            int length = SceneHudMath.EffectiveLength(m_Length);
            float r = 4.5f;
            for (int i = 0; i < m_Keys.Count; i++)
            {
                int f = m_Keys[i];
                if (f < 0 || f > length) continue;
                float x = SceneHudMath.FrameToX(f, m_Length, w);
                p.fillColor = f == m_Frame ? UiColors.Selected : UiColors.Keyed;
                p.BeginPath();
                p.MoveTo(new Vector2(x, mid - r));
                p.LineTo(new Vector2(x + r, mid));
                p.LineTo(new Vector2(x, mid + r));
                p.LineTo(new Vector2(x - r, mid));
                p.ClosePath();
                p.Fill();
            }

            // 再生ヘッド
            float hx = SceneHudMath.FrameToX(m_Frame, m_Length, w);
            p.strokeColor = UiColors.Accent;
            p.lineWidth = 2f;
            p.BeginPath();
            p.MoveTo(new Vector2(hx, 0f));
            p.LineTo(new Vector2(hx, h));
            p.Stroke();
            p.fillColor = UiColors.Accent;
            p.BeginPath();
            p.MoveTo(new Vector2(hx - 4f, 0f));
            p.LineTo(new Vector2(hx + 4f, 0f));
            p.LineTo(new Vector2(hx, 5f));
            p.ClosePath();
            p.Fill();
        }
    }
}
