using System;
using System.IO;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Persistence;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Serialization;
using Dennokoworks.DenAni.Model.Viewport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using static Dennokoworks.DenAni.Tests.Core.CoreTestUtil;

namespace Dennokoworks.DenAni.Tests.Core
{
    public class BackupServiceTests : CoreTestBase
    {
        private ManualTimeSource m_Time;
        private BackupService m_Service;
        private string m_Source;

        [SetUp]
        public void SetUp()
        {
            m_Time = new ManualTimeSource(0, new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc));
            m_Service = new BackupService(Path.Combine(TempDir, "Backups"), m_Time)
            {
                MaxPerGuidOverride = 30,
                KeepStartOverride = 10,
                PeriodicPerSessionOverride = 5,
            };
            m_Source = Path.Combine(TempDir, "source.anim");
            File.WriteAllText(m_Source, "v0");
        }

        private BackupEntry Take(BackupReason reason, string session = "s1", string content = null)
        {
            if (content != null) File.WriteAllText(m_Source, content);
            var e = m_Service.BackupFile(m_Source, "Assets/source.anim", "guid-a", "guid-a", "Clip", reason, session);
            m_Time.Advance(1);
            return e;
        }

        [Test]
        public void Backup_WritesCopyAndMeta()
        {
            var e = Take(BackupReason.SessionStart, "session-x", "hello");
            Assert.IsTrue(File.Exists(e.FilePath));
            Assert.IsTrue(File.Exists(e.MetaPath));
            Assert.AreEqual("hello", File.ReadAllText(e.FilePath));
            StringAssert.StartsWith(Path.Combine(m_Service.Root, "guid-a"), e.FilePath);
            Assert.AreEqual("20260304-050607_Clip.anim", Path.GetFileName(e.FilePath));

            var listed = m_Service.List("guid-a").Single();
            Assert.AreEqual(BackupReason.SessionStart, listed.Reason);
            Assert.AreEqual("session-x", listed.SessionId);
            Assert.AreEqual("guid-a", listed.SourceGuid);
            Assert.AreEqual(e.CreatedUtc, listed.CreatedUtc);
            Assert.IsTrue(m_Service.HasStartBackup("guid-a", "session-x"));
            Assert.IsFalse(m_Service.HasStartBackup("guid-a", "other"));
            CollectionAssert.AreEqual(new[] { "guid-a" }, m_Service.ListGuids());
        }

        [Test]
        public void List_IsNewestFirst_IncludingSameSecond()
        {
            var a = m_Service.BackupFile(m_Source, "Assets/source.anim", "guid-a", "guid-a", "Clip", BackupReason.Manual, "s");
            var b = m_Service.BackupFile(m_Source, "Assets/source.anim", "guid-a", "guid-a", "Clip", BackupReason.Manual, "s");
            m_Time.Advance(1);
            var c = m_Service.BackupFile(m_Source, "Assets/source.anim", "guid-a", "guid-a", "Clip", BackupReason.Manual, "s");
            Assert.AreNotEqual(a.FilePath, b.FilePath, "same-second backups get a numbered name");
            CollectionAssert.AreEqual(new[] { c.FilePath, b.FilePath, a.FilePath }, m_Service.List("guid-a").Select(e => e.FilePath));
        }

        [Test]
        public void Prune_KeepsAtMostMaxPerGuid_DeletingOldestFirst()
        {
            m_Service.MaxPerGuidOverride = 3;
            m_Service.KeepStartOverride = 0;
            var entries = Enumerable.Range(0, 5).Select(i => Take(BackupReason.Manual, content: "v" + i)).ToList();
            var listed = m_Service.List("guid-a");
            Assert.AreEqual(3, listed.Count);
            CollectionAssert.AreEqual(entries.Skip(2).Reverse().Select(e => e.FilePath), listed.Select(e => e.FilePath));
            Assert.IsFalse(File.Exists(entries[0].MetaPath), "meta is deleted with the copy");
        }

        [Test]
        public void Prune_ProtectsNewestStartBackups()
        {
            m_Service.MaxPerGuidOverride = 3;
            m_Service.KeepStartOverride = 2;
            var start1 = Take(BackupReason.SessionStart);
            var start2 = Take(BackupReason.SessionStart);
            var manual = Enumerable.Range(0, 4).Select(_ => Take(BackupReason.Manual)).ToList();
            var listed = m_Service.List("guid-a");
            Assert.AreEqual(3, listed.Count);
            CollectionAssert.Contains(listed.Select(e => e.FilePath), start1.FilePath);
            CollectionAssert.Contains(listed.Select(e => e.FilePath), start2.FilePath);
            CollectionAssert.Contains(listed.Select(e => e.FilePath), manual[3].FilePath, "the newest manual backup survives");
        }

