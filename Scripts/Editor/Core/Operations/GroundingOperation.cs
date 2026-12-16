using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.IK.Bake;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Viewport;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>接地する足。</summary>
    public enum GroundFoot
    {
        Left = 0,
        Right = 1,
    }

    /// <summary>
    /// 足の裏のモデル。バインドポーズ（セッション開始時のアバターの姿勢。通常は足の裏がアバターのルートの高さにある）から、
    /// 足首（Foot）とつま先（Toes）のボーンごとに次を求めて、ボーンのローカルの向きで持つ。
    /// <list type="bullet">
    /// <item>接地点: ボーンから真下の地面への点（ボーンの回転に乗せて今の姿勢での足の裏の点を求める）</item>
    /// <item>上向き: 地面の法線（今の姿勢での「足の裏の向き」。地面と平行にするときにこれを地面の法線に合わせる）</item>
    /// </list>
    /// バインドポーズで足首が地面から 5 mm 未満、または身長の 30% より高いときは、高さを身長の 4.5% とみなす（向きはバインドポーズのまま）。
    /// つま先は高さがおかしければ使わない。
    /// </summary>
    public sealed class FootSoleModel
    {
        /// <summary>足首の高さが分からないときの、身長に対する割合。</summary>
        public const float FallbackAnkleRatio = 0.045f;

        private readonly Vector3[] m_Contact = new Vector3[4];
        private readonly Vector3[] m_Up = new Vector3[4];
        private readonly bool[] m_Valid = new bool[4];

        /// <summary>地面の基準点（バインドポーズのアバターのルートの位置）。</summary>
        public Vector3 GroundPoint { get; private set; }
        /// <summary>地面の法線（バインドポーズのアバターのルートの上向き）。</summary>
        public Vector3 GroundNormal { get; private set; } = new Vector3(0f, 1f, 0f);

        /// <summary>トポロジのバインドポーズから作る。height は身長（<see cref="RigDescriptor.Height"/>。足首の高さの代わりの値に使う）。</summary>
        public static FootSoleModel Create(BoneTopology topology, float height)
        {
            if (topology == null) throw new ArgumentNullException(nameof(topology));
            var bind = new ArrayPoseWorkspace(topology);
            var model = new FootSoleModel
            {
                GroundPoint = bind.GetWorldPosition(0),
                GroundNormal = PoseMath.Normalize(PoseMath.Rotate(bind.GetWorldRotation(0), new Vector3(0f, 1f, 0f)), new Vector3(0f, 1f, 0f)),
            };
            float h = height > 0f ? height : 1.6f;
            model.Fill(bind, topology.GetBoneIndex(HumanBodyBones.LeftFoot), 0, h, true);
            model.Fill(bind, topology.GetBoneIndex(HumanBodyBones.RightFoot), 1, h, true);
            model.Fill(bind, topology.GetBoneIndex(HumanBodyBones.LeftToes), 2, h, false);
            model.Fill(bind, topology.GetBoneIndex(HumanBodyBones.RightToes), 3, h, false);
            return model;
        }

        private void Fill(IPoseWorkspace bind, int bone, int slot, float height, bool isFoot)
        {
            if (bone < 0) return;
            var p = bind.GetWorldPosition(bone);
            var inv = PoseMath.Inverse(bind.GetWorldRotation(bone));
            float above = PoseMath.Dot(GroundNormal, p - GroundPoint);
            if (above < 0.005f || above > height * 0.3f)
            {
                if (!isFoot) return;
                above = height * FallbackAnkleRatio;
            }
            m_Contact[slot] = PoseMath.Rotate(inv, GroundNormal * -above);
            m_Up[slot] = PoseMath.Rotate(inv, GroundNormal);
            m_Valid[slot] = true;
        }

        private static int SlotOf(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.LeftFoot: return 0;
                case HumanBodyBones.RightFoot: return 1;
                case HumanBodyBones.LeftToes: return 2;
                case HumanBodyBones.RightToes: return 3;
                default: return -1;
            }
        }

        /// <summary>ボーン（LeftFoot / RightFoot / LeftToes / RightToes）の接地点と上向き（ボーンのローカルの向き）。</summary>
        public bool TryGet(HumanBodyBones bone, out Vector3 contactLocal, out Vector3 upLocal)
        {
            int slot = SlotOf(bone);
            contactLocal = Vector3.zero;
            upLocal = new Vector3(0f, 1f, 0f);
            if (slot < 0 || !m_Valid[slot]) return false;
            contactLocal = m_Contact[slot];
            upLocal = m_Up[slot];
            return true;
        }

        /// <summary>点の地面からの高さ（法線方向。下なら負）。</summary>
        public float HeightOf(Vector3 point) => PoseMath.Dot(GroundNormal, point - GroundPoint);

        /// <summary>今の姿勢でのボーンの足の裏の点（ワールド）。モデルに無いボーンなら false。</summary>
        public bool TryGetContact(IPoseWorkspace ws, BoneTopology topology, HumanBodyBones bone, out Vector3 contact)
        {
            contact = Vector3.zero;
            int index = topology.GetBoneIndex(bone);
            if (index < 0 || !TryGet(bone, out var local, out _)) return false;
            contact = ws.GetWorldPosition(index) + PoseMath.Rotate(ws.GetWorldRotation(index), local);
            return true;
        }

        /// <summary>今の姿勢でのボーンの足の裏の向き（ワールド）。</summary>
        public bool TryGetUp(IPoseWorkspace ws, BoneTopology topology, HumanBodyBones bone, out Vector3 up)
        {
            up = GroundNormal;
            int index = topology.GetBoneIndex(bone);
            if (index < 0 || !TryGet(bone, out _, out var local)) return false;
            up = PoseMath.Rotate(ws.GetWorldRotation(index), local);
            return true;
        }

        /// <summary>
        /// 両足（足首とつま先）の足の裏の点のうち、いちばん低いものの地面からの高さ。どれも無ければ false。
        /// </summary>
        public bool TryGetLowestHeight(IPoseWorkspace ws, BoneTopology topology, out float height)
        {
            height = float.PositiveInfinity;
            bool any = false;
            foreach (var bone in s_SoleBones)
            {
                if (!TryGetContact(ws, topology, bone, out var c)) continue;
                height = Math.Min(height, HeightOf(c));
                any = true;
            }
            if (!any) height = 0f;
            return any;
        }

        private static readonly HumanBodyBones[] s_SoleBones =
        {
            HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        };

        /// <summary>回転 rotation のボーンの上向き upLocal を地面の法線に合わせた回転（向き（ヨー）は最小の回転で保つ）。</summary>
        public Quaternion Level(Quaternion rotation, Vector3 upLocal)
        {
            var up = PoseMath.Rotate(rotation, upLocal);
            return PoseMath.Normalize(PoseMath.Mul(PoseMath.FromTo(up, GroundNormal), rotation));
        }
    }

    /// <summary>
    /// 接地（今のフレームの 1 回の操作。結果はオートキーならキー、OFF なら未登録の変更）。地面はアバターのルートの高さの水平面
    /// （<see cref="FootSoleModel"/>）。
    /// <list type="bullet">
    /// <item><see cref="PlantFoot(EditSession, GroundFoot, bool)"/>: 足首を地面と平行にし、足の裏を地面の高さに置く（脚の IK。TwoBoneSolver）。
    ///   つま先も地面と平行にする。変えるのはその脚とつま先の Muscle だけ</item>
    /// <item><see cref="GroundBody(EditSession, bool)"/>: いちばん低い足の裏が地面の高さになるように、全身を上下に動かす（RootT / RootQ だけ）</item>
    /// </list>
    /// </summary>
    public static class GroundingOperation
    {
        public const string PlantLabelKey = "cmd.plantFoot";
        public const string BodyLabelKey = "cmd.groundBody";
        /// <summary>足が届かなかったとみなすずれ（ワールドの長さ）。</summary>
        public const float ReachTolerance = 0.005f;
        /// <summary>すでに地面の高さとみなす差（ワールドの長さ）。</summary>
        public const float AlreadyGroundedTolerance = 0.001f;

        /// <summary>足首のボーン。</summary>
        public static HumanBodyBones FootBone(GroundFoot foot) => foot == GroundFoot.Left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
        /// <summary>つま先のボーン。</summary>
        public static HumanBodyBones ToesBone(GroundFoot foot) => foot == GroundFoot.Left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes;

        /// <summary>脚のボーン（太もも・すね・足首・つま先）ならその側。</summary>
        public static bool TryGetFootOfBone(int humanBone, out GroundFoot foot)
        {
            foot = GroundFoot.Left;
            switch ((HumanBodyBones)humanBone)
            {
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.LeftLowerLeg:
                case HumanBodyBones.LeftFoot:
                case HumanBodyBones.LeftToes:
                    foot = GroundFoot.Left;
                    return true;
                case HumanBodyBones.RightUpperLeg:
                case HumanBodyBones.RightLowerLeg:
                case HumanBodyBones.RightFoot:
                case HumanBodyBones.RightToes:
                    foot = GroundFoot.Right;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 足を接地した値（その脚とつま先の Muscle）。error には足の裏の点の地面からのずれ（届かなかった量。ワールドの長さ）を入れる。
        /// 足のボーンが無ければ null。
        /// </summary>
        public static ChannelValues ComputePlantFoot(HumanoidPoseContext pose, FootSoleModel sole, in HumanPoseData current, GroundFoot foot, out float error)
        {
            if (pose == null) throw new ArgumentNullException(nameof(pose));
            if (sole == null) throw new ArgumentNullException(nameof(sole));
            if (pose.Rig == null) throw new InvalidOperationException("IK requires a RigDescriptor.");
            error = 0f;
            var topo = pose.Topology;
            var footBone = FootBone(foot);
            int footIndex = topo.GetBoneIndex(footBone);
            if (footIndex < 0 || !sole.TryGet(footBone, out var contactLocal, out var upLocal)) return null;

            var ws = pose.CreateWorkspace(current);
            var p = ws.GetWorldPosition(footIndex);
            var target = sole.Level(ws.GetWorldRotation(footIndex), upLocal);
            var contact = p + PoseMath.Rotate(target, contactLocal);
            var targetPosition = p - sole.GroundNormal * sole.HeightOf(contact);

            var request = new IkRequest { SwivelMode = SwivelMode.KeepCurrent };
            request.Set(foot == GroundFoot.Left ? IkEffector.LeftFoot : IkEffector.RightFoot, EffectorGoal.AtPose(targetPosition, target));
            var baker = new IkBaker(pose.Converter, pose.Rig);
            var result = baker.Bake(current, request, new TwoBoneSolver(pose.Rig), ws);
            var values = new ChannelValues();
            values.SetAll(result.Values);
            RefineFoot(pose, sole, current, foot, values, targetPosition, target);

            // つま先も地面と平行に（つま先の Muscle だけを取る）
            var solved = pose.CreateWorkspace(Apply(current, values));
            var toesBone = ToesBone(foot);
            int toesIndex = topo.GetBoneIndex(toesBone);
            if (toesIndex >= 0 && sole.TryGet(toesBone, out _, out var toesUp))
            {
                solved.SetWorldRotation(toesIndex, sole.Level(solved.GetWorldRotation(toesIndex), toesUp));
                var leveled = pose.Converter.ToMuscles(solved);
                foreach (int m in MuscleMap.GetMusclesOfBone(toesBone))
                    values.Set(ChannelId.Muscle(m), Mathf.Clamp(leveled.Muscles[m], -1f, 1f));
                solved = pose.CreateWorkspace(Apply(current, values));
            }

            if (sole.TryGetContact(solved, topo, footBone, out var after)) error = Math.Abs(sole.HeightOf(after));
            return values;
        }

        private const int RefineIterations = 20;

        /// <summary>
        /// IK の結果では足の裏が水平にならないときに、脚の Muscle を数値的に仕上げる（減衰最小二乗法）。
        /// 足首の Muscle は足の裏の左右の傾きをほとんど表せないので、股関節と膝の回転も使って水平にする。
        /// 足の位置と向きは IK の目標の近くに、Muscle は IK の結果の近くに保つ。届かないときは何もしない。
        /// </summary>
        private static void RefineFoot(HumanoidPoseContext pose, FootSoleModel sole, in HumanPoseData current, GroundFoot foot,
            ChannelValues values, Vector3 targetPosition, Quaternion targetRotation)
        {
            var topo = pose.Topology;
            var footBone = FootBone(foot);
            int footIndex = topo.GetBoneIndex(footBone);
            var upperBone = foot == GroundFoot.Left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
            var lowerBone = foot == GroundFoot.Left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;

            var muscles = new List<int>();
            foreach (var bone in new[] { upperBone, lowerBone, footBone })
                foreach (int m in MuscleMap.GetMusclesOfBone(bone)) muscles.Add(m);

            var work = Apply(current, values);
            var start = new float[muscles.Count];
            for (int i = 0; i < start.Length; i++) start[i] = work.Muscles[muscles[i]];

            var heading = PoseMath.Rotate(targetRotation, Vector3.forward);
            int count = 7 + muscles.Count;

            // 残差: 上向きの差(3)、高さ(1、1 mm を約 1° の重み)、位置のずれ(3、弱)、Muscle の動き(弱)
            double[] Residuals(float[] x, out float tilt, out float miss)
            {
                for (int i = 0; i < x.Length; i++) work.Muscles[muscles[i]] = x[i];
                var ws = pose.CreateWorkspace(work);
                sole.TryGetUp(ws, topo, footBone, out var up);
                sole.TryGetContact(ws, topo, footBone, out var contact);
                var position = ws.GetWorldPosition(footIndex);
                var forward = PoseMath.Rotate(ws.GetWorldRotation(footIndex), Vector3.forward);
                float height = sole.HeightOf(contact);
                tilt = Vector3.Angle(up, sole.GroundNormal);
                miss = Math.Abs(height);

                var r = new double[count];
                for (int c = 0; c < 3; c++) r[c] = up[c] - sole.GroundNormal[c];
                r[3] = height * 17.0;
                var drift = PoseMath.RejectFrom(position - targetPosition, sole.GroundNormal);
                var turn = PoseMath.RejectFrom(forward - heading, sole.GroundNormal);
                for (int c = 0; c < 3; c++) r[4 + c] = drift[c] * 0.5 + turn[c] * 0.15;
                for (int i = 0; i < x.Length; i++) r[7 + i] = (x[i] - start[i]) * 0.005;
                return r;
            }

            static double Cost(double[] r)
            {
                double sum = 0;
                foreach (var v in r) sum += v * v;
                return sum;
            }

            var best = (float[])start.Clone();
            var residual = Residuals(best, out float bestTilt, out float bestMiss);
            if ((bestTilt < 0.5f && bestMiss < 0.002f) || bestMiss > ReachTolerance * 4f) return;

            int n = muscles.Count;
            double damping = 1e-3;
            for (int iteration = 0; iteration < RefineIterations && !(bestTilt < 0.2f && bestMiss < 0.0005f); iteration++)
            {
                const float Step = 0.002f;
                var jacobian = new double[count, n];
                for (int j = 0; j < n; j++)
                {
                    var x = (float[])best.Clone();
                    float h = x[j] + Step <= 1f ? Step : -Step;
                    x[j] += h;
                    var r = Residuals(x, out _, out _);
                    for (int i = 0; i < count; i++) jacobian[i, j] = (r[i] - residual[i]) / h;
                }

                var matrix = new double[n, n + 1];
                for (int a = 0; a < n; a++)
                {
                    for (int b = 0; b < n; b++)
                        for (int i = 0; i < count; i++) matrix[a, b] += jacobian[i, a] * jacobian[i, b];
                    for (int i = 0; i < count; i++) matrix[a, n] -= jacobian[i, a] * residual[i];
                    matrix[a, a] += damping;
                }
                var delta = SolveLinear(matrix, n);

                var next = (float[])best.Clone();
                for (int j = 0; j < n; j++) next[j] = Mathf.Clamp(next[j] + (float)delta[j], -1f, 1f);
                var nextResidual = Residuals(next, out float tilt, out float miss);
                if (Cost(nextResidual) < Cost(residual))
                {
                    best = next;
                    residual = nextResidual;
                    bestTilt = tilt;
                    bestMiss = miss;
                    damping = Math.Max(1e-6, damping * 0.3);
                }
                else damping *= 10;
            }
            for (int i = 0; i < n; i++) values.Set(ChannelId.Muscle(muscles[i]), best[i]);
        }

        /// <summary>拡大係数行列 n×(n+1) の連立一次方程式を解く（部分ピボット選択のガウスの消去法。matrix は書き換える）。</summary>
        private static double[] SolveLinear(double[,] matrix, int n)
        {
            for (int column = 0; column < n; column++)
            {
                int pivot = column;
                for (int row = column + 1; row < n; row++)
                    if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column])) pivot = row;
                if (Math.Abs(matrix[pivot, column]) < 1e-12) continue;
                for (int k = 0; k <= n; k++) (matrix[column, k], matrix[pivot, k]) = (matrix[pivot, k], matrix[column, k]);
                for (int row = 0; row < n; row++)
                {
                    if (row == column) continue;
                    double factor = matrix[row, column] / matrix[column, column];
                    for (int k = column; k <= n; k++) matrix[row, k] -= factor * matrix[column, k];
                }
            }
            var result = new double[n];
            for (int i = 0; i < n; i++) result[i] = Math.Abs(matrix[i, i]) < 1e-12 ? 0 : matrix[i, n] / matrix[i, i];
            return result;
        }

        /// <summary>
        /// 全身の高さを地面に合わせた値（RootT / RootQ）。delta には動かした量（法線方向。上が正）を入れる。
        /// 足の裏の点が無い、またはすでに地面の高さなら空の値。
        /// </summary>
        public static ChannelValues ComputeGroundBody(HumanoidPoseContext pose, FootSoleModel sole, in HumanPoseData current, out float delta)
        {
            if (pose == null) throw new ArgumentNullException(nameof(pose));
            if (sole == null) throw new ArgumentNullException(nameof(sole));
            if (pose.Rig == null) throw new InvalidOperationException("IK requires a RigDescriptor.");
            delta = 0f;
            var values = new ChannelValues();
            var ws = pose.CreateWorkspace(current);
            if (!sole.TryGetLowestHeight(ws, pose.Topology, out float lowest)) return values;
            if (Math.Abs(lowest) < AlreadyGroundedTolerance) return values;
            int hips = pose.Rig.Hips;
            if (hips < 0) return values;
            delta = -lowest;
            var request = new IkRequest();
            request.Set(IkEffector.Hips, EffectorGoal.AtPose(ws.GetWorldPosition(hips) + sole.GroundNormal * delta, ws.GetWorldRotation(hips)));
            var baker = new IkBaker(pose.Converter, pose.Rig);
            var result = baker.Bake(current, request, new PelvisFollow(pose.Rig), ws);
            values.SetAll(result.Values);
            return values;
        }

        /// <summary>姿勢に値（Muscle と RootT / RootQ）を重ねた新しい姿勢。</summary>
        public static HumanPoseData Apply(in HumanPoseData pose, IReadOnlyChannelValues values)
        {
            var result = pose.Clone();
            if (values == null) return result;
            var root = new float[7];
            for (int c = 0; c < 3; c++) root[c] = result.BodyPosition[c];
            for (int c = 0; c < 4; c++) root[3 + c] = result.BodyRotation[c];
            bool rootChanged = false;
            foreach (var kv in values)
            {
                var ch = kv.Key;
                if (ch.Kind == ChannelKind.Muscle && ch.Index >= 0 && ch.Index < result.Muscles.Length) result.Muscles[ch.Index] = kv.Value;
                else if (ch.Kind == ChannelKind.Root && ch.Index >= 0 && ch.Index < 7)
                {
                    root[ch.Index] = kv.Value;
                    rootChanged = true;
                }
            }
            if (rootChanged)
            {
                result.BodyPosition = new Vector3(root[0], root[1], root[2]);
                result.BodyRotation = PoseMath.Normalize(new Quaternion(root[3], root[4], root[5], root[6]));
            }
            return result;
        }

        // ---------------- セッション ----------------

        /// <summary>今のフレームの姿勢（未登録の変更を含む。作業モードの評価）。</summary>
        public static HumanPoseData SampleCurrent(EditSession session, HumanoidPoseContext pose)
        {
            var doc = session.Document;
            return HumanoidPoseSampling.Sample(session.CreateSampler(), FrameMath.FrameToTime(session.Viewport.Time.CurrentFrame, doc.FrameRate),
                pose.RestPose, session.Overrides, OverrideLayers.Pending);
        }

        private static bool TryGetService(EditSession session, out HumanoidPoseService service, out OperationResult error)
        {
            service = HumanoidPoseService.Get(session);
            error = null;
            if (service == null) error = OperationResult.Error("op.notHumanoid");
            else if (service.Rig == null) error = OperationResult.Error("op.ikUnavailable");
            return error == null;
        }

        /// <summary>セッションの足の裏のモデル。</summary>
        public static FootSoleModel CreateSoleModel(HumanoidPoseContext pose) =>
            FootSoleModel.Create(pose.Topology, pose.Rig != null ? pose.Rig.Height : 0f);

        /// <summary>
        /// 足を接地する（asKeys が true ならキー、false なら未登録の変更。<see cref="MirrorOperation.ApplyValues"/> と同じ規則）。
        /// 届かなかったときは警告 "op.ground.unreachable"（値は置く）。
        /// </summary>
        public static OperationResult PlantFoot(EditSession session, GroundFoot foot, bool asKeys)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (!TryGetService(session, out var service, out var error)) return error;
            var pose = service.Context;
            var values = ComputePlantFoot(pose, CreateSoleModel(pose), SampleCurrent(session, pose), foot, out float miss);
            if (values == null) return OperationResult.Error("op.ground.footMissing");
            var result = MirrorOperation.ApplyValues(session, values, asKeys, PlantLabelKey);
            if (miss > ReachTolerance) result.AddWarning("op.ground.unreachable", miss * 100f);
            return result;
        }

        /// <summary>全身の高さを地面に合わせる（asKeys の扱いは <see cref="PlantFoot"/> と同じ）。</summary>
        public static OperationResult GroundBody(EditSession session, bool asKeys) => GroundBody(session, asKeys, out _);

        /// <summary>全身の高さを地面に合わせる。delta には動かした量（ワールドの長さ。上が正）を入れる。</summary>
        public static OperationResult GroundBody(EditSession session, bool asKeys, out float delta)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            delta = 0f;
            if (!TryGetService(session, out var service, out var error)) return error;
            var pose = service.Context;
            var values = ComputeGroundBody(pose, CreateSoleModel(pose), SampleCurrent(session, pose), out delta);
            if (values.Count == 0)
            {
                var none = OperationResult.NoChange();
                none.AddNotice("op.ground.alreadyGrounded");
                return none;
            }
            return MirrorOperation.ApplyValues(session, values, asKeys, BodyLabelKey);
        }
    }
}
