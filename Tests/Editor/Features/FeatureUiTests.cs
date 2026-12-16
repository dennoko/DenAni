using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features;
using Dennokoworks.DenAni.Editor.Features.Colliders;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Editor.Features.Fbik;
using Dennokoworks.DenAni.Editor.Features.Fbik.UI;
using Dennokoworks.DenAni.Editor.Features.FootIk;
using Dennokoworks.DenAni.Editor.Features.FootIk.UI;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Editor.Features.Layers.UI;
using Dennokoworks.DenAni.Editor.Features.OnionSkin.UI;
using Dennokoworks.DenAni.Editor.Features.PlayPreview;
using Dennokoworks.DenAni.Editor.Features.PlayPreview.UI;
using Dennokoworks.DenAni.Editor.Features.Reduction;
using Dennokoworks.DenAni.Editor.Features.Reduction.UI;
using Dennokoworks.DenAni.Editor.Features.VrcChecks;
using Dennokoworks.DenAni.Editor.Features.VrcChecks.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Core;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine.UIElements;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;
using DenAniLanguage = Dennokoworks.DenAni.Editor.Core.Localization.DenAniLanguage;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>WP5b のパネル・ツール・補助描画・ツールバーの登録（UiRegistry で見つかるか）。</summary>
    public class FeatureUiRegistrationTests
    {
        public static readonly string[] PanelIds =
        {
            LayerPanel.PanelId, FootIkPanel.PanelId, ReductionPanel.PanelId, OnionSkinPanel.PanelId,
            FbikPanel.PanelId, PlayPreviewPanel.PanelId, VrcChecksPanel.PanelId,
        };

        [Test]
        public void NewPanels_AreRegistered_InOrder_AfterStandardPanels()
        {
            var ids = UiRegistry.GetPanels().Select(p => p.Id).ToList();
            CollectionAssert.IsSubsetOf(PanelIds, ids);
            CollectionAssert.IsOrdered(PanelIds.Select(id => ids.IndexOf(id)).ToList());
            Assert.Greater(ids.IndexOf(LayerPanel.PanelId), ids.IndexOf(BackupPanel.PanelId), "Phase 2 panels follow the standard panels");
            foreach (var id in PanelIds)
            {
                var p = UiRegistry.FindPanel(id);
                Assert.IsNotNull(p, id);
                Assert.AreEqual(id, p.Id);
                Assert.AreEqual(PanelPlacement.Right, p.Placement);
            }
            Assert.IsInstanceOf<LayerPanel>(UiRegistry.FindPanel(LayerPanel.PanelId));
        }

        [Test]
        public void FbikTool_IsRegistered()
        {
            Assert.IsInstanceOf<FbikTool>(UiRegistry.FindSceneTool(FbikTool.ToolId));
            var tools = UiRegistry.GetSceneTools().Select(t => t.Id).ToList();
            // R2a: 標準のツールはポーズツール 1 つ（選択・FK・IK を統合）。全身 IK は詳細のツールとしてその後ろに残る
            Assert.Greater(tools.IndexOf(FbikTool.ToolId), tools.IndexOf(Dennokoworks.DenAni.Editor.UI.Scene.PoseTool.ToolId), "after the standard pose tool");
        }

        [Test]
        public void Overlays_AndToolbarItem_AreRegistered()
        {
            var overlays = UiRegistry.GetSceneOverlays();
            Assert.IsTrue(overlays.Any(o => o is OnionSkinOverlay), "onion skin overlay");
            Assert.IsTrue(overlays.Any(o => o is FbikCenterOfMassOverlay), "center of mass overlay");
            Assert.IsTrue(UiRegistry.GetToolbarItems(ToolbarSection.Left).Any(i => i is OnionSkinToolbarItem), "onion skin toolbar toggle");
        }

        [Test]
        public void Titles_AreLocalized_InBothLanguages()
        {
            FeaturesL10n.RegisterAll();
            var keys = PanelIds.Select(id => UiRegistry.FindPanel(id).TitleKey).ToList();
            keys.Add(new FbikTool().TitleKey);
            keys.Add("features.onionSkin.toggle");
            keys.Add(LayerCloseGuard.WarningKey);
            foreach (var k in keys)
            {
                Assert.IsTrue(L10n.Contains(k), k);
                Assert.AreNotEqual(k, L10n.Get(k, DenAniLanguage.Japanese), k);
                Assert.AreNotEqual(k, L10n.Get(k, DenAniLanguage.English), k);
            }
            foreach (PlayPreviewState s in Enum.GetValues(typeof(PlayPreviewState)))
                Assert.IsTrue(L10n.Contains(PlayPreviewPanel.StateKey(s)), s.ToString());
        }

        [Test]
        public void Availability_DependsOnSession()
        {
            foreach (var id in PanelIds) Assert.IsFalse(UiRegistry.FindPanel(id).IsAvailable(null), id);
        }
    }

    /// <summary>WP5b のパネルを Generic のテスト用セッションで組み立てる（例外が出ないこと）と、パネルの補助のロジック。</summary>
    public class FeatureUiSessionTests : CoreTestBase
    {
        private ClipDocument m_Doc;
        private EditSession m_Session;
        private GenericAvatar m_Avatar;
        private readonly List<string> m_Messages = new List<string>();

        [SetUp]
        public void SetUp()
        {
            FeaturesL10n.RegisterAll();
            m_Avatar = CreateGenericAvatar();
            m_Doc = new ClipDocument(60f, 60);
            m_Doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f, 0.5f, 3f, 1f, 4f));
            m_Doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 0f, 1f, 100f));
            m_Session = new EditSession(null, m_Doc, AvatarContext.Capture(m_Avatar.Root), null, EditTargetMode.Direct);
            m_Messages.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            FbikToolState.Release();
            OnionSkinState.Enabled = false;
        }

        private PanelContext Context() => new PanelContext(m_Session, null, m_Messages.Add);

        private void AddLayer(string name, LayerBlendMode mode = LayerBlendMode.Override)
        {
            var r = LayerOperations.AddLayer(m_Session.Document, name, mode);
            Assert.IsTrue(FeatureOperations.Run(m_Session, r), "layer added");
        }

        [Test]
        public void AllNewPanels_BuildWithoutExceptions()
        {
            using (var context = Context())
            {
                foreach (var id in FeatureUiRegistrationTests.PanelIds)
                {
                    var panel = UiRegistry.FindPanel(id);
                    VisualElement e = null;
                    Assert.DoesNotThrow(() => e = panel.Create(context), id);
                    Assert.IsNotNull(e, id);
                }
                Assert.DoesNotThrow(() => context.RaiseChanged(PanelChange.All));
                m_Session.Viewport.Time.SetFrame(10);
                Assert.DoesNotThrow(() => m_Session.Execute(SetMarkersCommand.AddMarker(m_Session.Document,
                    new RangeMarker("m", 0f, 0.5f, RangeMarkerTags.Protected))));
            }
        }

        [Test]
        public void AllNewPanels_BuildWithLayersAndMarkers()
        {
            AddLayer("A");
            AddLayer("B", LayerBlendMode.Additive);
            Assert.IsTrue(FeatureOperations.Run(m_Session, ProtectedRanges.Add(m_Session.Document, 0f, 0.5f)));
            using (var context = Context())
            {
                foreach (var id in FeatureUiRegistrationTests.PanelIds)
                    Assert.IsNotNull(UiRegistry.FindPanel(id).Create(context), id);
            }
        }

        [Test]
        public void LayerPanel_RowsFollowTheDocument()
        {
            using (var context = Context())
            {
                var root = new LayerPanel().Create(context);
                // パネルには合成用のスライダーもあるので、レイヤーの行のウェイトだけを数える
                UQueryBuilder<Slider> LayerWeights() => root.Query<Slider>().Where(s => s.tooltip == Dennokoworks.DenAni.Editor.Features.Common.UI.FeatureUi.TooltipOf("features.layers.weight"));
                Assert.AreEqual(0, LayerWeights().ToList().Count, "no layer rows");
                AddLayer("A");
                Assert.AreEqual(1, LayerWeights().ToList().Count, "one weight slider per layer");
                AddLayer("B");
                Assert.AreEqual(2, LayerWeights().ToList().Count);

                // 設定だけの変更では行を作り直さず、表示を更新する（一番上の行が最後のレイヤー）
                var layers = LayerOperations.GetLayers(m_Session.Document);
                var topSlider = LayerWeights().First();
                Assert.IsTrue(FeatureOperations.Run(m_Session, LayerOperations.SetWeight(m_Session.Document, layers[1].Id, 0.25f)));
                Assert.AreSame(topSlider, LayerWeights().First(), "rows are kept when only properties change");
                Assert.AreEqual(0.25f, topSlider.value, 1e-6f, "the top row shows the last layer");
                Assert.AreEqual(1f, LayerWeights().Last().value, 1e-6f);

                Assert.IsTrue(m_Session.Commands.Undo());
                Assert.AreEqual(1f, topSlider.value, 1e-6f);
                Assert.IsTrue(FeatureOperations.Run(m_Session, LayerOperations.RemoveLayer(m_Session.Document, layers[0].Id)));
                Assert.AreEqual(1, LayerWeights().ToList().Count, "rows are rebuilt when the structure changes");
            }
        }

        [Test]
        public void LayerPanel_Helpers()
        {
            CollectionAssert.AreEqual(new[] { "Armature/Hair", "Body" }, LayerPanel.ParsePaths(" Armature/Hair/ ,\nBody\n\nBody"));
            Assert.IsEmpty(LayerPanel.ParsePaths(null));

            var mask = LayerPanel.WithPart(LayerMaskData.All, HumanPart.LeftArm, false);
            Assert.IsFalse(mask.IncludesPart(HumanPart.LeftArm));
            Assert.IsTrue(mask.IncludesPart(HumanPart.RightArm));
            var paths = LayerPanel.WithNonHumanoid(mask, false, new[] { "Prop" });
            Assert.IsFalse(paths.IncludeNonHumanoid);
            CollectionAssert.AreEqual(new[] { "Prop" }, paths.ExcludedPaths);
            Assert.IsFalse(paths.IncludesPart(HumanPart.LeftArm), "parts are kept");
            foreach (var p in LayerPanel.MaskParts()) Assert.AreNotEqual(0, LayerMaskData.Bit(p) & LayerMaskData.AllHumanParts);
            Assert.AreEqual(LayerMaskData.AllHumanParts, LayerPanel.MaskParts().Aggregate(0, (b, p) => b | LayerMaskData.Bit(p)));
        }

        [Test]
        public void ReductionPanel_SelectedOnly_FiltersTracks()
        {
            var prop = m_Doc.Tracks[0];
            var smile = m_Doc.Tracks[1];
            m_Session.Viewport.Selection.SetTracks(new[] { prop.Id });
            var s = ReductionPanel.BuildSettings(m_Session, new ReductionSettings(), selectedOnly: true);
            Assert.IsTrue(s.TrackFilter(prop));
            Assert.IsFalse(s.TrackFilter(smile));
            Assert.IsNull(ReductionPanel.BuildSettings(m_Session, new ReductionSettings(), selectedOnly: false).TrackFilter);
        }

        [Test]
        public void FbikPanel_ChangesSettingsThroughCommands()
        {
            using (var context = Context())
            {
                Assert.IsNull(m_Doc.GetExtension<FbikSettingsExtension>());
                Assert.IsTrue(FbikPanel.ChangeFbik(context, s => s.Iterations = 7));
                Assert.AreEqual(7, m_Doc.GetExtension<FbikSettingsExtension>().Iterations);
                Assert.IsFalse(FbikPanel.ChangeFbik(context, s => s.Iterations = 7), "no command when nothing changes");
                Assert.IsTrue(FbikPanel.ChangeContacts(context, c => c.UseSceneColliders = true));
                Assert.IsTrue(m_Doc.GetExtension<ContactSettingsExtension>().UseSceneColliders);
                Assert.IsTrue(m_Session.Commands.Undo());
                Assert.IsTrue(m_Session.Commands.Undo());
                Assert.IsNull(m_Doc.GetExtension<FbikSettingsExtension>());
            }
        }

        [Test]
        public void FootIkPanel_ModeDefaultsToOff_AndSetSettingsWorks()
        {
            Assert.AreEqual(FootIkGenerationMode.Off, FootIkPanel.CurrentMode(m_Doc));
            Assert.IsTrue(FeatureOperations.Run(m_Session, FootIkOperations.SetSettings(m_Doc, new FootIkSettingsExtension(FootIkGenerationMode.Manual, true))));
            Assert.AreEqual(FootIkGenerationMode.Manual, FootIkPanel.CurrentMode(m_Doc));
            var tracker = FootIkPanel.GetTracker(m_Session);
            Assert.AreSame(tracker, FootIkPanel.GetTracker(m_Session), "kept across panel rebuilds");
        }

        [Test]
        public void FbikToolState_IsNull_ForGenericAvatar()
        {
            Assert.IsNull(FbikToolState.GetController(m_Session));
            var tool = new FbikTool();
            Assert.DoesNotThrow(() => tool.OnActivate(new ToolContext(m_Session, null, null)));
            Assert.DoesNotThrow(tool.OnDeactivate);
        }

        [Test]
        public void OnionSkin_ToolbarItemAndOverlay_FollowState()
        {
            var overlay = new OnionSkinOverlay();
            OnionSkinState.Enabled = false;
            using (var context = new PanelContext(null))
            {
                var item = new OnionSkinToolbarItem().Create(context);
                Assert.IsInstanceOf<Toggle>(item);
                var toggle = (Toggle)item;
                Assert.IsFalse(toggle.value);
                OnionSkinState.Enabled = true;
                Assert.IsTrue(toggle.value, "the toggle follows the state");
                Assert.IsTrue(overlay.Enabled);
                Assert.IsTrue(OnionSkinState.Settings.Enabled);
                OnionSkinState.Enabled = false;
                Assert.IsFalse(toggle.value);
                Assert.IsFalse(overlay.Enabled);
                Assert.IsNull(OnionSkinState.EnsureController(null));
            }
        }

        [Test]
        public void VrcCheckRunner_RunsEachValidatorAtItsStage()
        {
            Assert.AreEqual(ValidationStage.Save, VrcCheckRunner.ChooseStage(ValidationStage.Save | ValidationStage.Export));
            Assert.AreEqual(ValidationStage.Export, VrcCheckRunner.ChooseStage(ValidationStage.Start | ValidationStage.Export));
            Assert.AreEqual(ValidationStage.Start, VrcCheckRunner.ChooseStage(ValidationStage.Start));
            Assert.AreEqual(ValidationStage.None, VrcCheckRunner.ChooseStage(ValidationStage.None));

            var save = new RecordingValidator("vrc.testSave", ValidationStage.Save | ValidationStage.Export);
            var start = new RecordingValidator("vrc.testStart", ValidationStage.Start);
            var issues = VrcCheckRunner.Run(m_Session, new IValidator[] { save, start });
            Assert.AreEqual(2, issues.Count);
            Assert.AreEqual(ValidationStage.Save, save.Seen.Stage);
            Assert.IsNotNull(save.Seen.Compiled, "save and export validators get the compiled clip");
            Assert.AreSame(m_Avatar.Root, save.Seen.AvatarRoot);
            Assert.AreEqual(ValidationStage.Start, start.Seen.Stage);
            Assert.IsNull(start.Seen.Compiled);
            Assert.AreEqual("vrc.testSave", issues[0].Source);

            using (ExtensionRegistry.Override<IValidator>(save, new RecordingValidator("other", ValidationStage.Save)))
            {
                Assert.AreEqual(1, VrcCheckRunner.GetValidators().Count, "only vrc.* validators");
                Assert.IsTrue(VrcCheckRunner.HasVrcModule);
                Assert.IsTrue(new VrcChecksPanel().IsAvailable(m_Session));
            }
            Assert.IsNull(VrcCheckRunner.ScanAvatarAnimator(m_Avatar.Root), "the test avatar has no controller");
        }

        private sealed class RecordingValidator : IValidator
        {
            public RecordingValidator(string id, ValidationStage stages)
            {
                Id = id;
                Stages = stages;
            }

            public string Id { get; }
            public ValidationStage Stages { get; }
            public ValidationContext Seen;

            public IEnumerable<ValidationIssue> Validate(ValidationContext context)
            {
                Seen = context;
                yield return new ValidationIssue(ValidationSeverity.Info, Id, Id);
            }
        }
    }

    /// <summary>保護範囲（denani.protected のマーカー）の追加と削除。</summary>
    public class ProtectedRangesTests
    {
        [Test]
        public void AddAndRemove_AreSingleUndoSteps()
        {
            var doc = new ClipDocument(60f, 60);
            var id = doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 0f, 1f, 1f)).Id;
            var bus = FeatureTestUtil.Bus(doc);
            doc.SetMarkers(new[] { new RangeMarker("other", 0f, 1f, "other.tag") });

            var add = ProtectedRanges.Add(doc, 0.1f, 0.4f, new[] { id });
            Assert.IsTrue(add.Success);
            Assert.IsTrue(bus.Execute(add.Command));
            var list = ProtectedRanges.List(doc);
            Assert.AreEqual(1, list.Count, "markers with other tags are not listed");
            Assert.AreEqual(RangeMarkerTags.Protected, list[0].Tag);
            Assert.IsTrue(list[0].AppliesTo(id));
            Assert.AreEqual(0.1f, list[0].StartTime, 1e-6f);

            var remove = ProtectedRanges.Remove(doc, list[0].Id);
            Assert.IsTrue(bus.Execute(remove.Command));
            Assert.AreEqual(0, ProtectedRanges.List(doc).Count);
            Assert.AreEqual(1, doc.Markers.Count, "other markers are kept");
            Assert.IsTrue(bus.Undo());
            Assert.AreEqual(1, ProtectedRanges.List(doc).Count);
        }

        [Test]
        public void InvalidInput_ReturnsErrors()
        {
            var doc = new ClipDocument(60f, 60);
            Assert.AreEqual(ProtectedRanges.InvalidRangeKey, ProtectedRanges.Add(doc, 0.5f, 0.1f).ErrorKey);
            Assert.AreEqual(ProtectedRanges.InvalidRangeKey, ProtectedRanges.Add(doc, -1f, 0.1f).ErrorKey);
            Assert.AreEqual(ProtectedRanges.NotFoundKey, ProtectedRanges.Remove(doc, "missing").ErrorKey);
        }
    }

    /// <summary>セッションを閉じる前の警告（Core の拡張ポイント ISessionCloseGuard と、レイヤーの実装）。</summary>
    public class SessionCloseGuardTests : CoreTestBase
    {
        private EditSession m_Session;

        [SetUp]
        public void SetUp()
        {
            FeaturesL10n.RegisterAll();
            var avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 1f, 1f, 2f));
            m_Session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
        }

        private void AddLayer() => Assert.IsTrue(FeatureOperations.Run(m_Session, LayerOperations.AddLayer(m_Session.Document, "L")));

        [Test]
        public void LayerGuard_IsRegistered()
        {
            Assert.IsTrue(ExtensionRegistry.GetAll<ISessionCloseGuard>().Any(g => g is LayerCloseGuard));
            Assert.IsEmpty(SessionCloseGuards.Collect(m_Session, CloseReason.User), "no layers, no warning");
            AddLayer();
            CollectionAssert.Contains(SessionCloseGuards.Collect(m_Session, CloseReason.User), LayerCloseGuard.WarningKey);
        }

        [Test]
        public void Confirm_DoesNotAsk_WithoutLayers()
        {
            using (ExtensionRegistry.Override<ISessionCloseGuard>(new LayerCloseGuard()))
            {
                var prompt = new FixedSessionPrompt(confirm: false);
                Assert.IsTrue(SessionCloseGuards.Confirm(m_Session, CloseReason.User, prompt));
                Assert.IsTrue(SessionCloseGuards.Confirm(m_Session, CloseReason.SwitchTarget, prompt));
                Assert.AreEqual(0, prompt.AskCount);
            }
        }

        [Test]
        public void Confirm_Asks_WhenLayersExist_AndRespectsTheAnswer()
        {
            AddLayer();
            using (ExtensionRegistry.Override<ISessionCloseGuard>(new LayerCloseGuard()))
            {
                CollectionAssert.AreEqual(new[] { LayerCloseGuard.WarningKey }, SessionCloseGuards.Collect(m_Session, CloseReason.SwitchTarget));
                var no = new FixedSessionPrompt(confirm: false);
                Assert.IsFalse(SessionCloseGuards.Confirm(m_Session, CloseReason.User, no), "cancelled");
                Assert.AreEqual(1, no.AskCount);
                var yes = new FixedSessionPrompt(confirm: true);
                Assert.IsTrue(SessionCloseGuards.Confirm(m_Session, CloseReason.SwitchTarget, yes));
                Assert.AreEqual(1, yes.AskCount);
            }
        }

        [Test]
        public void Confirm_DoesNotAsk_ForNonInteractiveReasons()
        {
            AddLayer();
            using (ExtensionRegistry.Override<ISessionCloseGuard>(new LayerCloseGuard()))
            {
                var prompt = new FixedSessionPrompt(confirm: false);
                Assert.IsEmpty(SessionCloseGuards.Collect(m_Session, CloseReason.AvatarLost));
                Assert.IsTrue(SessionCloseGuards.Confirm(m_Session, CloseReason.AvatarLost, prompt));
                Assert.IsTrue(SessionCloseGuards.Confirm(m_Session, CloseReason.EditorQuit, prompt));
                Assert.AreEqual(0, prompt.AskCount);
            }
        }

        [Test]
        public void Collect_SkipsFailingGuards_AndRemovesDuplicates()
        {
            AddLayer();
            using (ExtensionRegistry.Override<ISessionCloseGuard>(new ThrowingGuard(), new LayerCloseGuard(), new LayerCloseGuard()))
            {
                UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Exception, new System.Text.RegularExpressions.Regex("guard failed"));
                CollectionAssert.AreEqual(new[] { LayerCloseGuard.WarningKey }, SessionCloseGuards.Collect(m_Session, CloseReason.User));
            }
        }

        private sealed class ThrowingGuard : ISessionCloseGuard
        {
            public IEnumerable<string> GetWarnings(EditSession session, CloseReason reason) => throw new InvalidOperationException("guard failed");
        }
    }

    /// <summary>Core の OperationResult の公開の生成メソッドと、Features の結果からの変換（WP5b）。</summary>
    public class OperationResultFactoryTests : CoreTestBase
    {
        private const string FormatKey = "test.wp5b.format";

        [SetUp]
        public void SetUp() => L10n.Register(FormatKey, "値 {0}", "value {0}");

        private static AddTrackCommand Cmd() => new AddTrackCommand(Pos("Prop", 'y'), AutoCurve(0f, 1f));

        [Test]
        public void Factories_CreateResults()
        {
            var cmd = Cmd();
            var ok = OperationResult.Ok(cmd, new[] { Pos("Prop", 'y') });
            Assert.IsTrue(ok.Success);
            Assert.IsTrue(ok.HasCommand);
            Assert.AreSame(cmd, ok.Command);
            CollectionAssert.AreEqual(new[] { Pos("Prop", 'y') }, ok.CommittedChannels);
            Assert.IsNull(ok.ErrorMessage);

            var none = OperationResult.NoChange();
            Assert.IsTrue(none.Success);
            Assert.IsFalse(none.HasCommand);
            Assert.IsEmpty(none.CommittedChannels);

            var error = OperationResult.Error(FormatKey, 5);
            Assert.IsFalse(error.Success);
            Assert.AreEqual(FormatKey, error.ErrorKey);
            CollectionAssert.AreEqual(new object[] { 5 }, error.ErrorArgs);
            StringAssert.Contains("5", error.ErrorMessage);
            Assert.AreEqual("op.failed", OperationResult.Error(null).ErrorKey);

            ok.AddWarning(FormatKey, 1).AddNotice("n").AddNotice("n");
            Assert.AreEqual(1, ok.Warnings.Count);
            Assert.AreEqual(ValidationSeverity.Warning, ok.Warnings[0].Severity);
            Assert.AreEqual(FormatKey, ok.Warnings[0].Code);
            CollectionAssert.AreEqual(new[] { "n" }, ok.Notices);

            var confirm = OperationResult.NeedsConfirm(cmd, FormatKey, 3);
            Assert.IsTrue(confirm.NeedsConfirmation);
            Assert.AreEqual(FormatKey, confirm.ConfirmationKey);
        }

        [Test]
        public void Runner_ExecutesOk_ButNotConfirmOrError()
        {
            var avatar = CreateGenericAvatar();
            var session = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            Assert.IsFalse(OperationRunner.Run(session, OperationResult.NeedsConfirm(Cmd(), FormatKey)));
            Assert.IsFalse(OperationRunner.Run(session, OperationResult.Error(FormatKey)));
            Assert.IsFalse(OperationRunner.Run(session, OperationResult.NoChange()));
            var ok = OperationResult.Ok(Cmd());
            Assert.IsTrue(OperationRunner.Run(session, ok));
            Assert.IsTrue(ok.Executed);
            Assert.AreEqual(1, session.Document.Tracks.Count);
        }

        [Test]
        public void FeatureResult_ConvertsToCoreResult()
        {
            var cmd = Cmd();
            var f = FeatureOperationResult.Ok(cmd);
            f.Warnings.Add(FormatKey);
            f.Notices.Add(LayerOperations.SessionOnlyNoticeKey);
            f.AffectedChannels.Add(Pos("Prop", 'y'));
            var core = f.ToOperationResult();
            Assert.AreSame(cmd, core.Command);
            Assert.AreEqual(FormatKey, core.Warnings.Single().Code);
            CollectionAssert.AreEqual(new[] { LayerOperations.SessionOnlyNoticeKey }, core.Notices);
            CollectionAssert.AreEqual(new[] { Pos("Prop", 'y') }, core.CommittedChannels);

            OperationResult implicitCore = FeatureOperationResult.Error(FormatKey, 9);
            Assert.IsFalse(implicitCore.Success);
            CollectionAssert.AreEqual(new object[] { 9 }, implicitCore.ErrorArgs);
            Assert.IsNull(((FeatureOperationResult)null)?.ToOperationResult());
        }

        [Test]
        public void FeatureResults_RunThroughPanelContext_AndFeatureOperations()
        {
            var avatar = CreateGenericAvatar();
            var session = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            var messages = new List<string>();
            using (var context = new PanelContext(session, null, messages.Add))
            {
                FeaturesL10n.RegisterAll();
                var add = LayerOperations.AddLayer(session.Document, "L");
                Assert.IsTrue(context.Run(add), "PanelContext.Run accepts a Features result");
                Assert.IsTrue(LayerOperations.HasLayers(session.Document));
                Assert.AreEqual(L10n.Get(LayerOperations.SessionOnlyNoticeKey), messages.Last(), "notices are reported");

                var second = LayerOperations.AddLayer(session.Document, "M");
                Assert.IsTrue(FeatureOperations.Run(session, second));
                Assert.IsTrue(second.Executed);
                Assert.AreEqual(2, LayerOperations.GetLayers(session.Document).Count);
            }
        }

        [Test]
        public void FootIkService_SharesTheCoreConverter()
        {
            var avatar = AvatarContext.Capture(CreateGenericAvatar().Root);
            var rig = TestRig.Create();
            avatar.SetService(typeof(HumanoidPoseService), new HumanoidPoseService(rig.Converter, rig.Rig));
            var service = (FootIkAvatarService)new FootIkAvatarServiceFactory().Create(avatar);
            Assert.IsFalse(service.OwnsConverter, "the converter of HumanoidPoseService is reused");
            Assert.IsNotNull(service.Solver);
            service.Dispose();
            Assert.IsFalse(avatar.GetService<HumanoidPoseService>().IsDisposed, "disposing the FootIk service keeps the shared converter");
            avatar.DisposeServices();
        }
    }
}