        [Test]
        public void Prune_LimitsPeriodicSnapshotsPerSession()
        {
            m_Service.PeriodicPerSessionOverride = 2;
            var s1 = Enumerable.Range(0, 4).Select(_ => Take(BackupReason.Periodic, "s1")).ToList();
            var s2 = Take(BackupReason.Periodic, "s2");
            var listed = m_Service.List("guid-a");
            Assert.AreEqual(3, listed.Count);
            CollectionAssert.AreEquivalent(new[] { s1[3].FilePath, s1[2].FilePath, s2.FilePath }, listed.Select(e => e.FilePath));
        }

        [Test]
        public void Delete_RemovesCopyAndMeta()
        {
            var e = Take(BackupReason.Manual);
            Assert.IsTrue(m_Service.Delete(e));
            Assert.IsFalse(File.Exists(e.FilePath));
            Assert.IsFalse(File.Exists(e.MetaPath));
            Assert.IsEmpty(m_Service.List("guid-a"));
        }

        [Test]
        public void List_EntryWithoutMeta_IsManual()
        {
            var e = Take(BackupReason.SessionStart);
            File.Delete(e.MetaPath);
            var listed = m_Service.List("guid-a").Single();
            Assert.AreEqual(BackupReason.Manual, listed.Reason);
        }

        [Test]
        public void Backup_RaisesRootCreatedOnce()
        {
            int raised = 0;
            Action<string> handler = _ => raised++;
            BackupService.RootCreated += handler;
            try
            {
                Take(BackupReason.Manual);
                Take(BackupReason.Manual);
            }
            finally
            {
                BackupService.RootCreated -= handler;
            }
            Assert.AreEqual(1, raised);
        }

        [Test]
        public void Backup_MissingSource_Throws()
        {
            Assert.Throws<FileNotFoundException>(() => m_Service.BackupFile(Path.Combine(TempDir, "nope.anim"), null, "g", "g", "Clip", BackupReason.Manual, "s"));
        }

