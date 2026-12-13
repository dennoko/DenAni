using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>R2a: Scene のタイムライン HUD の計算（スクラブバー、◆、中割りの表示条件）。</summary>
    public class SceneHudMathTests
    {
        // 幅 216、余白 8 → 使える幅 200。長さ 100 なら 1 フレーム = 2 px
        private const float W = 216f;

        [Test]
        public void FrameToX_MapsTheRangeBetweenThePaddings()
        {
            Assert.AreEqual(8f, SceneHudMath.FrameToX(0, 100, W), 1e-4f);
            Assert.AreEqual(108f, SceneHudMath.FrameToX(50, 100, W), 1e-4f);
            Assert.AreEqual(208f, SceneHudMath.FrameToX(100, 100, W), 1e-4f);
            Assert.AreEqual(208f, SceneHudMath.FrameToX(130, 100, W), 1e-4f, "beyond the length is clamped to the end");
            Assert.AreEqual(8f, SceneHudMath.FrameToX(-5, 100, W), 1e-4f);
            Assert.AreEqual(208f, SceneHudMath.FrameToX(1, 0, W), 1e-4f, "a zero length counts as one frame");
        }

        [Test]
        public void XToFrame_RoundsAndClamps()
        {
            Assert.AreEqual(50, SceneHudMath.XToFrame(108f, 100, W));
            Assert.AreEqual(51, SceneHudMath.XToFrame(110.2f, 100, W));
            Assert.AreEqual(50, SceneHudMath.XToFrame(108.9f, 100, W), "rounds to the nearest frame");
            Assert.AreEqual(0, SceneHudMath.XToFrame(-20f, 100, W));
            Assert.AreEqual(100, SceneHudMath.XToFrame(1000f, 100, W));
            Assert.AreEqual(0, SceneHudMath.XToFrame(5f, 100, 10f), "no usable width");
        }

        [Test]
        public void FrameAndX_RoundTrip()
        {
            foreach (float width in new[] { 120f, 333f, 1024f })
                for (int f = 0; f <= 120; f++)
                    Assert.AreEqual(f, SceneHudMath.XToFrame(SceneHudMath.FrameToX(f, 120, width), 120, width), $"{f} @ {width}");
        }

        [Test]
        public void HitDiamond_PicksTheNearestWithinTheRadius()
        {
            var keys = new[] { 10, 12, 50, 150 };
            Assert.AreEqual(10, SceneHudMath.HitDiamond(keys, 29f, 100, W), "x(10) = 28, x(12) = 32");
            Assert.AreEqual(12, SceneHudMath.HitDiamond(keys, 31f, 100, W));
            Assert.AreEqual(50, SceneHudMath.HitDiamond(keys, 112f, 100, W));
            Assert.IsNull(SceneHudMath.HitDiamond(keys, 70f, 100, W));
            Assert.IsNull(SceneHudMath.HitDiamond(new[] { 150 }, 208f, 100, W), "keys beyond the length are not drawn");
            Assert.IsNull(SceneHudMath.HitDiamond(null, 10f, 100, W));
            Assert.AreEqual(10, SceneHudMath.HitDiamond(new[] { 10, 11 }, 29f, 100, W), "a tie goes to the earlier key");
        }

        private static ClipDocument Doc(out Track arm)
        {
            var doc = new ClipDocument(60f, 60);
            arm = doc.AddTrack(ArmMuscle, AutoCurve(T(0), 0f, T(30), 1f));
            doc.AddTrack(Pos("Prop", 'x'), AutoCurve(T(10), 0f, T(40), 1f));
            return doc;
        }

        [Test]
        public void Diamonds_FollowTheModeAndTheSelection()
        {
            var doc = Doc(out var arm);
            var viewport = new ViewportState();
            viewport.SetWorkMode(WorkMode.Blocking);
            CollectionAssert.AreEqual(new[] { 0, 10, 30, 40 }, SceneHudMath.CollectDiamonds(doc, viewport), "blocking: all keys");
            viewport.Selection.SetTracks(new[] { arm.Id });
            CollectionAssert.AreEqual(new[] { 0, 10, 30, 40 }, SceneHudMath.CollectDiamonds(doc, viewport), "blocking ignores the selection");
            Assert.IsNull(SceneHudMath.ResolveDiamondTracks(viewport));

            viewport.SetWorkMode(WorkMode.Refine);
            CollectionAssert.AreEqual(new[] { 0, 30 }, SceneHudMath.CollectDiamonds(doc, viewport), "refine: the selected bone's keys");
            viewport.Selection.SetTracks(null);
            CollectionAssert.AreEqual(new[] { 0, 10, 30, 40 }, SceneHudMath.CollectDiamonds(doc, viewport), "refine without a selection: all keys");
        }

        [Test]
        public void Inbetween_IsShownOnlyBetweenKeysInRefine()
        {
            var keys = new[] { 0, 30 };
            Assert.IsTrue(SceneHudMath.ShouldShowInbetween(WorkMode.Refine, true, keys, 15));
            Assert.IsFalse(SceneHudMath.ShouldShowInbetween(WorkMode.Refine, true, keys, 0), "on a key");
            Assert.IsFalse(SceneHudMath.ShouldShowInbetween(WorkMode.Refine, true, keys, 30), "on a key");
            Assert.IsFalse(SceneHudMath.ShouldShowInbetween(WorkMode.Refine, true, keys, 40), "no next key");
            Assert.IsFalse(SceneHudMath.ShouldShowInbetween(WorkMode.Blocking, true, keys, 15), "blocking");
            Assert.IsFalse(SceneHudMath.ShouldShowInbetween(WorkMode.Refine, false, keys, 15), "not humanoid");
            Assert.AreEqual(0.5f, SceneHudMath.LinearT(0, 30, 15), 1e-6f);
            Assert.AreEqual(0f, SceneHudMath.LinearT(10, 10, 10));
        }

        [Test]
        public void PendingCount_AndWidth()
        {
            Assert.AreEqual(2, SceneHudMath.DisplayPendingCount(2, 6));
            Assert.AreEqual(3, SceneHudMath.DisplayPendingCount(0, 3), "non-bone changes fall back to channels");
            Assert.AreEqual(0, SceneHudMath.DisplayPendingCount(0, 0));
            Assert.AreEqual(1000f - SceneHudMath.HudSideMargin, SceneHudMath.ComputeHudWidth(1000f), 1e-4f);
            Assert.AreEqual(SceneHudMath.MinHudWidth, SceneHudMath.ComputeHudWidth(100f), 1e-4f, "narrow views keep a minimum");
            Assert.AreEqual(SceneHudMath.MinHudWidth, SceneHudMath.ComputeHudWidth(float.NaN), 1e-4f);
            Assert.AreEqual(SceneHudMath.MaxHudWidth, SceneHudMath.ComputeHudWidth(10000f), 1e-4f);
        }
    }

    /// <summary>R2a: HUD の組み立て（パネルに付けずに、セッションあり / なしで例外なく作れること）。</summary>
    public class SceneHudViewTests
    {
        private SceneHudView m_View;

        [TearDown]
        public void TearDown()
        {
            m_View?.Bind(null, null);
            m_View = null;
        }

        [Test]
        public void WithoutSession_ShowsTheHint()
        {
            m_View = new SceneHudView();
            m_View.Bind(null, null);
            Assert.AreEqual(DisplayStyle.Flex, m_View.NoSessionLabel.style.display.value);
            Assert.AreEqual(DisplayStyle.None, m_View.Content.style.display.value);
            Assert.IsFalse(string.IsNullOrEmpty(m_View.NoSessionLabel.text));
            Assert.IsFalse(m_View.Content.enabledSelf);
        }

        [Test]
        public void WithSession_FollowsTheSessionEvents()
        {
            var doc = Doc();
            var session = new EditSession(null, doc, null, null, EditTargetMode.Direct);
            session.Viewport.SetWorkMode(WorkMode.Refine);
            m_View = new SceneHudView();
            m_View.Bind(session, null);
            Assert.AreSame(session, m_View.Session);
            Assert.AreEqual(DisplayStyle.Flex, m_View.Content.style.display.value);
            Assert.AreEqual(DisplayStyle.None, m_View.NoSessionLabel.style.display.value);
            CollectionAssert.AreEqual(new[] { 0, 30 }, m_View.KeyFrames);
            Assert.AreEqual(60, m_View.ScrubBar.LengthFrames);
            StringAssert.Contains("60", m_View.FrameLabel.text);
            Assert.AreEqual(DisplayStyle.None, m_View.PendingLabel.style.display.value, "nothing unkeyed");
            Assert.AreEqual(DisplayStyle.None, m_View.InbetweenRow.style.display.value, "on a key");

            // パネルに付いていないので、イベントで同期して更新される
            session.Viewport.Time.SetFrame(15);
            Assert.AreEqual(15, m_View.ScrubBar.CurrentFrame);
            StringAssert.StartsWith("15", m_View.FrameLabel.text);
            Assert.AreEqual(DisplayStyle.Flex, m_View.InbetweenRow.style.display.value, "refine, between keys");

            session.Overrides.SetPending(ArmMuscle, 0.3f);
            Assert.AreEqual(DisplayStyle.Flex, m_View.PendingLabel.style.display.value);
            StringAssert.Contains("1", m_View.PendingLabel.text);

            session.Viewport.SetWorkMode(WorkMode.Blocking);
            Assert.AreEqual(DisplayStyle.None, m_View.InbetweenRow.style.display.value, "no breakdown slider in blocking");

            session.Viewport.Time.SetFrame(16);
            Assert.AreEqual(16, m_View.ScrubBar.CurrentFrame);

            m_View.Bind(null, null);
            Assert.AreEqual(DisplayStyle.Flex, m_View.NoSessionLabel.style.display.value);
            session.Viewport.Time.SetFrame(20);
            Assert.AreEqual(16, m_View.ScrubBar.CurrentFrame, "unsubscribed after unbinding");
        }

        [Test]
        public void EveryButtonAndTheSlider_HaveTooltips()
        {
            m_View = new SceneHudView();
            var buttons = m_View.Query<Button>().ToList();
            Assert.GreaterOrEqual(buttons.Count, 11, "7 transport buttons, middle, key, 2 modes");
            foreach (var b in buttons) Assert.IsFalse(string.IsNullOrEmpty(b.tooltip), b.text);
            foreach (var s in m_View.Query<Slider>().ToList()) Assert.IsFalse(string.IsNullOrEmpty(s.tooltip));
            Assert.IsFalse(string.IsNullOrEmpty(m_View.ScrubBar.tooltip));
            StringAssert.Contains("K", m_View.KeyButton.text, "the main button shows its shortcut");
        }

        private static ClipDocument Doc()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(ArmMuscle, AutoCurve(T(0), 0f, T(30), 1f));
            return doc;
        }
    }
}
