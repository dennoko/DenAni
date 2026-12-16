using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Editor.UI.Window;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using Dennokoworks.DenAni.Tests.Core;
using NUnit.Framework;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.UI
{
    /// <summary>R1: ショートカットの登録。</summary>
    public class WorkflowShortcutTests
    {
        private static readonly (string id, KeyCode key, ShortcutModifiers mods)[] Expected =
        {
            ("Key", KeyCode.K, ShortcutModifiers.None),
            ("Key Full Body", KeyCode.K, ShortcutModifiers.Shift),
            ("Play or Stop", KeyCode.Space, ShortcutModifiers.None),
            ("Previous Frame", KeyCode.Comma, ShortcutModifiers.None),
            ("Next Frame", KeyCode.Period, ShortcutModifiers.None),
            ("Previous Key", KeyCode.Comma, ShortcutModifiers.Alt),
            ("Next Key", KeyCode.Period, ShortcutModifiers.Alt),
            ("Middle Frame", KeyCode.Slash, ShortcutModifiers.None),
            ("Mirror Pose", KeyCode.M, ShortcutModifiers.None),
            ("Toggle Work Mode", KeyCode.Tab, ShortcutModifiers.None),
            ("Ground (Selected Foot or Body)", KeyCode.G, ShortcutModifiers.None),
            ("Ground the Body", KeyCode.G, ShortcutModifiers.Shift),
            ("Copy Keys at Frame", KeyCode.C, ShortcutModifiers.Alt),
            ("Paste Keys at Frame", KeyCode.V, ShortcutModifiers.Alt),
        };

        [Test]
        public void EditShortcuts_AreRegisteredInBothContexts()
        {
            var ids = new HashSet<string>(ShortcutManager.instance.GetAvailableShortcutIds());
            foreach (var (name, key, mods) in Expected)
            {
                foreach (var prefix in new[] { "DenAni/Scene/", "DenAni/Window/" })
                {
                    string id = prefix + name;
                    Assert.IsTrue(ids.Contains(id), id);
                    if (ShortcutManager.instance.IsShortcutOverridden(id)) continue; // 利用者が割り当てを変えている
                    var combo = ShortcutManager.instance.GetShortcutBinding(id).keyCombinationSequence.Single();
                    Assert.AreEqual(key, combo.keyCode, id);
                    Assert.AreEqual(mods, combo.modifiers, id);
                }
            }
            Assert.AreEqual(DenAniShortcuts.SceneIds.Key, "DenAni/Scene/Key");
            Assert.AreEqual(DenAniShortcuts.WindowIds.Save, "DenAni/Window/Save");
        }

        [Test]
        public void Save_IsOnlyInTheWindowContext()
        {
            var ids = ShortcutManager.instance.GetAvailableShortcutIds().ToList();
            Assert.Contains(DenAniShortcuts.WindowIds.Save, ids);
            Assert.IsFalse(ids.Any(id => id.StartsWith("DenAni/Scene/") && id.Contains("Save")), "Ctrl+S in the Scene view is Unity's scene save");
            foreach (var id in ids.Where(i => i.StartsWith("DenAni/Scene/")))
            {
                foreach (var combo in ShortcutManager.instance.GetShortcutBinding(id).keyCombinationSequence)
                    Assert.IsFalse(combo.keyCode == KeyCode.S && (combo.modifiers & ShortcutModifiers.Action) != 0, id);
            }
            if (!ShortcutManager.instance.IsShortcutOverridden(DenAniShortcuts.WindowIds.Save))
            {
                var combo = ShortcutManager.instance.GetShortcutBinding(DenAniShortcuts.WindowIds.Save).keyCombinationSequence.Single();
                Assert.AreEqual(KeyCode.S, combo.keyCode);
                Assert.AreEqual(ShortcutModifiers.Action, combo.modifiers);
            }
        }
    }

    /// <summary>R1: 共通の操作（EditActions、TimelineCommands）、状態色、作業モードの通知。</summary>
    public class WorkflowUiTests : CoreTestBase
    {
        private string m_Tag;
        private readonly List<SessionRuntime> m_Runtimes = new List<SessionRuntime>();

        [SetUp]
        public void SetUp()
        {
            m_Tag = "DenAni.Test." + Guid.NewGuid().ToString("N");
            SceneDragState.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            SceneDragState.Reset();
            foreach (var rt in m_Runtimes)
            {
                try { if (!rt.Lifecycle.IsClosed) rt.ReleaseAll(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            m_Runtimes.Clear();
            ManagedPlayableGraph.DisposeAll(m_Tag);
        }

        private SessionRuntime Begin(out GenericAvatar avatar)
        {
            avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(T(0), 2f, T(20), 4f, T(40), 1f));
            var time = new ManualTimeSource(1000);
            var options = new SessionRuntimeOptions
            {
                Backup = new BackupService(Path.Combine(TempDir, "Backups"), time),
                Journal = new RecoveryJournal(Path.Combine(TempDir, "Recovery")),
                Time = time,
                Prompt = new FixedSessionPrompt(UnsavedChangesChoice.Discard),
                HookEditorUpdate = false,
                EnablePreview = false,
                AutoSaveOverride = false,
                OwnerTag = m_Tag,
                PendingDiscardOverride = Editor.Core.Settings.PendingDiscardBehavior.Discard,
            };
            var session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            var runtime = new SessionRuntime(session, options);
            m_Runtimes.Add(runtime);
            runtime.Lifecycle.Start();
            return runtime;
        }

        [Test]
        public void Escape_CancelsTheDragFirst_ThenDiscardsUndoably()
        {
            var runtime = Begin(out _);
            var session = runtime.Session;
            var ch = Pos(GenericAvatar.PropPath, 'y');
            session.Overrides.SetPending(ch, 3f);
            int cancelled = 0;
            var owner = new object();
            SceneDragState.Begin(owner, () => cancelled++);
            Assert.IsTrue(SceneDragState.IsDragging);

            Assert.IsTrue(EditActions.Escape(session, runtime));
            Assert.AreEqual(1, cancelled, "the drag is cancelled first");
            Assert.IsFalse(SceneDragState.IsDragging);
            Assert.IsTrue(session.Overrides.HasPending, "the pending pose is kept");

            session.Overrides.SetInteraction(Pos(GenericAvatar.PropPath, 'z'), 1f);
            Assert.IsTrue(EditActions.Escape(session, runtime));
            Assert.IsFalse(session.Overrides.HasInteraction, "a slider interaction counts as a drag");
            Assert.IsTrue(session.Overrides.HasPending);

            var notices = new List<string>();
            runtime.Notified += i => notices.Add(i.Code);
            Assert.IsTrue(EditActions.Escape(session, runtime));
            Assert.IsFalse(session.Overrides.HasPending);
            CollectionAssert.Contains(notices, DiscardPendingOperation.NoticeKey);
            Assert.IsTrue(session.Commands.Undo());
            Assert.AreEqual(3f, session.Overrides.Pending[ch]);
            Assert.IsFalse(EditActions.Escape(null, runtime), "no session");
        }

        [Test]
        public void SceneDragState_EndIgnoresOtherOwners()
        {
            var a = new object();
            SceneDragState.Begin(a, null);
            SceneDragState.End(new object());
            Assert.IsTrue(SceneDragState.IsDragging);
            SceneDragState.End(a);
            Assert.IsFalse(SceneDragState.IsDragging);
            Assert.IsFalse(SceneDragState.CancelActive());
        }

        [Test]
        public void Key_IsOneUndoStep()
        {
            var runtime = Begin(out _);
            var session = runtime.Session;
            var ch = Pos(GenericAvatar.PropPath, 'x');
            session.Viewport.Time.SetFrame(10);
            session.Overrides.SetPending(ch, 9f);
            var result = EditActions.Key(session, runtime);
            Assert.IsNotNull(result);
            Assert.IsTrue(result.Executed, result.ErrorKey);
            Assert.AreEqual(1, session.History.Count);
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.IsTrue(session.Commands.Undo());
            Assert.IsTrue(session.Document.TryGetTrackByChannel(ch, out var track));
            Assert.Less(track.Curve.FindKeyIndex(T(10)), 0);
        }

        [Test]
        public void Navigation_FrameKeyMiddlePlayAndMode()
        {
            var runtime = Begin(out _);
            var session = runtime.Session;
            var time = session.Viewport.Time;
            Assert.IsTrue(EditActions.StepFrame(session, runtime, 1));
            Assert.AreEqual(1, time.CurrentFrame);
            Assert.IsTrue(EditActions.StepFrame(session, runtime, -1));
            Assert.IsFalse(EditActions.StepFrame(session, runtime, -1), "not before frame 0");

            Assert.IsTrue(EditActions.JumpToKey(session, runtime, 1));
            Assert.AreEqual(20, time.CurrentFrame);
            Assert.IsTrue(EditActions.JumpToKey(session, runtime, 1));
            Assert.AreEqual(40, time.CurrentFrame);
            Assert.IsFalse(EditActions.JumpToKey(session, runtime, 1), "no next key");
            Assert.IsTrue(EditActions.JumpToKey(session, runtime, -1));
            Assert.AreEqual(20, time.CurrentFrame);
            Assert.IsTrue(EditActions.JumpToMiddle(session, runtime));
            Assert.AreEqual(30, time.CurrentFrame);

            Assert.IsTrue(EditActions.TogglePlay(session, runtime));
            Assert.IsTrue(time.IsPlaying);
            Assert.IsTrue(EditActions.TogglePlay(session, runtime));
            Assert.IsFalse(time.IsPlaying);

            var before = session.Viewport.WorkMode;
            var after = EditActions.ToggleWorkMode(session, runtime);
            Assert.IsTrue(after.HasValue);
            Assert.AreNotEqual(before, after.Value);
            Assert.AreEqual(after.Value, session.Viewport.WorkMode);
        }

        [Test]
        public void ToggleStepInBlocking_SwitchesTheEvaluation_AndRemembersIt()
        {
            var runtime = Begin(out _);
            var session = runtime.Session;
            Editor.Core.Settings.DenAniUserPrefs.Store = new Editor.Core.Settings.MemoryPrefsStore();
            try
            {
                session.Viewport.SetWorkMode(WorkMode.Blocking);
                Assert.IsFalse(session.Viewport.IsStepEvaluation, "blocking interpolates by default");
                Assert.AreEqual(true, EditActions.ToggleStepInBlocking(session, runtime));
                Assert.IsTrue(session.Viewport.IsStepEvaluation);
                Assert.IsTrue(Editor.Core.Settings.DenAniUserPrefs.StepInBlocking, "remembered for new sessions");
                Assert.AreEqual(false, EditActions.ToggleStepInBlocking(session, runtime));
                Assert.IsFalse(session.Viewport.IsStepEvaluation);
                Assert.IsFalse(Editor.Core.Settings.DenAniUserPrefs.StepInBlocking);
            }
            finally
            {
                Editor.Core.Settings.DenAniUserPrefs.Store = null;
            }
        }

        [Test]
        public void Ground_OnAGenericAvatar_ReportsInsteadOfThrowing()
        {
            var runtime = Begin(out _);
            var session = runtime.Session;
            var result = EditActions.Ground(session, runtime);
            Assert.IsNotNull(result);
            Assert.IsFalse(result.Success);
            Assert.IsNotNull(EditActions.GroundBody(session, runtime));
        }

        [Test]
        public void Actions_DoNothingWhenTheSessionIsNotActive()
        {
            var runtime = Begin(out _);
            var session = runtime.Session;
            Assert.IsTrue(EditActions.CanRun(session, runtime));
            runtime.Lifecycle.Close(CloseReason.User);
            Assert.IsFalse(EditActions.CanRun(session, runtime));
            Assert.IsNull(EditActions.Key(session, runtime));
            Assert.IsFalse(EditActions.StepFrame(session, runtime, 1));
            Assert.IsNull(EditActions.ToggleWorkMode(session, runtime));
            Assert.IsNull(EditActions.ToggleStepInBlocking(session, runtime));
            Assert.IsNull(EditActions.Ground(session, runtime));
            Assert.IsNull(EditActions.Save(session, runtime));
        }

        [Test]
        public void TimelineCommands_KeyAndDiscard_WithoutARuntime()
        {
            var avatar = CreateGenericAvatar();
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f));
            var session = new EditSession(null, doc, AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            var context = new PanelContext(session);
            var ch = Pos(GenericAvatar.PropPath, 'x');
            session.Overrides.SetPending(ch, 5f);
            Assert.IsTrue(TimelineCommands.DiscardPending(context));
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.IsTrue(session.Commands.Undo());
            Assert.AreEqual(5f, session.Overrides.Pending[ch]);

            Assert.IsTrue(TimelineCommands.Key(context));
            Assert.IsFalse(session.Overrides.HasPending);
            Assert.AreEqual(5f, doc.Tracks[0].Curve[0].Value);
            context.Dispose();
        }

        [Test]
        public void PanelContext_ReportsWorkModeChanges()
        {
            var avatar = CreateGenericAvatar();
            var session = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(avatar.Root), null, EditTargetMode.Direct);
            var context = new PanelContext(session);
            var seen = PanelChange.None;
            context.Changed += c => seen |= c;
            session.Viewport.ToggleWorkMode();
            Assert.AreNotEqual(PanelChange.None, seen & PanelChange.WorkMode);
            Assert.AreEqual(session.Viewport.WorkMode, context.WorkMode);
            Assert.IsNotNull(context.CreateSampler());
            context.Dispose();
        }

        [Test]
        public void UiColors_Priority()
        {
            Assert.AreEqual(UiColors.Pending, UiColors.ForBone(BoneStatus.Pending | BoneStatus.KeyedAtCurrentFrame, true));
            Assert.AreEqual(UiColors.Selected, UiColors.ForBone(BoneStatus.KeyedAtCurrentFrame, true));
            Assert.AreEqual(UiColors.Keyed, UiColors.ForBone(BoneStatus.KeyedAtCurrentFrame | BoneStatus.Locked, false));
            Assert.AreEqual(UiColors.Locked, UiColors.ForBone(BoneStatus.Locked | BoneStatus.HasTracks, false));
            Assert.AreEqual(UiColors.Normal, UiColors.ForBone(BoneStatus.None, false));
            Assert.Less(UiColors.Normal.a, 1f, "normal bones are translucent");
        }
    }
}
