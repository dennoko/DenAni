using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;

namespace Dennokoworks.DenAni.Editor.Core.Preview
{
    /// <summary>
    /// ChannelId → ストリームハンドルの対応表を管理し、<see cref="OverrideJob"/> の配列を用意する。
    /// 上書き対象のチャンネル集合が変わったときだけ <see cref="Bind"/> で作り直し（戻り値 true）、
    /// 値の変更は <see cref="WriteValues"/> で配列に書くだけにする。
    /// <para>
    /// Bind で作り直した後は、呼び出し側が AnimationScriptPlayable.SetJobData(Job) で新しいジョブを渡してから
    /// <see cref="ReleaseRetired"/> で古い配列を破棄すること（グラフが古い配列を参照している間に破棄しないため）。
    /// </para>
    /// IK ゴールのチャンネルはプレビューでは使わない（Foot IK を解かないため）ので無視する。
    /// </summary>
    public sealed class OverrideJobBinder : IDisposable
    {
        private readonly Animator m_Animator;
        private readonly int[] m_MuscleHandleIndexOfTrait;
        private readonly HashSet<ChannelId> m_Bound = new HashSet<ChannelId>();
        private readonly List<ChannelId> m_Unsupported = new List<ChannelId>();
        private readonly Dictionary<ChannelId, int> m_PropertySlot = new Dictionary<ChannelId, int>();
        private readonly Dictionary<ChannelId, (int slot, int bit, int kind)> m_TransformSlot = new Dictionary<ChannelId, (int, int, int)>();
        private OverrideJob m_Job;
        private readonly List<OverrideJob> m_Retired = new List<OverrideJob>();
        private bool m_HasJob;
        private bool m_Disposed;

        private const int KindPosition = 0, KindRotation = 1, KindEuler = 2, KindScale = 3;

        public OverrideJobBinder(Animator animator)
        {
            m_Animator = animator ? animator : throw new ArgumentNullException(nameof(animator));
            IsHumanoid = animator.avatar != null && animator.avatar.isHuman;
            if (IsHumanoid)
            {
                var handles = new MuscleHandle[MuscleHandle.muscleHandleCount];
                MuscleHandle.GetMuscleHandles(handles);
                m_MuscleHandles = handles;
                m_MuscleHandleIndexOfTrait = new int[HumanoidChannelNaming.MuscleCount];
                for (int i = 0; i < m_MuscleHandleIndexOfTrait.Length; i++) m_MuscleHandleIndexOfTrait[i] = -1;
                for (int h = 0; h < handles.Length; h++)
                {
                    if (HumanoidChannelNaming.TryGetMuscleIndexByTraitName(handles[h].name, out int trait) && m_MuscleHandleIndexOfTrait[trait] < 0)
                        m_MuscleHandleIndexOfTrait[trait] = h;
                }
                // 名前で対応付けられなかったものは同じ並び順とみなす
                for (int i = 0; i < m_MuscleHandleIndexOfTrait.Length; i++)
                    if (m_MuscleHandleIndexOfTrait[i] < 0 && i < handles.Length) m_MuscleHandleIndexOfTrait[i] = i;
            }
            AllocateEmpty();
        }

        private readonly MuscleHandle[] m_MuscleHandles;

        /// <summary>アバターが Humanoid か（Muscle と Root の上書きができるか）。</summary>
        public bool IsHumanoid { get; }
        /// <summary>現在のジョブ（SetJobData に渡す）。</summary>
        public OverrideJob Job => m_Job;
        /// <summary>対応表にあるチャンネル（上書きできないものを含む）。</summary>
        public IReadOnlyCollection<ChannelId> BoundChannels => m_Bound;
        /// <summary>上書きできなかったチャンネル（対象が無い、Humanoid でない、型を解決できない）。</summary>
        public IReadOnlyList<ChannelId> UnsupportedChannels => m_Unsupported;

        /// <summary>channels と対応表が同じか。</summary>
        public bool Matches(IEnumerable<ChannelId> channels)
        {
            int n = 0;
            foreach (var ch in channels)
            {
                if (!m_Bound.Contains(ch)) return false;
                n++;
            }
            return n == m_Bound.Count;
        }

