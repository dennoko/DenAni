using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>ブロッキングの階段表示の切り替え（HUD）と、ユーザー設定の既定値。</summary>
    public class StepInBlockingUiTests
    {
        private SceneHudView m_View;

        [TearDown]
        public void TearDown()
        {
            m_View?.Bind(null, null);
            m_View = null;
            DenAniUserPrefs.Store = null;
        }

        [Test]
        public void Prefs_DefaultInterpolates_AndStoresTheChoice()
        {
            DenAniUserPrefs.Store = new MemoryPrefsStore();
            Assert.IsFalse(DenAniUserPrefs.StepInBlocking, "blocking interpolates by default");
            DenAniUserPrefs.StepInBlocking = true;
            Assert.IsTrue(DenAniUserPrefs.StepInBlocking);
        }

        [Test]
        public void Hud_ShowsTheSteppedButtonOnlyInBlocking_AndFollowsTheOption()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(ArmMuscle, AutoCurve(T(0), 0f, T(30), 1f));
            var session = new EditSession(null, doc, null, null, EditTargetMode.Direct);
            session.Viewport.SetWorkMode(WorkMode.Refine);
            m_View = new SceneHudView();
            m_View.Bind(session, null);
            Assert.IsNotNull(m_View.StepButton);
            Assert.IsFalse(string.IsNullOrEmpty(m_View.StepButton.tooltip), "the stepped button explains itself");
            Assert.AreEqual(DisplayStyle.None, m_View.StepButton.style.display.value, "hidden in Refine (always interpolated)");

            session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.AreEqual(DisplayStyle.Flex, m_View.StepButton.style.display.value);
            var off = m_View.StepButton.style.unityFontStyleAndWeight.value;

            session.Viewport.SetStepInBlocking(true);
            Assert.AreNotEqual(off, m_View.StepButton.style.unityFontStyleAndWeight.value, "the button shows that stepped is on");
            session.Viewport.SetStepInBlocking(false);
            Assert.AreEqual(off, m_View.StepButton.style.unityFontStyleAndWeight.value);
        }
    }

    /// <summary>ポーズタブの接地のボタン。</summary>
    public class GroundingPanelTests
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();
        private PanelContext m_Context;

        [TearDown]
        public void TearDown()
        {
            m_Context?.Dispose();
            m_Cleanup.Dispose();
        }

        [Test]
        public void PoseTab_HasTheGroundingButtons_WithTooltips()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            var session = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            m_Context = new PanelContext(session);
            var root = new PosePanel().Create(m_Context);
            var row = root.Q(PosePanel.GroundRowName);
            Assert.IsNotNull(row);
            Assert.AreEqual(DisplayStyle.Flex, row.style.display.value, "shown for a Humanoid avatar");
            foreach (var name in new[] { PosePanel.PlantLeftButtonName, PosePanel.PlantRightButtonName, PosePanel.GroundBodyButtonName })
            {
                var button = root.Q<Button>(name);
                Assert.IsNotNull(button, name);
                Assert.IsFalse(string.IsNullOrEmpty(button.text), name);
                Assert.IsFalse(string.IsNullOrEmpty(button.tooltip), name);
            }
        }

        [Test]
        public void ShortcutIds_AreRegistered()
        {
            Assert.AreEqual("DenAni/Scene/Ground (Selected Foot or Body)", DenAniShortcuts.SceneIds.Ground);
            Assert.AreEqual("DenAni/Window/Ground the Body", DenAniShortcuts.WindowIds.GroundBody);
        }
    }
}
