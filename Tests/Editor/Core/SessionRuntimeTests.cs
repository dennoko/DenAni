using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Compat;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;
using DenAniWindow = Dennokoworks.DenAni.Editor.UI.Window.DenAniWindow;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>アバターのシーン上の状態（Transform、有効状態、BlendShape）の比較用の記録。</summary>
    internal sealed class SceneStateSnapshot
    {
        private readonly List<(string path, Vector3 pos, Quaternion rot, Vector3 scale, bool active)> m_Transforms = new List<(string, Vector3, Quaternion, Vector3, bool)>();
        private readonly List<float> m_Weights = new List<float>();

        public static SceneStateSnapshot Capture(GameObject root)
        {
            var s = new SceneStateSnapshot();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var path = t == root.transform ? string.Empty : AnimationUtility.CalculateTransformPath(t, root.transform);
                s.m_Transforms.Add((path, t.localPosition, t.localRotation, t.localScale, t.gameObject.activeSelf));
            }
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++) s.m_Weights.Add(smr.GetBlendShapeWeight(i));
            return s;
        }

        public void AssertEquals(SceneStateSnapshot other, string context)
        {
            Assert.AreEqual(m_Transforms.Count, other.m_Transforms.Count, context + ": transform count");
            for (int i = 0; i < m_Transforms.Count; i++)
            {
                var a = m_Transforms[i];
                var b = other.m_Transforms[i];
                Assert.AreEqual(a.path, b.path, context);
                Assert.Less(Vector3.Distance(a.pos, b.pos), 1e-5f, $"{context}: position of '{a.path}' {a.pos} vs {b.pos}");
                Assert.Greater(Mathf.Abs(Quaternion.Dot(a.rot, b.rot)), 1f - 1e-6f, $"{context}: rotation of '{a.path}' {a.rot.eulerAngles} vs {b.rot.eulerAngles}");
                Assert.Less(Vector3.Distance(a.scale, b.scale), 1e-5f, $"{context}: scale of '{a.path}'");
                Assert.AreEqual(a.active, b.active, $"{context}: active of '{a.path}'");
            }
            CollectionAssert.AreEqual(m_Weights, other.m_Weights, context + ": blend shape weights");
        }
    }

    public class PreviewDriverTests : CoreTestBase
    {
        private string m_Tag;
        private PreviewDriver m_Driver;

        [SetUp]
        public void SetUp()
        {
            m_Tag = "DenAni.Test." + Guid.NewGuid().ToString("N");
            if (AnimationModeCompat.IsAnyActive) Assert.Ignore("Another tool is in AnimationMode.");
        }

        [TearDown]
        public void TearDown()
        {
            m_Driver?.Dispose();
            m_Driver = null;
            ManagedPlayableGraph.DisposeAll(m_Tag);
        }

        private static ClipDocument AnimatedDocument()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f, 1f, 4f));
            doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 80f, 1f, 80f));
            doc.AddTrack(Active(GenericAvatar.AccessoryPath), AutoCurve(0f, 0f, 1f, 0f));
            return doc;
        }

        [Test]
        public void Sample_AppliesCurves_StopRestoresTheAvatar()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var compiled = DocumentCompiler.CreateDefault(AnimatedDocument()).Compile(CompileMode.Preview);

            m_Driver = new PreviewDriver(avatar.Root, m_Tag);
            m_Driver.Sample(compiled, null, 0f);
            Assert.IsTrue(m_Driver.IsAnimationModeActive);
            Assert.IsTrue(m_Driver.HasGraph);
            Assert.AreEqual(1, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f);
            Assert.AreEqual(GenericAvatar.PropInitialPosition.y, avatar.Prop.localPosition.y, 1e-4f, "components without curves keep their value");
            Assert.AreEqual(80f, avatar.Body.GetBlendShapeWeight(0), 1e-3f);
            Assert.IsFalse(avatar.Accessory.activeSelf);

            m_Driver.Sample(null, null, 1f);
            Assert.AreEqual(4f, avatar.Prop.localPosition.x, 1e-4f);
            Assert.AreEqual(1f, m_Driver.LastSampleTime);
            Assert.AreEqual(2, m_Driver.SampleCount);

            m_Driver.Stop();
            Assert.IsFalse(m_Driver.IsAnimationModeActive);
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "after Stop");
            Assert.IsTrue(m_Driver.HasGraph, "the graph is kept for resuming");

            m_Driver.Dispose();
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag));
        }

        [Test]
        public void Sample_AppliesOverrides_OnTopOfCurves()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var compiled = DocumentCompiler.CreateDefault(AnimatedDocument()).Compile(CompileMode.Preview);
            var overrides = new ChannelOverrideBuffer();
            overrides.SetPending(Pos(GenericAvatar.PropPath, 'y'), 3f);
            overrides.SetInteraction(Pos(GenericAvatar.SpinePath, 'x'), 0.5f);

            m_Driver = new PreviewDriver(avatar.Root, m_Tag);
            m_Driver.Sample(compiled, overrides, 0f);
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f, "curve");
            Assert.AreEqual(3f, avatar.Prop.localPosition.y, 1e-4f, "pending override");
            Assert.AreEqual(0.5f, avatar.Spine.localPosition.x, 1e-4f, "interaction override on a transform without curves");
            Assert.IsEmpty(m_Driver.UnsupportedOverrides);

            overrides.ClearPending();
            overrides.ClearInteraction();
            m_Driver.Sample(null, overrides, 0f);
            Assert.AreEqual(GenericAvatar.PropInitialPosition.y, avatar.Prop.localPosition.y, 1e-4f, "override removed");

            m_Driver.Stop();
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "after Stop");
        }

        [Test]
        public void Overrides_MuscleOnGenericAvatar_IsUnsupported()
        {
            var avatar = CreateGenericAvatar();
            var overrides = new ChannelOverrideBuffer();
            overrides.SetPending(ArmMuscle, 0.5f);
            m_Driver = new PreviewDriver(avatar.Root, m_Tag);
            m_Driver.Sample(DocumentCompiler.CreateDefault(new ClipDocument(60f, 60)).Compile(CompileMode.Preview), overrides, 0f);
            CollectionAssert.AreEqual(new[] { ArmMuscle }, m_Driver.UnsupportedOverrides);
        }

        [Test]
        public void DisposeGraph_ThenSample_Rebuilds()
        {
            var avatar = CreateGenericAvatar();
            var compiled = DocumentCompiler.CreateDefault(AnimatedDocument()).Compile(CompileMode.Preview);
            m_Driver = new PreviewDriver(avatar.Root, m_Tag);
            m_Driver.Sample(compiled, null, 0f);
            m_Driver.DisposeGraph();
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.IsNull(m_Driver.PreviewClip);
            m_Driver.Sample(compiled, null, 1f);
            Assert.AreEqual(1, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.AreEqual(4f, avatar.Prop.localPosition.x, 1e-4f);
        }

        [Test]
        public void PreviewClipBuilder_AppliesDiffsAndSkipsEvents()
        {
            var doc = AnimatedDocument();
            doc.SetEvents(new[] { new AnimationEventData { time = 0.5f, functionName = "ShouldNotFire" } });
            var bus = new CommandBus(doc, new History());
            var compiler = DocumentCompiler.CreateDefault(doc);
            bus.DocumentChanged += e => compiler.NotifyChanged(e.Changes);

            using (var builder = new PreviewClipBuilder())
            {
                Assert.IsTrue(builder.Apply(compiler.Compile(CompileMode.Preview)));
                var clip = builder.Clip;
                Assert.AreEqual(HideFlags.HideAndDontSave, clip.hideFlags);
                Assert.AreEqual(3, AnimationUtility.GetCurveBindings(clip).Length);
                Assert.AreEqual(0, AnimationUtility.GetAnimationEvents(clip).Length, "events are not fired in preview");

                Assert.IsFalse(builder.Apply(compiler.Compile(CompileMode.Preview)), "nothing changed");

                Assert.IsTrue(doc.TryGetTrackByChannel(Pos(GenericAvatar.PropPath, 'x'), out var prop));
                bus.Execute(new RemoveTrackCommand(prop.Id));
                Assert.IsTrue(builder.Apply(compiler.Compile(CompileMode.Preview)));
                Assert.AreEqual(2, AnimationUtility.GetCurveBindings(clip).Length);
            }
        }
    }

    public class SessionRuntimeTests : CoreTestBase
    {
        private string m_Tag;
        private ManualTimeSource m_Time;
        private readonly List<SessionRuntime> m_Runtimes = new List<SessionRuntime>();

        [SetUp]
        public void SetUp()
        {
            m_Tag = "DenAni.Test." + Guid.NewGuid().ToString("N");
            m_Time = new ManualTimeSource(1000);
            if (AnimationModeCompat.IsAnyActive) Assert.Ignore("Another tool is in AnimationMode.");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var rt in m_Runtimes)
            {
                try { if (!rt.Lifecycle.IsClosed) rt.ReleaseAll(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            m_Runtimes.Clear();
            ManagedPlayableGraph.DisposeAll(m_Tag);
        }

        private SessionRuntimeOptions Options(bool enablePreview = true, bool autoSave = false, ISessionPrompt prompt = null) => new SessionRuntimeOptions
        {
            Backup = new BackupService(Path.Combine(TempDir, "Backups"), m_Time) { MaxPerGuidOverride = 30, KeepStartOverride = 10, PeriodicPerSessionOverride = 5 },
            Journal = new RecoveryJournal(Path.Combine(TempDir, "Recovery")),
            Time = m_Time,
            Prompt = prompt ?? new FixedSessionPrompt(UnsavedChangesChoice.Discard),
            HookEditorUpdate = false,
            EnablePreview = enablePreview,
            AutoSaveOverride = autoSave,
            OwnerTag = m_Tag,
        };

        private SessionRuntime Begin(GenericAvatar avatar, ClipDocument doc, AnimationClip target = null, SessionRuntimeOptions options = null)
        {
            var ctx = AvatarContext.Capture(avatar.Root);
            var session = new EditSession(null, doc, ctx, target, EditTargetMode.Direct);
            var runtime = new SessionRuntime(session, options ?? Options());
            runtime.AutoSave.DelayOverride = 2f;
            runtime.JournalScheduler.DebounceOverride = 5f;
            runtime.Snapshots.IntervalMinutesOverride = 10f;
            m_Runtimes.Add(runtime);
            runtime.Lifecycle.Start();
            return runtime;
        }

        private static ClipDocument AnimatedDocument()
        {
            var doc = new ClipDocument(60f, 60);
            doc.AddTrack(Pos(GenericAvatar.PropPath, 'x'), AutoCurve(0f, 2f, 1f, 4f));
            var q0 = Quaternion.identity;
            var q1 = Quaternion.Euler(0f, 90f, 0f);
            doc.AddTrack(Rot(GenericAvatar.HipsPath, 'x'), AutoCurve(0f, q0.x, 1f, q1.x));
            doc.AddTrack(Rot(GenericAvatar.HipsPath, 'y'), AutoCurve(0f, q0.y, 1f, q1.y));
            doc.AddTrack(Rot(GenericAvatar.HipsPath, 'z'), AutoCurve(0f, q0.z, 1f, q1.z));
            doc.AddTrack(Rot(GenericAvatar.HipsPath, 'w'), AutoCurve(0f, q0.w, 1f, q1.w));
            doc.AddTrack(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), AutoCurve(0f, 80f, 1f, 30f));
            doc.AddTrack(Active(GenericAvatar.AccessoryPath), AutoCurve(0f, 0f, 1f, 0f));
            return doc;
        }

        [Test]
        public void Start_SamplesCurrentFrame()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, AnimatedDocument());
            Assert.IsTrue(runtime.Lifecycle.IsActive);
            Assert.IsNotNull(runtime.Preview);
            Assert.IsTrue(runtime.Preview.IsAnimationModeActive);
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f);
            Assert.AreEqual(80f, avatar.Body.GetBlendShapeWeight(0), 1e-3f);
        }

        [Test]
        public void FrameChange_IsSampledOnTick()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, AnimatedDocument());
            int count = runtime.Preview.SampleCount;
            runtime.Session.Viewport.Time.SetFrame(60);
            runtime.Session.Viewport.Time.SetFrame(60);
            runtime.Tick();
            runtime.Tick();
            Assert.AreEqual(count + 1, runtime.Preview.SampleCount, "requests are coalesced into one sample per tick");
            Assert.AreEqual(4f, avatar.Prop.localPosition.x, 1e-4f);
            Assert.AreEqual(90f, avatar.Hips.localEulerAngles.y, 0.1f);
        }

        [Test]
        public void Close_EmptiesTheGraphRegistry_AndRestoresTheAvatar()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var runtime = Begin(avatar, AnimatedDocument());
            Assert.AreEqual(1, ManagedPlayableGraph.LiveCountFor(m_Tag));

            Assert.IsTrue(runtime.Lifecycle.Close(CloseReason.User));
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag), "Close disposes every graph of the session");
            Assert.IsNull(runtime.Preview);
            Assert.IsFalse(AnimationModeCompat.IsAnyActive);
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "after Close");
        }

        [Test]
        public void Close_DisposesLeakedGraphsWithTheSameOwnerTag()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, AnimatedDocument());
            var extra = ManagedPlayableGraph.Create("Extra", avatar.Animator, UnityEngine.Playables.DirectorUpdateMode.Manual, m_Tag);
            Assert.AreEqual(2, ManagedPlayableGraph.LiveCountFor(m_Tag));
            runtime.Lifecycle.Close(CloseReason.User);
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.IsFalse(extra.IsValid);
        }

        [Test]
        public void SuspendForReload_DisposesPreview_ResumeRestartsIt()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var runtime = Begin(avatar, AnimatedDocument());

            runtime.Lifecycle.Suspend(SuspendReason.AssemblyReload);
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.IsFalse(AnimationModeCompat.IsAnyActive, "AnimationMode is stopped before a reload");
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "while suspended");
            runtime.Tick();
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag), "no sampling while suspended");

            runtime.Lifecycle.Resume(SuspendReason.AssemblyReload);
            Assert.IsTrue(runtime.Lifecycle.IsActive);
            Assert.AreEqual(1, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f);
        }

        [Test]
        public void SuspendForSceneSave_RestoresTheAvatarButKeepsTheGraph()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var runtime = Begin(avatar, AnimatedDocument());
            runtime.Lifecycle.Suspend(SuspendReason.SceneSave);
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "values written to the scene file must be the originals");
            Assert.AreEqual(1, ManagedPlayableGraph.LiveCountFor(m_Tag));
            runtime.Lifecycle.Resume(SuspendReason.SceneSave);
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f);
        }

        [Test]
        public void EditingSession_DoesNotPolluteTheScene()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var initial = InitialValueSnapshot.Capture(avatar.Root);
            var runtime = Begin(avatar, AnimatedDocument());
            var session = runtime.Session;

            // 編集、上書き、フレーム移動、再生を一通り行う
            session.Viewport.Time.SetFrame(30);
            session.Overrides.SetPending(Pos(GenericAvatar.SpinePath, 'z'), 0.3f);
            session.Overrides.SetInteraction(BlendShape(GenericAvatar.BodyPath, GenericAvatar.SmileName), 55f);
            runtime.Tick();
            Assert.AreEqual(0.3f, avatar.Spine.localPosition.z, 1e-4f);
            session.Overrides.ClearInteraction();
            Assert.IsTrue(CommitOverridesOperation.Run(session).Executed);
            session.Viewport.Time.SetPlaying(true);
            runtime.Tick(); // 再生の時計はここで始まる
            m_Time.Advance(0.25);
            runtime.Tick();
            Assert.Greater(session.Viewport.Time.CurrentFrame, 30);
            session.Viewport.Time.SetPlaying(false);
            runtime.Tick();

            Assert.IsTrue(runtime.Lifecycle.Close(CloseReason.User), "the prompt discards the changes");
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "after the session");
            var after = InitialValueSnapshot.Capture(avatar.Root);
            Assert.AreEqual(initial.Count, after.Count);
            foreach (var kv in initial.Entries)
            {
                // オイラー角は四元数から導かれる表現（0 と 360 など）なので、回転は SceneStateSnapshot の四元数で比べる
                if (kv.Key.PropertyName.StartsWith("localEulerAnglesRaw", StringComparison.Ordinal)) continue;
                Assert.IsTrue(after.TryGetValue(kv.Key, out var v), kv.Key.ToString());
                Assert.AreEqual(kv.Value, v, 1e-3f, kv.Key.ToString());
            }
        }

        [Test]
        public void AutoSave_WaitsTwoSeconds_AndNotWhilePending()
        {
            var avatar = CreateGenericAvatar();
            var propX = EditorCurveBinding.FloatCurve(GenericAvatar.PropPath, typeof(Transform), "m_LocalPosition.x");
            var clip = CreateClipAsset("AutoSaveTarget", c => AnimationUtility.SetEditorCurve(c, propX, AnimationCurve.Linear(0f, 0f, 1f, 1f)));
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
            var doc = ClipReader.Read(clip, avatar.Root).Document;
            var runtime = Begin(avatar, doc, clip, Options(enablePreview: false, autoSave: true));
            var session = runtime.Session;

            session.Overrides.SetPending(Pos(GenericAvatar.PropPath, 'y'), 1f);
            Assert.IsTrue(doc.TryGetTrackByChannel(Pos(GenericAvatar.PropPath, 'x'), out var track));
            session.Execute(SetKeysCommand.Create(doc, track.Id, new[] { new Key(0f, 5f), new Key(1f, 6f) }));
            Assert.IsTrue(session.IsDirty);
            Assert.AreEqual(SaveStatus.Waiting, runtime.SaveStatus);

            m_Time.Advance(1.5);
            runtime.Tick();
            Assert.IsTrue(session.IsDirty, "the 2 second delay has not passed");

            m_Time.Advance(1.0);
            runtime.Tick();
            Assert.IsTrue(session.IsDirty, "a pending pose blocks the auto save");
            Assert.IsNull(runtime.LastSave);

            session.Overrides.ClearPending();
            runtime.Tick();
            Assert.IsFalse(session.IsDirty);
            Assert.IsNotNull(runtime.LastSave);
            Assert.IsTrue(runtime.LastSave.Success, runtime.LastSave.ErrorKey);
            Assert.IsTrue(runtime.LastSave.IsAuto);
            Assert.AreEqual(SaveStatus.Saved, runtime.SaveStatus);
            Assert.AreEqual(5f, AnimationUtility.GetEditorCurve(clip, propX)[0].value, 1e-6f);
            Assert.IsTrue(runtime.Backup.HasStartBackup(guid, session.SessionId), "the original is backed up before the first overwrite");
        }

        [Test]
        public void AutoSave_NotDuringInteraction()
        {
            var avatar = CreateGenericAvatar();
            var clip = CreateClipAsset("InteractionTarget");
            var doc = ClipReader.Read(clip, avatar.Root).Document;
            var runtime = Begin(avatar, doc, clip, Options(enablePreview: false, autoSave: true));
            var session = runtime.Session;
            session.Execute(new AddTrackCommand(Pos(GenericAvatar.PropPath, 'z'), AutoCurve(0f, 1f)));
            session.Overrides.SetInteraction(Pos(GenericAvatar.PropPath, 'z'), 2f);
            m_Time.Advance(10);
            runtime.Tick();
            Assert.IsTrue(session.IsDirty);
            session.Overrides.ClearInteraction();
            runtime.Tick();
            Assert.IsFalse(session.IsDirty);
        }

        [Test]
        public void SaveFailure_PausesAutoSave_AndNotifies()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, new ClipDocument(60f, 60), null, Options(enablePreview: false, autoSave: true));
            var notified = new List<ValidationIssue>();
            runtime.Notified += notified.Add;
            runtime.Session.Execute(new AddTrackCommand(Pos(GenericAvatar.PropPath, 'z'), AutoCurve(0f, 1f)));
            m_Time.Advance(3);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("save.noTarget"));
            runtime.Tick();
            Assert.IsFalse(runtime.LastSave.Success);
            Assert.AreEqual("save.noTarget", runtime.LastSave.ErrorKey);
            Assert.IsTrue(runtime.AutoSave.IsPaused);
            Assert.AreEqual(SaveStatus.Paused, runtime.SaveStatus);
            Assert.AreEqual(1, notified.Count);
        }

        [Test]
        public void Journal_IsWrittenAfterDebounce_AndDeletedWhenClean()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, AnimatedDocument(), null, Options(enablePreview: false));
            var session = runtime.Session;
            var path = runtime.Journal.GetPath(session.SessionId);

            session.Overrides.SetPending(ArmMuscle, 0.25f);
            m_Time.Advance(4);
            runtime.Tick();
            Assert.IsFalse(File.Exists(path), "debounced");
            m_Time.Advance(2);
            runtime.Tick();
            Assert.IsTrue(File.Exists(path));
            var load = runtime.Journal.Load(path);
            Assert.IsTrue(load.Success, load.Error);
            Assert.AreEqual(0.25f, load.Restored.Pending[ArmMuscle], 1e-6f);
            Assert.AreEqual(session.SessionId, load.Restored.SessionId);

            session.Overrides.ClearPending();
            m_Time.Advance(6);
            runtime.Tick();
            Assert.IsFalse(File.Exists(path), "nothing to recover: the journal is removed");
        }

        [Test]
        public void SuspendForReload_WritesJournal_CloseByUserDeletesIt()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, AnimatedDocument(), null, Options(enablePreview: false));
            var session = runtime.Session;
            session.Execute(new AddTrackCommand(Pos(GenericAvatar.PropPath, 'z'), AutoCurve(0f, 1f)));
            var path = runtime.Journal.GetPath(session.SessionId);

            runtime.Lifecycle.Suspend(SuspendReason.AssemblyReload);
            Assert.IsTrue(File.Exists(path), "the journal is written before a domain reload");
            runtime.Lifecycle.Resume(SuspendReason.AssemblyReload);
            Assert.IsTrue(runtime.Lifecycle.Close(CloseReason.User));
            Assert.IsFalse(File.Exists(path));
        }

        [Test]
        public void Close_EditorQuit_KeepsJournal()
        {
            var avatar = CreateGenericAvatar();
            var runtime = Begin(avatar, AnimatedDocument(), null, Options(enablePreview: false));
            runtime.Session.Execute(new AddTrackCommand(Pos(GenericAvatar.PropPath, 'z'), AutoCurve(0f, 1f)));
            Assert.IsTrue(runtime.Lifecycle.Close(CloseReason.EditorQuit));
            Assert.IsTrue(File.Exists(runtime.Journal.GetPath(runtime.Session.SessionId)));
        }

        [Test]
        public void PeriodicSnapshot_IsTakenWhileDirty()
        {
            var avatar = CreateGenericAvatar();
            var clip = CreateClipAsset("SnapshotTarget");
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
            var runtime = Begin(avatar, ClipReader.Read(clip).Document, clip, Options(enablePreview: false));
            runtime.Session.Execute(new AddTrackCommand(Pos(GenericAvatar.PropPath, 'z'), AutoCurve(0f, 1f)));
            m_Time.Advance(601);
            runtime.Tick();
            var entries = runtime.Backup.List(guid);
            Assert.AreEqual(1, entries.Count(e => e.Reason == BackupReason.Periodic));
        }

        [Test]
        public void AvatarServices_AreBuiltOnStart_DisposedOnSuspend_RebuiltOnResume()
        {
            var factory = new FakeServiceFactory();
            using (ExtensionRegistry.Override<IAvatarServiceFactory>(factory))
            {
                var avatar = CreateGenericAvatar();
                var runtime = Begin(avatar, AnimatedDocument(), null, Options(enablePreview: false));
                var first = runtime.Session.Avatar.GetService<FakeService>();
                Assert.IsNotNull(first);
                runtime.Lifecycle.Suspend(SuspendReason.PlayMode);
                Assert.IsTrue(first.Disposed);
                Assert.IsNull(runtime.Session.Avatar.GetService<FakeService>());
                runtime.Lifecycle.Resume(SuspendReason.PlayMode);
                var second = runtime.Session.Avatar.GetService<FakeService>();
                Assert.IsNotNull(second);
                Assert.AreNotSame(first, second);
                runtime.Lifecycle.Close(CloseReason.User);
                Assert.IsTrue(second.Disposed);
                Assert.AreEqual(2, factory.Created);
            }
        }

        [Test]
        public void RestoreInitialValues_RevertsManualChanges()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var ctx = AvatarContext.Capture(avatar.Root);
            Assert.IsFalse(ctx.IsHumanoid);
            Assert.AreEqual(1f, ctx.HumanScale);
            Assert.AreEqual(avatar.Root.name, ctx.Name);
            Assert.Greater(ctx.InitialValues.Count, 0);

            avatar.Prop.localPosition = Vector3.one * 9f;
            avatar.Hips.localRotation = Quaternion.identity;
            avatar.Accessory.SetActive(false);
            avatar.Body.SetBlendShapeWeight(0, 90f);
            Assert.Greater(ctx.RestoreInitialValues(), 0);
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "after RestoreInitialValues");
            Assert.AreEqual(0, ctx.RestoreInitialValues(), "nothing left to restore");
        }

        private sealed class FakeService : IAvatarService
        {
            public bool Disposed;
            public void Dispose() => Disposed = true;
        }

        private sealed class FakeServiceFactory : IAvatarServiceFactory
        {
            public int Created;
            public Type ServiceType => typeof(FakeService);
            public bool IsSupported(AvatarContext avatar) => true;

            public IAvatarService Create(AvatarContext avatar)
            {
                Created++;
                return new FakeService();
            }
        }
    }

    /// <summary>SessionHost がドメインリロードをまたぐときの直列化。</summary>
    public class SessionHostSerializationTests
    {
        [Test]
        public void EmptyHost_DoesNotComeBackWithAPhantomSession()
        {
            var host = ScriptableObject.CreateInstance<SessionHost>();
            SessionHost copy = null;
            try
            {
                Assert.IsNull(host.Session);
                // Instantiate は直列化を通る。Unity は null の [Serializable] のクラスを保てず、空のインスタンスを作る
                copy = UnityEngine.Object.Instantiate(host);
                Assert.IsNull(copy.Session, "an empty session would show the editor with no target, and could not be closed");
            }
            finally
            {
                if (copy != null) UnityEngine.Object.DestroyImmediate(copy);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }

    /// <summary>SessionService（開始の検査、直接 / 派生、SessionHost への登録）。ユーザーのセッションが開いていれば Ignore。</summary>
    public class SessionServiceTests : CoreTestBase
    {
        private string m_Tag;
        private bool m_HubWasEnabled;

        [SetUp]
        public void SetUp()
        {
            if (SessionService.Current != null) Assert.Ignore("A DenAni session is open in this editor.");
            if (AnimationModeCompat.IsAnyActive) Assert.Ignore("Another tool is in AnimationMode.");
            m_Tag = "DenAni.Test." + Guid.NewGuid().ToString("N");
            m_HubWasEnabled = LifecycleEventHub.Enabled;
            LifecycleEventHub.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Tag == null) return; // SetUp で Ignore した
            if (SessionService.Current != null)
            {
                SessionService.CurrentRuntime?.Session.History.MarkSaved();
                SessionService.Close(CloseReason.User);
            }
            ManagedPlayableGraph.DisposeAll(m_Tag);
            LifecycleEventHub.Enabled = m_HubWasEnabled;
            m_Tag = null;
        }

        private SessionRuntimeOptions Options() => new SessionRuntimeOptions
        {
            Backup = new BackupService(Path.Combine(TempDir, "Backups"), new ManualTimeSource()),
            Journal = new RecoveryJournal(Path.Combine(TempDir, "Recovery")),
            Time = new ManualTimeSource(),
            Prompt = new FixedSessionPrompt(UnsavedChangesChoice.Discard),
            HookEditorUpdate = false,
            EnablePreview = true,
            AutoSaveOverride = false,
            OwnerTag = m_Tag,
        };

        private AnimationClip PropClip(string name) => CreateClipAsset(name, c =>
            AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve(GenericAvatar.PropPath, typeof(Transform), "m_LocalPosition.x"), AnimationCurve.Linear(0f, 2f, 1f, 4f)));

        [Test]
        public void Inspect_ReportsMissingInputs()
        {
            var issues = SessionService.Inspect(null, null, EditTargetMode.Direct);
            Assert.IsTrue(issues.Any(i => i.Code == "start.noAvatar" && i.IsError));

            var noAnimator = Track(new GameObject("NoAnimator"));
            Assert.IsTrue(SessionService.Inspect(noAnimator, null, EditTargetMode.Direct).Any(i => i.Code == "start.noAnimator"));

            var avatar = CreateGenericAvatar();
            var direct = SessionService.Inspect(avatar.Root, null, EditTargetMode.Direct);
            Assert.IsTrue(direct.Any(i => i.Code == "start.noClip" && i.IsError));
            Assert.IsTrue(direct.Any(i => i.Code == "start.genericAvatar" && !i.IsError), "a generic avatar is only a notice");

            Assert.IsTrue(SessionService.Inspect(avatar.Root, CreateClip(), EditTargetMode.Direct).Any(i => i.Code == "start.clipNotAsset"));
            avatar.Root.SetActive(false);
            Assert.IsTrue(SessionService.Inspect(avatar.Root, PropClip("Inactive"), EditTargetMode.Direct).Any(i => i.Code == "start.inactive" && i.IsError));
        }

        [Test]
        public void ResolveAvatarRoot_FindsAnimatorAncestor()
        {
            var avatar = CreateGenericAvatar();
            Assert.AreSame(avatar.Root, SessionService.ResolveAvatarRoot(avatar.Spine.gameObject));
            Assert.IsNull(SessionService.ResolveAvatarRoot(Track(new GameObject("Loose"))));
        }

        [Test]
        public void Start_Direct_BacksUpAndPreviews_CloseCleansUp()
        {
            var avatar = CreateGenericAvatar();
            var before = SceneStateSnapshot.Capture(avatar.Root);
            var clip = PropClip("Direct");
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));

            var result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Spine.gameObject, Clip = clip, Mode = EditTargetMode.Direct, Options = Options() });
            Assert.IsTrue(result.Success, result.ErrorKey + " " + result.ErrorDetail + "\n" + string.Join("\n", result.Issues));
            Assert.AreSame(result.Session, SessionService.Current);
            Assert.AreSame(avatar.Root, result.Session.Avatar.Root);
            Assert.AreSame(clip, result.Session.TargetClip);
            Assert.AreEqual(guid, result.Session.Document.TargetGuid);
            Assert.AreEqual(guid, result.Session.Document.OriginGuid);
            Assert.IsNotNull(result.StartBackup);
            Assert.AreEqual(BackupReason.SessionStart, result.StartBackup.Reason);
            Assert.AreEqual(2f, avatar.Prop.localPosition.x, 1e-4f, "the preview is running");

            Assert.IsTrue(SessionService.Close());
            Assert.IsNull(SessionService.Current);
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag));
            SceneStateSnapshot.Capture(avatar.Root).AssertEquals(before, "after the session");
        }

        [Test]
        public void Start_UsesTheDefaultWorkMode_OrTheRequestedOne()
        {
            var avatar = CreateGenericAvatar();
            var clip = PropClip("WorkMode");
            DenAniUserPrefs.Store = new MemoryPrefsStore();
            try
            {
                DenAniUserPrefs.DefaultWorkMode = WorkMode.Refine;
                var result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = clip, Mode = EditTargetMode.Direct, Options = Options() });
                Assert.IsTrue(result.Success, result.ErrorKey);
                Assert.AreEqual(WorkMode.Refine, result.Session.Viewport.WorkMode);
                Assert.IsTrue(SessionService.Close());

                DenAniUserPrefs.DefaultWorkMode = WorkMode.Blocking;
                result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = clip, Mode = EditTargetMode.Direct, Options = Options() });
                Assert.IsTrue(result.Success, result.ErrorKey);
                Assert.AreEqual(WorkMode.Blocking, result.Session.Viewport.WorkMode, "the default for new sessions is blocking");
                Assert.IsTrue(SessionService.Close());

                result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = clip, Mode = EditTargetMode.Direct, Options = Options(), WorkMode = WorkMode.Refine });
                Assert.IsTrue(result.Success, result.ErrorKey);
                Assert.AreEqual(WorkMode.Refine, result.Session.Viewport.WorkMode);
                Assert.IsFalse(result.Session.Viewport.StepInBlocking, "blocking interpolates by default");
                Assert.IsTrue(SessionService.Close());

                DenAniUserPrefs.StepInBlocking = true;
                result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = clip, Mode = EditTargetMode.Direct, Options = Options() });
                Assert.IsTrue(result.Success, result.ErrorKey);
                Assert.IsTrue(result.Session.Viewport.StepInBlocking, "the stepped option comes from the user preference");
            }
            finally
            {
                DenAniUserPrefs.Store = null;
            }
        }

        [Test]
        public void Start_Derived_CreatesCopyAndLeavesTheOriginal()
        {
            var avatar = CreateGenericAvatar();
            var clip = PropClip("Original");
            var originalPath = AssetDatabase.GetAssetPath(clip);
            var originalGuid = AssetDatabase.AssetPathToGUID(originalPath);
            var originalText = File.ReadAllText(BackupService.ToAbsolutePath(originalPath));

            var result = SessionService.Start(new SessionStartRequest
            {
                Avatar = avatar.Root,
                Clip = clip,
                Mode = EditTargetMode.Derived,
                TargetPath = TempAssetFolder + "/Derived/Original_Edit.anim",
                Options = Options(),
            });
            Assert.IsTrue(result.Success, result.ErrorKey + " " + result.ErrorDetail);
            Assert.IsNull(result.StartBackup, "derived editing does not back up the original");
            var target = result.Session.TargetClip;
            Assert.AreNotSame(clip, target);
            var targetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(target));
            Assert.AreNotEqual(originalGuid, targetGuid);
            Assert.AreEqual(targetGuid, result.Session.Document.TargetGuid);
            Assert.AreEqual(originalGuid, result.Session.Document.OriginGuid);
            Assert.AreEqual(1, result.Session.Document.Tracks.Count);

            // 派生クリップに保存しても元のファイルは変わらない
            var track = result.Session.Document.Tracks[0];
            result.Session.Execute(SetKeysCommand.Create(result.Session.Document, track.Id, new[] { new Key(0f, 9f) }));
            Assert.IsTrue(result.Runtime.Save().Success);
            Assert.AreEqual(originalText, File.ReadAllText(BackupService.ToAbsolutePath(originalPath)));
            Assert.AreEqual(EditTargetMode.Derived, result.Session.TargetMode);
        }

        [Test]
        public void ClosingTheWindow_EndsTheSessionItShowed()
        {
            var avatar = CreateGenericAvatar();
            var result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = PropClip("WindowClose"), Mode = EditTargetMode.Direct, Options = Options() });
            Assert.IsTrue(result.Success, result.ErrorKey);
            bool reopened = false;

            // 対象の選択を出していたウィンドウや、今のセッション以外を出していたウィンドウ（テスト）では何もしない
            Assert.IsFalse(DenAniWindow.EndSessionForClosedWindow(null, () => reopened = true));
            var other = CreateGenericAvatar();
            var otherSession = new EditSession(null, new ClipDocument(60f, 60), AvatarContext.Capture(other.Root), null, EditTargetMode.Direct);
            Assert.IsFalse(DenAniWindow.EndSessionForClosedWindow(otherSession, () => reopened = true));
            Assert.AreSame(result.Session, SessionService.Current);

            Assert.IsTrue(DenAniWindow.EndSessionForClosedWindow(result.Session, () => reopened = true));
            Assert.IsNull(SessionService.Current, "closing the tab ends the session");
            Assert.IsFalse(reopened);
        }

        [Test]
        public void ClosingTheWindow_Cancelled_KeepsTheSession_AndReopens()
        {
            var avatar = CreateGenericAvatar();
            var options = Options();
            options.Prompt = new FixedSessionPrompt(UnsavedChangesChoice.Cancel);
            var result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = PropClip("WindowCancel"), Mode = EditTargetMode.Direct, Options = options });
            Assert.IsTrue(result.Success, result.ErrorKey);
            var track = result.Session.Document.Tracks[0];
            result.Session.Execute(SetKeysCommand.Create(result.Session.Document, track.Id, new[] { new Key(0f, 9f) }));
            Assert.IsTrue(result.Session.IsDirty);

            bool reopened = false;
            Assert.IsFalse(DenAniWindow.EndSessionForClosedWindow(result.Session, () => reopened = true));
            Assert.AreSame(result.Session, SessionService.Current, "cancelling the unsaved-changes dialog keeps the session");
            Assert.IsTrue(reopened, "the window comes back so the session stays reachable");
        }

        [Test]
        public void Start_WithErrors_DoesNotCreateASession()
        {
            var avatar = CreateGenericAvatar();
            var result = SessionService.Start(new SessionStartRequest { Avatar = avatar.Root, Clip = CreateClip(), Mode = EditTargetMode.Direct, Options = Options() });
            Assert.IsFalse(result.Success);
            Assert.AreEqual("start.inspectionFailed", result.ErrorKey);
            Assert.IsNull(SessionService.Current);
        }
    }
}
