using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Mirror;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// FK（ボーンの回転・移動・スケール）をチャンネル値にする（ARCHITECTURE.md §8.3、P1-POSE-05、06）。
    /// 結果はチャンネル値だけで、ドラッグ中は Interaction 層に書き、確定は <see cref="InteractionCommit"/> で行う。
    /// <list type="bullet">
    /// <item>Humanoid: 作業領域で該当ボーンを回す → WorkspaceToMuscles → <b>そのボーンに属する Muscle だけ</b>を返す（ほかはドリフトさせない）。
    ///   可動域（-1..1）に収まらない成分は捨てる。Hips の回転は RootQ（と回転で動く RootT）、移動は RootT</item>
    /// <item>Generic: そのボーンの Transform のチャンネル。回転は既存の表現（Euler かクォータニオン）を保ち、無ければ Euler で作る。
    ///   Euler は現在の値に最も近い表現を選び、360° 飛ばないようにする</item>
    /// </list>
    /// </summary>
    public static class FkRotateOperation
    {
        public const string LabelKey = "cmd.fkRotate";

        // ---------------- Humanoid ----------------

        /// <summary>
        /// bone のワールド回転を targetWorldRotation にしたときの、そのボーンの Muscle の値（Hips なら RootT / RootQ）。
        /// basePose は今の姿勢（ドキュメントの評価に仮ポーズを重ねたもの）。ボーンが無ければ空。
        /// </summary>
        public static ChannelValues ComputeHumanoidRotation(HumanoidPoseContext context, in HumanPoseData basePose, HumanBodyBones bone, Quaternion targetWorldRotation)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var result = new ChannelValues();
            int index = context.Topology.GetBoneIndex(bone);
            if (index < 0) return result;
            var ws = context.CreateWorkspace(basePose);
            ws.SetWorldRotation(index, PoseMath.Normalize(targetWorldRotation));
            return Extract(context, ws, basePose, bone, rootRotation: true);
        }

        /// <summary>bone をワールドで worldDelta だけ回したときの値（ギズモの差分の回転を渡す）。</summary>
        public static ChannelValues ComputeHumanoidRotationDelta(HumanoidPoseContext context, in HumanPoseData basePose, HumanBodyBones bone, Quaternion worldDelta)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            int index = context.Topology.GetBoneIndex(bone);
            if (index < 0) return new ChannelValues();
            var ws = context.CreateWorkspace(basePose);
            var target = PoseMath.Mul(PoseMath.Normalize(worldDelta), ws.GetWorldRotation(index));
            ws.SetWorldRotation(index, PoseMath.Normalize(target));
            return Extract(context, ws, basePose, bone, rootRotation: true);
        }

        /// <summary>Hips をワールドで worldDelta だけ移動したときの RootT（P1-POSE-05 の移動ギズモ）。</summary>
        public static ChannelValues ComputeHipsTranslation(HumanoidPoseContext context, in HumanPoseData basePose, Vector3 worldDelta)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var result = new ChannelValues();
            int hips = context.Topology.GetBoneIndex(HumanBodyBones.Hips);
            if (hips < 0) return result;
            var ws = context.CreateWorkspace(basePose);
            ws.SetWorldPosition(hips, ws.GetWorldPosition(hips) + worldDelta);
            var pose = basePose.Clone();
            context.Converter.WorkspaceToMuscles(ws, ref pose);
            result.Set(HumanChannels.RootT(0), pose.BodyPosition.x);
            result.Set(HumanChannels.RootT(1), pose.BodyPosition.y);
            result.Set(HumanChannels.RootT(2), pose.BodyPosition.z);
            return result;
        }

        /// <summary>姿勢でのボーンのワールドの位置と回転（ギズモの表示用。Scene の Transform を読めないとき）。</summary>
        public static bool TryGetBoneWorldPose(HumanoidPoseContext context, in HumanPoseData pose, HumanBodyBones bone, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = PoseMath.Identity;
            if (context == null) return false;
            int index = context.Topology.GetBoneIndex(bone);
            if (index < 0) return false;
            var ws = context.CreateWorkspace(pose);
            position = ws.GetWorldPosition(index);
            rotation = ws.GetWorldRotation(index);
            return true;
        }

        private static ChannelValues Extract(HumanoidPoseContext context, IPoseWorkspace ws, in HumanPoseData basePose, HumanBodyBones bone, bool rootRotation)
        {
            var result = new ChannelValues();
            var pose = basePose.Clone();
            context.Converter.WorkspaceToMuscles(ws, ref pose);
            if (bone == HumanBodyBones.Hips)
            {
                // Hips は Muscle を持たない。回転は RootQ、回転で動いた体の中心は RootT に入れる
                pose.WriteRootChannels(result);
                if (!rootRotation) for (int c = 3; c < 7; c++) result.Remove(ChannelId.Root(c));
                return result;
            }
            var muscles = MuscleMap.GetMusclesOfBone(bone);
            for (int k = 0; k < muscles.Count; k++)
            {
                int m = muscles[k];
                float v = pose.Muscles[m];
                if (float.IsNaN(v) || float.IsInfinity(v)) continue;
                result.Set(ChannelId.Muscle(m), Mathf.Clamp(v, -1f, 1f));
            }
            return result;
        }

        // ---------------- Generic ----------------

        /// <summary>
        /// Generic のボーン（path）のローカル回転を localRotation にするチャンネル値。
        /// 既存のクォータニオンのトラックがあればクォータニオン（今の値と同じ半球）、そうでなければ Euler（既存の接頭辞、無ければ localEulerAnglesRaw）。
        /// Euler は今の値（overrides → ドキュメント → reference）に最も近い表現にする。
        /// </summary>
        public static ChannelValues ComputeGenericRotation(IReadOnlyClipDocument document, float time, ChannelOverrideBuffer overrides, string path,
            Quaternion localRotation, Vector3? referenceEuler = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            path = path ?? string.Empty;
            var result = new ChannelValues();
            var q = PoseMath.Normalize(localRotation);
            FindRotationRepresentation(document, path, out bool hasQuaternion, out string eulerPrefix);
            if (hasQuaternion)
            {
                var current = new Quaternion(0f, 0f, 0f, 1f);
                bool any = false;
                for (int c = 0; c < 4; c++)
                {
                    if (TryCurrent(document, time, overrides, TransformProperty.Channel(path, TransformProperty.QuaternionPrefix, c), out float v))
                    {
                        current[c] = v;
                        any = true;
                    }
                }
                if (any) q = PoseMath.SameHemisphere(q, current);
                for (int c = 0; c < 4; c++) result.Set(TransformProperty.Channel(path, TransformProperty.QuaternionPrefix, c), q[c]);
                return result;
            }

            string prefix = eulerPrefix ?? TransformProperty.EulerRawPrefix;
            Vector3 reference = referenceEuler ?? PoseMath.QuaternionToEuler(q);
            for (int c = 0; c < 3; c++)
            {
                if (TryCurrent(document, time, overrides, TransformProperty.Channel(path, prefix, c), out float v)) reference[c] = v;
            }
            var e = PoseMath.QuaternionToEuler(q, reference);
            for (int c = 0; c < 3; c++) result.Set(TransformProperty.Channel(path, prefix, c), e[c]);
            return result;
        }

        /// <summary>Generic のボーンのローカル位置のチャンネル値。</summary>
        public static ChannelValues ComputeGenericPosition(string path, Vector3 localPosition)
        {
            var result = new ChannelValues();
            for (int c = 0; c < 3; c++) result.Set(TransformProperty.Channel(path ?? string.Empty, TransformProperty.PositionPrefix, c), localPosition[c]);
            return result;
        }

        /// <summary>Generic のボーンのローカルスケールのチャンネル値。</summary>
        public static ChannelValues ComputeGenericScale(string path, Vector3 localScale)
        {
            var result = new ChannelValues();
            for (int c = 0; c < 3; c++) result.Set(TransformProperty.Channel(path ?? string.Empty, TransformProperty.ScalePrefix, c), localScale[c]);
            return result;
        }

        /// <summary>path の回転のトラックの表現（クォータニオンのトラックがあるか、Euler の接頭辞）。</summary>
        public static void FindRotationRepresentation(IReadOnlyClipDocument document, string path, out bool hasQuaternion, out string eulerPrefix)
        {
            hasQuaternion = false;
            eulerPrefix = null;
            foreach (var t in document.Tracks)
            {
                if (t.Passthrough || t.Channel.Kind != ChannelKind.Binding) continue;
                if (!string.Equals(t.Channel.Binding.Path, path, StringComparison.Ordinal)) continue;
                if (!TransformProperty.TryParse(t.Channel, out var kind, out _, out string prefix)) continue;
                if (kind == TransformPropertyKind.Quaternion) hasQuaternion = true;
                else if (kind == TransformPropertyKind.Euler && eulerPrefix == null) eulerPrefix = prefix;
            }
        }

        private static bool TryCurrent(IReadOnlyClipDocument document, float time, ChannelOverrideBuffer overrides, ChannelId channel, out float value)
        {
            if (overrides != null && overrides.TryGetOverride(channel, out value)) return true;
            if (document.TryGetTrackByChannel(channel, out var track) && track.Curve.Count > 0)
            {
                value = track.Curve.Evaluate(time);
                return true;
            }
            value = 0f;
            return false;
        }
    }
}
