using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.Features.Fbik;
using Dennokoworks.DenAni.Editor.Features.Fbik.UI;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Editor.Features.OnionSkin.UI;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Editor.Features.VrcChecks;
using Dennokoworks.DenAni.Editor.Features.VrcChecks.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Core;
using Dennokoworks.DenAni.Tests.Shared;
using Dennokoworks.DenAni.Tests.UI;
using NUnit.Framework;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;
using DenAniLanguage = Dennokoworks.DenAni.Editor.Core.Localization.DenAniLanguage;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>R3（UI_UX_PLAN.md §4.9）: Features のパネルのボタンとトグル、主な入力欄にツールチップがあること。</summary>
    public class FeatureTooltipTests : CoreTestBase
    {
        private readonly TestCleanup m_Cleanup = new TestCleanup();

        [SetUp]
        public void SetUp() => FeaturesL10n.RegisterAll();

        [TearDown]
        public void TearDown()
        {
            FbikToolState.Release();
            OnionSkinState.Enabled = false;
            m_Cleanup.Dispose();
        }

        private EditSession GenericSession()
        {
            var avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f, 0.5f, 3f, 1f, 4f));
            doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 0f, 1f, 100f));
            return new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
        }

        private EditSession HumanoidSession()
        {
            var avatar = m_Cleanup.Add(TestAvatarFactory.CreateTPose());
            return new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
        }

        /// <summary>レイヤー 2 つ（Override と Additive）と保護区間を足す（行ごとのボタンも検査するため）。</summary>
        private static void AddLayersAndRanges(EditSession session)
        {
            Assert.IsTrue(FeatureOperations.Run(session, LayerOperations.AddLayer(session.Document, "A", LayerBlendMode.Override)));
            Assert.IsTrue(FeatureOperations.Run(session, LayerOperations.AddLayer(session.Document, "B", LayerBlendMode.Additive)));
            Assert.IsTrue(FeatureOperations.Run(session, ProtectedRanges.Add(session.Document, 0f, 0.5f)));
        }

        private static List<string> Missing(EditSession session)
        {
            var missing = new List<string>();
            using (var context = new PanelContext(session))
            {
                foreach (var id in FeatureUiRegistrationTests.PanelIds)
                {
                    var panel = UiRegistry.FindPanel(id);
                    VisualElement root;
                    if (panel.IsAvailable(session)) root = panel.Create(context);
                    else if (id == VrcChecksPanel.PanelId) root = panel.Create(context); // VRC SDK が無くても組み立てて検査する
                    else continue;
                    missing.AddRange(TooltipWalker.FindMissing(root).Select(m => id + ": " + m));
                    missing.AddRange(MissingFieldTooltips(root).Select(m => id + ": " + m));
                }
            }
            return missing;
        }

        /// <summary>
        /// 主な入力欄（Enum、Object、Text、Slider、Color、LayerMask、数値）でツールチップの無いもの。
        /// 部品の中に入れ子で使われる欄（スライダーの数値欄など）はラベルが無いので、ラベルのある欄だけを見る。
        /// </summary>
        private static IEnumerable<string> MissingFieldTooltips(VisualElement root)
        {
            var result = new List<string>();
            void Check<T, TValue>() where T : BaseField<TValue> =>
                root.Query<T>().ForEach(f =>
                {
                    if (!string.IsNullOrEmpty(f.label) && string.IsNullOrEmpty(f.tooltip)) result.Add(typeof(T).Name + " '" + f.label + "'");
                });
            Check<EnumField, System.Enum>();
            Check<UnityEditor.UIElements.ObjectField, UnityEngine.Object>();
            Check<UnityEditor.UIElements.ColorField, UnityEngine.Color>();
            Check<UnityEditor.UIElements.LayerMaskField, int>();
            Check<Slider, float>();
            Check<IntegerField, int>();
            Check<FloatField, float>();
            Check<TextField, string>();
            return result;
        }

        [Test]
        public void FeaturePanels_HaveTooltips_Generic()
        {
            var session = GenericSession();
            AddLayersAndRanges(session);
            var missing = Missing(session);
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }

        [Test]
        public void FeaturePanels_HaveTooltips_Humanoid()
        {
            var session = HumanoidSession();
            AddLayersAndRanges(session);
            var missing = Missing(session);
            Assert.IsEmpty(missing, string.Join(", ", missing));
        }

        [Test]
        public void FeaturePanels_HaveTabTooltips_InBothLanguages()
        {
            foreach (var id in FeatureUiRegistrationTests.PanelIds)
            {
                string key = UiRegistry.FindPanel(id).TitleKey + ".tooltip";
                Assert.IsTrue(L10n.TryGetEntry(key, out var ja, out var en), key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(ja), key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(en), key);
            }
        }

        [Test]
        public void FeatureUi_TakesTheTooltipFromTheLabelKey()
        {
            Assert.AreEqual(L10n.Get("features.layers.add.tooltip"), FeatureUi.Button("features.layers.add", () => { }).tooltip);
            Assert.IsNull(FeatureUi.TooltipOf("test.r3.noTooltip"));
            Assert.IsNull(FeatureUi.TooltipOf(null));
        }

        [Test]
        public void LayerWording_UsesUnkeyedChanges_AndTheGlossary()
        {
            StringAssert.Contains("未登録の変更", L10n.Get("features.layers.keyOverrides", DenAniLanguage.Japanese));
            StringAssert.EndsWith(L10n.Get(L10n.GlossaryPrefix + "pending", DenAniLanguage.English),
                L10n.Get("features.layers.keyOverrides.tooltip", DenAniLanguage.English));
            StringAssert.EndsWith(L10n.Get(L10n.GlossaryPrefix + "protectedRange", DenAniLanguage.Japanese),
                L10n.Get("features.reduce.protectedMode.tooltip", DenAniLanguage.Japanese));
            StringAssert.EndsWith(L10n.Get(L10n.GlossaryPrefix + "writeDefaults", DenAniLanguage.English),
                L10n.Get("features.vrc.wd.tooltip", DenAniLanguage.English));
        }
    }
}
