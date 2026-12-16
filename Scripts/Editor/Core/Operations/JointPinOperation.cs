using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// 関節のピン止め（Docs/Impl/PIN_DESIGN.md）。手動の調整が作った値（proposed）に対して、ピンした関節が目標に留まるように
    /// 手足と腰の値を足す。動かしている関節そのもののピン（manipulated）は守らず、確定のときに新しい位置へ移す（<see cref="Follow(IHumanoidPoseConverter, RigDescriptor, in HumanPoseData, IReadOnlyChannelValues, PinState, ICollection{PinJoint})"/>）。
    /// </summary>
    public static class JointPinOperation
    {
        /// <summary>ピンが守れているとみなす位置の誤差（作業領域の長さ）。</summary>
        public const float PositionTolerance = 0.001f;
        /// <summary>ピンが守れているとみなす回転の誤差（度）。</summary>
        public const float RotationToleranceDegrees = 0.5f;

        private static readonly ConditionalWeakTable<IHumanoidPoseConverter, Dictionary<RigDescriptor, IkBaker>> s_Bakers =
            new ConditionalWeakTable<IHumanoidPoseConverter, Dictionary<RigDescriptor, IkBaker>>();

        public static readonly PinJoint[] AllJoints = (PinJoint[])Enum.GetValues(typeof(PinJoint));

        public static HumanBodyBones BoneOf(PinJoint joint) => IkRequest.BoneOf((IkEffector)(int)joint);

        /// <summary>ボーンがピン止めできる関節なら返す（肘 = 前腕の根元、膝 = すねの根元）。</summary>
        public static bool TryGetJoint(HumanBodyBones bone, out PinJoint joint)
        {
            foreach (var j in AllJoints)
            {
                if (BoneOf(j) != bone) continue;
                joint = j;
                return true;
            }
            joint = default;
            return false;
        }

        /// <summary>位置だけでなく回転も固定する関節か（肘・膝は位置だけ）。</summary>
        public static bool PinsRotation(PinJoint joint) => (int)joint <= (int)PinJoint.Hips;

        /// <summary>ボーンを直接回すと、そのボーンのピン自体が動くか（手首・足首・腰。肘・膝の位置は前腕を回しても変わらない）。</summary>
        public static bool TryGetManipulated(HumanBodyBones bone, out PinJoint joint) => TryGetJoint(bone, out joint) && PinsRotation(joint);

        /// <summary>値を変えることが、そのまま関節の操作になるピンの関節（手首・足首の Muscle と、腰の Root）。</summary>
        public static HashSet<PinJoint> ManipulatedBy(IEnumerable<ChannelId> channels)
        {
            var result = new HashSet<PinJoint>();
            foreach (var channel in channels)
            {
                if (channel.Kind == ChannelKind.Root) result.Add(PinJoint.Hips);
                else if (channel.Kind == ChannelKind.Muscle)
                {
                    for (int j = 0; j <= (int)PinJoint.RightFoot; j++)
                    {
                        var muscles = MuscleMap.GetMusclesOfBone(BoneOf((PinJoint)j));
                        for (int k = 0; k < muscles.Count; k++)
                            if (muscles[k] == channel.Index) result.Add((PinJoint)j);
                    }
                }
            }
            return result;
        }

        /// <summary>姿勢での関節の今の位置と回転をピンにする。ボーンが無ければ false。</summary>
        public static bool TryCapture(IHumanoidPoseConverter converter, RigDescriptor rig, in HumanPoseData pose, PinJoint joint, out JointPin pin)
        {
            var ws = converter.CreateWorkspace();
            converter.MusclesToWorkspace(pose, ws);
            return TryCapture(rig, ws, joint, out pin);
        }

        private static bool TryCapture(RigDescriptor rig, IPoseWorkspace ws, PinJoint joint, out JointPin pin)
        {
            int bone = IkRequest.BoneIndexOf(rig, (IkEffector)(int)joint);
            pin = bone >= 0
                ? new JointPin { Joint = joint, Position = ws.GetWorldPosition(bone), Rotation = ws.GetWorldRotation(bone) }
                : default;
            return bone >= 0;
        }

        /// <summary>
        /// proposed を basePose に重ねた姿勢でピンがずれるなら、戻すための値を足して返す。ピンが守れていれば proposed のまま。
        /// </summary>
        public static ChannelValues Apply(IHumanoidPoseConverter converter, RigDescriptor rig, in HumanPoseData basePose,
            IReadOnlyChannelValues proposed, PinState pins, ICollection<PinJoint> manipulated = null)
        {
            var result = new ChannelValues(proposed);
            if (rig == null || pins == null || pins.Count == 0) return result;
            var posed = Overlay(basePose, proposed);
            var ws = converter.CreateWorkspace();
            converter.MusclesToWorkspace(posed, ws);

            var request = new IkRequest { MidJointsAreTargets = true };
            bool violated = false;
            foreach (var pin in pins.All)
            {
                if (manipulated != null && manipulated.Contains(pin.Joint)) continue;
                int bone = IkRequest.BoneIndexOf(rig, (IkEffector)(int)pin.Joint);
                if (bone < 0) continue;
                bool rotation = PinsRotation(pin.Joint);
                request.Set((IkEffector)(int)pin.Joint, rotation
                    ? EffectorGoal.AtPose(pin.Position, pin.Rotation, 1f)
                    : EffectorGoal.AtPosition(pin.Position));
                violated |= Vector3.Distance(ws.GetWorldPosition(bone), pin.Position) > PositionTolerance ||
                    (rotation && PoseMath.Angle(ws.GetWorldRotation(bone), pin.Rotation) * PoseMath.Rad2Deg > RotationToleranceDegrees);
            }
            if (!violated) return result;
            HoldManipulated(rig, ws, request, manipulated);

            var baker = s_Bakers.GetValue(converter, _ => new Dictionary<RigDescriptor, IkBaker>());
            if (!baker.TryGetValue(rig, out var b)) baker[rig] = b = new IkBaker(converter, rig);
            var baked = b.Bake(posed, request, new PinSolver(rig), ws);

            var baseline = new ChannelValues();
            foreach (var kv in baked.Values) baseline.Set(kv.Key, ValueOf(posed, kv.Key));
            foreach (var kv in baked.Values)
                if (result.Contains(kv.Key) || Mathf.Abs(kv.Value - baseline[kv.Key]) > 1e-4f) result.Set(kv.Key, kv.Value);
            return result;
        }

        // ピンと同じ手足の関節を動かしているときは、ピンを戻しても動かした関節が目標に残るようにする
        private static void HoldManipulated(RigDescriptor rig, IPoseWorkspace ws, IkRequest request, ICollection<PinJoint> manipulated)
        {
            if (manipulated == null) return;
            foreach (var joint in manipulated)
            {
                if (joint == PinJoint.Hips) continue;
                var effector = (IkEffector)(int)joint;
                var limb = (LimbId)(PinsRotation(joint) ? (int)joint : (int)joint - (int)PinJoint.LeftElbow);
                if (!request.IsActive(IkRequest.EndEffectorOf(limb)) && !request.IsActive(IkRequest.PoleEffectorOf(limb))) continue;
                int bone = IkRequest.BoneIndexOf(rig, effector);
                if (bone < 0) continue;
                request.Set(effector, PinsRotation(joint)
                    ? EffectorGoal.AtPose(ws.GetWorldPosition(bone), ws.GetWorldRotation(bone), 1f)
                    : EffectorGoal.AtPosition(ws.GetWorldPosition(bone)));
            }
        }

        /// <summary>動かした関節のピンを、確定する姿勢（basePose + values）の位置へ移す。</summary>
        public static void Follow(IHumanoidPoseConverter converter, RigDescriptor rig, in HumanPoseData basePose,
            IReadOnlyChannelValues values, PinState pins, ICollection<PinJoint> manipulated)
        {
            if (rig == null || pins == null || manipulated == null) return;
            ArrayPoseWorkspace ws = null;
            foreach (var joint in manipulated)
            {
                if (!pins.IsPinned(joint)) continue;
                if (ws == null)
                {
                    ws = converter.CreateWorkspace();
                    converter.MusclesToWorkspace(Overlay(basePose, values), ws);
                }
                if (TryCapture(rig, ws, joint, out var pin)) pins.Set(pin);
            }
        }

        /// <summary>セッションの今の姿勢（仮ポーズまで）。ドラッグの基準にする。</summary>
        public static HumanPoseData SampleBase(EditSession session, HumanoidPoseContext context) =>
            HumanoidPoseSampling.Sample(session.CreateSampler(), session.Viewport.Time.GetCurrentTime(session.Document.FrameRate),
                context.RestPose, session.Overrides, OverrideLayers.Pending);

        private static HumanPoseData Overlay(in HumanPoseData basePose, IReadOnlyChannelValues values)
        {
            var pose = basePose.Clone();
            foreach (var kv in values)
            {
                if (kv.Key.Kind == ChannelKind.Muscle) pose.Muscles[kv.Key.Index] = kv.Value;
                else if (kv.Key.Kind == ChannelKind.Root)
                {
                    int c = kv.Key.Index;
                    if (c < 3)
                    {
                        var p = pose.BodyPosition;
                        p[c] = kv.Value;
                        pose.BodyPosition = p;
                    }
                    else
                    {
                        var q = pose.BodyRotation;
                        q[c - 3] = kv.Value;
                        pose.BodyRotation = q;
                    }
                }
            }
            return pose;
        }

        private static float ValueOf(in HumanPoseData pose, ChannelId channel)
        {
            if (channel.Kind == ChannelKind.Muscle) return pose.Muscles[channel.Index];
            int c = channel.Index;
            return c < 3 ? pose.BodyPosition[c] : pose.BodyRotation[c - 3];
        }
    }
}
