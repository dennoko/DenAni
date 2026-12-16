using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// ポーズツールの右クリックのメニューと Ctrl+C / Ctrl+V の処理（UI_UX_PLAN.md §4.1、§5）。UI から切り離してテストできるようにした。
    /// <list type="bullet">
    /// <item>リセット: Humanoid のボーンはそのボーンの Muscle を休止姿勢の値（無ければ 0）、Hips は RootT / RootQ を休止姿勢に。
    ///   Generic のボーンは Transform のチャンネルを開始時の値に。どれも仮ポーズ（Pending）として置く</item>
    /// <item>反対側へ反転コピー: <see cref="MirrorOperation.MirrorPaste"/>（左右のある部位だけ）</item>
    /// <item>部位を選択: そのボーンの部位（<see cref="MuscleMap.GetPartOfBone"/>）のボーンをまとめて選ぶ</item>
    /// <item>キーの削除: 今のフレーム（最も近いフレームに丸めて一致）のそのボーンのキーを消す（ロック中・Passthrough のトラックは除く）</item>
    /// <item>コピー: 選んだボーンの部位のチャンネル（今の値。仮ポーズを含む）をクリップボードへ。貼り付けは <see cref="PastePoseOperation.Paste"/></item>
    /// </list>
    /// </summary>
    public static class PoseToolActions
    {
        // ---------------- ボーンのチャンネル ----------------

        /// <summary>
        /// ボーンのチャンネル。Humanoid のボーン（humanBone ≥ 0）はその Muscle（Hips は RootT / RootQ）。
        /// Generic はそのパスの Transform のトラックと、そのパスの Transform の仮ポーズ（overrides があれば）。
        /// </summary>
        public static List<ChannelId> ChannelsOfBone(IReadOnlyClipDocument document, int humanBone, string path, ChannelOverrideBuffer overrides = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new List<ChannelId>();
            if (humanBone >= 0 && humanBone < (int)HumanBodyBones.LastBone)
            {
                PoseChannelSets.AddHumanBoneChannels((HumanBodyBones)humanBone, result);
                return result;
            }
            PoseChannelSets.AddTransformChannelsOfPath(document, path, result);
            if (overrides != null)
            {
                var set = new HashSet<ChannelId>();
                overrides.CollectChannels(set);
                foreach (var ch in set)
                    if (IsTransformOf(ch, path) && !result.Contains(ch)) result.Add(ch);
            }
            result.Sort();
            return result;
        }

        private static bool IsTransformOf(ChannelId ch, string path) =>
            ch.Kind == ChannelKind.Binding && ch.Binding.IsTransform && string.Equals(ch.Binding.Path ?? string.Empty, path ?? string.Empty, StringComparison.Ordinal);

        // ---------------- リセット ----------------

        /// <summary>
        /// Humanoid のボーンのリセットの値: そのボーンの Muscle を休止姿勢の値（休止姿勢が無ければ 0）。Hips は RootT / RootQ を休止姿勢に
        /// （休止姿勢が無ければ RootT は変えず、RootQ を単位回転にする）。
        /// </summary>
        public static ChannelValues ComputeHumanBoneReset(HumanBodyBones bone, HumanPoseData? restPose)
        {
            var values = new ChannelValues();
            bool hasRest = restPose.HasValue && restPose.Value.IsValid;
            if (bone == HumanBodyBones.Hips)
            {
                if (hasRest)
                {
                    var rest = restPose.Value;
                    for (int c = 0; c < 3; c++) values.Set(ChannelId.Root(c), rest.BodyPosition[c]);
                    for (int c = 0; c < 4; c++) values.Set(ChannelId.Root(3 + c), rest.BodyRotation[c]);
                }
                else
                {
                    var q = Quaternion.identity;
                    for (int c = 0; c < 4; c++) values.Set(ChannelId.Root(3 + c), q[c]);
                }
                return values;
            }
            foreach (int m in MuscleMap.GetMusclesOfBone(bone))
            {
                float v = hasRest && m < restPose.Value.Muscles.Length ? restPose.Value.Muscles[m] : 0f;
                values.Set(ChannelId.Muscle(m), v);
            }
            return values;
        }

        /// <summary>Generic のボーンのリセットの値: そのパスの Transform のチャンネルを開始時の値（スナップショットにあるものだけ）。</summary>
        public static ChannelValues ComputeGenericBoneReset(IReadOnlyClipDocument document, string path, InitialValueSnapshot initialValues,
            ChannelOverrideBuffer overrides = null)
        {
            var values = new ChannelValues();
            if (initialValues == null) return values;
            foreach (var ch in ChannelsOfBone(document, -1, path, overrides))
            {
                if (initialValues.TryGetValue(ch.Binding, out float v)) values.Set(ch, v);
            }
            return values;
        }

        /// <summary>セッションでボーンをリセットする（仮ポーズにする）。置いたチャンネルの数を返す。</summary>
        public static int ResetBone(EditSession session, int humanBone, string path)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            ChannelValues values;
            if (humanBone >= 0 && humanBone < (int)HumanBodyBones.LastBone)
            {
                var service = HumanoidPoseService.Get(session);
                values = ComputeHumanBoneReset((HumanBodyBones)humanBone, service != null ? service.Context.RestPose : (HumanPoseData?)null);
            }
            else
            {
                values = ComputeGenericBoneReset(session.Document, path, session.Avatar != null ? session.Avatar.InitialValues : null, session.Overrides);
            }
            if (values.Count == 0) return 0;
            using var record = session.Overrides.Record();
            session.Overrides.SetPending(values);
            return values.Count;
        }

        // ---------------- 部位 ----------------

        /// <summary>Humanoid のボーンの部位（Humanoid のボーンでなければ false）。</summary>
        public static bool TryGetPart(int humanBone, out HumanPart part)
        {
            part = HumanPart.Body;
            if (humanBone < 0 || humanBone >= (int)HumanBodyBones.LastBone) return false;
            try
            {
                part = MuscleMap.GetPartOfBone((HumanBodyBones)humanBone);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        /// <summary>反転コピーの元と先の部位（左右のある部位のボーンだけ true）。</summary>
        public static bool TryGetMirrorParts(int humanBone, out HumanPart source, out HumanPart target)
        {
            target = HumanPart.Body;
            if (!TryGetPart(humanBone, out source)) return false;
            target = MuscleMap.GetMirrorPart(source);
            return target != source;
        }

        /// <summary>反対側へ反転コピーする（<see cref="MirrorOperation.MirrorPaste"/>。asKeys が false なら仮ポーズ）。</summary>
        public static OperationResult MirrorToOtherSide(EditSession session, HumanPart source, bool asKeys)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            return MirrorOperation.MirrorPaste(session, source, asKeys);
        }

        /// <summary>bones のうち、部位 part に属する Humanoid のボーンの添字（bones の順）。</summary>
        public static List<int> GetPartBoneIndices(IReadOnlyList<SceneBone> bones, HumanPart part)
        {
            var result = new List<int>();
            if (bones == null) return result;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b != null && TryGetPart(b.HumanBone, out var p) && p == part) result.Add(i);
            }
            return result;
        }

        /// <summary>
        /// 部位のボーンをまとめて選ぶ（ボーンとトラックの選択。<see cref="SceneBones.SelectMany"/>）。activeHumanBone を選択の中心にする。
        /// 部位のボーンが無ければ false。
        /// </summary>
        public static bool SelectPart(EditSession session, IReadOnlyList<SceneBone> bones, HumanPart part, int activeHumanBone = SelectionState.NoHumanBone)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var indices = GetPartBoneIndices(bones, part);
            if (indices.Count == 0) return false;
            var list = new List<SceneBone>();
            foreach (int i in indices) list.Add(bones[i]);
            bool activeInPart = false;
            foreach (var b in list) if (b.HumanBone == activeHumanBone) activeInPart = true;
            SceneBones.SelectMany(session, list, activeInPart ? activeHumanBone : list[0].HumanBone);
            return true;
        }

        // ---------------- キーの削除 ----------------

        /// <summary>
        /// channels のトラックの、frame（キーの時刻を最も近いフレームに丸めて一致）のキー。ロック中と Passthrough のトラックは除く。
        /// </summary>
        public static List<KeyRef> CollectKeysAtFrame(IReadOnlyClipDocument document, IEnumerable<ChannelId> channels, int frame)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var result = new List<KeyRef>();
            if (channels == null) return result;
            float fps = document.FrameRate;
            foreach (var ch in channels)
            {
                if (!document.TryGetTrackByChannel(ch, out var track) || track.Locked || track.Passthrough) continue;
                foreach (var k in track.Curve.Keys)
                {
                    if (FrameMath.TimeToNearestFrame(k.Time, fps) == frame) result.Add(new KeyRef(track.Id, k.Time));
                }
            }
            return result;
        }

        /// <summary>今のフレームのボーンのキーを消すコマンドを作る（<see cref="KeyOperations.Delete"/>。消すものが無ければコマンドなし）。</summary>
        public static OperationResult BuildDeleteKeysAtFrame(IReadOnlyClipDocument document, IEnumerable<ChannelId> channels, int frame)
        {
            var keys = CollectKeysAtFrame(document, channels, frame);
            if (keys.Count == 0) return OperationResult.NoChange();
            return KeyOperations.Delete(document, keys);
        }

        // ---------------- コピーとペースト ----------------

        /// <summary>ボーンを選んでいるか（Ctrl+C / Ctrl+V を横取りする条件）。</summary>
        public static bool HasBoneSelection(EditSession session)
        {
            if (session == null) return false;
            var sel = session.Viewport.Selection;
            return sel.BonePaths.Count > 0 || sel.ActiveHumanBone >= 0;
        }

        /// <summary>
        /// コピーするチャンネル: 選んだ Humanoid のボーンの部位の全 Muscle（Hips を選んでいれば RootT / RootQ も）と、
        /// 選んだ Generic のボーンの Transform のチャンネル。
        /// </summary>
        public static List<ChannelId> CollectCopyChannels(EditSession session)
        {
            var result = new List<ChannelId>();
            if (session == null) return result;
            var parts = new HashSet<HumanPart>();
            bool hips = false;
            foreach (var bone in PoseChannelSets.GetSelectedHumanBones(session))
            {
                if (bone == HumanBodyBones.Hips) hips = true;
                if (TryGetPart((int)bone, out var part)) parts.Add(part);
            }
            var set = new HashSet<ChannelId>();
            foreach (var part in parts)
                foreach (int m in MuscleMap.GetMusclesOfPart(part)) set.Add(ChannelId.Muscle(m));
            if (hips) PoseChannelSets.AddHumanBoneChannels(HumanBodyBones.Hips, set);
            foreach (var path in session.Viewport.Selection.BonePaths)
            {
                if (PoseChannelSets.FindHumanBone(session.Avatar, path) >= 0) continue;
                foreach (var ch in ChannelsOfBone(session.Document, -1, path, session.Overrides)) set.Add(ch);
            }
            result.AddRange(set);
            result.Sort();
            return result;
        }

        /// <summary>
        /// チャンネルの今の値（仮ポーズ → 作業モードの評価 → 既定値。<see cref="KeyPoseOperation.TryResolve"/>）。値の決まらないものは除く。
        /// </summary>
        public static ChannelValues ComputeCurrentValues(EditSession session, IEnumerable<ChannelId> channels)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var values = new ChannelValues();
            if (channels == null) return values;
            var service = HumanoidPoseService.Get(session);
            HumanPoseData? rest = service != null ? service.Context.RestPose : (HumanPoseData?)null;
            var sampler = session.CreateSampler();
            var effective = session.Overrides.GetEffectiveOverrides();
            float time = session.Viewport.Time.GetCurrentTime(session.Document.FrameRate);
            foreach (var ch in channels)
                if (KeyPoseOperation.TryResolve(ch, session.Document, sampler, effective, time, rest, out float v)) values.Set(ch, v);
            return values;
        }

        /// <summary>選んだボーンの部位のポーズをクリップボード（<see cref="PoseClipboard"/>）へコピーする。コピーしたチャンネルの数（0 ならクリップボードは変えない）。</summary>
        public static int CopyPose(EditSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var values = ComputeCurrentValues(session, CollectCopyChannels(session));
            if (values.Count == 0) return 0;
            PoseClipboard.Set(values);
            return values.Count;
        }

        /// <summary>クリップボードのポーズを今のフレームに貼る（asKeys が false なら仮ポーズ。<see cref="PastePoseOperation.Paste"/>）。</summary>
        public static OperationResult PastePose(EditSession session, bool asKeys)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            return PastePoseOperation.Paste(session, asKeys);
        }
    }
}
