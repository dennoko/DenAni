using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Dennokoworks.DenAni.Editor.Core.Localization;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.Features;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Editor.UI.Window;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Core;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>R3（UX6）: 文字列の ja / en のそろい、用語集、グループ名。</summary>
    public class LocalizationR3Tests
    {
        private static readonly Regex s_Placeholder = new Regex(@"\{(\d+)(?:[,:][^}]*)?\}");

        private static void RegisterEverything()
        {
            UiText.EnsureRegistered();
            FeaturesL10n.RegisterAll();
        }

        private static HashSet<string> Placeholders(string s) =>
            new HashSet<string>(s_Placeholder.Matches(s ?? string.Empty).Cast<Match>().Select(m => m.Groups[1].Value));

        [Test]
        public void EveryRegisteredKey_HasJapaneseAndEnglish_WithTheSamePlaceholders()
        {
            RegisterEverything();
            var problems = new List<string>();
            foreach (var key in L10n.Keys.ToList())
            {
                if (key.StartsWith("test.", StringComparison.Ordinal)) continue;
                Assert.IsTrue(L10n.TryGetEntry(key, out var ja, out var en), key);
                if (string.IsNullOrWhiteSpace(ja)) problems.Add(key + " (ja missing)");
                if (string.IsNullOrWhiteSpace(en)) problems.Add(key + " (en missing)");
                if (!Placeholders(ja).SetEquals(Placeholders(en))) problems.Add(key + " (placeholders differ)");
            }
            Assert.IsEmpty(problems, string.Join(", ", problems));
        }

        [Test]
        public void TryGetEntry_DoesNotFallBack()
        {
            Assert.IsFalse(L10n.TryGetEntry("test.r3.missing." + Guid.NewGuid().ToString("N"), out _, out _));
            const string key = "test.r3.jaOnly";
            L10n.Register(key, "日本語", null);
            Assert.IsTrue(L10n.TryGetEntry(key, out var ja, out var en));
            Assert.AreEqual("日本語", ja);
            Assert.IsNull(en);
            Assert.AreEqual("日本語", L10n.Get(key, DenAniLanguage.English), "Get still falls back");
        }

        [Test]
        public void Glossary_DefinesEveryTerm_InBothLanguages()
        {
            var expected = new[]
            {
                "pending", "setKey", "autoKey", "muscle", "tangentMode", "blocking", "refine", "inbetween",
                "writeDefaults", "playableLayers", "protectedRange", "keyLock",
            };
            CollectionAssert.AreEquivalent(expected, UiText.GlossaryTerms);
            foreach (var term in UiText.GlossaryTerms)
            {
                Assert.IsTrue(L10n.TryGetEntry(L10n.GlossaryPrefix + term, out var ja, out var en), term);
                Assert.IsFalse(string.IsNullOrWhiteSpace(ja), term);
                Assert.IsFalse(string.IsNullOrWhiteSpace(en), term);
                Assert.IsFalse(string.IsNullOrEmpty(UiText.Term(term)), term);
            }
        }

        [Test]
        public void WithTerms_AppendsTheDefinitions()
        {
            string def = L10n.Get(L10n.GlossaryPrefix + "blocking", DenAniLanguage.English);
            Assert.AreEqual("Text\n\n" + def, L10n.WithTerms("Text", DenAniLanguage.English, "blocking"));
            Assert.AreEqual(def, L10n.WithTerms(string.Empty, DenAniLanguage.English, "blocking"), "only the definition when the text is empty");
            Assert.AreEqual("Text", L10n.WithTerms("Text", DenAniLanguage.English), "no terms");
            Assert.AreEqual("Text", L10n.WithTerms("Text", DenAniLanguage.English, null, ""), "empty terms are ignored");

            // 登録のときに足したツールチップ（作業モードのトグル）
            RegisterEverything();
            Assert.IsTrue(L10n.Get("ui.toolbar.mode.blocking.tooltip", DenAniLanguage.Japanese)
                .EndsWith(L10n.Get(L10n.GlossaryPrefix + "blocking", DenAniLanguage.Japanese), StringComparison.Ordinal));
        }

        [Test]
        public void GroupNames_AndPoseTool_UseTheR3Wording()
        {
            RegisterEverything();
            Assert.AreEqual("出力", L10n.Get("ui.group.Output", DenAniLanguage.Japanese));
            Assert.AreEqual("Output", L10n.Get("ui.group.Output", DenAniLanguage.English));
            Assert.AreNotEqual(L10n.Get("ui.group.Refine", DenAniLanguage.English), L10n.Get("workMode.Refine", DenAniLanguage.English),
                "the Adjust group is not confused with the Refine work mode");
            StringAssert.Contains("ポーズツール", L10n.Get("ui.ik.tool", DenAniLanguage.Japanese));
            foreach (var group in PanelTabs.Groups)
                Assert.IsTrue(L10n.Contains("ui.group." + group + ".tooltip"), group.ToString());
        }

        [Test]
        public void RemovedKeys_AreNotRegistered()
        {
            RegisterEverything();
            foreach (var key in new[] { "ui.tool.select", "ui.tool.fk", "ui.tool.ik", "ui.tool.none", "ui.target.start", "ui.target.path", "ui.noSession" })
                Assert.IsFalse(L10n.Contains(key), key);
        }

        [Test]
        public void Tooltips_NameTheShortcuts()
        {
            RegisterEverything();
            StringAssert.Contains("Ctrl+S", L10n.Get("ui.toolbar.save.tooltip", DenAniLanguage.English));
            StringAssert.Contains("Shift+K", L10n.Get("ui.transport.key.tooltip", DenAniLanguage.English));
            StringAssert.Contains("Alt+,", L10n.Get("ui.transport.prevKey.tooltip", DenAniLanguage.English));
            StringAssert.Contains("Alt+.", L10n.Get("ui.transport.nextKey.tooltip", DenAniLanguage.English));
            StringAssert.Contains("Tab", L10n.Get("ui.toolbar.mode.refine.tooltip", DenAniLanguage.English));
        }

        [Test]
        public void SceneUiText_ForwardsToUiText()
        {
            SceneUiText.EnsureRegistered();
            Assert.AreEqual(UiText.Get("ui.scene.tool.pose"), SceneUiText.Get("ui.scene.tool.pose"));
            Assert.Greater(SceneUiText.Keys.Count, 20);
            Assert.IsTrue(SceneUiText.Keys.All(k => k.StartsWith("ui.scene.", StringComparison.Ordinal)));
        }
    }

    /// <summary>R3: 標準のパネル（作る / 出力 / その他）のボタンとトグルにツールチップがあること。</summary>
    public class PanelTooltipR3Tests : CoreTestBase
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();

        private static readonly string[] StandardPanels =
        {
            PosePanel.PanelId, IkPanel.PanelId, BlendShapePanel.PanelId, ValidationPanel.PanelId,
            ExportPanel.PanelId, HistoryPanel.PanelId, BackupPanel.PanelId,
        };

        [TearDown]
        public void TearDown() => m_Cleanup.Dispose();

        private EditSession HumanoidSession()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var context = AvatarContext.Capture(avatar.Root);
            // テストのアバターは Unity の Humanoid ではないので、姿勢のサービスを直接入れる
            var rig = TestRig.Create();
            context.SetService(typeof(HumanoidPoseService), new HumanoidPoseService(rig.Converter, rig.Rig));
            return new EditSession(null, new ClipDocument(60f, 60), context, null, EditTargetMode.Direct);
        }

        private EditSession GenericSession()
        {
            var avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 0f, 0.5f, 1f));
            doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 0f, 0.5f, 100f));
            return new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
        }

        private static List<string> MissingIn(EditSession session)
        {
            var missing = new List<string>();
            using (var context = new PanelContext(session))
            {
                foreach (var id in StandardPanels)
                {
                    var panel = UiRegistry.FindPanel(id);
                    Assert.IsNotNull(panel, id);
                    if (!panel.IsAvailable(session)) continue;
                    var root = panel.Create(context);
                    Assert.IsNotNull(root, id);
                    missing.AddRange(TooltipWalker.FindMissing(root).Select(m => id + ": " + m));
                }
            }
            return missing;
        }

        [Test]
        public void StandardPanels_HaveTooltips_Humanoid()
        {
            var missing = MissingIn(HumanoidSession());
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }

        [Test]
        public void StandardPanels_HaveTooltips_Generic()
        {
            var missing = MissingIn(GenericSession());
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }

        [Test]
        public void EveryPanel_HasATabTooltip()
        {
            UiText.EnsureRegistered();
            FeaturesL10n.RegisterAll();
            foreach (var panel in UiRegistry.GetPanels())
            {
                if (string.IsNullOrEmpty(panel.TitleKey) || !panel.Id.StartsWith("denani.", StringComparison.Ordinal)) continue;
                Assert.IsTrue(L10n.Contains(panel.TitleKey + ".tooltip"), panel.Id);
            }
        }

        [Test]
        public void IkPanel_FieldsHaveTooltips()
        {
            var session = HumanoidSession();
            using (var context = new PanelContext(session))
            {
                var root = new IkPanel().Create(context);
                var fields = new List<VisualElement>();
                root.Query<IntegerField>().ForEach(fields.Add);
                root.Query<FloatField>().ForEach(fields.Add);
                root.Query<EnumField>().ForEach(fields.Add);
                Assert.IsNotEmpty(fields);
                foreach (var f in fields) Assert.IsFalse(string.IsNullOrEmpty(f.tooltip), f.GetType().Name + " " + f.name);
            }
        }
    }

    /// <summary>R3: Preferences と Project Settings の DenAni のページ。</summary>
    public class SettingsPageR3Tests
    {
        [Test]
        public void UserPage_EveryFieldHasATooltip()
        {
            var root = DenAniSettingsProvider.BuildUserPageForTests();
            var missing = TooltipWalker.FindMissing(root);
            Assert.IsEmpty(missing, string.Join(", ", missing));
            int enums = 0;
            root.Query<EnumField>().ForEach(f =>
            {
                enums++;
                Assert.IsFalse(string.IsNullOrEmpty(f.tooltip), f.label);
            });
            Assert.AreEqual(3, enums, "language, unkeyed changes, default work mode");
            StringAssert.Contains(L10n.Get(L10n.GlossaryPrefix + "blocking"), root.Query<EnumField>().ToList().Last().tooltip);
        }

        [Test]
        public void ProjectPage_EveryFieldIsLabelledAndExplained()
        {
            var root = DenAniSettingsProvider.BuildProjectPageForTests();
            var fields = root.Query<PropertyField>().ToList();
            Assert.GreaterOrEqual(fields.Count, 15);
            foreach (var f in fields)
            {
                Assert.IsFalse(string.IsNullOrEmpty(f.label), f.bindingPath);
                Assert.IsFalse(string.IsNullOrEmpty(f.tooltip), f.bindingPath);
            }
            Assert.AreEqual("settings.project.BackupFolder", DenAniSettingsProvider.ProjectKey("m_BackupFolder"));
            Assert.AreEqual("settings.project.X", DenAniSettingsProvider.ProjectKey("X"));
        }
    }

    /// <summary>R3: 開始画面の決まりごと（純粋な関数）と組み立て。</summary>
    public class StartScreenR3Tests : CoreTestBase
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();
        private UnityEngine.Object[] m_SavedSelection;

        [SetUp]
        public void SetUp()
        {
            m_SavedSelection = Selection.objects;
            Selection.objects = new UnityEngine.Object[0];
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = m_SavedSelection;
            m_Cleanup.Dispose();
        }

        [Test]
        public void NewClipPath_IsNamedAfterTheAvatar()
        {
            Assert.AreEqual("Assets/Avatar_NewClip.anim", StartScreenRules.NewClipPath("Avatar"));
            Assert.AreEqual("Assets/NewClip.anim", StartScreenRules.NewClipPath(null));
            Assert.AreEqual("Assets/NewClip.anim", StartScreenRules.NewClipPath(string.Empty));
            Assert.AreEqual("Assets/NewClip.anim", StartScreenRules.NewClipPath("   "));
            Assert.AreEqual("Assets/A_B_NewClip.anim", StartScreenRules.NewClipPath("A/B"), "invalid file name characters are replaced");
        }

        [Test]
        public void OpenMode_FallsBackToDerived_WhenTheClipIsNotWritable()
        {
            Assert.AreEqual(EditTargetMode.Direct, StartScreenRules.ResolveOpenMode(EditTargetMode.Direct, true));
            Assert.AreEqual(EditTargetMode.Derived, StartScreenRules.ResolveOpenMode(EditTargetMode.Direct, false));
            Assert.AreEqual(EditTargetMode.Derived, StartScreenRules.ResolveOpenMode(EditTargetMode.Derived, true));
            Assert.AreEqual(EditTargetMode.Derived, StartScreenRules.ResolveOpenMode(EditTargetMode.Derived, false));
            Assert.AreEqual(EditTargetMode.Direct, StartScreenRules.ResolveOpenMode(EditTargetMode.NewClip, true), "NewClip is not an open mode");
        }

        [Test]
        public void Selection_FillsOnlyAnEmptyOrAutoFilledAvatar()
        {
            Assert.IsTrue(StartScreenRules.ShouldAdoptSelection(false, false, true));
            Assert.IsTrue(StartScreenRules.ShouldAdoptSelection(true, true, true));
            Assert.IsFalse(StartScreenRules.ShouldAdoptSelection(true, false, true), "an avatar picked by hand stays");
            Assert.IsFalse(StartScreenRules.ShouldAdoptSelection(false, false, false));
        }

        [Test]
        public void View_WithoutAvatar_ShowsTwoPrimaryButtons_Disabled_AndAClosedAdvancedSection()
        {
            var view = new TargetSelectView(null);
            var newClip = view.Q<Button>(TargetSelectView.NewClipButtonName);
            var open = view.Q<Button>(TargetSelectView.OpenButtonName);
            Assert.IsNotNull(newClip);
            Assert.IsNotNull(open);
            Assert.IsFalse(newClip.enabledSelf);
            Assert.IsFalse(open.enabledSelf);
            var advanced = view.Q<Foldout>(TargetSelectView.AdvancedName);
            Assert.IsNotNull(advanced);
            Assert.IsFalse(advanced.value, "the advanced section starts closed");
            var missing = TooltipWalker.FindMissing(view);
            Assert.IsEmpty(missing, string.Join(", ", missing));
            Assert.AreEqual(EditTargetMode.Direct, view.Mode, "the default edit mode");
        }

        [Test]
        public void View_WithAvatar_CanStartANewClip_WithAnAutomaticPath()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var view = new TargetSelectView(null) { Avatar = avatar.Root };
            Assert.AreEqual(avatar.Root, view.Avatar);
            Assert.AreEqual(StartScreenRules.NewClipPath(avatar.Root.name), view.NewClipTargetPath);
            bool startable = !SessionService.Inspect(avatar.Root, null, EditTargetMode.NewClip).Any(i => i.IsError);
            Assert.AreEqual(startable, view.Q<Button>(TargetSelectView.NewClipButtonName).enabledSelf, "two clicks: avatar, then start");
            Assert.IsFalse(view.Q<Button>(TargetSelectView.OpenButtonName).enabledSelf, "nothing to open yet");
            StringAssert.Contains(view.NewClipTargetPath, view.Q<Button>(TargetSelectView.NewClipButtonName).tooltip);
        }

        [Test]
        public void View_AdoptsTheHierarchySelection()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            Selection.activeGameObject = avatar.Root;
            var view = new TargetSelectView(null);
            Assert.AreEqual(avatar.Root, view.Avatar);
        }
    }

    /// <summary>R3: 全身図を右パネルの幅に合わせて縮める。</summary>
    public class BodyMapScaleR3Tests
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();

        [TearDown]
        public void TearDown() => m_Cleanup.Dispose();

        [Test]
        public void ComputeScale_FitsTheWidth_WithinLimits()
        {
            Assert.AreEqual(298f, BodyMapLayout.NaturalWidth, 0.01f);
            Assert.AreEqual(1f, BodyMapLayout.ComputeScale(1000f));
            Assert.AreEqual(1f, BodyMapLayout.ComputeScale(BodyMapLayout.NaturalWidth));
            Assert.AreEqual(0.8f, BodyMapLayout.ComputeScale(BodyMapLayout.NaturalWidth * 0.8f), 1e-4f);
            Assert.AreEqual(BodyMapLayout.MinScale, BodyMapLayout.ComputeScale(10f));
            Assert.AreEqual(1f, BodyMapLayout.ComputeScale(0f), "unknown width");
            Assert.AreEqual(1f, BodyMapLayout.ComputeScale(float.NaN), "unknown width");
            Assert.AreEqual(10f, BodyMapLayout.ScaleDot(10f, 1f), 1e-4f);
            Assert.AreEqual(10f * BodyMapLayout.MinDotScale, BodyMapLayout.ScaleDot(10f, 0.6f), 1e-4f, "dots stay clickable");
        }

        [Test]
        public void SetScale_ResizesTheCanvases_AndMovesTheDots()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var session = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            using (var context = new PanelContext(session))
            {
                var view = new BodyMapView(context);
                Assert.AreEqual(1f, view.Scale);
                var body = view.Q("bodymap-" + BodyMapRegion.Body);
                Assert.AreEqual(BodyMapLayout.BodyCanvas.x, body.style.width.value.value, 1e-3f);

                view.SetScale(0.8f);
                Assert.AreEqual(0.8f, view.Scale, 1e-4f);
                Assert.AreEqual(BodyMapLayout.BodyCanvas.x * 0.8f, body.style.width.value.value, 1e-3f);
                Assert.AreEqual(BodyMapLayout.BodyCanvas.y * 0.8f, body.style.height.value.value, 1e-3f);
                var hand = view.Q("bodymap-" + BodyMapRegion.LeftHand);
                Assert.AreEqual(BodyMapLayout.HandCanvas.x * 0.8f, hand.style.width.value.value, 1e-3f);

                Assert.IsTrue(BodyMapLayout.TryGet(HumanBodyBones.Head, out _, out var p));
                var dot = view.Dots[HumanBodyBones.Head];
                float d = BodyMapLayout.ScaleDot(BodyMapLayout.BodyDotSize, 0.8f);
                Assert.AreEqual(p.x * BodyMapLayout.BodyCanvas.x * 0.8f - d * 0.5f, dot.style.left.value.value, 1e-3f);
                Assert.AreEqual(d, dot.style.width.value.value, 1e-3f);

                view.SetScale(0.1f);
                Assert.AreEqual(BodyMapLayout.MinScale, view.Scale, 1e-4f, "clamped");
            }
        }
    }
}