        /// <summary>
        /// 上書き対象のチャンネル集合を設定する。集合が変わってハンドルを作り直したら true（SetJobData が必要）。
        /// </summary>
        public bool Bind(IEnumerable<ChannelId> channels)
        {
            ThrowIfDisposed();
            var list = channels != null ? new List<ChannelId>(channels) : new List<ChannelId>();
            if (m_HasJob && Matches(list)) return false;

            if (m_HasJob) m_Retired.Add(m_Job);
            m_Bound.Clear();
            m_Unsupported.Clear();
            m_PropertySlot.Clear();
            m_TransformSlot.Clear();

            var root = m_Animator.transform;
            var propertyHandles = new List<PropertyStreamHandle>();
            var transformHandles = new List<TransformStreamHandle>();
            var transformIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var transformMasks = new List<int>();
            bool anyMuscle = false;
            var muscleMask = new byte[IsHumanoid ? HumanoidChannelNaming.MuscleCount : 0];
            var rootMask = new byte[7];

            list.Sort();
            foreach (var ch in list)
            {
                m_Bound.Add(ch);
                switch (ch.Kind)
                {
                    case ChannelKind.Muscle:
                        if (!IsHumanoid || (uint)ch.Index >= (uint)muscleMask.Length || m_MuscleHandleIndexOfTrait[ch.Index] < 0) { m_Unsupported.Add(ch); break; }
                        muscleMask[ch.Index] = 1;
                        anyMuscle = true;
                        break;
                    case ChannelKind.Root:
                        if (!IsHumanoid) { m_Unsupported.Add(ch); break; }
                        rootMask[ch.Index] = 1;
                        break;
                    case ChannelKind.Binding:
                    {
                        var key = ch.Binding;
                        var target = string.IsNullOrEmpty(key.Path) ? root : root.Find(key.Path);
                        if (target == null) { m_Unsupported.Add(ch); break; }
                        if (key.IsTransform)
                        {
                            if (!TryParseTransformProperty(key.PropertyName, out int kind, out int axis)) { m_Unsupported.Add(ch); break; }
                            if (!transformIndex.TryGetValue(key.Path, out int slot))
                            {
                                TransformStreamHandle h;
                                try { h = m_Animator.BindStreamTransform(target); }
                                catch (Exception) { m_Unsupported.Add(ch); break; }
                                slot = transformHandles.Count;
                                transformHandles.Add(h);
                                transformMasks.Add(0);
                                transformIndex[key.Path] = slot;
                            }
                            int bit = BitFor(kind, axis);
                            transformMasks[slot] |= bit;
                            m_TransformSlot[ch] = (slot, axis, kind);
                        }
                        else
                        {
                            var type = key.ResolveType();
                            if (type == null) { m_Unsupported.Add(ch); break; }
                            PropertyStreamHandle h;
                            try { h = m_Animator.BindStreamProperty(target, type, key.PropertyName); }
                            catch (Exception) { m_Unsupported.Add(ch); break; }
                            m_PropertySlot[ch] = propertyHandles.Count;
                            propertyHandles.Add(h);
                        }
                        break;
                    }
                    default:
                        m_Unsupported.Add(ch);
                        break;
                }
            }

            var job = new OverrideJob();
            int muscleCount = anyMuscle ? muscleMask.Length : 0;
            job.muscleHandles = new NativeArray<MuscleHandle>(muscleCount, Allocator.Persistent);
            job.muscleValues = new NativeArray<float>(muscleCount, Allocator.Persistent);
            job.muscleMask = new NativeArray<byte>(muscleCount, Allocator.Persistent);
            for (int i = 0; i < muscleCount; i++)
            {
                int h = m_MuscleHandleIndexOfTrait[i];
                job.muscleHandles[i] = h >= 0 ? m_MuscleHandles[h] : default;
                job.muscleMask[i] = muscleMask[i];
            }
            job.rootValues = new NativeArray<float>(7, Allocator.Persistent);
            job.rootMask = new NativeArray<byte>(rootMask, Allocator.Persistent);
            job.properties = new NativeArray<PropertyStreamHandle>(propertyHandles.ToArray(), Allocator.Persistent);
            job.propertyValues = new NativeArray<float>(propertyHandles.Count, Allocator.Persistent);
            int tn = transformHandles.Count;
            job.transforms = new NativeArray<TransformStreamHandle>(transformHandles.ToArray(), Allocator.Persistent);
            job.positions = new NativeArray<Vector3>(tn, Allocator.Persistent);
            job.rotations = new NativeArray<Quaternion>(tn, Allocator.Persistent);
            job.eulers = new NativeArray<Vector3>(tn, Allocator.Persistent);
            job.scales = new NativeArray<Vector3>(tn, Allocator.Persistent);
            job.transformMasks = new NativeArray<int>(transformMasks.ToArray(), Allocator.Persistent);
            for (int i = 0; i < tn; i++)
            {
                job.rotations[i] = Quaternion.identity;
                job.scales[i] = Vector3.one;
            }
            m_Job = job;
            m_HasJob = true;
            return true;
        }

