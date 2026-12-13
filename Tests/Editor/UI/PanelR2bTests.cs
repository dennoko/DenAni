using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Editor.UI.Window;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>R2b: 右パネルのグループ（作る / 整える / 仕上げ / その他）とタブ。</summary>
    public class PanelCategoryTests
    {
        private sealed class FakePanel : IPanelProvider
        {
            public FakePanel(string id, int order = 0) { Id = id; Order = order; }
            public string Id { get; }
            public string TitleKey => "ui.panel.pose";
            public PanelPlacement Placement => PanelPlacement.Right;
            public int Order { get; }
            public bool IsAvailable(EditSession session) => true;
            public VisualElement Create(PanelContext context) => new Label(Id);
        }

        private sealed class CategorizedPanel : IPanelProvider, IPanelCategory
        {
            public CategorizedPanel(string id, PanelCategory category, int order = 0) { Id = id; Category = category; Order = order; }
            public string Id { get; }
            public PanelCategory Category { get; }
            public string TitleKey => "ui.panel.pose";
            public PanelPlacement Placement => PanelPlacement.Right;
            public int Order { get; }
            public bool IsAvailable(EditSession session) => true;
            public VisualElement Create(PanelContext context) => new Label(Id);
        }

        private sealed class EmbeddedPanel : IPanelProvider, IPanelCategory, IEmbeddedPanel
        {
            public EmbeddedPanel(string id, string host) { Id = id; HostPanelId = host; }
            public string Id { get; }
            public string HostPanelId { get; }
            public PanelCategory Category => PanelCategory.Output;
            public string TitleKey => "ui.panel.pose";
            public PanelPlacement Placement => PanelPlacement.Right;
            public int Order => 100;
            public bool IsAvailable(EditSession session) => true;
            public VisualElement Create(PanelContext context) => new Label(Id);
        }

        private static readonly (string id, PanelCategory category)[] Expected =
        {
            (PosePanel.PanelId, PanelCategory.Create),
            (IkPanel.PanelId, PanelCategory.Create),
            (BlendShapePanel.PanelId, PanelCategory.Create),
            ("denani.panel.reduction", PanelCategory.Refine),
            ("denani.panel.layers", PanelCategory.Refine),
            ("denani.panel.onionSkin", PanelCategory.Refine),
            ("denani.panel.footIk", PanelCategory.Refine),
            ("denani.panel.fbik", PanelCategory.Refine),
            (ValidationPanel.PanelId, PanelCategory.Output),
            ("denani.panel.vrcChecks", PanelCategory.Output),
            (ExportPanel.PanelId, PanelCategory.Output),
            ("denani.panel.playPreview", PanelCategory.Output),
            (HistoryPanel.PanelId, PanelCategory.Utility),
            (BackupPanel.PanelId, PanelCategory.Utility),
        };

        [Test]
        public void StandardPanels_AreInTheirGroups()
        {
            foreach (var (id, category) in Expected)
            {
                var panel = UiRegistry.FindPanel(id);
                Assert.IsNotNull(panel, id);
                Assert.AreEqual(category, UiRegistry.GetCategory(panel), id);
                Assert.Contains(panel, UiRegistry.GetPanels(category).ToList(), id);
            }
        }

        [Test]
        public void PanelWithoutCategory_IsRefine()
        {
            var fake = new FakePanel("test.nocategory");
            Assert.AreEqual(PanelCategory.Refine, UiRegistry.GetCategory(fake));
            using (ExtensionRegistry.Override<IPanelProvider>(fake))
            {
                Assert.AreSame(fake, UiRegistry.GetPanels(PanelCategory.Refine).Single());
                Assert.AreEqual(0, UiRegistry.GetPanels(PanelCategory.Create).Count);
                Assert.AreEqual(1, PanelTabs.Build((EditSession)null, PanelCategory.Refine).Count, "available panels of the group");
            }
        }

        [Test]
        public void UtilityPanels_AreNotTabs()
        {
            var all = UiRegistry.GetPanels();
            Assert.AreEqual(0, PanelTabs.Build(all, PanelCategory.Utility).Count);
            foreach (var g in PanelTabs.Groups)
            {
                var ids = PanelTabs.Build(all, g).SelectMany(t => t.Members).Select(p => p.Id).ToList();
                CollectionAssert.DoesNotContain(ids, HistoryPanel.PanelId, g.ToString());
                CollectionAssert.DoesNotContain(ids, BackupPanel.PanelId, g.ToString());
            }
            CollectionAssert.DoesNotContain(PanelTabs.Groups, PanelCategory.Utility);
            Assert.AreEqual(PanelCategory.Create, PanelTabs.DefaultGroup);
        }

        [Test]
        public void ValidationAndVrcChecks_ShareTheChecksTab()
        {
            var tabs = PanelTabs.Build(UiRegistry.GetPanels(), PanelCategory.Output);
            var checks = PanelTabs.Find(tabs, ValidationPanel.PanelId);
            Assert.IsNotNull(checks);
            Assert.AreEqual(ValidationPanel.PanelId, checks.Members[0].Id, "the host comes first");
            CollectionAssert.Contains(checks.Members.Select(p => p.Id).ToList(), "denani.panel.vrcChecks");
            Assert.IsFalse(tabs.Any(t => t.Id == "denani.panel.vrcChecks"), "no separate tab");
            Assert.AreSame(checks, PanelTabs.Find(tabs, "denani.panel.vrcChecks"), "finding the embedded id finds the host tab");
            Assert.Less(tabs.IndexOf(checks), tabs.FindIndex(t => t.Id == ExportPanel.PanelId), "Checks comes before Export");
        }

        [Test]
        public void EmbeddedPanel_WithoutItsHost_GetsItsOwnTab()
        {
            var host = new CategorizedPanel("test.host", PanelCategory.Output);
            var embedded = new EmbeddedPanel("test.embedded", "test.host");
            var both = PanelTabs.Build(new IPanelProvider[] { host, embedded }, PanelCategory.Output);
            Assert.AreEqual(1, both.Count);
            CollectionAssert.AreEqual(new[] { "test.host", "test.embedded" }, both[0].Members.Select(p => p.Id).ToArray());

            var alone = PanelTabs.Build(new IPanelProvider[] { embedded }, PanelCategory.Output);
            Assert.AreEqual(1, alone.Count);
            Assert.AreEqual("test.embedded", alone[0].Id);
        }

        [Test]
        public void Groups_ListOnlyTheirPanels()
        {
            var a = new CategorizedPanel("test.a", PanelCategory.Create, 1);
            var b = new CategorizedPanel("test.b", PanelCategory.Create, 2);
            var c = new CategorizedPanel("test.c", PanelCategory.Output);
            var u = new CategorizedPanel("test.u", PanelCategory.Utility);
            using (ExtensionRegistry.Override<IPanelProvider>(a, b, c, u))
            {
                CollectionAssert.AreEqual(new[] { "test.a", "test.b" }, PanelTabs.Build((EditSession)null, PanelCategory.Create).Select(t => t.Id).ToArray());
                CollectionAssert.AreEqual(new[] { "test.c" }, PanelTabs.Build((EditSession)null, PanelCategory.Output).Select(t => t.Id).ToArray());
                Assert.AreEqual(0, PanelTabs.Build((EditSession)null, PanelCategory.Refine).Count);
                Assert.AreSame(u, UiRegistry.GetPanels(PanelCategory.Utility).Single());
            }
        }
    }

    /// <summary>R2b: 全身図の座標の表。</summary>
    public class BodyMapLayoutTests
    {
        [Test]
        public void AllHumanoidBones_ArePlaced_InsideTheirCanvas()
        {
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var bone = (HumanBodyBones)i;
                Assert.IsTrue(BodyMapLayout.TryGet(bone, out var region, out var p), bone.ToString());
                var size = BodyMapLayout.GetCanvasSize(region);
                float r = BodyMapLayout.GetDotSize(region) * 0.5f;
                Assert.GreaterOrEqual(p.x * size.x - r, 0f, bone + " left");
                Assert.LessOrEqual(p.x * size.x + r, size.x, bone + " right");
                Assert.GreaterOrEqual(p.y * size.y - r, 0f, bone + " top");
                Assert.LessOrEqual(p.y * size.y + r, size.y, bone + " bottom");
            }
            Assert.AreEqual((int)HumanBodyBones.LastBone, BodyMapLayout.Bones.Count());
        }

        [Test]
        public void Dots_DoNotOverlap()
        {
            var bones = BodyMapLayout.Bones.ToList();
            for (int i = 0; i < bones.Count; i++)
            {
                BodyMapLayout.TryGet(bones[i], out var ra, out var pa);
                for (int j = i + 1; j < bones.Count; j++)
                {
                    BodyMapLayout.TryGet(bones[j], out var rb, out var pb);
                    if (ra != rb) continue;
                    var size = BodyMapLayout.GetCanvasSize(ra);
                    float d = Vector2.Distance(Vector2.Scale(pa, size), Vector2.Scale(pb, size));
                    Assert.GreaterOrEqual(d, BodyMapLayout.GetDotSize(ra), bones[i] + " / " + bones[j]);
                }
            }
        }

        [Test]
        public void Layout_IsSymmetric_AndFacesTheViewer()
        {
            foreach (var bone in BodyMapLayout.Bones)
            {
                BodyMapLayout.TryGet(bone, out var region, out var p);
                var mirror = MuscleMap.GetMirrorBone(bone);
                BodyMapLayout.TryGet(mirror, out var mregion, out var mp);
                Assert.AreEqual(1f - p.x, mp.x, 1e-4f, bone.ToString());
                Assert.AreEqual(p.y, mp.y, 1e-4f, bone.ToString());
                if (mirror == bone)
                {
                    Assert.AreEqual(BodyMapRegion.Body, region, bone.ToString());
                    Assert.AreEqual(0.5f, p.x, 1e-4f, bone + " is on the center line");
                }
            }
            // アバターの左は画面の右（向かい合って見る）
            BodyMapLayout.TryGet(HumanBodyBones.LeftUpperArm, out _, out var leftArm);
            Assert.Greater(leftArm.x, 0.5f);
            BodyMapLayout.TryGet(HumanBodyBones.LeftIndexProximal, out var leftHand, out _);
            BodyMapLayout.TryGet(HumanBodyBones.RightIndexProximal, out var rightHand, out _);
            Assert.AreEqual(BodyMapRegion.LeftHand, leftHand);
            Assert.AreEqual(BodyMapRegion.RightHand, rightHand);
        }

        [Test]
        public void Parts_CoverTheirBones()
        {
            foreach (var part in BodyMapLayout.Parts)
                Assert.IsNotEmpty(BodyMapLayout.GetBonesOfPart(part), part.ToString());
            Assert.AreEqual(15, BodyMapLayout.GetBonesOfPart(HumanPart.LeftFingers).Count);
            CollectionAssert.IsSubsetOf(
                new[] { HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand },
                BodyMapLayout.GetBonesOfPart(HumanPart.LeftArm));
            foreach (var part in BodyMapLayout.Parts)
                Assert.IsFalse(string.IsNullOrEmpty(UiText.Get("ui.part." + part)) || UiText.Get("ui.part." + part) == "ui.part." + part, part.ToString());
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                Assert.AreNotEqual("ui.bone." + (HumanBodyBones)i, UiText.GetBoneName((HumanBodyBones)i));
        }
    }

    /// <summary>R2b: 指のプリセットの値。</summary>
    public class FingerPresetTests
    {
        [Test]
        public void PresetValues_AreInRange_AndResolve()
        {
            foreach (var preset in FingerPresets.All)
            {
                for (int f = 0; f < FingerPresets.Fingers.Length; f++)
                    for (int s = 0; s < FingerPresets.Segments.Length; s++)
                    {
                        float v = FingerPresets.GetValue(preset, f, s);
                        Assert.GreaterOrEqual(v, -1f, $"{preset} {f} {s}");
                        Assert.LessOrEqual(v, 1f, $"{preset} {f} {s}");
                    }
                foreach (bool left in new[] { true, false })
                {
                    var values = FingerPresets.GetValues(preset, left);
                    Assert.AreEqual(FingerPresets.Fingers.Length * FingerPresets.Segments.Length, values.Count, preset.ToString());
                    var part = left ? HumanPart.LeftFingers : HumanPart.RightFingers;
                    foreach (var kv in values)
                    {
                        Assert.IsTrue(MuscleMap.TryGetIndex(kv.Key, out int index), preset.ToString());
                        Assert.AreEqual(part, MuscleMap.GetPart(index), preset.ToString());
                    }
                }
            }
            Assert.AreEqual("LeftHand.Index.1 Stretched", FingerPresets.GetClipName(true, "Index", "1 Stretched"));
        }

        [Test]
        public void Presets_AreDistinct()
        {
            var fist = FingerPresets.GetValues(FingerPreset.Fist, true).Select(kv => kv.Value).ToArray();
            var open = FingerPresets.GetValues(FingerPreset.Open, true).Select(kv => kv.Value).ToArray();
            CollectionAssert.AreNotEqual(fist, open);
        }
    }

    /// <summary>R2b: ポーズタブ（全身図のクリック、選んだボーンのスライダー、中割り）。Humanoid のアバターを使う。</summary>
    public class PoseTabTests
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();
        private EditSession m_Session;
        private PanelContext m_Context;
        private ClipDocument m_Doc;

        [SetUp]
        public void SetUp()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var doc = m_Doc = new ClipDocument(60f, 60);
            m_Session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            m_Context = new PanelContext(m_Session);
        }

        [TearDown]
        public void TearDown()
        {
            m_Context?.Dispose();
            m_Cleanup.Dispose();
        }

        [Test]
        public void ClickingDots_SelectsBones()
        {
            var view = new BodyMapView(m_Context);
            Assert.IsTrue(view.Dots.ContainsKey(HumanBodyBones.LeftUpperArm));
            Assert.IsFalse(view.Dots.ContainsKey(HumanBodyBones.Jaw), "unmapped optional bones are hidden");

            view.ClickBone(HumanBodyBones.LeftUpperArm, false);
            CollectionAssert.AreEqual(new[] { HumanBodyBones.LeftUpperArm }, BodyMapSelection.GetSelected(m_Session));
            Assert.AreEqual((int)HumanBodyBones.LeftUpperArm, m_Session.Viewport.Selection.ActiveHumanBone);
            Assert.AreEqual(1, m_Session.Viewport.Selection.BonePaths.Count);

            view.ClickBone(HumanBodyBones.LeftLowerArm, true);
            CollectionAssert.AreEquivalent(new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm }, BodyMapSelection.GetSelected(m_Session));

            view.ClickBone(HumanBodyBones.LeftUpperArm, true);
            CollectionAssert.AreEqual(new[] { HumanBodyBones.LeftLowerArm }, BodyMapSelection.GetSelected(m_Session), "shift-click toggles");

            view.ClickBone(HumanBodyBones.Head, false);
            CollectionAssert.AreEqual(new[] { HumanBodyBones.Head }, BodyMapSelection.GetSelected(m_Session));
        }

        [Test]
        public void ClickingAPartHeading_SelectsThePart()
        {
            var view = new BodyMapView(m_Context);
            view.ClickPart(HumanPart.RightArm, false);
            var selected = BodyMapSelection.GetSelected(m_Session);
            CollectionAssert.IsSubsetOf(new[] { HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand }, selected);
            CollectionAssert.AreEqual(new[] { HumanPart.RightArm }, BodyMapSelection.GetSelectedParts(m_Session));

            view.ClickPart(HumanPart.LeftLeg, true);
            CollectionAssert.AreEquivalent(new[] { HumanPart.RightArm, HumanPart.LeftLeg }, BodyMapSelection.GetSelectedParts(m_Session));
        }

        [Test]
        public void SelectingABone_SelectsItsMuscleTracks()
        {
            var ch = ChannelId.Muscle(MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftUpperArm)[0]);
            var other = ChannelId.Muscle(MuscleMap.GetMusclesOfBone(HumanBodyBones.Head)[0]);
            m_Doc.AddTrack(ch, AutoCurve(0f, 0.1f));
            m_Doc.AddTrack(other, AutoCurve(0f, 0.1f));
            BodyMapSelection.Select(m_Session, HumanBodyBones.LeftUpperArm, false);
            var tracks = m_Session.Viewport.Selection.Tracks;
            Assert.AreEqual(1, tracks.Count);
            Assert.IsTrue(m_Session.Document.TryGetTrack(tracks.First(), out var t));
            Assert.AreEqual(ch, t.Channel);
        }

        [Test]
        public void SelectedBoneSliders_FollowTheSelection()
        {
            var panel = new PosePanel();
            Assert.IsTrue(panel.IsAvailable(m_Session));
            var root = panel.Create(m_Context);
            var container = root.Q(PosePanel.SelectedBoneContainerName);
            Assert.IsNotNull(container);
            Assert.AreEqual(0, container.Query<Slider>().ToList().Count);

            BodyMapSelection.Select(m_Session, HumanBodyBones.LeftUpperArm, false);
            Assert.AreEqual(MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftUpperArm).Count, container.Query<Slider>().ToList().Count);

            BodyMapSelection.Select(m_Session, HumanBodyBones.Head, false);
            Assert.AreEqual(MuscleMap.GetMusclesOfBone(HumanBodyBones.Head).Count, container.Query<Slider>().ToList().Count);

            BodyMapSelection.Select(m_Session, HumanBodyBones.Hips, false);
            Assert.AreEqual(0, container.Query<Slider>().ToList().Count, "hips are moved in the Scene view");
            Assert.IsTrue(container.Query<Label>().ToList().Any(l => l.text == UiText.Get("ui.pose.selected.hips")));
        }

        [Test]
        public void Inbetween_NeedsRefineAndSurroundingKeys()
        {
            var ch = ChannelId.Muscle(MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftUpperArm)[0]);
            m_Doc.AddTrack(ch, AutoCurve(T(0), 0f, T(20), 1f));
            m_Session.Viewport.SetWorkMode(WorkMode.Refine);
            m_Session.Viewport.Time.SetFrame(5);
            Assert.IsTrue(PosePanel.CanInbetween(m_Session, out float t));
            Assert.AreEqual(0.25f, t, 1e-4f);

            var root = new PosePanel().Create(m_Context);
            var slider = root.Q<Slider>(PosePanel.InbetweenSliderName);
            Assert.IsNotNull(slider);
            Assert.IsTrue(slider.enabledSelf);

            m_Session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.IsFalse(PosePanel.CanInbetween(m_Session, out _));
            Assert.IsFalse(slider.enabledSelf, "disabled in Blocking");

            m_Session.Viewport.SetWorkMode(WorkMode.Refine);
            m_Session.Viewport.Time.SetFrame(30);
            Assert.IsFalse(PosePanel.CanInbetween(m_Session, out _), "no key after frame 30");
            Assert.IsFalse(slider.enabledSelf);
        }

        [Test]
        public void FingerPreset_SetsTheHandsMuscles()
        {
            var result = PosePanel.ApplyFingerPreset(m_Context, FingerPreset.Fist, left: true);
            Assert.IsNotNull(result);
            Assert.IsTrue(result.Success);
            foreach (var kv in FingerPresets.GetValues(FingerPreset.Fist, true))
                Assert.AreEqual(kv.Value, PanelUtil.CurrentValue(m_Context, kv.Key), 1e-4f, kv.Key.ToString());
        }

        [Test]
        public void PoseTab_ButtonsHaveTooltips()
        {
            var root = new PosePanel().Create(m_Context);
            var missing = TooltipWalker.FindMissing(root);
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }
    }

    /// <summary>テストの補助: ツールチップの無い Button / Toggle を集める。</summary>
    internal static class TooltipWalker
    {
        /// <summary>
        /// root の中の Button と Toggle（ToolbarButton、ToolbarToggle を含む）で、ツールチップの無いものの説明を返す。
        /// Foldout の見出しと、ToolbarSearchField の中の部品は除く（Unity の標準の部品）。
        /// </summary>
        public static List<string> FindMissing(VisualElement root)
        {
            var missing = new List<string>();
            if (root == null) return missing;
            root.Query<VisualElement>().ForEach(e =>
            {
                string text;
                if (e is Button b) text = b.text;
                else if (e is Toggle t) text = t.text ?? t.label;
                else return;
                if (e.ClassListContains(Foldout.toggleUssClassName)) return;
                for (var p = e.parent; p != null; p = p.parent)
                    if (p is UnityEditor.UIElements.ToolbarSearchField) return;
                if (string.IsNullOrEmpty(e.tooltip)) missing.Add($"{e.GetType().Name} name='{e.name}' text='{text}'");
            });
            return missing;
        }
    }
}
