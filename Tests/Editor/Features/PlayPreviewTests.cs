using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Features.PlayPreview;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>Play Mode プレビューの状態遷移（偽の環境で。Play Mode には入らない）。</summary>
    public class PlayPreviewTests
    {
        private sealed class FakePlayer : IPlayPreviewPlayer
        {
            public readonly List<float> Samples = new List<float>();
            public bool Disposed;
            public void Sample(float time) => Samples.Add(time);
            public void Dispose() => Disposed = true;
        }

        private sealed class FakeHook : IPlayPreviewHook
        {
            public readonly List<string> Log;
            public FakeHook(List<string> log) { Log = log; }
            public void OnPlayPreviewStart(GameObject avatarRoot) => Log.Add("hook.start");
            public void OnPlayPreviewStop(GameObject avatarRoot) => Log.Add("hook.stop");
        }

        private sealed class FakeEnv : IPlayPreviewEnvironment
        {
            public readonly List<string> Log = new List<string>();
            public readonly List<FakePlayer> Players = new List<FakePlayer>();
            public bool FailPlayer;
            private readonly List<IPlayPreviewHook> m_Hooks = new List<IPlayPreviewHook>();

            public FakeEnv() { m_Hooks.Add(new FakeHook(Log)); }

            public bool IsPlaying { get; set; }
            public void EnterPlayMode() => Log.Add("enter");
            public void ExitPlayMode() => Log.Add("exit");
            public void SuspendSession() => Log.Add("suspend");
            public void ResumeSession() => Log.Add("resume");
            public IReadOnlyList<IPlayPreviewHook> Hooks => m_Hooks;
            public GameObject ResolveAvatarRoot(PlayPreviewRequest request) => null;

            public IPlayPreviewPlayer CreatePlayer(PlayPreviewRequest request)
            {
                if (FailPlayer) return null;
                var p = new FakePlayer();
                Players.Add(p);
                return p;
            }

            public void ReleaseRequest(PlayPreviewRequest request) => Log.Add("release");
        }

        private FakeEnv m_Env;
        private MemoryPlayPreviewStateStore m_Store;
        private PlayPreviewController m_Controller;

        private static PlayPreviewRequest Request() => new PlayPreviewRequest { FrameRate = 60f, LengthFrames = 60 };

        [SetUp]
        public void SetUp()
        {
            m_Env = new FakeEnv();
            m_Store = new MemoryPlayPreviewStateStore();
            m_Controller = new PlayPreviewController(m_Env, m_Store);
        }

        /// <summary>Play Mode に入るところまで（ドメインリロード後の新しいコントローラーで続ける）。</summary>
        private PlayPreviewController StartAndEnter(PlayPreviewSettings settings)
        {
            Assert.IsTrue(m_Controller.Start(Request(), settings));
            m_Env.IsPlaying = true;
            var reloaded = new PlayPreviewController(m_Env, m_Store);
            Assert.AreEqual(PlayPreviewState.EnteringPlayMode, reloaded.State, "state survives the domain reload");
            reloaded.OnEnteredPlayMode();
            return reloaded;
        }

        [Test]
        public void Start_SuspendsSessionCallsHooksAndEntersPlayMode()
        {
            var states = new List<PlayPreviewState>();
            m_Controller.StateChanged += states.Add;
            Assert.IsTrue(m_Controller.Start(Request()));
            Assert.AreEqual(PlayPreviewState.EnteringPlayMode, m_Controller.State);
            CollectionAssert.AreEqual(new[] { "suspend", "hook.start", "enter" }, m_Env.Log);
            CollectionAssert.AreEqual(new[] { PlayPreviewState.EnteringPlayMode }, states);
            Assert.IsNotNull(m_Store.Load());
        }

        [Test]
        public void Start_IsRejectedWhenBusyOrAlreadyPlaying()
        {
            Assert.IsTrue(m_Controller.Start(Request()));
            Assert.IsFalse(m_Controller.Start(Request()));
            Assert.AreEqual("playPreview.busy", m_Controller.LastError);

            var other = new PlayPreviewController(new FakeEnv { IsPlaying = true }, new MemoryPlayPreviewStateStore());
            Assert.IsFalse(other.Start(Request()));
            Assert.AreEqual(PlayPreviewState.Idle, other.State);
        }

        [Test]
        public void WarmUp_HoldsStartFrameThenPlays()
        {
            var c = StartAndEnter(new PlayPreviewSettings { WarmupFrames = 3, RangeStart = 6 });
            Assert.AreEqual(PlayPreviewState.WarmingUp, c.State);
            var player = m_Env.Players[0];
            c.Tick(0.5f);
            c.Tick(0.5f);
            Assert.AreEqual(PlayPreviewState.WarmingUp, c.State);
            c.Tick(0.5f);
            Assert.AreEqual(PlayPreviewState.Playing, c.State);
            CollectionAssert.AreEqual(new[] { 0.1f, 0.1f, 0.1f }, player.Samples, "warm-up samples the range start");
            c.Tick(0.2f);
            Assert.That(c.CurrentTime, Is.EqualTo(0.3f).Within(1e-5f));
        }

        [Test]
        public void Playing_LoopsOrClampsAtRangeEnd_WithSpeed()
        {
            var c = StartAndEnter(new PlayPreviewSettings { WarmupFrames = 0, RangeStart = 0, RangeEnd = 30, Speed = 2f });
            c.Tick(0f);
            Assert.AreEqual(PlayPreviewState.Playing, c.State);
            c.Tick(0.2f);
            Assert.That(c.CurrentTime, Is.EqualTo(0.4f).Within(1e-5f));
            c.Tick(0.1f);
            Assert.That(c.CurrentTime, Is.EqualTo(0.1f).Within(1e-5f), "0.6 wraps to 0.1 in a 0.5 s range");

            c.Settings.Loop = false;
            c.Tick(1f);
            Assert.That(c.CurrentTime, Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void Scrub_SetsTimeAndPausesAdvance()
        {
            var c = StartAndEnter(new PlayPreviewSettings { WarmupFrames = 5 });
            Assert.IsTrue(c.Scrub(0.75f));
            Assert.AreEqual(PlayPreviewState.Playing, c.State, "scrubbing ends the warm-up");
            Assert.That(c.CurrentTime, Is.EqualTo(0.75f).Within(1e-6f));
            c.Tick(0.1f);
            Assert.That(c.CurrentTime, Is.EqualTo(0.75f).Within(1e-6f));
            c.Scrub(5f);
            Assert.That(c.CurrentTime, Is.EqualTo(1f).Within(1e-6f), "clamped to the range");
            c.EndScrub();
            c.Settings.Loop = false;
            c.Tick(0.1f);
            Assert.That(c.CurrentTime, Is.EqualTo(1f).Within(1e-6f));
            Assert.IsFalse(m_Controller.Scrub(0.1f), "not playing in the original controller");
        }

        [Test]
        public void Stop_ExitsPlayModeThenRestoresOnEditMode()
        {
            var c = StartAndEnter(new PlayPreviewSettings { WarmupFrames = 0 });
            c.Tick(0.1f);
            m_Env.Log.Clear();
            c.Stop();
            Assert.AreEqual(PlayPreviewState.Stopping, c.State);
            Assert.IsTrue(m_Env.Players[0].Disposed);
            CollectionAssert.AreEqual(new[] { "exit" }, m_Env.Log);

            m_Env.IsPlaying = false;
            var reloaded = new PlayPreviewController(m_Env, m_Store);
            Assert.AreEqual(PlayPreviewState.Stopping, reloaded.State);
            reloaded.OnEnteredEditMode();
            Assert.AreEqual(PlayPreviewState.Idle, reloaded.State);
            CollectionAssert.AreEqual(new[] { "exit", "hook.stop", "release", "resume" }, m_Env.Log);
            Assert.IsNull(m_Store.Load());
        }

        [Test]
        public void ManualExitFromPlayMode_IsTreatedAsStop()
        {
            var c = StartAndEnter(new PlayPreviewSettings { WarmupFrames = 0 });
            c.OnExitingPlayMode();
            Assert.AreEqual(PlayPreviewState.Stopping, c.State);
            Assert.IsTrue(m_Env.Players[0].Disposed);
            m_Env.IsPlaying = false;
            c.OnEnteredEditMode();
            Assert.AreEqual(PlayPreviewState.Idle, c.State);
            CollectionAssert.Contains(m_Env.Log, "resume");
            CollectionAssert.Contains(m_Env.Log, "hook.stop");
        }

        [Test]
        public void PlayerCreationFailure_StopsWithError()
        {
            m_Env.FailPlayer = true;
            var c = StartAndEnter(new PlayPreviewSettings());
            Assert.AreEqual(PlayPreviewState.Stopping, c.State);
            Assert.AreEqual("playPreview.noPlayer", c.LastError);
            CollectionAssert.Contains(m_Env.Log, "exit");
            m_Env.IsPlaying = false;
            c.OnEnteredEditMode();
            Assert.AreEqual(PlayPreviewState.Idle, c.State);
            Assert.AreEqual("playPreview.noPlayer", c.LastError);
        }

        [Test]
        public void Stop_BeforePlayModeStarted_FinishesImmediately()
        {
            Assert.IsTrue(m_Controller.Start(Request()));
            m_Controller.Stop();
            Assert.AreEqual(PlayPreviewState.Idle, m_Controller.State);
            CollectionAssert.AreEqual(new[] { "suspend", "hook.start", "enter", "hook.stop", "release", "resume" }, m_Env.Log);
        }

        [Test]
        public void EventsInIdle_AreIgnored()
        {
            m_Controller.OnEnteredPlayMode();
            m_Controller.Tick(0.1f);
            m_Controller.OnExitingPlayMode();
            m_Controller.OnEnteredEditMode();
            m_Controller.Stop();
            Assert.AreEqual(PlayPreviewState.Idle, m_Controller.State);
            CollectionAssert.IsEmpty(m_Env.Log);
        }
    }
}
