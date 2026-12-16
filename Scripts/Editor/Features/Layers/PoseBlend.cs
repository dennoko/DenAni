using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.ClipIO;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>
    /// ポーズブレンド（P2-LAY-07）。現在のポーズと別のポーズ（別のフレーム、別のクリップのフレーム、コピーしたポーズ）を、
    /// 部位マスク付きでウェイトを指定して混ぜる。結果は仮ポーズ（Pending）に入れ、キーにするのは CommitOverridesOperation。
    /// スカラーは線形補間、クォータニオンのグループ（RootQ など）は slerp。
    /// </summary>
    public static class PoseBlend
    {
        /// <summary>
        /// current と other を混ぜた値を返す（current に無く other にあるチャンネルは、Humanoid なら既定値から混ぜ、
        /// それ以外は混ぜない）。mask が含まないチャンネルは current のまま。
        /// </summary>
        public static ChannelValues Blend(IReadOnlyChannelValues current, IReadOnlyChannelValues other, float weight, LayerMaskData mask = null)
        {
            var result = current != null ? new ChannelValues(current) : new ChannelValues();
            if (other == null) return result;
            float w = float.IsNaN(weight) ? 0f : Math.Max(0f, Math.Min(1f, weight));
            mask = mask ?? LayerMaskData.All;
            var done = new HashSet<TrackGroupId>();
            var members = new List<ChannelId>(4);
            foreach (var kv in other)
            {
                var ch = kv.Key;
                if (!mask.Includes(ch)) continue;
                if (TrackGroupRules.TryClassify(ch, out var gid, out var kind, out _) && TrackGroupRules.IsQuaternionKind(kind))
                {
                    if (!done.Add(gid)) continue;
                    members.Clear();
                    TrackGroupRules.TryGetSiblings(ch, members);
                    bool haveCurrent = false;
                    foreach (var m in members) if (current != null && current.TryGetValue(m, out _)) haveCurrent = true;
                    if (!haveCurrent && !ch.IsHumanoid) continue;
                    var a = ReadQuaternion(current, members);
                    var b = ReadQuaternion(other, members);
                    var q = PoseMath.Slerp(a, b, w);
                    for (int i = 0; i < 4; i++) result.Set(members[i], Component(q, i));
                    continue;
                }
                float baseValue;
                if (current != null && current.TryGetValue(ch, out var cv)) baseValue = cv;
                else if (ch.IsHumanoid) baseValue = LayerBlender.DefaultValue(ch);
                else continue;
                result.Set(ch, baseValue + (kv.Value - baseValue) * w);
            }
            return result;
        }

        /// <summary>セッションの現在フレームのポーズ（プレビューのコンパイル結果 + 上書きバッファ）。</summary>
        public static ChannelValues SampleCurrent(EditSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            var compiled = session.Compiler.Compile(CompileMode.Preview);
            return PoseSampling.WithOverrides(PoseSampling.Sample(compiled, time, null, session.Viewport.IsStepEvaluation), session.Overrides);
        }

        /// <summary>セッションの別のフレームのポーズ（プレビューのコンパイル結果。上書きは含まない）。</summary>
        public static ChannelValues SampleFrame(EditSession session, int frame)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var compiled = session.Compiler.Compile(CompileMode.Preview);
            return PoseSampling.Sample(compiled, FrameMath.FrameToTime(frame, session.Document.FrameRate));
        }

        /// <summary>別のクリップの時刻 time のポーズ（クリップを読み込んでトラックを評価する）。</summary>
        public static ChannelValues SampleClip(AnimationClip clip, float time, GameObject avatarRoot = null)
        {
            if (clip == null) return new ChannelValues();
            var read = ClipReader.Read(clip, avatarRoot);
            return PoseSampling.Sample(read.Document, time);
        }

        /// <summary>
        /// 現在のポーズと other を混ぜて Pending に入れる。mask と weight は UI の指定。書き込んだチャンネルの数を返す。
        /// </summary>
        public static int ApplyToPending(EditSession session, IReadOnlyChannelValues other, float weight, LayerMaskData mask = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            using var record = session.Overrides.Record();
            var current = SampleCurrent(session);
            var blended = Blend(current, other, weight, mask);
            var changed = new ChannelValues();
            foreach (var kv in blended)
            {
                if (current.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value)) continue;
                changed.Set(kv.Key, kv.Value);
            }
            if (changed.Count > 0) session.Overrides.SetPending(changed);
            return changed.Count;
        }

        private static Quaternion ReadQuaternion(IReadOnlyChannelValues values, List<ChannelId> members)
        {
            float x = 0f, y = 0f, z = 0f, w = 1f;
            if (values != null)
            {
                if (values.TryGetValue(members[0], out var vx)) x = vx;
                if (values.TryGetValue(members[1], out var vy)) y = vy;
                if (values.TryGetValue(members[2], out var vz)) z = vz;
                if (values.TryGetValue(members[3], out var vw)) w = vw;
            }
            var q = new Quaternion(x, y, z, w);
            return x == 0f && y == 0f && z == 0f && w == 0f ? PoseMath.Identity : PoseMath.Normalize(q);
        }

        private static float Component(Quaternion q, int i) => i == 0 ? q.x : i == 1 ? q.y : i == 2 ? q.z : q.w;
    }
}
