using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>ボーン（Humanoid のボーンか Generic のパス）の状態（<see cref="BoneStateQuery"/>）。</summary>
    [Flags]
    public enum BoneStatus
    {
        None = 0,
        /// <summary>未登録の変更（仮ポーズ: Pending か Interaction）がある。</summary>
        Pending = 1 << 0,
        /// <summary>今のフレームにキーがある（そのボーンのトラックのどれか）。</summary>
        KeyedAtCurrentFrame = 1 << 1,
        /// <summary>そのボーンのトラックのどれかがロック中（P1-TL-13）。</summary>
        Locked = 1 << 2,
        /// <summary>そのボーンのトラックがある。</summary>
        HasTracks = 1 << 3,
    }

    /// <summary>
    /// ボーンの表示状態の問い合わせ（UI_UX_PLAN.md §4.2。Scene のボーンの色、HUD の「未登録 N」など）。
    /// <list type="bullet">
    /// <item>セッションごとに 1 つ（<see cref="For"/>）。ドキュメントの Revision、今のフレーム、仮ポーズの変更で作り直す（問い合わせたときに遅延して）</item>
    /// <item>Humanoid のボーンは Muscle（Root は Hips）のチャンネルで、Generic のボーンはパスの Transform のチャンネルで判定する</item>
    /// <item>BlendShape などボーンでないチャンネルは <see cref="PendingChannelCount"/> にだけ数える</item>
    /// </list>
    /// </summary>
    public sealed class BoneStateQuery
    {
        private static readonly ConditionalWeakTable<EditSession, BoneStateQuery> s_Table = new ConditionalWeakTable<EditSession, BoneStateQuery>();

        private readonly EditSession m_Session;
        private readonly Dictionary<int, BoneStatus> m_HumanBones = new Dictionary<int, BoneStatus>();
        private readonly Dictionary<string, BoneStatus> m_Paths = new Dictionary<string, BoneStatus>(StringComparer.Ordinal);
        private ChannelOverrideBuffer m_SubscribedOverrides;
        private long m_Revision = -1;
        private int m_Frame = -1;
        private bool m_OverridesDirty = true;
        private int m_PendingChannels;
        private int m_PendingBones;

        private BoneStateQuery(EditSession session)
        {
            m_Session = session;
        }

        /// <summary>セッションの問い合わせ（同じセッションには同じものを返す）。</summary>
        public static BoneStateQuery For(EditSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            return s_Table.GetValue(session, s => new BoneStateQuery(s));
        }

        /// <summary>未登録の変更のチャンネルの数（Pending と Interaction を合わせたもの）。</summary>
        public int PendingChannelCount
        {
            get { Refresh(); return m_PendingChannels; }
        }

        /// <summary>未登録の変更のあるボーン（Humanoid のボーンと Generic のパス）の数。</summary>
        public int PendingBoneCount
        {
            get { Refresh(); return m_PendingBones; }
        }

        /// <summary>Humanoid のボーンの状態。</summary>
        public BoneStatus GetHumanBoneState(HumanBodyBones bone)
        {
            Refresh();
            return m_HumanBones.TryGetValue((int)bone, out var s) ? s : BoneStatus.None;
        }

        /// <summary>
        /// アバターのルートからのパスのボーンの状態。Humanoid のボーンのパスなら、そのボーンの Muscle の状態も合わせる。
        /// </summary>
        public BoneStatus GetPathState(string path)
        {
            Refresh();
            path = path ?? string.Empty;
            var state = m_Paths.TryGetValue(path, out var s) ? s : BoneStatus.None;
            int bone = PoseChannelSets.FindHumanBone(m_Session.Avatar, path);
            if (bone >= 0 && m_HumanBones.TryGetValue(bone, out var h)) state |= h;
            return state;
        }

        /// <summary>Humanoid のボーンに未登録の変更があるか。</summary>
        public bool HasPendingChange(HumanBodyBones bone) => (GetHumanBoneState(bone) & BoneStatus.Pending) != 0;
        /// <summary>パスのボーンに未登録の変更があるか。</summary>
        public bool HasPendingChange(string path) => (GetPathState(path) & BoneStatus.Pending) != 0;
        /// <summary>Humanoid のボーンの今のフレームにキーがあるか。</summary>
        public bool HasKeyAtCurrentFrame(HumanBodyBones bone) => (GetHumanBoneState(bone) & BoneStatus.KeyedAtCurrentFrame) != 0;
        /// <summary>パスのボーンの今のフレームにキーがあるか。</summary>
        public bool HasKeyAtCurrentFrame(string path) => (GetPathState(path) & BoneStatus.KeyedAtCurrentFrame) != 0;

        /// <summary>キャッシュを捨てる（次の問い合わせで作り直す）。</summary>
        public void Invalidate()
        {
            m_Revision = -1;
            m_OverridesDirty = true;
        }

        private void OnOverridesChanged(OverrideChangedEventArgs e) => m_OverridesDirty = true;

        private void Refresh()
        {
            var overrides = m_Session.Overrides;
            if (!ReferenceEquals(overrides, m_SubscribedOverrides))
            {
                if (m_SubscribedOverrides != null) m_SubscribedOverrides.Changed -= OnOverridesChanged;
                m_SubscribedOverrides = overrides;
                if (overrides != null) overrides.Changed += OnOverridesChanged;
                m_OverridesDirty = true;
            }
            var document = m_Session.Document;
            int frame = m_Session.Viewport.Time.CurrentFrame;
            long revision = document != null ? document.Revision : 0;
            if (!m_OverridesDirty && revision == m_Revision && frame == m_Frame) return;
            m_Revision = revision;
            m_Frame = frame;
            m_OverridesDirty = false;
            Rebuild(document, overrides, frame);
        }

        private void Rebuild(IReadOnlyClipDocument document, ChannelOverrideBuffer overrides, int frame)
        {
            m_HumanBones.Clear();
            m_Paths.Clear();
            m_PendingChannels = 0;
            m_PendingBones = 0;

            if (document != null)
            {
                float fps = document.FrameRate;
                foreach (var t in document.Tracks)
                {
                    if (t.Passthrough) continue;
                    var state = BoneStatus.HasTracks;
                    if (t.Locked) state |= BoneStatus.Locked;
                    foreach (var k in t.Curve.Keys)
                    {
                        if (FrameMath.TimeToNearestFrame(k.Time, fps) == frame) { state |= BoneStatus.KeyedAtCurrentFrame; break; }
                    }
                    Mark(t.Channel, state);
                }
            }

            if (overrides != null)
            {
                var channels = new HashSet<ChannelId>();
                overrides.CollectChannels(channels);
                m_PendingChannels = channels.Count;
                foreach (var ch in channels) Mark(ch, BoneStatus.Pending);
            }

            foreach (var s in m_HumanBones.Values) if ((s & BoneStatus.Pending) != 0) m_PendingBones++;
            foreach (var s in m_Paths.Values) if ((s & BoneStatus.Pending) != 0) m_PendingBones++;
        }

        private void Mark(ChannelId channel, BoneStatus state)
        {
            int bone = PoseChannelSets.GetHumanBoneOfChannel(channel);
            if (bone >= 0)
            {
                m_HumanBones[bone] = (m_HumanBones.TryGetValue(bone, out var s) ? s : BoneStatus.None) | state;
                return;
            }
            if (TransformProperty.TryParse(channel, out _, out _, out _))
            {
                string path = channel.Binding.Path ?? string.Empty;
                m_Paths[path] = (m_Paths.TryGetValue(path, out var s) ? s : BoneStatus.None) | state;
            }
        }
    }
}
