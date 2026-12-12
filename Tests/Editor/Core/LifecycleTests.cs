using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Dennokoworks.DenAni.Tests.Core
{
    /// <summary>呼び出しを記録する偽の ISessionRuntime。</summary>
    internal sealed class RecordingRuntime : ISessionRuntime
    {
        public readonly List<string> Calls = new List<string>();
        public bool AvatarAlive = true;
        public bool Dirty;
        public bool SaveResult = true;
        public UnsavedChangesChoice Choice = UnsavedChangesChoice.Discard;
        public string ThrowOn;

        public bool IsAvatarAlive => AvatarAlive;
        public bool IsDirty => Dirty;

        private void Record(string name)
        {
            Calls.Add(name);
            if (ThrowOn == name) throw new InvalidOperationException("boom: " + name);
        }

        public void CommitAutoSave() => Record(nameof(CommitAutoSave));
        public void WriteJournal() => Record(nameof(WriteJournal));
        public void DeleteJournal() => Record(nameof(DeleteJournal));
        public void StopAnimationMode(bool ownDriverOnly) => Record(nameof(StopAnimationMode) + (ownDriverOnly ? "(own)" : "(all)"));
        public void DisposePreview() => Record(nameof(DisposePreview));
        public void DisposeAvatarServices() => Record(nameof(DisposeAvatarServices));
        public void BuildAvatarServices() => Record(nameof(BuildAvatarServices));
        public void StartPreview() => Record(nameof(StartPreview));

        public UnsavedChangesChoice ConfirmUnsaved()
        {
            Record(nameof(ConfirmUnsaved));
            return Choice;
        }

        public bool Save()
        {
            Record(nameof(Save));
            if (SaveResult) Dirty = false;
            return SaveResult;
        }

        public void ReleaseAll() => Record(nameof(ReleaseAll));
    }

    public class LifecycleTests
    {
        private RecordingRuntime m_Runtime;
        private LifecycleState m_State;
        private SessionLifecycleController m_Controller;

        [SetUp]
        public void SetUp()
        {
            m_Runtime = new RecordingRuntime();
            m_State = new LifecycleState();
            m_Controller = new SessionLifecycleController(m_Runtime, m_State);
        }

        private void StartAndClear()
        {
            m_Controller.Start();
            m_Runtime.Calls.Clear();
        }

        [Test]
        public void Start_BuildsServicesAndPreview()
        {
            var phases = new List<SessionPhase>();
            m_Controller.PhaseChanged += phases.Add;
            m_Controller.Start();
            CollectionAssert.AreEqual(new[] { "BuildAvatarServices", "StartPreview" }, m_Runtime.Calls);
            Assert.AreEqual(SessionPhase.Active, m_Controller.Phase);
            CollectionAssert.AreEqual(new[] { SessionPhase.Active }, phases);
            Assert.Throws<InvalidOperationException>(() => m_Controller.Start(), "cannot start twice");
        }

        [Test]
        public void Start_WithPendingSuspendReason_StaysSuspended()
        {
            m_State.SuspendReasons.Add(SuspendReason.PlayMode);
            m_Controller.Start();
            Assert.AreEqual(SessionPhase.Suspended, m_Controller.Phase);
            Assert.IsEmpty(m_Runtime.Calls);
            Assert.IsTrue(m_Controller.Resume(SuspendReason.PlayMode));
            Assert.AreEqual(SessionPhase.Active, m_Controller.Phase);
            CollectionAssert.AreEqual(new[] { "BuildAvatarServices", "StartPreview" }, m_Runtime.Calls);
        }

        [Test]
        public void Start_FailureReleasesEverythingAndCloses()
        {
            m_Runtime.ThrowOn = "StartPreview";
            // 例外は記録せずに投げ直す（呼び出し側の SessionService が失敗として扱う）
            Assert.Throws<InvalidOperationException>(() => m_Controller.Start());
            Assert.AreEqual(SessionPhase.Closed, m_Controller.Phase);
            CollectionAssert.Contains(m_Runtime.Calls, "ReleaseAll");
        }

        [Test]
        public void Suspend_IsNested_ResumesOnlyWhenAllReasonsAreGone()
        {
            StartAndClear();
            Assert.IsTrue(m_Controller.Suspend(SuspendReason.SceneSave));
            Assert.IsTrue(m_Controller.Suspend(SuspendReason.PlayMode));
            Assert.IsTrue(m_Controller.IsSuspended);
            CollectionAssert.AreEquivalent(new[] { SuspendReason.SceneSave, SuspendReason.PlayMode }, m_Controller.SuspendReasons);

            m_Runtime.Calls.Clear();
            var resumed = new List<(SuspendReason, bool)>();
            m_Controller.Resumed += (r, b) => resumed.Add((r, b));

            Assert.IsTrue(m_Controller.Resume(SuspendReason.SceneSave));
            Assert.IsTrue(m_Controller.IsSuspended, "still suspended for PlayMode");
            Assert.IsEmpty(m_Runtime.Calls, "nothing is rebuilt while another reason remains");

            Assert.IsTrue(m_Controller.Resume(SuspendReason.PlayMode));
            Assert.IsTrue(m_Controller.IsActive);
            CollectionAssert.AreEqual(new[] { "BuildAvatarServices", "StartPreview" }, m_Runtime.Calls);
            CollectionAssert.AreEqual(new[] { (SuspendReason.SceneSave, false), (SuspendReason.PlayMode, true) }, resumed);
        }

        [Test]
        public void Suspend_SameReasonTwice_IsCountedOnce()
        {
            StartAndClear();
            Assert.IsTrue(m_Controller.Suspend(SuspendReason.PrefabOperation));
            Assert.IsFalse(m_Controller.Suspend(SuspendReason.PrefabOperation));
            Assert.AreEqual(1, m_Controller.SuspendReasons.Count);
            Assert.IsTrue(m_Controller.Resume(SuspendReason.PrefabOperation));
            Assert.IsTrue(m_Controller.IsActive);
            Assert.IsFalse(m_Controller.Resume(SuspendReason.PrefabOperation), "not suspended for it any more");
        }

        [Test]
        public void Resume_UnknownReason_ReturnsFalse()
        {
            StartAndClear();
            Assert.IsFalse(m_Controller.Resume(SuspendReason.AssemblyReload));
            Assert.IsTrue(m_Controller.IsActive);
        }

        [Test]
        public void Suspend_BeforeStartOrAfterClose_DoesNothing()
        {
            Assert.IsFalse(m_Controller.Suspend(SuspendReason.PlayMode));
            Assert.AreEqual(SessionPhase.Idle, m_Controller.Phase);
            StartAndClear();
            m_Controller.Close(CloseReason.EditorQuit);
            m_Runtime.Calls.Clear();
            Assert.IsFalse(m_Controller.Suspend(SuspendReason.PlayMode));
            Assert.IsFalse(m_Controller.Resume(SuspendReason.PlayMode));
            Assert.IsEmpty(m_Runtime.Calls);
            Assert.IsTrue(m_Controller.IsClosed);
        }

        [Test]
        public void SuspendPolicy_AssemblyReload_SavesJournalsAndDisposesEverything()
        {
            StartAndClear();
            m_Controller.Suspend(SuspendReason.AssemblyReload);
            CollectionAssert.AreEqual(new[]
            {
                "CommitAutoSave", "WriteJournal", "StopAnimationMode(own)", "DisposePreview", "DisposeAvatarServices",
            }, m_Runtime.Calls, "autosave and journal come before the resources are released");
        }

        [Test]
        public void SuspendPolicy_SceneSave_OnlyStopsAnimationMode()
        {
            StartAndClear();
            m_Controller.Suspend(SuspendReason.SceneSave);
            CollectionAssert.AreEqual(new[] { "StopAnimationMode(own)" }, m_Runtime.Calls);
        }

        [Test]
        public void SuspendPolicy_ExternalAnimationMode_KeepsGraph()
        {
            StartAndClear();
            m_Controller.Suspend(SuspendReason.ExternalAnimationMode);
            CollectionAssert.AreEqual(new[] { "CommitAutoSave", "WriteJournal", "StopAnimationMode(own)" }, m_Runtime.Calls);
        }

        [Test]
        public void PolicyTable_CoversEveryReason()
        {
            foreach (SuspendReason r in Enum.GetValues(typeof(SuspendReason)))
            {
                var p = LifecyclePolicyTable.Get(r);
                Assert.IsTrue(p.StopAnimationMode, r + " must stop AnimationMode so that preview values are not saved");
                Assert.IsTrue(p.OwnDriverOnly, r + " must not stop other tools' AnimationMode");
            }
            foreach (CloseReason r in Enum.GetValues(typeof(CloseReason))) Assert.DoesNotThrow(() => LifecyclePolicyTable.Get(r));
            Assert.IsTrue(LifecyclePolicyTable.Get(SuspendReason.AssemblyReload).DisposePreview, "graphs must not survive a domain reload");
            Assert.IsTrue(LifecyclePolicyTable.Get(SuspendReason.PlayMode).DisposePreview);
        }

        [Test]
        public void Resume_WhenAvatarIsLost_ClosesAndKeepsJournal()
        {
            StartAndClear();
            CloseReason? closed = null;
            m_Controller.Closed += r => closed = r;
            m_Controller.Suspend(SuspendReason.PlayMode);
            m_Runtime.Calls.Clear();
            m_Runtime.AvatarAlive = false;
            Assert.IsTrue(m_Controller.Resume(SuspendReason.PlayMode));
            Assert.IsTrue(m_Controller.IsClosed);
            Assert.AreEqual(CloseReason.AvatarLost, closed);
            CollectionAssert.AreEqual(new[] { "WriteJournal", "ReleaseAll" }, m_Runtime.Calls);
        }

        [Test]
        public void Close_User_Clean_DoesNotAsk()
        {
            StartAndClear();
            Assert.IsTrue(m_Controller.Close(CloseReason.User));
            CollectionAssert.AreEqual(new[] { "DeleteJournal", "ReleaseAll" }, m_Runtime.Calls);
            Assert.IsTrue(m_Controller.IsClosed);
            Assert.IsEmpty(m_Controller.SuspendReasons);
        }

        [Test]
        public void Close_User_Dirty_Cancel_KeepsSession()
        {
            StartAndClear();
            m_Runtime.Dirty = true;
            m_Runtime.Choice = UnsavedChangesChoice.Cancel;
            Assert.IsFalse(m_Controller.Close(CloseReason.User));
            Assert.IsTrue(m_Controller.IsActive);
            CollectionAssert.AreEqual(new[] { "ConfirmUnsaved" }, m_Runtime.Calls);
        }

        [Test]
        public void Close_User_Dirty_Discard_DeletesJournal()
        {
            StartAndClear();
            m_Runtime.Dirty = true;
            m_Runtime.Choice = UnsavedChangesChoice.Discard;
            Assert.IsTrue(m_Controller.Close(CloseReason.User));
            CollectionAssert.AreEqual(new[] { "ConfirmUnsaved", "DeleteJournal", "ReleaseAll" }, m_Runtime.Calls);
        }

        [Test]
        public void Close_User_Dirty_Save_SavesFirst()
        {
            StartAndClear();
            m_Runtime.Dirty = true;
            m_Runtime.Choice = UnsavedChangesChoice.Save;
            Assert.IsTrue(m_Controller.Close(CloseReason.SwitchTarget));
            CollectionAssert.AreEqual(new[] { "ConfirmUnsaved", "Save", "DeleteJournal", "ReleaseAll" }, m_Runtime.Calls);
        }

        [Test]
        public void Close_User_Dirty_SaveFails_KeepsSession()
        {
            StartAndClear();
            m_Runtime.Dirty = true;
            m_Runtime.Choice = UnsavedChangesChoice.Save;
            m_Runtime.SaveResult = false;
            Assert.IsFalse(m_Controller.Close(CloseReason.User));
            Assert.IsTrue(m_Controller.IsActive);
            CollectionAssert.DoesNotContain(m_Runtime.Calls, "ReleaseAll");
        }

        [Test]
        public void Close_EditorQuit_CommitsAutoSaveAndKeepsJournal_WithoutAsking()
        {
            StartAndClear();
            m_Runtime.Dirty = true;
            Assert.IsTrue(m_Controller.Close(CloseReason.EditorQuit));
            CollectionAssert.AreEqual(new[] { "CommitAutoSave", "WriteJournal", "ReleaseAll" }, m_Runtime.Calls);
        }

        [Test]
        public void Close_WhileSuspended_ClearsReasons()
        {
            StartAndClear();
            m_Controller.Suspend(SuspendReason.PlayMode);
            Assert.IsTrue(m_Controller.Close(CloseReason.AvatarLost));
            Assert.IsEmpty(m_Controller.SuspendReasons);
            Assert.IsTrue(m_Controller.Close(CloseReason.User), "closing twice is harmless");
        }

        [Test]
        public void ResourceException_IsLoggedAndTheRestContinues()
        {
            StartAndClear();
            m_Runtime.ThrowOn = "WriteJournal";
            LogAssert.Expect(LogType.Exception, new Regex("boom: WriteJournal"));
            m_Controller.Suspend(SuspendReason.AssemblyReload);
            Assert.IsTrue(m_Controller.IsSuspended);
            CollectionAssert.Contains(m_Runtime.Calls, "DisposePreview");
            CollectionAssert.Contains(m_Runtime.Calls, "DisposeAvatarServices");
        }

        [Test]
        public void Events_AreRaised()
        {
            var log = new List<string>();
            m_Controller.Suspended += r => log.Add("suspended:" + r);
            m_Controller.Closed += r => log.Add("closed:" + r);
            StartAndClear();
            m_Controller.Suspend(SuspendReason.SceneSave);
            m_Controller.Suspend(SuspendReason.SceneSave);
            m_Controller.Close(CloseReason.User);
            CollectionAssert.AreEqual(new[] { "suspended:SceneSave", "closed:User" }, log);
        }
    }
}
