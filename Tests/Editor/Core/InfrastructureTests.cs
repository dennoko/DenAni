using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Localization;
using Dennokoworks.DenAni.Editor.Core.Playables;
using Dennokoworks.DenAni.Editor.Core.Preview;
using Dennokoworks.DenAni.Editor.Core.Settings;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Tests.Core
{
    public class LocalizationTests
    {
        private DenAniLanguage m_Saved;
        private string m_Key;

        [SetUp]
        public void SetUp()
        {
            m_Saved = L10n.Current;
            m_Key = "test." + Guid.NewGuid().ToString("N");
        }

        [TearDown]
        public void TearDown() => L10n.Current = m_Saved;

        [Test]
        public void Get_SwitchesLanguage()
        {
            L10n.Register(m_Key, "こんにちは", "Hello");
            L10n.Current = DenAniLanguage.Japanese;
            Assert.AreEqual("こんにちは", L10n.Get(m_Key));
            L10n.Current = DenAniLanguage.English;
            Assert.AreEqual("Hello", L10n.Get(m_Key));
            Assert.AreEqual("こんにちは", L10n.Get(m_Key, DenAniLanguage.Japanese));
            Assert.IsTrue(L10n.Contains(m_Key));
            CollectionAssert.Contains(L10n.Keys, m_Key);
        }

        [Test]
        public void Get_FallsBackToTheOtherLanguage_ThenToTheKey()
        {
            L10n.Register(m_Key, "日本語だけ", null);
            Assert.AreEqual("日本語だけ", L10n.Get(m_Key, DenAniLanguage.English));
            Assert.AreEqual("missing." + m_Key, L10n.Get("missing." + m_Key));
            Assert.AreEqual(string.Empty, L10n.Get(null));
            Assert.IsFalse(L10n.Contains(null));
        }

        [Test]
        public void Format_UsesInvariantCulture_AndSurvivesBadFormats()
        {
            L10n.Register(m_Key, "{0} 個 ({1:0.0})", "{0} items ({1:0.0})");
            L10n.Current = DenAniLanguage.English;
            Assert.AreEqual("3 items (1.5)", L10n.Format(m_Key, 3, 1.5f));
            L10n.Register(m_Key, "{5}", "{5}");
            Assert.AreEqual("{5} a, b", L10n.Format(m_Key, "a", "b"));
            Assert.AreEqual("{5}", L10n.Format(m_Key));
        }

        [Test]
        public void Changed_IsRaisedOnlyWhenTheLanguageChanges()
        {
            L10n.Current = DenAniLanguage.Japanese;
            int count = 0;
            Action handler = () => count++;
            L10n.Changed += handler;
            try
            {
                L10n.Current = DenAniLanguage.Japanese;
                Assert.AreEqual(0, count);
                L10n.Current = DenAniLanguage.English;
                Assert.AreEqual(1, count);
                L10n.Current = DenAniLanguage.English;
                Assert.AreEqual(1, count);
            }
            finally
            {
                L10n.Changed -= handler;
            }
        }

        [Test]
        public void Register_RejectsEmptyKey()
        {
            Assert.Throws<ArgumentException>(() => L10n.Register("", "a", "b"));
        }

        [Test]
        public void BuiltInTable_HasTextForEveryKey()
        {
            var missing = new List<string>();
            foreach (var key in L10n.Keys.Where(k => !k.StartsWith("test.", StringComparison.Ordinal)))
            {
                if (L10n.Get(key, DenAniLanguage.Japanese) == key || L10n.Get(key, DenAniLanguage.English) == key) missing.Add(key);
            }
            CollectionAssert.IsEmpty(missing);
        }
    }

    public class UserPrefsTests
    {
        private DenAniLanguage m_SavedLanguage;
        private MemoryPrefsStore m_Store;

        [SetUp]
        public void SetUp()
        {
            m_SavedLanguage = L10n.Current;
            m_Store = new MemoryPrefsStore();
            DenAniUserPrefs.Store = m_Store;
        }

        [TearDown]
        public void TearDown()
        {
            DenAniUserPrefs.Store = null;
            L10n.Current = m_SavedLanguage;
        }

        [Test]
        public void Defaults()
        {
            Assert.AreEqual(LanguagePreference.Auto, DenAniUserPrefs.Language);
            Assert.IsFalse(DenAniUserPrefs.AutoKey);
            Assert.IsTrue(DenAniUserPrefs.AutoSave);
            Assert.AreEqual(PendingDiscardBehavior.Discard, DenAniUserPrefs.PendingDiscard);
            Assert.IsTrue(DenAniUserPrefs.ShowBones);
            Assert.IsTrue(DenAniUserPrefs.OnlyKeyedTracks);
            Assert.IsFalse(DenAniUserPrefs.ShowSeconds);
        }

        [Test]
        public void Setters_StoreValues_AndRaiseChanged()
        {
            var changed = new List<string>();
            Action<string> handler = changed.Add;
            DenAniUserPrefs.Changed += handler;
            try
            {
                DenAniUserPrefs.AutoSave = false;
                DenAniUserPrefs.AutoKey = true;
                DenAniUserPrefs.PendingDiscard = PendingDiscardBehavior.Confirm;
            }
            finally
            {
                DenAniUserPrefs.Changed -= handler;
            }
            Assert.IsFalse(DenAniUserPrefs.AutoSave);
            Assert.IsTrue(DenAniUserPrefs.AutoKey);
            Assert.AreEqual(PendingDiscardBehavior.Confirm, DenAniUserPrefs.PendingDiscard);
            Assert.AreEqual(3, changed.Count);
            Assert.IsTrue(changed.All(k => k.StartsWith(DenAniUserPrefs.KeyPrefix, StringComparison.Ordinal)));
            Assert.IsTrue(m_Store.HasKey(DenAniUserPrefs.KeyPrefix + "AutoSave"), "values go to the replaced store, not EditorPrefs");
        }

        [Test]
        public void Language_AppliesToL10n()
        {
            DenAniUserPrefs.Language = LanguagePreference.English;
            Assert.AreEqual(DenAniLanguage.English, L10n.Current);
            DenAniUserPrefs.Language = LanguagePreference.Japanese;
            Assert.AreEqual(DenAniLanguage.Japanese, L10n.Current);
            DenAniUserPrefs.Language = LanguagePreference.Auto;
            Assert.AreEqual(L10n.DefaultLanguage(), L10n.Current);
            Assert.AreEqual(DenAniLanguage.English, DenAniUserPrefs.ResolveLanguage(LanguagePreference.English));
        }
    }

    public class ProjectSettingsTests
    {
        [Test]
        public void AutoSaveDelay_IsClampedByTheScheduler()
        {
            var scheduler = new Dennokoworks.DenAni.Editor.Core.Persistence.AutoSaveScheduler(new Dennokoworks.DenAni.Editor.Core.Persistence.ManualTimeSource());
            Assert.GreaterOrEqual(scheduler.Delay, DenAniProjectSettings.MinAutoSaveDelay);
            Assert.LessOrEqual(scheduler.Delay, DenAniProjectSettings.MaxAutoSaveDelay);
            Assert.IsNotNull(DenAniProjectSettings.instance);
        }
    }

    public class ExtensionRegistryTests
    {
        public interface ITestContract
        {
            string Name { get; }
        }

        private sealed class Impl : ITestContract
        {
            public Impl(string name) { Name = name; }
            public string Name { get; }
        }

        [Test]
        public void Register_Unregister()
        {
            var a = new Impl("a");
            var b = new Impl("b");
            ExtensionRegistry.Register<ITestContract>(b, order: 10);
            ExtensionRegistry.Register<ITestContract>(a, order: -10);
            try
            {
                CollectionAssert.AreEqual(new[] { "a", "b" }, ExtensionRegistry.GetAll<ITestContract>().Select(x => x.Name), "sorted by order");
                Assert.IsTrue(ExtensionRegistry.Unregister<ITestContract>(a));
                Assert.IsFalse(ExtensionRegistry.Unregister<ITestContract>(a));
                CollectionAssert.AreEqual(new[] { "b" }, ExtensionRegistry.GetAll<ITestContract>().Select(x => x.Name));
            }
            finally
            {
                ExtensionRegistry.Unregister<ITestContract>(a);
                ExtensionRegistry.Unregister<ITestContract>(b);
            }
            Assert.IsEmpty(ExtensionRegistry.GetAll<ITestContract>());
        }

        [Test]
        public void Override_ReplacesAndRestores()
        {
            var a = new Impl("a");
            ExtensionRegistry.Register<ITestContract>(a);
            try
            {
                using (ExtensionRegistry.Override<ITestContract>(new Impl("x"), new Impl("y")))
                {
                    CollectionAssert.AreEqual(new[] { "x", "y" }, ExtensionRegistry.GetAll<ITestContract>().Select(x => x.Name));
                    using (ExtensionRegistry.Override<ITestContract>())
                        Assert.IsEmpty(ExtensionRegistry.GetAll<ITestContract>());
                    Assert.AreEqual(2, ExtensionRegistry.GetAll<ITestContract>().Count, "the outer override is restored");
                }
                CollectionAssert.AreEqual(new[] { "a" }, ExtensionRegistry.GetAll<ITestContract>().Select(x => x.Name));
            }
            finally
            {
                ExtensionRegistry.Unregister<ITestContract>(a);
            }
        }

        [Test]
        public void BuiltInExtensions_AreDiscovered()
        {
            Assert.IsTrue(ExtensionRegistry.GetAll<IValidator>().Any(v => v.Id == "core.startAvatar"));
            Assert.IsNotEmpty(ExtensionRegistry.GetAll<IExportProfile>());
        }
    }

    public class ValidationRunnerTests
    {
        private sealed class Validator : IValidator
        {
            private readonly Func<ValidationContext, IEnumerable<ValidationIssue>> m_Body;

            public Validator(string id, ValidationStage stages, Func<ValidationContext, IEnumerable<ValidationIssue>> body)
            {
                Id = id;
                Stages = stages;
                m_Body = body;
            }

            public string Id { get; }
            public ValidationStage Stages { get; }
            public IEnumerable<ValidationIssue> Validate(ValidationContext context) => m_Body(context);
        }

        private static IEnumerable<ValidationIssue> Throwing()
        {
            yield return new ValidationIssue(ValidationSeverity.Info, "first", "first");
            throw new InvalidOperationException("validator boom");
        }

        [Test]
        public void Run_FiltersByStage_SetsSource_AndCatchesExceptions()
        {
            var validators = new IValidator[]
            {
                new Validator("ok", ValidationStage.Save, _ => new[] { new ValidationIssue(ValidationSeverity.Error, "e", "e"), null }),
                new Validator("startOnly", ValidationStage.Start, _ => new[] { new ValidationIssue(ValidationSeverity.Error, "s", "s") }),
                new Validator("broken", ValidationStage.Save, _ => Throwing()),
                new Validator("null", ValidationStage.Save, _ => null),
            };
            LogAssert.Expect(LogType.Exception, new Regex("validator boom"));
            var issues = ValidationRunner.Run(validators, new ValidationContext(ValidationStage.Save));
            CollectionAssert.AreEqual(new[] { "e", "first", ValidationRunner.ValidatorFailedCode }, issues.Select(i => i.Code));
            Assert.AreEqual("ok", issues[0].Source);
            Assert.AreEqual("broken", issues[2].Source);
            Assert.AreEqual(ValidationSeverity.Warning, issues[2].Severity);
            Assert.IsTrue(ValidationRunner.HasErrors(issues));
            Assert.IsFalse(ValidationRunner.HasErrors(issues.Skip(1)));
            Assert.IsEmpty(ValidationRunner.Run(null, new ValidationContext(ValidationStage.Save)));
        }
    }

    public class ManagedPlayableGraphTests : CoreTestBase
    {
        private string m_Tag;

        [SetUp]
        public void SetUp() => m_Tag = "DenAni.Test." + Guid.NewGuid().ToString("N");

        [TearDown]
        public void TearDown() => ManagedPlayableGraph.DisposeAll(m_Tag);

        [Test]
        public void Registry_TracksLiveGraphsPerOwner()
        {
            var animator = Track(new GameObject("GraphOwner")).AddComponent<Animator>();
            var a = ManagedPlayableGraph.Create("A", animator, UnityEngine.Playables.DirectorUpdateMode.Manual, m_Tag);
            var b = ManagedPlayableGraph.Create("B", animator, UnityEngine.Playables.DirectorUpdateMode.Manual, m_Tag);
            Assert.AreEqual(2, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.IsTrue(a.IsValid);
            Assert.AreEqual(m_Tag, a.OwnerTag);
            Assert.IsTrue(ManagedPlayableGraph.DescribeLive().Any(s => s.Contains(m_Tag)));

            a.Dispose();
            a.Dispose();
            Assert.IsFalse(a.IsValid);
            Assert.AreEqual(1, ManagedPlayableGraph.LiveCountFor(m_Tag));

            Assert.AreEqual(1, ManagedPlayableGraph.DisposeAll(m_Tag));
            Assert.IsFalse(b.IsValid);
            Assert.AreEqual(0, ManagedPlayableGraph.LiveCountFor(m_Tag));
            Assert.AreEqual(0, ManagedPlayableGraph.DisposeAll(m_Tag));
        }
    }

    public class PlaybackClockTests
    {
        [Test]
        public void Advance_CountsFramesFromStart()
        {
            var clock = new PlaybackClock();
            Assert.IsFalse(clock.IsRunning);
            Assert.AreEqual(0, clock.Advance(10.0, 60f, 1f, 0, 100, false, out _), "not running: stays at the start frame");
            clock.Start(10.0, 20);
            Assert.IsTrue(clock.IsRunning);
            Assert.AreEqual(20, clock.Advance(10.0, 60f, 1f, 0, 100, false, out bool end));
            Assert.IsFalse(end);
            Assert.AreEqual(50, clock.Advance(10.5, 60f, 1f, 0, 100, false, out end));
            Assert.AreEqual(80, clock.Advance(10.5, 60f, 2f, 0, 100, false, out end), "speed doubles the frames");
            Assert.AreEqual(21, clock.Advance(10.0 + 1.0 / 60.0, 60f, 1f, 0, 100, false, out end), "exact frame boundaries are not lost to rounding");
        }

        [Test]
        public void Advance_StopsAtEnd_OrLoops()
        {
            var clock = new PlaybackClock();
            clock.Start(0.0, 50);
            Assert.AreEqual(60, clock.Advance(1.0, 60f, 1f, 0, 60, false, out bool end));
            Assert.IsTrue(end);
            Assert.AreEqual(49, clock.Advance(1.0, 60f, 1f, 0, 60, true, out end), "50 + 60 = 110 -> wraps within the 61 frames [0, 60]");
            Assert.IsFalse(end);
            Assert.AreEqual(30, clock.Advance(0.0, 60f, 1f, 12, 30, true, out end), "a start frame outside the range is clamped");
            clock.Stop();
            Assert.IsFalse(clock.IsRunning);
        }
    }
}
