using System;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Conversion
{
    /// <summary>
    /// Humanoid の姿勢（HumanPose に相当）。BodyPosition / BodyRotation はクリップの RootT / RootQ と同じ値、
    /// Muscles は Muscle のチャンネル値（HumanTrait のインデックスの順、95 個）。
    /// Muscles は参照型なので、値として複製するときは <see cref="Clone"/> か <see cref="CopyFrom"/> を使う。
    /// </summary>
    [Serializable]
    public struct HumanPoseData
    {
        /// <summary>RootT（体の中心の位置。HumanPose.bodyPosition と同じ単位）。</summary>
        public Vector3 BodyPosition;
        /// <summary>RootQ（体の中心の回転）。</summary>
        public Quaternion BodyRotation;
        /// <summary>Muscle の値（長さ MuscleMap.MuscleCount）。</summary>
        public float[] Muscles;

        /// <summary>Muscle をすべて 0、BodyPosition を 0、BodyRotation を単位回転にした姿勢を作る。</summary>
        public static HumanPoseData Create()
        {
            return new HumanPoseData
            {
                BodyPosition = Vector3.zero,
                BodyRotation = PoseMath.Identity,
                Muscles = new float[MuscleMap.MuscleCount],
            };
        }

        /// <summary>Muscles が正しい長さで確保されているか。</summary>
        public bool IsValid => Muscles != null && Muscles.Length == MuscleMap.MuscleCount;

        /// <summary>Muscles が無ければ確保する。</summary>
        public void EnsureAllocated()
        {
            if (Muscles == null || Muscles.Length != MuscleMap.MuscleCount)
            {
                var m = new float[MuscleMap.MuscleCount];
                if (Muscles != null) Array.Copy(Muscles, m, Math.Min(Muscles.Length, m.Length));
                Muscles = m;
            }
            if (BodyRotation.x == 0f && BodyRotation.y == 0f && BodyRotation.z == 0f && BodyRotation.w == 0f) BodyRotation = PoseMath.Identity;
        }

        /// <summary>深い複製。</summary>
        public HumanPoseData Clone()
        {
            var c = this;
            c.Muscles = Muscles != null ? (float[])Muscles.Clone() : new float[MuscleMap.MuscleCount];
            return c;
        }

        /// <summary>他の姿勢の値を写す（配列は再利用する）。</summary>
        public void CopyFrom(in HumanPoseData other)
        {
            EnsureAllocated();
            BodyPosition = other.BodyPosition;
            BodyRotation = other.BodyRotation;
            if (other.Muscles != null) Array.Copy(other.Muscles, Muscles, Math.Min(other.Muscles.Length, Muscles.Length));
            else Array.Clear(Muscles, 0, Muscles.Length);
        }

        /// <summary>
        /// チャンネル値で上書きする（含まれないチャンネルは今の値のまま）。RootQ は 4 成分のうち含まれるものだけを上書きして正規化する。
        /// </summary>
        public void ApplyChannels(IReadOnlyChannelValues values)
        {
            if (values == null) return;
            EnsureAllocated();
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
            {
                if (values.TryGetValue(ChannelId.Muscle(i), out float v)) Muscles[i] = v;
            }
            Vector3 p = BodyPosition;
            if (values.TryGetValue(HumanChannels.RootT(0), out float tx)) p.x = tx;
            if (values.TryGetValue(HumanChannels.RootT(1), out float ty)) p.y = ty;
            if (values.TryGetValue(HumanChannels.RootT(2), out float tz)) p.z = tz;
            BodyPosition = p;
            Quaternion q = BodyRotation;
            bool anyQ = false;
            if (values.TryGetValue(HumanChannels.RootQ(0), out float qx)) { q.x = qx; anyQ = true; }
            if (values.TryGetValue(HumanChannels.RootQ(1), out float qy)) { q.y = qy; anyQ = true; }
            if (values.TryGetValue(HumanChannels.RootQ(2), out float qz)) { q.z = qz; anyQ = true; }
            if (values.TryGetValue(HumanChannels.RootQ(3), out float qw)) { q.w = qw; anyQ = true; }
            if (anyQ) BodyRotation = PoseMath.Normalize(q);
        }

        /// <summary>チャンネル値として書き出す。</summary>
        public void WriteChannels(ChannelValues destination, bool includeRoot = true, bool includeMuscles = true)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (includeMuscles && Muscles != null)
            {
                for (int i = 0; i < MuscleMap.MuscleCount && i < Muscles.Length; i++) destination.Set(ChannelId.Muscle(i), Muscles[i]);
            }
            if (includeRoot) WriteRootChannels(destination);
        }

        /// <summary>RootT / RootQ のチャンネルを書き出す。</summary>
        public void WriteRootChannels(ChannelValues destination)
        {
            destination.Set(HumanChannels.RootT(0), BodyPosition.x);
            destination.Set(HumanChannels.RootT(1), BodyPosition.y);
            destination.Set(HumanChannels.RootT(2), BodyPosition.z);
            destination.Set(HumanChannels.RootQ(0), BodyRotation.x);
            destination.Set(HumanChannels.RootQ(1), BodyRotation.y);
            destination.Set(HumanChannels.RootQ(2), BodyRotation.z);
            destination.Set(HumanChannels.RootQ(3), BodyRotation.w);
        }

        /// <summary>チャンネル値から作る。含まれないチャンネルは fallback の値を使う。</summary>
        public static HumanPoseData FromChannels(IReadOnlyChannelValues values, in HumanPoseData fallback)
        {
            var pose = fallback.Clone();
            pose.EnsureAllocated();
            pose.ApplyChannels(values);
            return pose;
        }

        /// <summary>UnityEngine.HumanPose に写す（muscles の配列は必要なら確保する）。</summary>
        public void CopyTo(ref HumanPose pose)
        {
            EnsureAllocated();
            if (pose.muscles == null || pose.muscles.Length != Muscles.Length) pose.muscles = new float[Muscles.Length];
            Array.Copy(Muscles, pose.muscles, Muscles.Length);
            pose.bodyPosition = BodyPosition;
            pose.bodyRotation = PoseMath.Normalize(BodyRotation);
        }

        /// <summary>UnityEngine.HumanPose から写す。</summary>
        public void CopyFrom(in HumanPose pose)
        {
            EnsureAllocated();
            if (pose.muscles != null) Array.Copy(pose.muscles, Muscles, Math.Min(pose.muscles.Length, Muscles.Length));
            BodyPosition = pose.bodyPosition;
            BodyRotation = pose.bodyRotation;
        }

        /// <summary>差の最大値（Muscle と BodyPosition の成分、BodyRotation は角度（度））。テストと診断用。</summary>
        public static void MaxDifference(in HumanPoseData a, in HumanPoseData b, out float muscle, out float bodyPosition, out float bodyRotationDegrees)
        {
            muscle = 0f;
            int n = Math.Min(a.Muscles?.Length ?? 0, b.Muscles?.Length ?? 0);
            for (int i = 0; i < n; i++) muscle = Math.Max(muscle, Math.Abs(a.Muscles[i] - b.Muscles[i]));
            bodyPosition = PoseMath.Length(a.BodyPosition - b.BodyPosition);
            bodyRotationDegrees = PoseMath.Angle(a.BodyRotation, b.BodyRotation) * PoseMath.Rad2Deg;
        }
    }
}
