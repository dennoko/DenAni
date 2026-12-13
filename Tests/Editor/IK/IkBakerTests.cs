using System;
using System.Collections.Generic;
using System.Threading;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.IK
{
    /// <summary>IkBaker（補正ループ）と RangePinBakeAlgorithm（区間ピン留めベイク）のテスト（TestRig の上で）。</summary>
    public class IkBakerTests
    {
        /// <summary>ベイク後の誤差の上限（1 mm）。</summary>
        private const float BakeTolerance = 1e-3f;

        private static IEnumerable<TestCaseData> Variants()
        {
            yield return new TestCaseData(TestAvatarOptions.TPose()).SetName("TPose");
            yield return new TestCaseData(TestAvatarOptions.APose()).SetName("APose");
            yield return new TestCaseData(new TestAvatarOptions { Pose = TestRestPose.APose, AxisStyle = TestBoneAxisStyle.AlongBone }).SetName("AlongBoneAPose");
            yield return new TestCaseData(TestAvatarOptions.NonUniformScale()).SetName("NonUniformScale");
            yield return new TestCaseData(TestAvatarOptions.WithHeight(1.2f)).SetName("Height1_2");
        }

        private static HashSet<int> MusclesOf(params HumanBodyBones[] bones)
        {
            var set = new HashSet<int>();
            foreach (var b in bones) foreach (int m in MuscleMap.GetMusclesOfBone(b)) set.Add(m);
            return set;
        }

        [TestCaseSource(nameof(Variants))]
        public void Bake_HandTargets_ErrorBelowOneMillimeter_AndOnlyArmMusclesChange(TestAvatarOptions options)
        {
            var rig = TestRig.Create(options);
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var solver = new TwoBoneSolver(rig.Rig);
            var rng = new TestRandom(21);
            float k = options.Height / 1.6f;
            var armMuscles = MusclesOf(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            int hand = rig.Bone(HumanBodyBones.LeftHand);
            int shoulder = rig.Bone(HumanBodyBones.LeftUpperArm), elbow = rig.Bone(HumanBodyBones.LeftLowerArm);
            for (int trial = 0; trial < 20; trial++)
            {
                // 体幹や脚も動いている基準の姿勢から
                var basePose = rig.RandomPose(rng, 0.15f);
                var ws = rig.CreateWorkspace(basePose);
                Vector3 target = ws.GetWorldPosition(hand) + rng.InsideUnitSphere() * (0.15f * k);
                // 届く目標にする（腕の長さの 92% 以内）
                Vector3 a = ws.GetWorldPosition(shoulder);
                float reach = 0.92f * (PoseMath.Length(ws.GetWorldPosition(elbow) - a) + PoseMath.Length(ws.GetWorldPosition(hand) - ws.GetWorldPosition(elbow)));
                if (PoseMath.Length(target - a) > reach) target = a + PoseMath.Normalize(target - a) * reach;
                var request = new IkRequest();
                request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
                var result = baker.Bake(basePose, request, solver);

                Assert.IsTrue(result.Converged, $"trial {trial}: error {result.PositionError * 1000f:F3} mm after {result.Passes} passes");
                Assert.Less(result.PositionError, BakeTolerance);
                // 実際に再生される姿勢（Muscle を作業領域に反映したもの）で測り直す
                var check = rig.CreateWorkspace(result.Pose);
                Assert.Less(PoseMath.Length(check.GetWorldPosition(hand) - target), BakeTolerance, $"trial {trial}");

                for (int m = 0; m < MuscleMap.MuscleCount; m++)
                {
                    if (armMuscles.Contains(m)) continue;
                    Assert.AreEqual(basePose.Muscles[m], result.Pose.Muscles[m], $"trial {trial}: {MuscleMap.GetTraitName(m)} must not drift");
                }
                Assert.AreEqual(basePose.BodyPosition, result.Pose.BodyPosition);
                Assert.AreEqual(armMuscles.Count, result.Values.Count);
                foreach (var kv in result.Values) Assert.IsTrue(armMuscles.Contains(kv.Key.Index), kv.Key.ToString());
            }
        }

        /// <summary>
        /// 回転の目標も焼き込める。目標は Muscle で表せる回転にする（手首の Down-Up と In-Out だけを変えた姿勢の手の回転）。
        /// 末端のボーンの軸まわりのねじれは手首の Muscle に無く、Two-Bone は前腕のツイストへ分配しないので、表せない回転は残る（制限）。
        /// </summary>
        [Test]
        public void Bake_WithRotationGoal_ConvergesInRotation()
        {
            var rig = TestRig.Create(TestAvatarOptions.APose());
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var basePose = rig.ZeroPose;
            SetMuscle(basePose, "Right Arm Down-Up", -0.3f);
            SetMuscle(basePose, "Right Forearm Stretch", -0.5f);
            var goalPose = basePose.Clone();
            SetMuscle(goalPose, "Right Hand Down-Up", 0.4f);
            SetMuscle(goalPose, "Right Hand In-Out", -0.3f);
            var goal = rig.CreateWorkspace(goalPose);
            int hand = rig.Bone(HumanBodyBones.RightHand);
            Vector3 target = goal.GetWorldPosition(hand);
            Quaternion rot = goal.GetWorldRotation(hand);
            Assert.Greater(PoseMath.Angle(rot, rig.CreateWorkspace(basePose).GetWorldRotation(hand)) * PoseMath.Rad2Deg, 20f, "the goal differs from the base pose");

            var request = new IkRequest();
            request.Set(IkEffector.RightHand, EffectorGoal.AtPose(target, rot));
            var result = baker.Bake(basePose, request, new TwoBoneSolver(rig.Rig));
            Assert.IsTrue(result.Converged, $"pos {result.PositionError}, rot {result.RotationErrorDegrees}");
            Assert.Less(result.RotationErrorDegrees, baker.RotationToleranceDegrees);
            var check = rig.CreateWorkspace(result.Pose);
            Assert.Less(PoseMath.Angle(check.GetWorldRotation(hand), rot) * PoseMath.Rad2Deg, baker.RotationToleranceDegrees);
            Assert.AreEqual(0.4f, result.Pose.Muscles[Index("Right Hand Down-Up")], 0.01f);
            Assert.AreEqual(-0.3f, result.Pose.Muscles[Index("Right Hand In-Out")], 0.01f);
        }

        private static int Index(string traitName)
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName(traitName, out int i), traitName);
            return i;
        }

        private static void SetMuscle(HumanPoseData pose, string traitName, float value) => pose.Muscles[Index(traitName)] = value;

        [Test]
        public void Bake_ClampedMuscles_ReportsUnconverged()
        {
            var rig = TestRig.Create();
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var basePose = rig.ZeroPose;
            var ws = rig.CreateWorkspace(basePose);
            var chain = rig.Rig.GetLimb(LimbId.LeftArm);
            // 手を背中側の真上へ（Muscle の可動域 ±1 では表せない）
            Vector3 target = ws.GetWorldPosition(chain.UpperIndex) + new Vector3(0.1f, 0.3f, -0.3f);
            var request = new IkRequest();
            request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(target));
            var result = baker.Bake(basePose, request, new TwoBoneSolver(rig.Rig));
            Assert.IsFalse(result.Converged);
            Assert.That(result.Passes, Is.InRange(1, baker.MaxPasses));
            foreach (var kv in result.Values) Assert.That(kv.Value, Is.InRange(-1f, 1f), kv.Key.ToString());

            baker.ClampMuscles = false;
            var unclamped = baker.Bake(basePose, request, new TwoBoneSolver(rig.Rig));
            Assert.Less(unclamped.PositionError, result.PositionError);
        }

        [Test]
        public void Bake_PelvisFollow_WritesRootChannels_AndKeepsFeet()
        {
            var rig = TestRig.Create();
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var basePose = rig.ZeroPose;
            var ws = rig.CreateWorkspace(basePose);
            int lf = rig.Bone(HumanBodyBones.LeftFoot), rf = rig.Bone(HumanBodyBones.RightFoot);
            Vector3 lf0 = ws.GetWorldPosition(lf), rf0 = ws.GetWorldPosition(rf);
            var request = new IkRequest();
            PelvisFollow.PinLimbs(request, ws, rig.Rig);
            // 足首は 2 自由度（Up-Down と Twist）なので、横方向の移動で足の向きを完全には保てない。ここでは位置だけ固定する
            request[IkEffector.LeftFoot].UseRotation = false;
            request[IkEffector.RightFoot].UseRotation = false;
            request.Set(IkEffector.Hips, EffectorGoal.AtPosition(ws.GetWorldPosition(rig.Rig.Hips) + new Vector3(0.03f, -0.12f, 0.05f)));
            var result = baker.Bake(basePose, request, new PelvisFollow(rig.Rig));
            Assert.IsTrue(result.Converged, $"error {result.PositionError}");
            Assert.IsTrue(result.Values.Contains(HumanChannels.RootT(1)));
            Assert.IsTrue(result.Values.Contains(HumanChannels.RootQ(3)));
            Assert.AreEqual(basePose.BodyPosition.y - 0.12f, result.Pose.BodyPosition.y, 1e-3f);
            var check = rig.CreateWorkspace(result.Pose);
            Assert.Less(PoseMath.Length(check.GetWorldPosition(lf) - lf0), BakeTolerance);
            Assert.Less(PoseMath.Length(check.GetWorldPosition(rf) - rf0), BakeTolerance);
        }

        [Test]
        public void Bake_LookAt_Converges()
        {
            var rig = TestRig.Create();
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var basePose = rig.ZeroPose;
            var ws = rig.CreateWorkspace(basePose);
            Vector3 target = ws.GetWorldPosition(rig.Rig.Head) + new Vector3(0.6f, -0.3f, 1.4f);
            var request = new IkRequest { LookAt = LookAtGoal.At(target) };
            var result = baker.Bake(basePose, request, new LookAtSolver(rig.Rig));
            Assert.IsTrue(result.Converged, $"error {result.PositionError}");
            var check = rig.CreateWorkspace(result.Pose);
            Assert.Less(LookAtSolver.MeasureError(check, rig.Rig, target, out _), BakeTolerance);
            var neckAndHead = MusclesOf(HumanBodyBones.Neck, HumanBodyBones.Head);
            foreach (var kv in result.Values) Assert.IsTrue(neckAndHead.Contains(kv.Key.Index));
        }

        [Test]
        public void Bake_ReusesResult_AndRejectsMismatchedRig()
        {
            var rig = TestRig.Create();
            var other = TestRig.Create(TestAvatarOptions.Minimal());
            Assert.Throws<ArgumentException>(() => new IkBaker(rig.Converter, other.Rig));
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var basePose = rig.ZeroPose;
            var request = new IkRequest();
            var ws = rig.CreateWorkspace(basePose);
            request.Set(IkEffector.RightHand, EffectorGoal.AtPosition(ws.GetWorldPosition(rig.Bone(HumanBodyBones.RightHand)) + new Vector3(0f, -0.1f, 0.1f)));
            var reused = new IkBakeResult();
            var r1 = baker.Bake(basePose, request, new TwoBoneSolver(rig.Rig), null, reused);
            Assert.AreSame(reused, r1);
            int count = r1.Values.Count;
            var r2 = baker.Bake(basePose, request, new TwoBoneSolver(rig.Rig), null, reused);
            Assert.AreEqual(count, r2.Values.Count, "values are rewritten, not accumulated");
        }

        // ---------------- RangePinBakeAlgorithm ----------------

        /// <summary>
        /// フレームごとに体の中心が動く（前へ進み、上下する）サンプラー。動きは矢状面（YZ 平面）の中だけにする:
        /// 足首は 2 自由度なので、横方向の動きでは足の向きを Muscle で完全には保てず、回転の誤差が残るため。
        /// </summary>
        private sealed class MovingBodySampler : IPoseSampler
        {
            private readonly HumanPoseData m_Base;
            public int Calls;
            public MovingBodySampler(HumanPoseData basePose) { m_Base = basePose; }

            public void SamplePose(int frame, ref HumanPoseData pose)
            {
                Calls++;
                if (!pose.IsValid) pose = HumanPoseData.Create();
                pose.CopyFrom(m_Base);
                // 体の高さは −0.06〜−0.10（いちばん高いのはフレーム 12 付近）。基準のフレームを最も高いフレームにすれば、
                // 他のフレームでは膝を曲げるだけで足が届く
                pose.BodyPosition += new Vector3(0f, -0.08f - 0.02f * Mathf.Sin(frame * 0.4f), 0.004f * frame);
                // 体幹も少し揺らす（足以外の Muscle は残ることを確かめるため）
                Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Spine Front-Back", out int spine));
                pose.Muscles[spine] = 0.2f * Mathf.Sin(frame * 0.2f);
            }
        }

        private sealed class SyncProgress : IProgress<float>
        {
            public readonly List<float> Values = new List<float>();
            public Action<int> OnReport;
            public void Report(float value)
            {
                Values.Add(value);
                OnReport?.Invoke(Values.Count);
            }
        }

        private sealed class MovingAnchor : IAnchorProvider
        {
            public bool TryGetFrame(int frame, out Vector3 position, out Quaternion rotation)
            {
                position = new Vector3(0.005f * frame, 0f, 0f);
                rotation = PoseMath.AngleAxis(0.01f * frame, new Vector3(0f, 1f, 0f));
                return frame != 3; // フレーム 3 は取れない → ワールドに固定
            }
        }

        private static RangePinBakeSettings FeetSettings(int start, int end, int reference, int step = 1)
        {
            var s = new RangePinBakeSettings { StartFrame = start, EndFrame = end, ReferenceFrame = reference, Step = step };
            s.PinnedEffectors.Add(IkEffector.LeftFoot);
            s.PinnedEffectors.Add(IkEffector.RightFoot);
            return s;
        }

        [Test]
        public void EnumerateFrames_IncludesLastFrame()
        {
            CollectionAssert.AreEqual(new[] { 0, 3, 6, 9, 10 }, RangePinBakeAlgorithm.EnumerateFrames(0, 10, 3));
            CollectionAssert.AreEqual(new[] { 0, 5, 10 }, RangePinBakeAlgorithm.EnumerateFrames(0, 10, 5));
            CollectionAssert.AreEqual(new[] { 5 }, RangePinBakeAlgorithm.EnumerateFrames(5, 5, 2));
            CollectionAssert.AreEqual(new[] { 2, 3, 4 }, RangePinBakeAlgorithm.EnumerateFrames(2, 4, 0));
            Assert.Throws<ArgumentException>(() => RangePinBakeAlgorithm.EnumerateFrames(3, 2, 1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RangeBake_PinsFeetAcrossFrames(bool nonUniform)
        {
            var rig = TestRig.Create(nonUniform ? TestAvatarOptions.NonUniformScale() : TestAvatarOptions.APose());
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var sampler = new MovingBodySampler(rig.ZeroPose);
            var algorithm = new RangePinBakeAlgorithm(baker);
            var progress = new SyncProgress();
            var settings = FeetSettings(0, 12, 12, step: 2);
            var result = algorithm.Run(settings, sampler, progress);

            CollectionAssert.AreEqual(new[] { 0, 2, 4, 6, 8, 10, 12 }, Frames(result));
            Assert.AreEqual(0, result.UnconvergedFrames, $"max error {result.MaxPositionError}");
            Assert.Less(result.MaxPositionError, BakeTolerance);
            Assert.AreEqual(1f, progress.Values[progress.Values.Count - 1], 1e-6f);
            for (int i = 1; i < progress.Values.Count; i++) Assert.Greater(progress.Values[i], progress.Values[i - 1]);

            // 基準のフレームでの足の位置と、各フレームのベイク結果を反映した足の位置を比べる
            var refPose = HumanPoseData.Create();
            sampler.SamplePose(12, ref refPose);
            var refWs = rig.CreateWorkspace(refPose);
            int lf = rig.Bone(HumanBodyBones.LeftFoot), rf = rig.Bone(HumanBodyBones.RightFoot);
            Assert.IsTrue(MuscleMap.TryGetIndexByTraitName("Spine Front-Back", out int spine));
            foreach (var frame in result.Frames)
            {
                var pose = HumanPoseData.Create();
                sampler.SamplePose(frame.Frame, ref pose);
                float spineBefore = pose.Muscles[spine];
                pose.ApplyChannels(frame.Values);
                Assert.AreEqual(spineBefore, pose.Muscles[spine], "non-leg muscles are not baked");
                var ws = rig.CreateWorkspace(pose);
                Assert.Less(PoseMath.Length(ws.GetWorldPosition(lf) - refWs.GetWorldPosition(lf)), BakeTolerance, $"frame {frame.Frame}");
                Assert.Less(PoseMath.Length(ws.GetWorldPosition(rf) - refWs.GetWorldPosition(rf)), BakeTolerance, $"frame {frame.Frame}");
                Assert.Less(PoseMath.Angle(ws.GetWorldRotation(lf), refWs.GetWorldRotation(lf)) * PoseMath.Rad2Deg, 0.5f, $"frame {frame.Frame}");
            }
            CollectionAssert.Contains(result.Channels, ChannelId.Muscle(MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftLowerLeg)[0]));
        }

        [Test]
        public void RangeBake_Cancellation_ThrowsAndReturnsNothing()
        {
            var rig = TestRig.Create();
            var algorithm = new RangePinBakeAlgorithm(new IkBaker(rig.Converter, rig.Rig));
            var sampler = new MovingBodySampler(rig.ZeroPose);
            using (var cts = new CancellationTokenSource())
            {
                var progress = new SyncProgress { OnReport = n => { if (n == 3) cts.Cancel(); } };
                RangePinBakeResult result = null;
                Assert.Throws<OperationCanceledException>(() => result = algorithm.Run(FeetSettings(0, 20, 0), sampler, progress, cts.Token));
                Assert.IsNull(result);
                Assert.AreEqual(3, progress.Values.Count, "stops at the next frame after the cancellation");
            }
        }

        [Test]
        public void RangeBake_PreCancelled_DoesNotSample()
        {
            var rig = TestRig.Create();
            var algorithm = new RangePinBakeAlgorithm(new IkBaker(rig.Converter, rig.Rig));
            var sampler = new MovingBodySampler(rig.ZeroPose);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                Assert.Throws<OperationCanceledException>(() => algorithm.Run(FeetSettings(0, 5, 0), sampler, null, cts.Token));
            }
            Assert.AreEqual(0, sampler.Calls);
        }

        [Test]
        public void RangeBake_RejectsInvalidSettings()
        {
            var rig = TestRig.Create();
            var algorithm = new RangePinBakeAlgorithm(new IkBaker(rig.Converter, rig.Rig));
            var sampler = new MovingBodySampler(rig.ZeroPose);
            Assert.Throws<ArgumentException>(() => algorithm.Run(new RangePinBakeSettings { StartFrame = 0, EndFrame = 3 }, sampler));
            Assert.Throws<ArgumentNullException>(() => algorithm.Run(null, sampler));
            Assert.Throws<ArgumentNullException>(() => algorithm.Run(FeetSettings(0, 3, 0), null));
        }

        [Test]
        public void RangeBake_WithAnchor_FollowsAnchor()
        {
            var rig = TestRig.Create();
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var sampler = new MovingBodySampler(rig.ZeroPose);
            var anchor = new MovingAnchor();
            var settings = FeetSettings(0, 6, 0);
            settings.Anchor = anchor;
            settings.PinRotation = false; // 基準の物体が横へ動くので、足の向きは固定しない（足首は 2 自由度）
            var result = new RangePinBakeAlgorithm(baker).Run(settings, sampler);
            Assert.AreEqual(0, result.UnconvergedFrames, $"max error {result.MaxPositionError}");

            var refPose = HumanPoseData.Create();
            sampler.SamplePose(0, ref refPose);
            var refWs = rig.CreateWorkspace(refPose);
            int lf = rig.Bone(HumanBodyBones.LeftFoot);
            anchor.TryGetFrame(0, out var p0, out var r0);
            var local = IkAnchor.FromWorld(refWs.GetWorldPosition(lf), refWs.GetWorldRotation(lf), p0, r0);
            foreach (var frame in result.Frames)
            {
                var pose = HumanPoseData.Create();
                sampler.SamplePose(frame.Frame, ref pose);
                pose.ApplyChannels(frame.Values);
                var ws = rig.CreateWorkspace(pose);
                Vector3 expected;
                if (anchor.TryGetFrame(frame.Frame, out var fp, out var fr)) local.ToWorld(fp, fr, out expected, out _);
                else expected = refWs.GetWorldPosition(lf); // 取れないフレームはワールドに固定
                Assert.Less(PoseMath.Length(ws.GetWorldPosition(lf) - expected), BakeTolerance, $"frame {frame.Frame}");
            }
        }

        [Test]
        public void RangeBake_ConfigureRequest_AddsGoals()
        {
            var rig = TestRig.Create();
            var baker = new IkBaker(rig.Converter, rig.Rig);
            var sampler = new MovingBodySampler(rig.ZeroPose);
            var settings = FeetSettings(0, 2, 0);
            var seen = new List<int>();
            settings.ConfigureRequest = (frame, ws, request) =>
            {
                seen.Add(frame);
                Assert.IsTrue(request.IsActive(IkEffector.LeftFoot));
                request.Set(IkEffector.LeftHand, EffectorGoal.AtPosition(ws.GetWorldPosition(rig.Bone(HumanBodyBones.LeftHand)) + new Vector3(0f, -0.1f, 0.1f)));
            };
            var result = new RangePinBakeAlgorithm(baker).Run(settings, sampler);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, seen);
            CollectionAssert.Contains(result.Channels, ChannelId.Muscle(MuscleMap.GetMusclesOfBone(HumanBodyBones.LeftLowerArm)[0]));
        }

        private static List<int> Frames(RangePinBakeResult result)
        {
            var list = new List<int>();
            foreach (var f in result.Frames) list.Add(f.Frame);
            return list;
        }
    }
}
