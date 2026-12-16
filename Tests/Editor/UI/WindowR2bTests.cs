using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Editor.UI.Window;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Core;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>R2b: ステータスバーのヒント、作業モードの表示の規則、保存の状態、ルーラーの間隔（純粋な関数）。</summary>
    public class WindowRuleTests
    {
        private static StatusHintState Ready(WorkMode mode = WorkMode.Blocking) =>
            new StatusHintState { HasSession = true, HasKeys = true, Mode = mode };

        [Test]
        public void StatusHint_FollowsThePriority()
        {
            Assert.AreEqual(UiText.Get("ui.hint.noSession"), StatusHints.GetHint(new StatusHintState()));

            var s = Ready();
            s.Suspended = true;
            s.Playing = true;
            s.PendingCount = 3;
            Assert.AreEqual(UiText.Get("ui.hint.suspended"), StatusHints.GetHint(s));
            s.Suspended = false;
            Assert.AreEqual(UiText.Get("ui.hint.playing"), StatusHints.GetHint(s));
            s.Playing = false;
            Assert.AreEqual(UiText.Format("ui.hint.pending", 3), StatusHints.GetHint(s));
            s.PendingCount = 0;
            s.HasKeys = false;
            Assert.AreEqual(UiText.Get("ui.timeline.emptyGuide"), StatusHints.GetHint(s));
            s.HasKeys = true;
            Assert.AreEqual(UiText.Get("ui.hint.blocking"), StatusHints.GetHint(s));
            s.Mode = WorkMode.Refine;
            Assert.AreEqual(UiText.Get("ui.hint.refine"), StatusHints.GetHint(s));
            s.CanInbetween = true;
            Assert.AreEqual(UiText.Get("ui.hint.refineBetween"), StatusHints.GetHint(s));

            foreach (var key in new[] { "ui.hint.noSession", "ui.hint.suspended", "ui.hint.playing", "ui.hint.pending", "ui.hint.blocking", "ui.hint.refine", "ui.hint.refineBetween", "ui.timeline.emptyGuide" })
                Assert.IsTrue(Editor.Core.Localization.L10n.Contains(key), key);
        }

        [Test]
        public void Notification_WinsForAWhile()
        {
            Assert.AreEqual("saved", StatusHints.Choose("saved", 0.5, "hint"));
            Assert.AreEqual("hint", StatusHints.Choose("saved", StatusHints.NotificationSeconds + 0.1, "hint"));
            Assert.AreEqual("hint", StatusHints.Choose(null, 0.0, "hint"));
            Assert.AreEqual("hint", StatusHints.Choose("", 0.0, "hint"));
            Assert.AreEqual(string.Empty, StatusHints.Choose(null, 0.0, null));
        }

        [Test]
        public void WorkModeView_DefaultsAndUserChoice()
        {
            Assert.IsFalse(WorkModeViewRules.DefaultCurveOpen(WorkMode.Blocking));
            Assert.IsTrue(WorkModeViewRules.DefaultCurveOpen(WorkMode.Refine));
            Assert.IsFalse(WorkModeViewRules.DefaultTracksExpanded(WorkMode.Blocking));
            Assert.IsTrue(WorkModeViewRules.DefaultTracksExpanded(WorkMode.Refine));
            Assert.IsFalse(WorkModeViewRules.IsCurveOpen(WorkMode.Blocking, WorkModeViewRules.NoChoice));
            Assert.IsTrue(WorkModeViewRules.IsCurveOpen(WorkMode.Blocking, 1));
            Assert.IsFalse(WorkModeViewRules.IsCurveOpen(WorkMode.Refine, 0));
        }

        [Test]
        public void SaveIndicator_HasAColorAndTooltipPerState()
        {
            var colors = new List<Color>
            {
                SaveIndicator.GetColor(SaveStatus.Saved, false),
                SaveIndicator.GetColor(SaveStatus.Unsaved, false),
                SaveIndicator.GetColor(SaveStatus.Waiting, false),
                SaveIndicator.GetColor(SaveStatus.Paused, false),
                SaveIndicator.GetColor(SaveStatus.Saved, true),
            };
            Assert.AreEqual(colors.Count, colors.Distinct().Count(), "every state has its own color");
            foreach (SaveStatus status in System.Enum.GetValues(typeof(SaveStatus)))
                Assert.IsFalse(string.IsNullOrEmpty(SaveIndicator.GetTooltip(status, false)), status.ToString());
            StringAssert.Contains("Play", SaveIndicator.GetTooltip(SaveStatus.Unsaved, true, "Play Mode"));
        }

        [Test]
        public void RulerIntervals_SkipCrowdedPairs()
        {
            var frames = new[] { 0, 2, 20, 50 };
            var wide = RulerIntervals.Compute(frames, 12f);
            CollectionAssert.AreEqual(new[] { (0, 2), (2, 20), (20, 50) }, wide);
            var narrow = RulerIntervals.Compute(frames, 2f);
            CollectionAssert.AreEqual(new[] { (2, 20), (20, 50) }, narrow, "2 frames × 2 px is too narrow");
            Assert.AreEqual(0, RulerIntervals.Compute(frames, 0.5f).Count);
            Assert.AreEqual(0, RulerIntervals.Compute(new[] { 5 }, 10f).Count);
        }

        [Test]
        public void StretchFactor_FromTheDraggedEdge()
        {
            Assert.AreEqual(2f, TimelineCommands.ComputeStretchFactor(10, 20, true, 30), 1e-6f);
            Assert.AreEqual(0.5f, TimelineCommands.ComputeStretchFactor(10, 20, true, 15), 1e-6f);
            Assert.AreEqual(2f, TimelineCommands.ComputeStretchFactor(10, 20, false, 0), 1e-6f);
            Assert.AreEqual(0f, TimelineCommands.ComputeStretchFactor(10, 20, true, 10), "collapsed range");
            Assert.AreEqual(1f, TimelineCommands.ComputeStretchFactor(10, 10, true, 30), "empty range");
        }
    }

    /// <summary>R2b: タイムラインの操作（まとめ行の列の移動、右クリックのメニュー、伸縮、モードの連動）。</summary>
    public class TimelineR2bTests : CoreTestBase
    {
        private ClipDocument m_Doc;
        private EditSession m_Session;
        private PanelContext m_Context;
        private IReadOnlyTrack m_A;
        private IReadOnlyTrack m_B;

        [SetUp]
        public void SetUp()
        {
            var avatar = CreateGenericAvatar();
            m_Doc = new ClipDocument(60f, 120);
            m_Doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(T(0), 0f, T(20), 1f, T(40), 2f));
            m_Doc.AddTrack(Pos(GenericAvatar.PropPath, 'y'), AutoCurve(T(0), 0f, T(20), 3f, T(40), 4f));
            m_Session = new EditSession(null, m_Doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            m_Context = new PanelContext(m_Session);
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(Pos(GenericAvatar.PropPath, 'x'), out m_A));
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(Pos(GenericAvatar.PropPath, 'y'), out m_B));
        }

        [TearDown]
        public void TearDown() => m_Context?.Dispose();

        private static int[] Frames(IReadOnlyTrack t) => Enumerable.Range(0, t.Curve.Count).Select(i => FrameMath.TimeToNearestFrame(t.Curve[i].Time, 60f)).ToArray();

        private TimelineMenuItem Menu(string key, int frame, int count = 5, float factor = 2f) =>
            TimelineMenu.Build(m_Context, frame, (k, run) => run(count), (k, run) => run(factor)).Single(i => i.Key == key);

        [Test]
        public void CopyFrame_PastesEveryKeyOfTheFrame()
        {
            m_Session.Viewport.Selection.SetKeys(new[] { new KeyRef(m_A.Id, m_A.Curve[0].Time) });
            Assert.AreEqual(2, KeyEditCommands.CopyFrame(m_Context, 20), "every track at the frame, whatever is selected");
            Assert.AreEqual(0, KeyEditCommands.CopyFrame(m_Context, 7), "no keys there");
            Assert.IsNotNull(m_Context.Clipboard.Data, "an empty frame keeps the clipboard");

            Assert.IsTrue(Menu(TimelineMenu.PasteFrameKey, 60).Enabled);
            Menu(TimelineMenu.PasteFrameKey, 60).Invoke();
            CollectionAssert.AreEqual(new[] { 0, 20, 40, 60 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 0, 20, 40, 60 }, Frames(m_B));
            Assert.AreEqual(3f, m_B.Curve[3].Value, 1e-5f);
            Assert.IsTrue(m_Session.Commands.Undo());
            CollectionAssert.AreEqual(new[] { 0, 20, 40 }, Frames(m_A), "one undo step");
        }

        [Test]
        public void TransportBar_ChangesTheClipLength()
        {
            var bar = new TransportBar(m_Context);
            bar.SetLength(m_Doc.LengthFrames + 30);
            Assert.AreEqual(m_Doc.LengthFrames, bar.Q<IntegerField>(TransportBar.LengthFieldName).value);
            int longer = m_Doc.LengthFrames;
            bar.SetLength(longer - 10);
            Assert.AreEqual(longer - 10, m_Doc.LengthFrames);
            Assert.IsTrue(m_Session.Commands.Undo());
            Assert.AreEqual(longer, m_Doc.LengthFrames);
        }

        [Test]
        public void SummaryColumnDrag_MovesThePoseColumn()
        {
            var members = new List<TrackId> { m_A.Id, m_B.Id };
            var sel = m_Session.Viewport.Selection;
            sel.SetKeys(new[] { new KeyRef(m_A.Id, m_A.Curve[1].Time), new KeyRef(m_B.Id, m_B.Curve[1].Time) });
            Assert.IsTrue(TimelineCommands.IsWholeColumnSelected(m_Doc, members, T(20), sel));
            sel.AddKey(new KeyRef(m_A.Id, m_A.Curve[0].Time));
            Assert.IsFalse(TimelineCommands.IsWholeColumnSelected(m_Doc, members, T(20), sel), "another key is selected too");
            sel.SetKeys(new[] { new KeyRef(m_A.Id, m_A.Curve[1].Time) });
            Assert.IsFalse(TimelineCommands.IsWholeColumnSelected(m_Doc, members, T(20), sel), "only part of the column");

            Assert.IsTrue(TimelineCommands.MovePoseColumn(m_Context, 20, 30, members));
            CollectionAssert.AreEqual(new[] { 0, 30, 40 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 0, 30, 40 }, Frames(m_B));
            Assert.AreEqual(3f, m_B.Curve[1].Value, 1e-6f);
            Assert.AreEqual(2, sel.Keys.Count, "the moved column is selected");
            Assert.IsTrue(sel.Keys.All(k => FrameMath.TimeToNearestFrame(k.Time, 60f) == 30));

            Assert.IsTrue(m_Session.Commands.Undo());
            CollectionAssert.AreEqual(new[] { 0, 20, 40 }, Frames(m_A));
        }

        [Test]
        public void ContextMenu_InsertAndDeleteFrames()
        {
            Menu(TimelineMenu.InsertKey, 10).Invoke();
            CollectionAssert.AreEqual(new[] { 0, 25, 45 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 0, 25, 45 }, Frames(m_B));
            Assert.IsTrue(m_Session.Commands.Undo());
            CollectionAssert.AreEqual(new[] { 0, 20, 40 }, Frames(m_A));

            Menu(TimelineMenu.DeleteKey, 10).Invoke();
            CollectionAssert.AreEqual(new[] { 0, 15, 35 }, Frames(m_A));
            Assert.IsTrue(m_Session.Commands.Undo());

            Menu(TimelineMenu.DeleteKey, 18, count: 5).Invoke();
            CollectionAssert.AreEqual(new[] { 0, 35 }, Frames(m_A), "the key at 20 is inside the deleted range");
        }

        [Test]
        public void ContextMenu_KeyHereAndNavigation()
        {
            m_Session.Viewport.Time.SetFrame(10);
            var items = TimelineMenu.Build(m_Context, 10, (k, run) => run(5), (k, run) => run(2f));
            Assert.IsTrue(items.Single(i => i.Key == TimelineMenu.PrevKeyKey).Enabled);
            Assert.IsTrue(items.Single(i => i.Key == TimelineMenu.NextKeyKey).Enabled);
            Assert.IsFalse(items.Single(i => i.Key == TimelineMenu.ScaleKey).Enabled, "no keys are selected");
            foreach (var item in items.Where(i => !i.Separator))
            {
                Assert.IsFalse(string.IsNullOrEmpty(item.Label), item.Key);
                Assert.AreNotEqual(item.Key, item.Label, item.Key + " is registered");
            }

            items.Single(i => i.Key == TimelineMenu.NextKeyKey).Invoke();
            Assert.AreEqual(20, m_Session.Viewport.Time.CurrentFrame);
            items = TimelineMenu.Build(m_Context, 20, (k, run) => run(5), (k, run) => run(2f));
            items.Single(i => i.Key == TimelineMenu.PrevKeyKey).Invoke();
            Assert.AreEqual(0, m_Session.Viewport.Time.CurrentFrame);

            m_Session.Viewport.Time.SetFrame(10);
            m_Session.Overrides.SetPending(Pos(GenericAvatar.PropPath, 'x'), 5f);
            Menu(TimelineMenu.KeyHereKey, 10).Invoke();
            Assert.AreEqual(10, m_Session.Viewport.Time.CurrentFrame);
            CollectionAssert.Contains(Frames(m_A), 10);
        }

        [Test]
        public void StretchSelection_ScalesFromTheStart()
        {
            m_Session.Viewport.Selection.SetKeys(new[]
            {
                new KeyRef(m_A.Id, m_A.Curve[1].Time), new KeyRef(m_A.Id, m_A.Curve[2].Time),
            });
            Assert.IsTrue(TimelineCommands.TryGetSelectedKeyRange(m_Doc, m_Session.Viewport.Selection, out int start, out int end));
            Assert.AreEqual(20, start);
            Assert.AreEqual(40, end);
            var item = Menu(TimelineMenu.ScaleKey, 0, factor: 2f);
            Assert.IsTrue(item.Enabled);
            item.Invoke();
            CollectionAssert.AreEqual(new[] { 0, 20, 60 }, Frames(m_A));
            CollectionAssert.AreEqual(new[] { 0, 20, 40 }, Frames(m_B), "unselected track stays");
            Assert.AreEqual(2, m_Session.Viewport.Selection.Keys.Count, "the scaled keys stay selected");

            // ハンドルのドラッグと同じ: 始まりの端（20）を支点に 0.5 倍
            Assert.IsTrue(TimelineCommands.ScaleSelectedKeys(m_Context, 20, 0.5f));
            CollectionAssert.AreEqual(new[] { 0, 20, 40 }, Frames(m_A));
        }

        [Test]
        public void JumpToKeyAndMiddle()
        {
            m_Session.Viewport.Time.SetFrame(5);
            Assert.IsTrue(TimelineCommands.JumpToKey(m_Context, 1));
            Assert.AreEqual(20, m_Session.Viewport.Time.CurrentFrame);
            Assert.IsTrue(TimelineCommands.JumpToKey(m_Context, -1));
            Assert.AreEqual(0, m_Session.Viewport.Time.CurrentFrame);
            Assert.IsFalse(TimelineCommands.JumpToKey(m_Context, -1), "no key before 0");
            m_Session.Viewport.Time.SetFrame(25);
            Assert.IsTrue(TimelineCommands.JumpToMiddle(m_Context));
            Assert.AreEqual(30, m_Session.Viewport.Time.CurrentFrame);
        }

        [Test]
        public void Timeline_SummaryRowAndModeLinkedExpansion()
        {
            m_Session.Viewport.SetWorkMode(WorkMode.Blocking);
            var timeline = new TimelineView(m_Context, new TimelineScale());
            Assert.AreEqual(TrackRowKind.Summary, timeline.Items[0].Kind);
            Assert.AreEqual(2, timeline.Items[0].Members.Count);
            Assert.AreEqual(2, timeline.Items.Count, "Blocking: summary + the collapsed Prop group");
            Assert.IsFalse(timeline.IsEmptyGuideVisible);

            m_Session.Viewport.SetWorkMode(WorkMode.Refine);
            Assert.AreEqual(4, timeline.Items.Count, "Refine: the group is expanded");

            // 手で畳んだら、次にモードを切り替えるまではそのまま
            var group = timeline.Items.First(r => r.Kind == TrackRowKind.Group);
            timeline.Model.Toggle(group.GroupKey);
            timeline.Refresh();
            Assert.AreEqual(2, timeline.Items.Count);
            m_Session.Viewport.SetWorkMode(WorkMode.Blocking);
            m_Session.Viewport.SetWorkMode(WorkMode.Refine);
            Assert.AreEqual(4, timeline.Items.Count, "switching modes restores the default");

            // まとめ行を選んでもトラックの選択は変えない
            m_Session.Viewport.Selection.SetTracks(new[] { m_A.Id });
            timeline.SelectRow(timeline.Items[0], false);
            CollectionAssert.AreEqual(new[] { m_A.Id }, m_Session.Viewport.Selection.Tracks.ToArray());
        }

        [Test]
        public void Timeline_ShowsTheEmptyGuide_WithoutKeys()
        {
            var avatar = CreateGenericAvatar("EmptyAvatar");
            var session = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            var context = new PanelContext(session);
            var timeline = new TimelineView(context, new TimelineScale());
            Assert.IsTrue(timeline.IsEmptyGuideVisible);
            Assert.AreEqual(UiText.Get("ui.timeline.emptyGuide"), timeline.Q<Label>(TimelineView.EmptyGuideName).text);
            context.Dispose();
        }

        [Test]
        public void ViewHint_RestoresKeySelection_OnlyOnUndoRedo()
        {
            var sel = m_Session.Viewport.Selection;
            var key = new KeyRef(m_A.Id, m_A.Curve[1].Time);
            var missing = new KeyRef(m_A.Id, T(33));
            var hint = ViewHint.Select(new[] { m_A.Id }, new[] { key, missing });
            Assert.IsFalse(ViewHintApplier.ApplySelection(sel, m_Doc, DocumentChangeOrigin.Execute, hint));
            Assert.AreEqual(0, sel.Keys.Count);
            Assert.IsTrue(ViewHintApplier.ApplySelection(sel, m_Doc, DocumentChangeOrigin.Undo, hint));
            CollectionAssert.AreEqual(new[] { key }, sel.Keys.ToArray(), "keys that no longer exist are skipped");
            Assert.IsFalse(ViewHintApplier.ApplySelection(sel, m_Doc, DocumentChangeOrigin.Redo, ViewHint.MoveTo(T(10))), "time hints are not applied");
            Assert.AreEqual(0, m_Session.Viewport.Time.CurrentFrame);
        }

        [Test]
        public void InlinePrompt_ConfirmsTheValue()
        {
            var prompt = new InlinePrompt();
            int got = -1;
            prompt.ShowInt("n", 5, 1, v => got = v);
            Assert.IsTrue(prompt.IsOpen);
            prompt.Confirm();
            Assert.AreEqual(5, got);
            Assert.IsFalse(prompt.IsOpen);

            float f = 0f;
            prompt.ShowFloat("x", 1.5f, v => f = v);
            prompt.Hide();
            Assert.AreEqual(0f, f, "cancel does not run");
        }
    }

    /// <summary>R2b: ウィンドウの組み立て（ツールバー、グループとタブ、カーブビューの開閉、ツールチップ）。</summary>
    public class DenAniWindowR2bTests : CoreTestBase
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();
        private DenAniWindow m_Window;

        [SetUp]
        public void SetUp()
        {
            m_Window = ScriptableObject.CreateInstance<DenAniWindow>();
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Window != null)
            {
                m_Window.SelectGroup(PanelTabs.DefaultGroup);
                Object.DestroyImmediate(m_Window);
            }
            m_Cleanup.Dispose();
        }

        private EditSession GenericSession()
        {
            var avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(T(0), 0f, T(20), 1f));
            return new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
        }

        private EditSession HumanoidSession()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            return new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
        }

        [Test]
        public void Builds_WithoutASession()
        {
            Assert.DoesNotThrow(() => m_Window.RebuildFor(null, null));
            Assert.IsNotNull(m_Window.rootVisualElement.Q<TargetSelectView>());
            Assert.IsNull(m_Window.BuiltFor);
            Assert.IsNotNull(m_Window.rootVisualElement.Q<Label>("denani-status"));
        }

        [Test]
        public void Builds_WithASession_AndSwitchesGroups()
        {
            var session = HumanoidSession();
            m_Window.SelectPanel(PosePanel.PanelId);
            Assert.DoesNotThrow(() => m_Window.RebuildFor(session, null));
            Assert.AreSame(session, m_Window.BuiltFor);
            Assert.IsNotNull(m_Window.rootVisualElement.Q(DenAniWindow.ToolbarName));
            Assert.IsNotNull(m_Window.rootVisualElement.Q<TransportBar>());
            Assert.IsNotNull(m_Window.Timeline);

            Assert.AreEqual(PanelCategory.Create, m_Window.SelectedGroup);
            CollectionAssert.Contains(m_Window.CurrentTabIds, PosePanel.PanelId);
            Assert.IsNotNull(m_Window.rootVisualElement.Q<BodyMapView>(), "the pose tab is shown first");

            m_Window.SelectGroup(PanelCategory.Output);
            CollectionAssert.Contains(m_Window.CurrentTabIds, ValidationPanel.PanelId);
            CollectionAssert.DoesNotContain(m_Window.CurrentTabIds, PosePanel.PanelId);
            CollectionAssert.DoesNotContain(m_Window.CurrentTabIds, "denani.panel.vrcChecks", "merged into the checks tab");

            m_Window.SelectGroup(PanelCategory.Refine);
            CollectionAssert.DoesNotContain(m_Window.CurrentTabIds, ValidationPanel.PanelId);

            // その他のパネルはタブではなく、⋮ から開く
            foreach (var g in PanelTabs.Groups)
            {
                m_Window.SelectGroup(g);
                CollectionAssert.DoesNotContain(m_Window.CurrentTabIds, HistoryPanel.PanelId);
            }
            m_Window.OpenUtilityPanel(HistoryPanel.PanelId);
            Assert.AreEqual(HistoryPanel.PanelId, m_Window.UtilityPanelId);
            m_Window.CloseUtilityPanel();
            Assert.AreEqual(string.Empty, m_Window.UtilityPanelId);

            // パネルを選ぶとそのグループへ移る
            m_Window.SelectPanel(ExportPanel.PanelId);
            Assert.AreEqual(PanelCategory.Output, m_Window.SelectedGroup);
            Assert.AreEqual(ExportPanel.PanelId, m_Window.SelectedPanelId);
            m_Window.SelectPanel(HistoryPanel.PanelId);
            Assert.AreEqual(HistoryPanel.PanelId, m_Window.UtilityPanelId);
            m_Window.SelectGroup(PanelCategory.Create);
            Assert.AreEqual(string.Empty, m_Window.UtilityPanelId, "choosing a group closes the utility panel");
        }

        [Test]
        public void CurveView_FollowsTheWorkMode_UntilTheUserToggles()
        {
            var session = GenericSession();
            m_Window.RebuildFor(session, null);
            session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.IsFalse(m_Window.IsCurveOpen);
            session.Viewport.SetWorkMode(WorkMode.Refine);
            Assert.IsTrue(m_Window.IsCurveOpen);
            Assert.IsNotNull(m_Window.rootVisualElement.Q<CurveView>());

            m_Window.SetCurveOpen(false);
            Assert.IsFalse(m_Window.IsCurveOpen, "the user's choice wins");
            m_Window.RebuildFor(session, null);
            Assert.IsFalse(m_Window.IsCurveOpen, "kept across a rebuild");

            session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.IsFalse(m_Window.IsCurveOpen);
            m_Window.SetCurveOpen(true);
            Assert.IsTrue(m_Window.IsCurveOpen);
            session.Viewport.SetWorkMode(WorkMode.Refine);
            session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.IsFalse(m_Window.IsCurveOpen, "switching modes restores the default");
        }

        [Test]
        public void ToolbarTransportAndTabs_HaveTooltips()
        {
            m_Window.SelectPanel(PosePanel.PanelId);
            m_Window.RebuildFor(HumanoidSession(), null);
            var root = m_Window.rootVisualElement;
            var parts = new[]
            {
                root.Q(DenAniWindow.ToolbarName),
                root.Q<TransportBar>(),
                root.Q(DenAniWindow.PanelHeaderName),
                m_Window.Timeline,
                root.Q<BodyMapView>(),
            };
            var missing = new List<string>();
            foreach (var p in parts)
            {
                Assert.IsNotNull(p);
                missing.AddRange(TooltipWalker.FindMissing(p));
            }
            foreach (var g in PanelTabs.Groups)
            {
                m_Window.SelectGroup(g);
                missing.AddRange(TooltipWalker.FindMissing(root.Q(DenAniWindow.PanelHeaderName)));
            }
            Assert.IsEmpty(missing, string.Join(", ", missing));

            var key = root.Q<Button>(TransportBar.KeyButtonName);
            Assert.IsNotNull(key, "the key button");
            Assert.IsFalse(string.IsNullOrEmpty(root.Q("denani-save-state")?.tooltip), "the save state dot explains itself");
        }
    }
}
