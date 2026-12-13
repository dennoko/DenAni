using System;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.PlayPreview
{
    /// <summary>
    /// Play Mode プレビューの状態遷移（P2-PLAY-01〜03）。エディタへの依存は <see cref="IPlayPreviewEnvironment"/> に分けてあるので、
    /// Play Mode に入らずにテストできる。状態は <see cref="IPlayPreviewStateStore"/> に保存し、ドメインリロードの後に作り直した
    /// コントローラーが続きから動く。
    /// <code>
    /// Idle --Start--> EnteringPlayMode --OnEnteredPlayMode--> WarmingUp --(WarmupFrames 回の Tick)--> Playing
    /// (EnteringPlayMode / WarmingUp / Playing) --Stop または OnExitingPlayMode--> Stopping --OnEnteredEditMode--> Idle
    /// </code>
    /// 前処理の拡張（IPlayPreviewHook.OnPlayPreviewStart）は Play Mode に入る直前（Edit Mode）に、後処理（OnPlayPreviewStop）は
    /// Edit Mode に戻った後に呼ぶ（エミュレーターの抑止などを Play Mode の Awake より前に行うため）。
    /// </summary>
    public sealed class PlayPreviewController
    {
        private readonly IPlayPreviewEnvironment m_Env;
        private readonly IPlayPreviewStateStore m_Store;
        private PlayPreviewPersistedState m_State;
        private IPlayPreviewPlayer m_Player;
        private int m_WarmupRemaining;

        public PlayPreviewController(IPlayPreviewEnvironment environment, IPlayPreviewStateStore store)
        {
            m_Env = environment ?? throw new ArgumentNullException(nameof(environment));
            m_Store = store ?? throw new ArgumentNullException(nameof(store));
            m_State = m_Store.Load() ?? new PlayPreviewPersistedState();
            if (m_State.State == PlayPreviewState.WarmingUp) m_WarmupRemaining = Math.Max(0, m_State.Settings.WarmupFrames);
        }

        public PlayPreviewState State => m_State.State;
        public PlayPreviewSettings Settings => m_State.Settings;
        public PlayPreviewRequest Request => m_State.Request;
        /// <summary>再生中の時刻（秒）。</summary>
        public float CurrentTime => m_State.CurrentTime;
        public bool IsScrubbing { get; private set; }
        public int WarmupRemaining => m_WarmupRemaining;
        /// <summary>最後のエラーの L10n キー（無ければ空）。</summary>
        public string LastError => m_State.LastError ?? string.Empty;
        public bool IsActive => m_State.State != PlayPreviewState.Idle;

        /// <summary>状態が変わったとき。</summary>
        public event Action<PlayPreviewState> StateChanged;

        public float RangeStartSeconds => Clamp(m_State.Settings.RangeStart / Fps, 0f, Length);
        public float RangeEndSeconds
        {
            get
            {
                float end = m_State.Settings.RangeEnd < 0 ? Length : m_State.Settings.RangeEnd / Fps;
                return Clamp(end, RangeStartSeconds, Length);
            }
        }

        private float Fps => m_State.Request.FrameRate > 0f ? m_State.Request.FrameRate : 60f;
        private float Length => Math.Max(0f, m_State.Request.LengthSeconds);

        /// <summary>
        /// 始める（Idle で、Play Mode でないときだけ）。セッションを中断し、前処理の拡張を呼んで、Play Mode に入る。
        /// </summary>
        public bool Start(PlayPreviewRequest request, PlayPreviewSettings settings = null)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (m_State.State != PlayPreviewState.Idle)
            {
                m_State.LastError = "playPreview.busy";
                return false;
            }
            if (m_Env.IsPlaying)
            {
                m_State.LastError = "playPreview.alreadyPlaying";
                return false;
            }
            m_State = new PlayPreviewPersistedState
            {
                State = PlayPreviewState.EnteringPlayMode,
                Settings = settings?.Clone() ?? new PlayPreviewSettings(),
                Request = request,
            };
            m_State.CurrentTime = RangeStartSeconds;
            IsScrubbing = false;
            Persist();
            m_Env.SuspendSession();
            InvokeHooks(true);
            RaiseChanged();
            m_Env.EnterPlayMode();
            return true;
        }

        /// <summary>Play Mode に入った（PlayModeStateChange.EnteredPlayMode）。</summary>
        public void OnEnteredPlayMode()
        {
            if (m_State.State != PlayPreviewState.EnteringPlayMode) return;
            m_Player = SafeCreatePlayer();
            if (m_Player == null)
            {
                m_State.LastError = "playPreview.noPlayer";
                Stop();
                return;
            }
            m_State.State = PlayPreviewState.WarmingUp;
            m_State.CurrentTime = RangeStartSeconds;
            m_WarmupRemaining = Math.Max(0, m_State.Settings.WarmupFrames);
            Persist();
            RaiseChanged();
        }

        /// <summary>毎フレームの処理（Play Mode 中に EditorApplication.update から呼ぶ）。deltaSeconds は前の呼び出しからの実時間。</summary>
        public void Tick(float deltaSeconds)
        {
            var s = m_State.State;
            if (s != PlayPreviewState.WarmingUp && s != PlayPreviewState.Playing) return;
            if (m_Player == null)
            {
                // Play Mode 中のスクリプトの再コンパイルなどで失われたら作り直す
                m_Player = SafeCreatePlayer();
                if (m_Player == null) return;
            }
            if (s == PlayPreviewState.WarmingUp)
            {
                m_State.CurrentTime = RangeStartSeconds;
                m_Player.Sample(m_State.CurrentTime);
                m_WarmupRemaining--;
                if (m_WarmupRemaining <= 0)
                {
                    m_State.State = PlayPreviewState.Playing;
                    Persist();
                    RaiseChanged();
                }
                return;
            }
            if (!IsScrubbing && !(deltaSeconds <= 0f) && !float.IsNaN(deltaSeconds))
                m_State.CurrentTime = Advance(m_State.CurrentTime, deltaSeconds * m_State.Settings.Speed);
            m_Player.Sample(m_State.CurrentTime);
        }

        /// <summary>時刻を進める（範囲の終わりでループするか止まる）。</summary>
        public float Advance(float time, float delta)
        {
            float start = RangeStartSeconds, end = RangeEndSeconds;
            float t = time + delta;
            float span = end - start;
            if (span <= 0f) return start;
            if (t < start) t = start;
            if (t <= end) return t;
            if (!m_State.Settings.Loop) return end;
            return start + Mod(t - start, span);
        }

        private static float Mod(float a, float b)
        {
            float r = a % b;
            return r < 0f ? r + b : r;
        }

        /// <summary>スクラブ（再生中・ウォームアップ中に時刻を直接指定する。EndScrub まで自動では進めない）。</summary>
        public bool Scrub(float time)
        {
            var s = m_State.State;
            if (s != PlayPreviewState.WarmingUp && s != PlayPreviewState.Playing) return false;
            IsScrubbing = true;
            m_State.CurrentTime = Clamp(time, RangeStartSeconds, RangeEndSeconds);
            if (s == PlayPreviewState.WarmingUp)
            {
                m_WarmupRemaining = 0;
                m_State.State = PlayPreviewState.Playing;
                Persist();
                RaiseChanged();
            }
            m_Player?.Sample(m_State.CurrentTime);
            return true;
        }

        /// <summary>スクラブを終え、そこから再生を続ける。</summary>
        public void EndScrub() => IsScrubbing = false;

        /// <summary>止める。Play Mode 中なら Play Mode を出る（後処理は Edit Mode に戻ってから）。</summary>
        public void Stop()
        {
            var s = m_State.State;
            if (s == PlayPreviewState.Idle || s == PlayPreviewState.Stopping) return;
            BeginStopping();
            if (m_Env.IsPlaying) m_Env.ExitPlayMode();
            else FinishStop();
        }

        /// <summary>Play Mode を出るところ（ユーザーが Play ボタンで止めた場合も、止めたものとして扱う）。</summary>
        public void OnExitingPlayMode()
        {
            var s = m_State.State;
            if (s == PlayPreviewState.Idle || s == PlayPreviewState.Stopping) return;
            BeginStopping();
        }

        /// <summary>Edit Mode に戻った（PlayModeStateChange.EnteredEditMode）。後処理の拡張を呼び、セッションを再開する。</summary>
        public void OnEnteredEditMode()
        {
            if (m_State.State == PlayPreviewState.Idle) return;
            if (m_State.State != PlayPreviewState.Stopping) BeginStopping();
            FinishStop();
        }

        private void BeginStopping()
        {
            DisposePlayer();
            IsScrubbing = false;
            m_State.State = PlayPreviewState.Stopping;
            Persist();
            RaiseChanged();
        }

        private void FinishStop()
        {
            DisposePlayer();
            InvokeHooks(false);
            try { m_Env.ReleaseRequest(m_State.Request); }
            catch (Exception e) { Debug.LogException(e); }
            m_Env.ResumeSession();
            var error = m_State.LastError;
            m_State = new PlayPreviewPersistedState { LastError = error };
            m_Store.Clear();
            RaiseChanged();
        }

        private IPlayPreviewPlayer SafeCreatePlayer()
        {
            try { return m_Env.CreatePlayer(m_State.Request); }
            catch (Exception e)
            {
                Debug.LogException(e);
                return null;
            }
        }

        private void DisposePlayer()
        {
            if (m_Player == null) return;
            try { m_Player.Dispose(); }
            catch (Exception e) { Debug.LogException(e); }
            m_Player = null;
        }

        private void InvokeHooks(bool start)
        {
            var hooks = m_Env.Hooks;
            if (hooks == null || hooks.Count == 0) return;
            var root = m_Env.ResolveAvatarRoot(m_State.Request);
            foreach (var h in hooks)
            {
                try
                {
                    if (start) h.OnPlayPreviewStart(root);
                    else h.OnPlayPreviewStop(root);
                }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        private void Persist() => m_Store.Save(m_State);

        private void RaiseChanged() => StateChanged?.Invoke(m_State.State);

        private static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    }
}