        /// <summary>上書き値を配列に書く（対応表に無いチャンネルは無視する）。</summary>
        public void WriteValues(IReadOnlyChannelValues values)
        {
            ThrowIfDisposed();
            if (values == null) return;
            foreach (var kv in values)
            {
                var ch = kv.Key;
                float v = kv.Value;
                switch (ch.Kind)
                {
                    case ChannelKind.Muscle:
                        if (m_Job.muscleValues.Length > ch.Index && ch.Index >= 0) m_Job.muscleValues[ch.Index] = v;
                        break;
                    case ChannelKind.Root:
                        if (ch.Index >= 0 && ch.Index < m_Job.rootValues.Length) m_Job.rootValues[ch.Index] = v;
                        break;
                    case ChannelKind.Binding:
                        if (m_PropertySlot.TryGetValue(ch, out int p))
                        {
                            m_Job.propertyValues[p] = v;
                        }
                        else if (m_TransformSlot.TryGetValue(ch, out var t))
                        {
                            switch (t.kind)
                            {
                                case KindPosition: { var x = m_Job.positions[t.slot]; x[t.bit] = v; m_Job.positions[t.slot] = x; break; }
                                case KindRotation: { var x = m_Job.rotations[t.slot]; x[t.bit] = v; m_Job.rotations[t.slot] = x; break; }
                                case KindEuler: { var x = m_Job.eulers[t.slot]; x[t.bit] = v; m_Job.eulers[t.slot] = x; break; }
                                case KindScale: { var x = m_Job.scales[t.slot]; x[t.bit] = v; m_Job.scales[t.slot] = x; break; }
                            }
                        }
                        break;
                }
            }
        }

        /// <summary>Bind で置き換えた古い配列を破棄する（新しいジョブを SetJobData した後に呼ぶ）。</summary>
        public void ReleaseRetired()
        {
            foreach (var j in m_Retired) j.DisposeArrays();
            m_Retired.Clear();
        }

        /// <summary>すべての配列を破棄する（グラフを破棄した後に呼ぶ）。</summary>
        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            ReleaseRetired();
            if (m_HasJob) m_Job.DisposeArrays();
            m_HasJob = false;
            m_Bound.Clear();
        }

        /// <summary>
        /// Transform のプロパティ名を種類（位置、クォータニオン、Euler、スケール）と成分に分ける。
        /// </summary>
        public static bool TryParseTransformProperty(string property, out int kind, out int axis)
        {
            kind = -1;
            axis = -1;
            if (string.IsNullOrEmpty(property) || property.Length < 3 || property[property.Length - 2] != '.') return false;
            switch (property[property.Length - 1])
            {
                case 'x': axis = 0; break;
                case 'y': axis = 1; break;
                case 'z': axis = 2; break;
                case 'w': axis = 3; break;
                default: return false;
            }
            var baseName = property.Substring(0, property.Length - 2);
            if (baseName == "m_LocalPosition" && axis < 3) kind = KindPosition;
            else if (baseName == "m_LocalRotation") kind = KindRotation;
            else if (baseName.StartsWith("localEulerAngles", StringComparison.Ordinal) && axis < 3) kind = KindEuler;
            else if (baseName == "m_LocalScale" && axis < 3) kind = KindScale;
            return kind >= 0;
        }

        private static int BitFor(int kind, int axis)
        {
            switch (kind)
            {
                case KindPosition: return 1 << (OverrideJob.PositionShift + axis);
                case KindRotation: return 1 << (OverrideJob.RotationShift + axis);
                case KindEuler: return 1 << (OverrideJob.EulerShift + axis);
                default: return 1 << (OverrideJob.ScaleShift + axis);
            }
        }

        private void AllocateEmpty() => Bind(Array.Empty<ChannelId>());

        private void ThrowIfDisposed()
        {
            if (m_Disposed) throw new ObjectDisposedException(nameof(OverrideJobBinder));
        }
    }
}
