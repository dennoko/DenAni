using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// 左右ミラー（ARCHITECTURE.md §8.4、P1-POSE-12、13）。
    /// <list type="bullet">
    /// <item>(a) 現在フレームのポーズを左右反転: <see cref="ComputeMirroredPose"/> → 仮ポーズかキー（<see cref="ApplyValues"/>）</item>
    /// <item>(b) 片側の部位を反対側へ反転して転写（反転ペースト）: <see cref="ComputeMirrorPaste"/></item>
    /// <item>(c) キー範囲を反転: <see cref="BuildRange"/>（Humanoid のチャンネル。左右のトラックの範囲内のキーを入れ替える）</item>
    /// </list>
    /// Humanoid は <see cref="HumanoidMirror"/>（MuscleMap の相手と符号、RootT.x と RootQ の鏡映）、Generic は <see cref="GenericMirror"/>。
    /// どれも 2 回行うと元に戻る（対合）。
    /// </summary>
    public static class MirrorOperation
    {
        public const string LabelKey = "cmd.mirrorPose";
        public const string PasteLabelKey = "cmd.mirrorPaste";
        public const string RangeLabelKey = "cmd.mirrorRange";

        // ---------------- (a) / (b) ----------------

        /// <summary>
        /// time の Humanoid のチャンネル値（トラックがあるか上書きされているチャンネルと、その左右の相手）。
        /// カーブの無い Muscle は 0。それ以外（Root、IK ゴール）でカーブの無いものは含めない。
        /// sampler を渡すとカーブの評価にそれを使う（作業モードのステップ評価。null なら通常の評価）。
        /// </summary>
        public static ChannelValues SampleHumanoid(IReadOnlyClipDocument document, float time, ChannelOverrideBuffer overrides = null, IChannelSampler sampler = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var set = new HashSet<ChannelId>();
            foreach (var t in document.Tracks)
                if (!t.Passthrough && t.Channel.IsHumanoid && t.Curve.Count > 0) set.Add(t.Channel);
            if (overrides != null)
            {
                var tmp = new HashSet<ChannelId>();
                overrides.CollectChannels(tmp);
                foreach (var ch in tmp) if (ch.IsHumanoid) set.Add(ch);
            }
            foreach (var ch in new List<ChannelId>(set))
                if (HumanoidMirror.TryGetMirror(ch, out var m, out _)) set.Add(m);

            var values = new ChannelValues();
            var sorted = new List<ChannelId>(set);
            sorted.Sort();
            foreach (var ch in sorted)
            {
                if (TryCurrent(document, time, overrides, ch, out float v, sampler)) values.Set(ch, v);
                else if (ch.Kind == ChannelKind.Muscle) values.Set(ch, 0f);
            }
            return values;
        }

        /// <summary>
        /// (a) frame のポーズを左右反転したチャンネル値。generic を渡すと Generic の Transform のチャンネルも反転する。
        /// sampler はカーブの評価器（null なら通常の評価）。
        /// </summary>
        public static ChannelValues ComputeMirroredPose(IReadOnlyClipDocument document, int frame, ChannelOverrideBuffer overrides = null, GenericMirrorContext generic = null,
            IChannelSampler sampler = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            float time = FrameMath.FrameToTime(frame, document.FrameRate);
            var result = HumanoidMirror.Mirror(SampleHumanoid(document, time, overrides, sampler));
            if (generic != null)
            {
                var source = SampleGenericWithPartners(document, time, overrides, generic, sampler);
                if (source.Count > 0) generic.Mirror.MirrorChannels(source, generic.BindWorkspace, source, result);
            }
            return result;
        }

        /// <summary>(b) sourcePart（左腕など）を反対側へ反転したチャンネル値（反対側の部位のチャンネルだけ）。</summary>
        public static ChannelValues ComputeMirrorPaste(IReadOnlyClipDocument document, int frame, HumanPart sourcePart, ChannelOverrideBuffer overrides = null,
            IChannelSampler sampler = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            float time = FrameMath.FrameToTime(frame, document.FrameRate);
            var source = SampleHumanoid(document, time, overrides, sampler);
            // 部位のすべての Muscle を対象にする（カーブが無ければ 0）
            foreach (var m in MuscleMap.GetMusclesOfPart(sourcePart))
            {
                var ch = ChannelId.Muscle(m);
                if (!source.Contains(ch)) source.Set(ch, TryCurrent(document, time, overrides, ch, out float v, sampler) ? v : 0f);
            }
            return HumanoidMirror.MirrorPart(source, sourcePart);
        }

        /// <summary>
        /// 値を現在フレームに適用する。asKeys が false なら仮ポーズ（Pending）、true ならキー（CommitOverridesOperation と同じ規則）。
        /// </summary>
        public static OperationResult ApplyValues(EditSession session, IReadOnlyChannelValues values, bool asKeys, string labelKey = LabelKey)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (values == null || values.Count == 0) return OperationResult.Empty();
            using var record = session.Overrides.Record(labelKey);
            if (!asKeys)
            {
                session.Overrides.SetPending(values);
                var channels = new List<ChannelId>();
                foreach (var kv in values) channels.Add(kv.Key);
                return new OperationResult { Executed = true, CommittedChannels = channels };
            }
            var result = CommitOverridesOperation.Build(session.Document, values, session.Viewport.Time.CurrentFrame);
            if (result.Command is CompositeCommand c)
            {
                var relabeled = new CompositeCommand(labelKey, null, c.Children);
                relabeled.WithHints(c.AfterApply, c.AfterRevert);
                result.Command = relabeled;
            }
            if (OperationRunner.Run(session, result)) session.Overrides.RemovePending(result.CommittedChannels);
            return result;
        }

        /// <summary>(a) セッションの現在フレームを反転する（Humanoid と Generic）。</summary>
        public static OperationResult MirrorCurrentFrame(EditSession session, bool asKeys, GenericMirrorContext generic = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            generic ??= GenericMirrorContext.Create(session.Avatar);
            var values = ComputeMirroredPose(session.Document, session.Viewport.Time.CurrentFrame, session.Overrides, generic, session.CreateSampler());
            return ApplyValues(session, values, asKeys, LabelKey);
        }

        /// <summary>(b) セッションで反転ペーストする。</summary>
        public static OperationResult MirrorPaste(EditSession session, HumanPart sourcePart, bool asKeys)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var values = ComputeMirrorPaste(session.Document, session.Viewport.Time.CurrentFrame, sourcePart, session.Overrides, session.CreateSampler());
            return ApplyValues(session, values, asKeys, PasteLabelKey);
        }

        // ---------------- (c) ----------------

        /// <summary>
        /// (c) [startFrame, endFrame] のキーを左右反転するコマンドを作る（Humanoid のチャンネル）。
        /// 各チャンネルの範囲内のキーを、相手のチャンネルの範囲内のキーを反転したもので置き換える（範囲外のキーはそのまま）。
        /// 相手のトラックが無ければ範囲内のキーは無いものとして扱い、必要ならトラックを追加する。
        /// filter を指定すると、その中のチャンネル（と相手）だけを対象にする。
        /// </summary>
        public static OperationResult BuildRange(IReadOnlyClipDocument document, int startFrame, int endFrame, IEnumerable<ChannelId> filter = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (startFrame < 0 || endFrame < startFrame) return OperationResult.Fail("op.invalidRange");
            var result = new OperationResult();
            float tol = Curve.DefaultTimeTolerance;
            float t0 = FrameMath.FrameToTime(startFrame, document.FrameRate) - tol;
            float t1 = FrameMath.FrameToTime(endFrame, document.FrameRate) + tol;
            HashSet<ChannelId> allowed = filter != null ? new HashSet<ChannelId>(filter) : null;

            var channels = new HashSet<ChannelId>();
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough || !t.Channel.IsHumanoid) continue;
                if (allowed != null && !allowed.Contains(t.Channel)) continue;
                channels.Add(t.Channel);
            }
            foreach (var ch in new List<ChannelId>(channels))
                if (HumanoidMirror.TryGetMirror(ch, out var m, out _)) channels.Add(m);

            // 元の範囲内のキー（反転の入力。すべてを元のドキュメントから読む）
            var inRange = new Dictionary<ChannelId, List<Key>>();
            foreach (var ch in channels)
            {
                var list = new List<Key>();
                if (document.TryGetTrackByChannel(ch, out var track) && !track.Passthrough)
                    foreach (var k in track.Curve.Keys) if (k.Time >= t0 && k.Time <= t1) list.Add(k);
                inRange[ch] = list;
            }

            var sorted = new List<ChannelId>(channels);
            sorted.Sort();
            var composite = new CompositeCommand(RangeLabelKey);
            var setKeys = new SetKeysCommand(RangeLabelKey);
            var committed = new List<ChannelId>();
            foreach (var target in sorted)
            {
                // target の新しい範囲内のキー = 相手（source）の範囲内のキーの反転
                if (!HumanoidMirror.TryGetMirror(target, out var source, out float sign)) continue;
                // TryGetMirror(target) は相手と符号を返す。符号は対称（相手の相手は自分、符号は同じ）
                var mirrored = HumanoidMirror.MirrorKeys(inRange[source], sign);
                bool hasTrack = document.TryGetTrackByChannel(target, out var track);
                if (hasTrack && track.Passthrough) continue;
                if (!hasTrack)
                {
                    if (mirrored.Length == 0) continue;
                    var curve = new Curve(mirrored);
                    curve.UpdateAllTangents(includeFree: false);
                    composite.Add(new AddTrackCommand(target, curve, default, false, RangeLabelKey));
                    committed.Add(target);
                    continue;
                }
                var keys = new List<Key>();
                foreach (var k in track.Curve.Keys) if (k.Time < t0 || k.Time > t1) keys.Add(k);
                if (track.Locked)
                {
                    // ロック中は新しい時刻のキーを作らない（既存の時刻のキーだけを置き換える）
                    bool sameTimes = SameTimes(inRange[target], mirrored);
                    if (!sameTimes)
                    {
                        result.Warn(CommitOverridesOperation.LockedCode, target.ToString());
                        continue;
                    }
                }
                keys.AddRange(mirrored);
                var newCurve = new Curve();
                newCurve.SetKeys(keys);
                newCurve.PreWrapMode = track.Curve.PreWrapMode;
                newCurve.PostWrapMode = track.Curve.PostWrapMode;
                newCurve.UpdateAllTangents(includeFree: false);
                if (newCurve.ContentEquals(track.Curve)) continue;
                setKeys.Add(document, track.Id, newCurve.Keys);
                committed.Add(target);
            }
            if (!setKeys.IsEmpty) composite.Add(setKeys);
            if (composite.IsEmpty) return result;
            result.Command = composite;
            result.CommittedChannels = committed;
            return result;
        }

        /// <summary>(c) セッションでキー範囲を反転する。</summary>
        public static OperationResult MirrorRange(EditSession session, int startFrame, int endFrame, IEnumerable<ChannelId> filter = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var result = BuildRange(session.Document, startFrame, endFrame, filter);
            OperationRunner.Run(session, result);
            return result;
        }

        // ---------------- 内部 ----------------

        private static bool SameTimes(IReadOnlyList<Key> a, IReadOnlyList<Key> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (Math.Abs(a[i].Time - b[i].Time) > Curve.DefaultTimeTolerance) return false;
            return true;
        }

        private static bool TryCurrent(IReadOnlyClipDocument document, float time, ChannelOverrideBuffer overrides, ChannelId channel, out float value,
            IChannelSampler sampler = null)
        {
            if (overrides != null && overrides.TryGetOverride(channel, out value)) return true;
            if (sampler != null) return sampler.TryEvaluate(channel, time, out value);
            if (document.TryGetTrackByChannel(channel, out var track) && !track.Passthrough && track.Curve.Count > 0)
            {
                value = track.Curve.Evaluate(time);
                return true;
            }
            value = 0f;
            return false;
        }

        /// <summary>
        /// Generic の Transform のチャンネル値（トラックか上書きのあるもの）と、その左右の相手のボーンの同じ種類のチャンネル
        /// （カーブが無ければバインドポーズの値）。
        /// </summary>
        private static ChannelValues SampleGenericWithPartners(IReadOnlyClipDocument document, float time, ChannelOverrideBuffer overrides, GenericMirrorContext generic,
            IChannelSampler sampler)
        {
            var topo = generic.Mirror.Topology;
            var channels = new HashSet<ChannelId>();
            foreach (var t in document.Tracks)
                if (!t.Passthrough && t.Curve.Count > 0 && TransformProperty.TryParse(t.Channel, out _, out _, out _)) channels.Add(t.Channel);
            if (overrides != null)
            {
                var tmp = new HashSet<ChannelId>();
                overrides.CollectChannels(tmp);
                foreach (var ch in tmp) if (TransformProperty.TryParse(ch, out _, out _, out _)) channels.Add(ch);
            }

            // ボーンごとの種類（接頭辞）。相手のボーンにも同じ種類の全成分を足す
            var kinds = new Dictionary<int, HashSet<string>>();
            foreach (var ch in channels)
            {
                TransformProperty.TryParse(ch, out _, out _, out string prefix);
                int bone = topo.FindByPath(ch.Binding.Path);
                if (bone <= 0) continue;
                AddKind(kinds, bone, prefix);
                AddKind(kinds, generic.Mirror.GetMirrorBone(bone), prefix);
            }

            var values = new ChannelValues();
            foreach (var kv in kinds)
            {
                int bone = kv.Key;
                string path = topo.GetPath(bone);
                foreach (var prefix in kv.Value)
                {
                    TransformProperty.TryParse(prefix + ".x", out var kind, out _, out _);
                    int n = TransformProperty.ComponentCount(kind);
                    Vector3 bindEuler = PoseMath.QuaternionToEuler(generic.BindWorkspace.GetLocalRotation(bone));
                    for (int c = 0; c < n; c++)
                    {
                        var ch = TransformProperty.Channel(path, prefix, c);
                        if (TryCurrent(document, time, overrides, ch, out float v, sampler)) { values.Set(ch, v); continue; }
                        switch (kind)
                        {
                            case TransformPropertyKind.Position: values.Set(ch, generic.BindWorkspace.GetLocalPosition(bone)[c]); break;
                            case TransformPropertyKind.Quaternion: values.Set(ch, generic.BindWorkspace.GetLocalRotation(bone)[c]); break;
                            case TransformPropertyKind.Scale: values.Set(ch, generic.BindWorkspace.GetLocalScale(bone)[c]); break;
                            case TransformPropertyKind.Euler: values.Set(ch, bindEuler[c]); break;
                        }
                    }
                }
            }
            return values;
        }

        private static void AddKind(Dictionary<int, HashSet<string>> kinds, int bone, string prefix)
        {
            if (bone <= 0) return;
            if (!kinds.TryGetValue(bone, out var set)) kinds[bone] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(prefix);
        }
    }
}
