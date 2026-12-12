using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>
    /// 上書きバッファの値をストリームに書く汎用のジョブ（ARCHITECTURE.md §6.3。Burst は使わない）。
    /// ツールの種類（FK、IK、スライダー）を知らない。ChannelId からストリームハンドルへの対応は <see cref="OverrideJobBinder"/> が管理し、
    /// 値の変更では NativeArray に書くだけにする（ハンドルの作り直しは上書き対象の集合が変わったときだけ）。
    /// <para>
    /// 配列はすべて確保済み（長さ 0 を含む）であること。未確保の NativeArray はジョブの安全性検査でエラーになる。
    /// </para>
    /// </summary>
    public struct OverrideJob : IAnimationJob
    {
        /// <summary>Transform の上書きのビット: 位置 xyz（0-2）、クォータニオン xyzw（3-6）、Euler xyz（7-9）、スケール xyz（10-12）。</summary>
        public const int PositionShift = 0;
        public const int RotationShift = 3;
        public const int EulerShift = 7;
        public const int ScaleShift = 10;

        /// <summary>HumanTrait の順の Muscle のハンドル（Humanoid でなければ長さ 0）。</summary>
        public NativeArray<MuscleHandle> muscleHandles;
        public NativeArray<float> muscleValues;
        public NativeArray<byte> muscleMask;
        /// <summary>RootT.xyz、RootQ.xyzw の値とマスク（長さ 7）。</summary>
        public NativeArray<float> rootValues;
        public NativeArray<byte> rootMask;
        /// <summary>Transform 以外の float のプロパティ。</summary>
        public NativeArray<PropertyStreamHandle> properties;
        public NativeArray<float> propertyValues;
        /// <summary>Transform の上書き（パスごとに 1 つ）。</summary>
        public NativeArray<TransformStreamHandle> transforms;
        public NativeArray<Vector3> positions;
        public NativeArray<Quaternion> rotations;
        public NativeArray<Vector3> eulers;
        public NativeArray<Vector3> scales;
        public NativeArray<int> transformMasks;

        /// <summary>何もしない。</summary>
        public void ProcessRootMotion(AnimationStream stream)
        {
        }

        /// <summary>上書き値をストリームに書く。</summary>
        public void ProcessAnimation(AnimationStream stream)
        {
            if (stream.isHumanStream && (muscleHandles.Length > 0 || HasAny(rootMask)))
            {
                var human = stream.AsHuman();
                for (int i = 0; i < muscleHandles.Length; i++)
                {
                    if (muscleMask[i] != 0) human.SetMuscle(muscleHandles[i], muscleValues[i]);
                }
                if (rootMask.Length >= 7)
                {
                    if (rootMask[0] != 0 || rootMask[1] != 0 || rootMask[2] != 0)
                    {
                        var p = human.bodyLocalPosition;
                        if (rootMask[0] != 0) p.x = rootValues[0];
                        if (rootMask[1] != 0) p.y = rootValues[1];
                        if (rootMask[2] != 0) p.z = rootValues[2];
                        human.bodyLocalPosition = p;
                    }
                    if (rootMask[3] != 0 || rootMask[4] != 0 || rootMask[5] != 0 || rootMask[6] != 0)
                    {
                        var q = human.bodyLocalRotation;
                        if (rootMask[3] != 0) q.x = rootValues[3];
                        if (rootMask[4] != 0) q.y = rootValues[4];
                        if (rootMask[5] != 0) q.z = rootValues[5];
                        if (rootMask[6] != 0) q.w = rootValues[6];
                        human.bodyLocalRotation = Normalize(q);
                    }
                }
            }

            for (int i = 0; i < properties.Length; i++)
            {
                var h = properties[i];
                if (!h.IsValid(stream)) continue;
                h.SetFloat(stream, propertyValues[i]);
            }

            for (int i = 0; i < transforms.Length; i++)
            {
                var h = transforms[i];
                if (!h.IsValid(stream)) continue;
                int mask = transformMasks[i];
                if ((mask & (7 << PositionShift)) != 0)
                {
                    var p = h.GetLocalPosition(stream);
                    var v = positions[i];
                    if ((mask & (1 << PositionShift)) != 0) p.x = v.x;
                    if ((mask & (2 << PositionShift)) != 0) p.y = v.y;
                    if ((mask & (4 << PositionShift)) != 0) p.z = v.z;
                    h.SetLocalPosition(stream, p);
                }
                if ((mask & (15 << RotationShift)) != 0)
                {
                    var q = h.GetLocalRotation(stream);
                    var v = rotations[i];
                    if ((mask & (1 << RotationShift)) != 0) q.x = v.x;
                    if ((mask & (2 << RotationShift)) != 0) q.y = v.y;
                    if ((mask & (4 << RotationShift)) != 0) q.z = v.z;
                    if ((mask & (8 << RotationShift)) != 0) q.w = v.w;
                    h.SetLocalRotation(stream, Normalize(q));
                }
                else if ((mask & (7 << EulerShift)) != 0)
                {
                    var e = h.GetLocalRotation(stream).eulerAngles;
                    var v = eulers[i];
                    if ((mask & (1 << EulerShift)) != 0) e.x = v.x;
                    if ((mask & (2 << EulerShift)) != 0) e.y = v.y;
                    if ((mask & (4 << EulerShift)) != 0) e.z = v.z;
                    h.SetLocalRotation(stream, Quaternion.Euler(e));
                }
                if ((mask & (7 << ScaleShift)) != 0)
                {
                    var s = h.GetLocalScale(stream);
                    var v = scales[i];
                    if ((mask & (1 << ScaleShift)) != 0) s.x = v.x;
                    if ((mask & (2 << ScaleShift)) != 0) s.y = v.y;
                    if ((mask & (4 << ScaleShift)) != 0) s.z = v.z;
                    h.SetLocalScale(stream, s);
                }
            }
        }

        private static bool HasAny(NativeArray<byte> mask)
        {
            for (int i = 0; i < mask.Length; i++) if (mask[i] != 0) return true;
            return false;
        }

        private static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-8f) return Quaternion.identity;
            return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        /// <summary>配列をすべて破棄する（確保されているものだけ）。</summary>
        public void DisposeArrays()
        {
            if (muscleHandles.IsCreated) muscleHandles.Dispose();
            if (muscleValues.IsCreated) muscleValues.Dispose();
            if (muscleMask.IsCreated) muscleMask.Dispose();
            if (rootValues.IsCreated) rootValues.Dispose();
            if (rootMask.IsCreated) rootMask.Dispose();
            if (properties.IsCreated) properties.Dispose();
            if (propertyValues.IsCreated) propertyValues.Dispose();
            if (transforms.IsCreated) transforms.Dispose();
            if (positions.IsCreated) positions.Dispose();
            if (rotations.IsCreated) rotations.Dispose();
            if (eulers.IsCreated) eulers.Dispose();
            if (scales.IsCreated) scales.Dispose();
            if (transformMasks.IsCreated) transformMasks.Dispose();
        }
    }
}
