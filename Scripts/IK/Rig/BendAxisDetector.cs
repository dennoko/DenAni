using System;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Rig
{
    /// <summary>
    /// 肘・膝の曲げ軸と自然な曲げ方向の検出（ARCHITECTURE.md §10.2、P1-IK-03）。
    /// 全 Muscle を 0 にした姿勢から Stretch の Muscle を ±delta 変化させ、変換器で作業領域に反映したときの末端の変位 d から、
    /// 曲げ軸 n = normalize(下位セグメント × d)、曲げ方向 pole = normalize(上位セグメント × n) を求める
    /// （d は曲げを強めたときの末端の動き）。作業領域の上で完結するので、変換器の実装に依存しない。
    /// </summary>
    public static class BendAxisDetector
    {
        /// <summary>既定の変化量（Muscle 値）。</summary>
        public const float DefaultDelta = 0.1f;

        /// <summary>検出結果。</summary>
        public struct Result
        {
            /// <summary>曲げ軸（ワールド、Muscle 0 の姿勢）。</summary>
            public Vector3 BendNormalWorld;
            /// <summary>曲げ方向（ワールド、Muscle 0 の姿勢）。</summary>
            public Vector3 PoleWorld;
            /// <summary>変位から検出できたか（false は既定値）。</summary>
            public bool Detected;
        }

        /// <summary>
        /// チェーンの曲げ軸を検出し、chain に保存する。zeroPose は全 Muscle が 0 の姿勢、zeroWorkspace はそれを反映済みの作業領域。
        /// scratch は作業用（zeroWorkspace と同じ構造）。avatarForward はアバターの前方向（ワールド。既定値の計算に使う）。
        /// </summary>
        public static Result Detect(IHumanoidPoseConverter converter, in HumanPoseData zeroPose, IPoseWorkspace zeroWorkspace,
            ArrayPoseWorkspace scratch, LimbChain chain, Vector3 avatarForward, float delta = DefaultDelta)
        {
            if (converter == null) throw new ArgumentNullException(nameof(converter));
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            if (!MuscleMap.TryGetIndexByTraitName(Limbs.StretchMuscleName(chain.Limb), out int muscle))
                throw new InvalidOperationException("Stretch muscle not found.");

            Vector3 a = zeroWorkspace.GetWorldPosition(chain.UpperIndex);
            Vector3 b = zeroWorkspace.GetWorldPosition(chain.MidIndex);
            Vector3 c = zeroWorkspace.GetWorldPosition(chain.EndIndex);
            Vector3 upperDir = PoseMath.Normalize(b - a, new Vector3(0f, -1f, 0f));

            var pose = zeroPose.Clone();
            scratch.CopyFrom(zeroWorkspace);
            pose.Muscles[muscle] = zeroPose.Muscles[muscle] + delta;
            converter.MusclesToWorkspace(pose, scratch);
            Vector3 straighter = scratch.GetWorldPosition(chain.EndIndex);
            scratch.CopyFrom(zeroWorkspace);
            pose.Muscles[muscle] = zeroPose.Muscles[muscle] - delta;
            converter.MusclesToWorkspace(pose, scratch);
            Vector3 bent = scratch.GetWorldPosition(chain.EndIndex);

            Vector3 d = bent - straighter;
            Vector3 lower = c - b;
            Vector3 n = PoseMath.Cross(lower, d);
            float scale = PoseMath.Length(lower) * PoseMath.Length(d);
            var result = new Result();
            if (scale > 1e-12f && PoseMath.Length(n) > 1e-3f * scale)
            {
                n = PoseMath.Normalize(n);
                result.Detected = true;
            }
            else
            {
                // 既定値: 肘は後ろ、膝は前に出る
                Vector3 fwd = PoseMath.Normalize(avatarForward, new Vector3(0f, 0f, 1f));
                Vector3 pole0 = Limbs.IsArm(chain.Limb) ? -fwd : fwd;
                pole0 = PoseMath.Normalize(PoseMath.RejectFrom(pole0, upperDir), PoseMath.AnyPerpendicular(upperDir));
                n = PoseMath.Normalize(PoseMath.Cross(pole0, upperDir), PoseMath.AnyPerpendicular(upperDir));
            }
            Vector3 pole = PoseMath.Normalize(PoseMath.Cross(upperDir, n), PoseMath.AnyPerpendicular(upperDir));
            result.BendNormalWorld = n;
            result.PoleWorld = pole;

            Quaternion upperRot = zeroWorkspace.GetWorldRotation(chain.UpperIndex);
            Quaternion midRot = zeroWorkspace.GetWorldRotation(chain.MidIndex);
            Quaternion parentRot = zeroWorkspace.GetWorldRotation(chain.ParentIndex);
            chain.BendNormalUpperLocal = PoseMath.Rotate(PoseMath.Inverse(upperRot), n);
            chain.BendNormalMidLocal = PoseMath.Rotate(PoseMath.Inverse(midRot), n);
            chain.BendNormalParentLocal = PoseMath.Rotate(PoseMath.Inverse(parentRot), n);
            chain.PoleParentLocal = PoseMath.Rotate(PoseMath.Inverse(parentRot), pole);
            chain.BendDetected = result.Detected;
            return result;
        }
    }
}
