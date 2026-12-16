using System;
using Dennokoworks.DenAni.Editor.Core.Lifecycle;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>
    /// EditSession をドメインリロードをまたいで保つ ScriptableObject（HideAndDontSave。ARCHITECTURE.md §4.1、§5）。
    /// ディスクには書かない（ディスクに書く復旧データは RecoveryJournal）。
    /// リロードの後は OnEnable で SessionRuntime を作り直し、LifecycleEventHub が Resume(AssemblyReload) を呼ぶ。
    /// </summary>
    public sealed class SessionHost : ScriptableObject
    {
        [SerializeField] private EditSession m_Session;
        [NonSerialized] private SessionRuntime m_Runtime;
        [NonSerialized] private SessionRuntimeOptions m_Options;

        private static SessionHost s_Instance;

        /// <summary>セッションが始まった、または終わったとき（引数は新しいセッション。終了なら null）。</summary>
        public static event Action<EditSession> CurrentChanged;

        /// <summary>現在のホスト（無ければ null）。</summary>
        public static SessionHost Instance
        {
            get
            {
                if (s_Instance == null)
                {
                    var found = Resources.FindObjectsOfTypeAll<SessionHost>();
                    s_Instance = found.Length > 0 ? found[0] : null;
                }
                return s_Instance;
            }
        }

        /// <summary>現在のセッション（無い、または終了していれば null）。</summary>
        public static EditSession CurrentSession
        {
            get
            {
                var host = Instance;
                if (host == null || host.m_Session == null) return null;
                return host.m_Session.Phase == SessionPhase.Closed ? null : host.m_Session;
            }
        }

        /// <summary>現在のセッションの実行時（無ければ null）。</summary>
        public static SessionRuntime CurrentRuntime
        {
            get
            {
                var host = Instance;
                return host != null && CurrentSession != null ? host.Runtime : null;
            }
        }

        /// <summary>ホストのセッション。</summary>
        public EditSession Session => m_Session;

        /// <summary>実行時（必要なら作り直す）。</summary>
        public SessionRuntime Runtime
        {
            get
            {
                EnsureRuntime();
                return m_Runtime;
            }
        }

        /// <summary>ホストを（無ければ）作る。</summary>
        public static SessionHost GetOrCreate()
        {
            var host = Instance;
            if (host != null) return host;
            host = CreateInstance<SessionHost>();
            host.hideFlags = HideFlags.HideAndDontSave;
            host.name = "DenAni.SessionHost";
            s_Instance = host;
            return host;
        }

        /// <summary>
        /// セッションを置いて実行時を作り、ライフサイクルを開始する（SessionService.Start から呼ぶ）。
        /// 前のセッションは閉じておくこと。
        /// </summary>
        internal SessionRuntime Begin(EditSession session, SessionRuntimeOptions options)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            DisposeRuntime();
            m_Session = session;
            m_Options = options;
            session.EnsureRuntime();
            m_Runtime = new SessionRuntime(session, options);
            m_Runtime.Lifecycle.Closed += OnClosed;
            try
            {
                m_Runtime.Lifecycle.Start();
            }
            catch
            {
                Clear();
                throw;
            }
            RaiseChanged(session);
            return m_Runtime;
        }

        /// <summary>セッションを外す（終了の後）。</summary>
        internal void Clear()
        {
            DisposeRuntime();
            m_Session = null;
            m_Options = null;
        }

        /// <summary>実行時が無ければ作り直す（ドメインリロードの後）。</summary>
        public void EnsureRuntime()
        {
            if (m_Runtime != null || m_Session == null) return;
            if (m_Session.Phase == SessionPhase.Closed || m_Session.Phase == SessionPhase.Idle) return;
            m_Session.EnsureRuntime();
            m_Runtime = new SessionRuntime(m_Session, m_Options);
            m_Runtime.Lifecycle.Closed += OnClosed;
        }

        private void OnClosed(CloseReason reason)
        {
            var closing = m_Session;
            Clear();
            if (closing != null) RaiseChanged(null);
        }

        private void DisposeRuntime()
        {
            if (m_Runtime == null) return;
            m_Runtime.Lifecycle.Closed -= OnClosed;
            m_Runtime.Dispose();
            m_Runtime = null;
        }

        private static void RaiseChanged(EditSession session)
        {
            try { CurrentChanged?.Invoke(session); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void OnEnable()
        {
            if (s_Instance == null) s_Instance = this;
            // Unity は null の [Serializable] のクラスを保てず、リロードの後に空のセッションを作る。開始していないものは捨てる
            // （残すと、対象の無い編集画面になり、実行時が無いので終了もできない）
            if (m_Session != null && m_Session.Phase == SessionPhase.Idle) m_Session = null;
            EnsureRuntime();
        }

        private void OnDisable()
        {
            // ドメインリロードの前: 購読だけをやめる（資源は beforeAssemblyReload の Suspend で破棄済み）
            DisposeRuntime();
        }

        private void OnDestroy()
        {
            if (m_Runtime != null && m_Session != null && m_Session.Phase != SessionPhase.Closed)
            {
                try { m_Runtime.ReleaseAll(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            DisposeRuntime();
            if (s_Instance == this) s_Instance = null;
        }
    }
}