        [Test]
        public void SanitizeFileName_ReplacesInvalidCharacters()
        {
            Assert.AreEqual("a_b", BackupService.SanitizeFileName("a/b"));
            Assert.AreEqual("_", BackupService.SanitizeFileName(null));
        }
    }

    public class BackupAssetTests : CoreTestBase
    {
        private static readonly EditorCurveBinding s_PropX = EditorCurveBinding.FloatCurve("Prop", typeof(Transform), "m_LocalPosition.x");

        private BackupService NewService(ManualTimeSource time) => new BackupService(Path.Combine(TempDir, "Backups"), time)
        {
            MaxPerGuidOverride = 30,
            KeepStartOverride = 10,
            PeriodicPerSessionOverride = 5,
        };

        [Test]
        public void Restore_OverwritesContentAndKeepsGuid()
        {
            var time = new ManualTimeSource();
            var service = NewService(time);
            var clip = CreateClipAsset("RestoreTarget", c => AnimationUtility.SetEditorCurve(c, s_PropX, AnimationCurve.Linear(0f, 1f, 1f, 1f)));
            var path = AssetDatabase.GetAssetPath(clip);
            var guid = AssetDatabase.AssetPathToGUID(path);

            var backup = service.Backup(clip, BackupReason.SessionStart, "s1");
            Assert.IsNotNull(backup);
            Assert.AreEqual(guid, backup.SourceGuid);
            time.Advance(1);

            // 内容を変えて保存する
            AnimationUtility.SetEditorCurve(clip, s_PropX, AnimationCurve.Linear(0f, 7f, 1f, 7f));
            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssetIfDirty(clip);

            Assert.IsTrue(service.Restore(backup, clip, "s1"));
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path), "GUID is kept");
            var restored = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            Assert.AreEqual(1f, AnimationUtility.GetEditorCurve(restored, s_PropX)[0].value, 1e-6f);

            var entries = service.List(guid);
            Assert.AreEqual(2, entries.Count);
            Assert.AreEqual(BackupReason.BeforeRestore, entries[0].Reason, "the state before restoring is backed up");
        }

        [Test]
        public void ExtractAsNew_CreatesNewAssetWithNewGuid()
        {
            var service = NewService(new ManualTimeSource());
            var clip = CreateClipAsset("ExtractSource", c => AnimationUtility.SetEditorCurve(c, s_PropX, AnimationCurve.Linear(0f, 3f, 1f, 3f)));
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
            var backup = service.Backup(clip, BackupReason.Manual, "s1");

            var path = service.ExtractAsNew(backup, TempAssetFolder + "/Extracted/Copy.anim");
            Assert.IsNotNull(path);
            var newGuid = AssetDatabase.AssetPathToGUID(path);
            Assert.IsFalse(string.IsNullOrEmpty(newGuid));
            Assert.AreNotEqual(guid, newGuid);
            var extracted = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            Assert.AreEqual(3f, AnimationUtility.GetEditorCurve(extracted, s_PropX)[0].value, 1e-6f);
        }

        [Test]
        public void Backup_NonAssetClip_ReturnsNull()
        {
            var service = NewService(new ManualTimeSource());
            Assert.IsNull(service.Backup(CreateClip(), BackupReason.Manual, "s1"));
        }
    }

    public class AtomicFileTests : CoreTestBase
    {
        [Test]
        public void WriteAllText_CreatesAndReplaces_WithoutLeftovers()
        {
            var path = Path.Combine(TempDir, "sub", "file.json");
            AtomicFile.WriteAllText(path, "first");
            Assert.AreEqual("first", File.ReadAllText(path));
            AtomicFile.WriteAllText(path, "second");
            Assert.AreEqual("second", File.ReadAllText(path));
            Assert.IsFalse(File.Exists(path + ".tmp"));
            CollectionAssert.AreEqual(new[] { "file.json" }, Directory.GetFiles(Path.GetDirectoryName(path)).Select(Path.GetFileName));
        }

        [Test]
        public void WriteAllText_StaleTempFile_IsOverwritten()
        {
            var path = Path.Combine(TempDir, "file.json");
            File.WriteAllText(path + ".tmp", "garbage from a crash");
            AtomicFile.WriteAllText(path, "ok");
            Assert.AreEqual("ok", File.ReadAllText(path));
            Assert.IsFalse(File.Exists(path + ".tmp"));
        }

        [Test]
        public void WriteAllText_HasNoBom()
        {
            var path = Path.Combine(TempDir, "file.json");
            AtomicFile.WriteAllText(path, "{}");
            var bytes = File.ReadAllBytes(path);
            Assert.AreEqual((byte)'{', bytes[0]);
        }
    }

    public class RecoveryJournalTests : CoreTestBase
    {
        private RecoveryJournal m_Journal;

        [SetUp]
        public void SetUp()
        {
            m_Journal = new RecoveryJournal(Path.Combine(TempDir, "Recovery"));
        }

        private static ClipDocument SampleDocument()
        {
            var doc = new ClipDocument(30f, 90) { Name = "Wave", TargetGuid = "target-guid" };
            doc.AddTrack(Pos("Prop", 'x'), AutoCurve(0f, 0f, 1f, 2f, 2f, 1f));
            doc.AddTrack(ArmMuscle, AutoCurve(0f, -0.5f, 3f, 0.5f));
            return doc;
        }

        [Test]
        public void WriteThenLoad_RestoresDocumentAndPending()
        {
            var doc = SampleDocument();
            var pending = new ChannelValues();
            pending.Set(FingerMuscle, 0.75f);
            var avatar = new AvatarRefDto { globalObjectId = "GlobalObjectId_V1-2-abc-1-0", scenePath = "Assets/Scene.unity", name = "Avatar" };

            var path = m_Journal.Write("session-1", doc, pending, avatar, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            Assert.AreEqual(m_Journal.GetPath("session-1"), path);
            Assert.IsTrue(File.Exists(path));
            Assert.IsFalse(File.Exists(path + ".tmp"));
            CollectionAssert.AreEqual(new[] { path }, m_Journal.ListPending());

            var load = m_Journal.Load(path);
            Assert.IsTrue(load.Success, load.Error);
            Assert.IsNull(load.CorruptPath);
            AssertDocumentsClose(doc, load.Restored.Document);
            Assert.AreEqual(0.75f, load.Restored.Pending.TryGetValue(FingerMuscle, out var v) ? v : float.NaN, 1e-6f);
            Assert.AreEqual("session-1", load.Restored.SessionId);
            Assert.AreEqual("Avatar", load.Restored.Avatar.name);
            Assert.IsTrue(File.Exists(path), "a successful load keeps the file");
        }

        [Test]
        public void Write_Twice_ReplacesAtomically()
        {
            var doc = SampleDocument();
            m_Journal.Write("s", doc, null, null);
            doc.Name = "Renamed";
            var path = m_Journal.Write("s", doc, null, null);
            var load = m_Journal.Load(path);
            Assert.IsTrue(load.Success, load.Error);
            Assert.AreEqual("Renamed", load.Restored.Document.Name);
            Assert.AreEqual(1, Directory.GetFiles(m_Journal.Folder).Length, "no temporary files remain");
        }

        [Test]
        public void Load_BrokenJson_IsRenamedToCorrupt()
        {
            Directory.CreateDirectory(m_Journal.Folder);
            var path = m_Journal.GetPath("broken");
            File.WriteAllText(path, "{ this is not json");

            var load = m_Journal.Load(path);
            Assert.IsFalse(load.Success);
            Assert.IsFalse(string.IsNullOrEmpty(load.Error));
            Assert.IsNotNull(load.CorruptPath);
            StringAssert.EndsWith(RecoveryJournal.CorruptExtension, load.CorruptPath);
            Assert.IsFalse(File.Exists(path));
            Assert.IsTrue(File.Exists(load.CorruptPath));
            Assert.AreEqual("{ this is not json", File.ReadAllText(load.CorruptPath), "the broken file is kept as-is");
            Assert.IsEmpty(m_Journal.ListPending(), ".corrupt files are not offered for recovery");
        }

        [Test]
        public void Load_TruncatedJournal_IsRenamedToCorrupt()
        {
            var path = m_Journal.Write("trunc", SampleDocument(), null, null);
            var json = File.ReadAllText(path);
            File.WriteAllText(path, json.Substring(0, json.Length / 2));
            var load = m_Journal.Load(path);
            Assert.IsFalse(load.Success);
            Assert.IsTrue(File.Exists(load.CorruptPath));
        }

        [Test]
        public void MarkCorrupt_NumbersWhenNameIsTaken()
        {
            Directory.CreateDirectory(m_Journal.Folder);
            var path = m_Journal.GetPath("dup");
            File.WriteAllText(path, "a");
            var first = RecoveryJournal.MarkCorrupt(path);
            File.WriteAllText(path, "b");
            var second = RecoveryJournal.MarkCorrupt(path);
            Assert.AreNotEqual(first, second);
            Assert.AreEqual("a", File.ReadAllText(first));
            Assert.AreEqual("b", File.ReadAllText(second));
        }

        [Test]
        public void Load_MissingFile_FailsWithoutCorrupt()
        {
            var load = m_Journal.Load(m_Journal.GetPath("none"));
            Assert.IsFalse(load.Success);
            Assert.IsNull(load.CorruptPath);
        }

        [Test]
        public void Delete_RemovesJournal()
        {
            m_Journal.Write("del", SampleDocument(), null, null);
            Assert.IsTrue(m_Journal.Delete("del"));
            Assert.IsFalse(m_Journal.Delete("del"));
            Assert.IsEmpty(m_Journal.ListPending());
        }

        [Test]
        public void Write_RequiresSessionId()
        {
            Assert.Throws<ArgumentException>(() => m_Journal.Write("", SampleDocument(), null, null));
        }
    }

    public class SchedulerTests
    {
        private static AutoSaveInputs Inputs(bool enabled = true, bool active = true, bool dirty = true, bool pending = false, bool interaction = false) =>
            new AutoSaveInputs(enabled, active, dirty, pending, interaction);

        [Test]
        public void AutoSave_WaitsForDelayAfterCommit()
        {
            var time = new ManualTimeSource(100);
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            Assert.IsFalse(s.ShouldSave(Inputs()), "nothing was committed");
            s.NotifyCommitted();
            Assert.IsTrue(s.IsWaiting);
            time.Advance(1.9);
            Assert.IsFalse(s.ShouldSave(Inputs()));
            time.Advance(0.2);
            Assert.IsTrue(s.ShouldSave(Inputs()));
            s.NotifySaved();
            Assert.IsFalse(s.IsWaiting);
            Assert.AreEqual(1, s.SaveCount);
            Assert.IsFalse(s.ShouldSave(Inputs()));
        }

        [Test]
        public void AutoSave_NewCommitRestartsTheDelay()
        {
            var time = new ManualTimeSource();
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            s.NotifyCommitted();
            time.Advance(1.5);
            s.NotifyCommitted();
            time.Advance(1.5);
            Assert.IsFalse(s.ShouldSave(Inputs()), "debounced by the second commit");
            time.Advance(0.6);
            Assert.IsTrue(s.ShouldSave(Inputs()));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void AutoSave_DoesNotSaveWithPendingOrInteraction(bool pending, bool interaction)
        {
            var time = new ManualTimeSource();
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            s.NotifyCommitted();
            time.Advance(10);
            Assert.IsFalse(s.ShouldSave(Inputs(pending: pending, interaction: interaction)));
            Assert.IsTrue(s.IsWaiting, "keeps waiting until the overrides are gone");
            Assert.IsFalse(s.ShouldCommitNow(Inputs(pending: pending, interaction: interaction)));
            Assert.IsTrue(s.ShouldSave(Inputs()), "saves on the first tick after the overrides are gone");
        }

        [Test]
        public void AutoSave_DisabledOrSuspended_DoesNotSave()
        {
            var time = new ManualTimeSource();
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            s.NotifyCommitted();
            time.Advance(5);
            Assert.IsFalse(s.ShouldSave(Inputs(enabled: false)));
            Assert.IsFalse(s.ShouldSave(Inputs(active: false)));
            Assert.IsTrue(s.ShouldSave(Inputs()));
        }

        [Test]
        public void AutoSave_NotDirty_CancelsWaiting()
        {
            var time = new ManualTimeSource();
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            s.NotifyCommitted();
            time.Advance(5);
            Assert.IsFalse(s.ShouldSave(Inputs(dirty: false)));
            Assert.IsFalse(s.IsWaiting);
        }

        [Test]
        public void AutoSave_FailurePausesUntilUnpaused()
        {
            var time = new ManualTimeSource();
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            s.NotifySaveFailed();
            Assert.IsTrue(s.IsPaused);
            s.NotifyCommitted();
            time.Advance(5);
            Assert.IsFalse(s.ShouldSave(Inputs()));
            Assert.AreEqual(SaveStatus.Paused, s.GetStatus(true, true));
            s.Unpause();
            Assert.IsTrue(s.ShouldSave(Inputs()));
        }

        [Test]
        public void AutoSave_ShouldCommitNow_IgnoresDeadline()
        {
            var time = new ManualTimeSource();
            var s = new AutoSaveScheduler(time) { DelayOverride = 2f };
            Assert.IsFalse(s.ShouldCommitNow(Inputs()));
            s.NotifyCommitted();
            Assert.IsTrue(s.ShouldCommitNow(Inputs()));
            Assert.IsFalse(s.ShouldCommitNow(Inputs(enabled: false)));
        }

        [Test]
        public void AutoSave_DelayIsClamped()
        {
            var s = new AutoSaveScheduler(new ManualTimeSource()) { DelayOverride = 0.01f };
            Assert.AreEqual(0.5, s.Delay, 1e-9);
            s.DelayOverride = 1000f;
            Assert.AreEqual(30.0, s.Delay, 1e-9);
        }

        [Test]
        public void AutoSave_Status()
        {
            var s = new AutoSaveScheduler(new ManualTimeSource()) { DelayOverride = 2f };
            Assert.AreEqual(SaveStatus.Saved, s.GetStatus(true, false));
            Assert.AreEqual(SaveStatus.Unsaved, s.GetStatus(true, true));
            s.NotifyCommitted();
            Assert.AreEqual(SaveStatus.Waiting, s.GetStatus(true, true));
            Assert.AreEqual(SaveStatus.Unsaved, s.GetStatus(false, true));
        }

        [Test]
        public void SnapshotTimer_FiresOnlyAfterIntervalWithChanges()
        {
            var time = new ManualTimeSource();
            var t = new SnapshotTimer(time) { IntervalMinutesOverride = 10f };
            Assert.IsFalse(t.Tick(true, 0), "not started");
            t.Start(0);
            time.Advance(599);
            Assert.IsFalse(t.Tick(true, 0));
            time.Advance(2);
            Assert.IsTrue(t.Tick(true, 0));
            time.Advance(601);
            Assert.IsFalse(t.Tick(false, 0), "no changes since the last snapshot");
            time.Advance(601);
            Assert.IsTrue(t.Tick(false, 1), "an auto save happened since the last snapshot");
            t.Stop();
            time.Advance(601);
            Assert.IsFalse(t.Tick(true, 1));
        }

        [Test]
        public void JournalScheduler_DebouncesFromFirstChange()
        {
            var time = new ManualTimeSource();
            var j = new JournalScheduler(time) { DebounceOverride = 5f };
            Assert.IsFalse(j.Tick());
            j.MarkChanged();
            time.Advance(3);
            j.MarkChanged();
            time.Advance(1.9);
            Assert.IsFalse(j.Tick());
            time.Advance(0.2);
            Assert.IsTrue(j.Tick(), "writes at most every debounce interval even while changes continue");
            Assert.IsFalse(j.IsPending);
            Assert.IsFalse(j.Tick());
            j.MarkChanged();
            j.Clear();
            time.Advance(10);
            Assert.IsFalse(j.Tick());
        }
    }
}
