using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Editor.UI.Window;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    public class UiRegistrationTests
    {
        private sealed class FakePanel : IPanelProvider
        {
            public bool Available;
            public int Created;
            public string Id => "test.panel";
            public string TitleKey => "ui.panel.pose";
            public PanelPlacement Placement => PanelPlacement.Right;
            public int Order => 5;
            public bool IsAvailable(EditSession session) => Available;
            public VisualElement Create(PanelContext context)
            {
                Created++;
                return new Label("fake");
            }
        }

        [Test]
        public void StandardPanels_AreRegisteredInOrder()
        {
            var ids = UiRegistry.GetPanels().Select(p => p.Id).ToList();
            var expected = new[]
            {
                // R2b: 書き出しは検査の後（「仕上げ」のグループの中の順）
                PosePanel.PanelId, IkPanel.PanelId, BlendShapePanel.PanelId, ValidationPanel.PanelId,
                ExportPanel.PanelId, HistoryPanel.PanelId, BackupPanel.PanelId,
            };
            CollectionAssert.IsSubsetOf(expected, ids);
            var order = expected.Select(id => ids.IndexOf(id)).ToList();
            CollectionAssert.IsOrdered(order);
            Assert.IsInstanceOf<PosePanel>(UiRegistry.FindPanel(PosePanel.PanelId));
        }

        [Test]
        public void SceneToolsAndOverlays_AreRegistered()
        {
            // R2a: 標準のツールはポーズツール 1 つ（旧 選択 / FK / IK は内部部品で、一覧には出ない）
            var tools = UiRegistry.GetSceneTools().Select(t => t.Id).ToList();
            Assert.Contains(PoseTool.ToolId, tools);
            Assert.IsInstanceOf<PoseTool>(UiRegistry.FindSceneTool(PoseTool.ToolId));
            CollectionAssert.DoesNotContain(tools, SelectTool.ToolId);
            CollectionAssert.DoesNotContain(tools, FkTool.ToolId);
            CollectionAssert.DoesNotContain(tools, "denani.tool.ik");
            Assert.IsTrue(UiRegistry.GetSceneOverlays().Any(o => o is BoneDisplayOverlay));
        }

        [Test]
        public void Override_ReplacesPanels_AndAvailabilityFilters()
        {
            var fake = new FakePanel();
            using (ExtensionRegistry.Override<IPanelProvider>(fake))
            {
                Assert.AreSame(fake, UiRegistry.GetPanels().Single());
                Assert.AreEqual(0, UiRegistry.GetPanels(null, filterAvailable: true).Count);
                fake.Available = true;
                Assert.AreSame(fake, UiRegistry.GetPanels(null, filterAvailable: true).Single());
            }
            Assert.IsTrue(UiRegistry.GetPanels().Any(p => p.Id == PosePanel.PanelId), "restored after the override");
        }

        [Test]
        public void UiStrings_AreRegistered()
        {
            Assert.AreNotEqual("ui.panel.pose", UiText.Get("ui.panel.pose"));
            foreach (var p in UiRegistry.GetPanels())
                if (p.Id.StartsWith("denani.")) Assert.IsTrue(Editor.Core.Localization.L10n.Contains(p.TitleKey), p.TitleKey);
            foreach (var t in UiRegistry.GetSceneTools())
                if (t.Id.StartsWith("denani.")) Assert.IsTrue(Editor.Core.Localization.L10n.Contains(t.TitleKey), t.TitleKey);
        }
    }

    public class TrackListModelTests
    {
        private static ClipDocument Doc()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(ArmMuscle, AutoCurve(0f, 0.1f));
            doc.AddTrack(FingerMuscle, AutoCurve(0f, 0.2f));
            doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 1f));
            doc.AddTrack(Pos("Prop", 'y'), new Curve());
            return doc;
        }

        [Test]
        public void Rows_AreGroupedAndCollapsible()
        {
            var model = new TrackListModel();
            model.Rebuild(Doc());
            Assert.AreEqual(3, model.Rows.Count);
            Assert.IsTrue(model.Rows.All(r => r.Kind == TrackRowKind.Group));
            CollectionAssert.AreEqual(new[] { "h:LeftArm", "h:LeftFingers", "tr:Prop" }, model.Rows.Select(r => r.GroupKey).ToArray());
            Assert.AreEqual(2, model.Rows[2].Members.Count);

            model.Toggle("tr:Prop");
            model.Rebuild(Doc());
            Assert.AreEqual(5, model.Rows.Count);
            Assert.AreEqual(TrackRowKind.Track, model.Rows[3].Kind);
            Assert.AreEqual("m_LocalPosition.x", model.Rows[3].Title);
        }

        [Test]
        public void Filter_AndOnlyKeyed_RemoveRows()
        {
            var model = new TrackListModel { CollapseNewGroups = false };
            var filter = new ViewFilter { ShowGeneric = false };
            model.Rebuild(Doc(), filter);
            Assert.IsFalse(model.Rows.Any(r => r.GroupKey == "tr:Prop"));

            model.OnlyKeyed = true;
            model.Rebuild(Doc());
            var prop = model.Rows.Single(r => r.Kind == TrackRowKind.Group && r.GroupKey == "tr:Prop");
            Assert.AreEqual(1, prop.Members.Count, "the track without keys is hidden");
        }

        [Test]
        public void TrackTitle_UsesMuscleNames()
        {
            Assert.AreEqual("Left Arm Down-Up", TrackListModel.GetTrackTitle(ArmMuscle));
            Assert.AreEqual("Smile", TrackListModel.GetTrackTitle(BlendShape("Body", "Smile")));
        }
    }

    public class UiSessionTests : CoreTestBase
    {
        private ClipDocument m_Doc;
        private EditSession m_Session;
        private GenericAvatar m_Avatar;

        [SetUp]
        public void SetUp()
        {
            m_Avatar = CreateGenericAvatar();
            m_Doc = new ClipDocument(60f, 60);
            m_Doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f, 1f, 4f));
            for (char c = 'x'; c <= 'z'; c++) m_Doc.AddTrack(Rot(GenericAvatar.HipsPath, c), AutoCurve(0f, 0f));
            m_Doc.AddTrack(Rot(GenericAvatar.HipsPath, 'w'), AutoCurve(0f, 1f));
            m_Session = new EditSession(null, m_Doc, AvatarContext.Capture(m_Avatar.Root), null, EditTargetMode.Direct);
        }

        [Test]
        public void PanelContext_ForwardsChanges_AndCleansUp()
        {
            var context = new PanelContext(m_Session);
            var seen = PanelChange.None;
            int cleanups = 0;
            context.Changed += c => seen |= c;
            context.RegisterCleanup(() => cleanups++);
            m_Session.Viewport.Time.SetFrame(5);
            Assert.IsTrue((seen & PanelChange.Time) != 0);
            m_Session.Overrides.SetPending(Pos(GenericAvatar.PropPath, 'x'), 3f);
            Assert.IsTrue((seen & PanelChange.Overrides) != 0);

            context.Dispose();
            Assert.AreEqual(1, cleanups);
            seen = PanelChange.None;
            m_Session.Viewport.Time.SetFrame(6);
            Assert.AreEqual(PanelChange.None, seen, "no events after dispose");
        }

        [Test]
        public void KeySelectedTracks_KeysCurrentValuesAndClearsPending()
        {
            var context = new PanelContext(m_Session);
            var prop = Pos(GenericAvatar.PropPath, 'x');
            Assert.IsTrue(m_Doc.TryGetTrackByChannel(prop, out var track));
            m_Session.Viewport.Selection.SetTracks(new[] { track.Id });
            m_Session.Viewport.Time.SetFrame(30);
            m_Session.Overrides.SetPending(prop, 7f);
            Assert.IsTrue(TimelineCommands.KeySelectedTracks(context));
            int k = track.Curve.FindKeyIndex(T(30));
            Assert.GreaterOrEqual(k, 0);
            Assert.AreEqual(7f, track.Curve[k].Value, 1e-6f);
            Assert.IsFalse(m_Session.Overrides.HasPending);
            Assert.IsTrue(m_Session.Commands.Undo());
            Assert.AreEqual(2, track.Curve.Count);
            context.Dispose();
        }

        [Test]
        public void StandardPanelsAndTimeline_CanBeBuilt()
        {
            var context = new PanelContext(m_Session);
            foreach (var p in UiRegistry.GetPanels().Where(p => p.Id.StartsWith("denani.")))
                Assert.IsNotNull(p.Create(context), p.Id);
            m_Session.Viewport.SetWorkMode(WorkMode.Blocking); // R2b: ブロッキングはグループを畳む
            var timeline = new TimelineView(context, new TimelineScale());
            Assert.AreEqual(3, timeline.Items.Count, "the summary row, Prop and Hips groups");
            Assert.AreEqual(TrackRowKind.Summary, timeline.Items[0].Kind);
            Assert.IsNotNull(new CurveView(context, new TimelineScale()));
            Assert.IsNotNull(new TransportBar(context));
            context.Dispose();
        }

        [Test]
        public void SelectingABone_SelectsItsTracks()
        {
            var bones = SceneBones.Build(m_Avatar.Root, null);
            var hips = bones.Single(b => b.Path == GenericAvatar.HipsPath);
            SceneBones.Select(m_Session, hips);
            var sel = m_Session.Viewport.Selection;
            CollectionAssert.Contains(sel.BonePaths, GenericAvatar.HipsPath);
            Assert.AreEqual(4, sel.Tracks.Count);
            foreach (var id in sel.Tracks)
            {
                Assert.IsTrue(m_Doc.TryGetTrack(id, out var t));
                Assert.AreEqual(GenericAvatar.HipsPath, t.Channel.Binding.Path);
            }
        }
    }

    public class DenAniWindowTests
    {
        [Test]
        public void Window_OpensAndCloses_WithoutSession()
        {
            if (SessionService.Current != null) Assert.Ignore("A DenAni session is open.");
            var window = DenAniWindow.Open();
            try
            {
                window.Rebuild();
                Assert.Greater(window.rootVisualElement.childCount, 0);
                Assert.IsNotNull(window.rootVisualElement.Q<TargetSelectView>());
                Assert.IsNull(window.BuiltFor);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
