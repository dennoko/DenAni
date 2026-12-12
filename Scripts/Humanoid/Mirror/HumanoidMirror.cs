using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Mirror
{
    /// <summary>
    /// Humanoid のチャンネルの左右反転（ARCHITECTURE.md §8.4、P1-POSE-12）。
    /// 左右の Muscle を入れ替え、中心軸の Left-Right 系の Muscle は符号を反転する。RootT.x は符号を反転し、RootQ は (x, −y, −z, w) にする。
    /// IK ゴールは左右を入れ替える。規則は <see cref="HumanChannels.TryGetMirror"/> に従う。どの操作も 2 回行うと元に戻る（対合）。
    /// </summary>
    public static class HumanoidMirror
    {
        /// <summary>チャンネルの反転の相手と符号（Humanoid 以外は false）。</summary>
        public static bool TryGetMirror(ChannelId channel, out ChannelId mirrored, out float sign) =>
            HumanChannels.TryGetMirror(channel, out mirrored, out sign);

        /// <summary>
        /// チャンネル値を反転する。Humanoid のチャンネルは相手のチャンネルに符号を掛けて移す。
        /// Humanoid 以外（Binding）は keepOthers が true ならそのまま写し、false なら捨てる（Generic のミラーは <see cref="GenericMirror"/>）。
        /// </summary>
        public static ChannelValues Mirror(IReadOnlyChannelValues source, bool keepOthers = false, ChannelValues destination = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (ReferenceEquals(source, destination)) throw new ArgumentException("source and destination must differ.");
            var dst = destination ?? new ChannelValues();
            foreach (var kv in source)
            {
                if (TryGetMirror(kv.Key, out var m, out float sign)) dst.Set(m, kv.Value * sign);
                else if (keepOthers) dst.Set(kv.Key, kv.Value);
            }
            return dst;
        }

        /// <summary>
        /// 反転ペースト（P1-POSE-12 (b)）: sourcePart に属するチャンネルだけを反転し、反対側の部位のチャンネル値を返す。
        /// 中心の部位（Body、Head、Root）を指定したときは、その部位の中で反転した値を返す。
        /// </summary>
        public static ChannelValues MirrorPart(IReadOnlyChannelValues source, HumanPart sourcePart, ChannelValues destination = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var dst = destination ?? new ChannelValues();
            foreach (var kv in source)
            {
                if (!HumanChannels.TryGetPart(kv.Key, out var part) || part != sourcePart) continue;
                if (TryGetMirror(kv.Key, out var m, out float sign)) dst.Set(m, kv.Value * sign);
            }
            return dst;
        }

        /// <summary>姿勢を反転する（destination の配列は再利用する）。source と destination は同じでもよい。</summary>
        public static void Mirror(in HumanPoseData source, ref HumanPoseData destination)
        {
            var src = source.Clone();
            destination.EnsureAllocated();
            for (int i = 0; i < MuscleMap.MuscleCount; i++)
            {
                var info = MuscleMap.Get(i);
                destination.Muscles[info.MirrorIndex] = src.Muscles[i] * info.MirrorSign;
            }
            destination.BodyPosition = MirrorPosition(src.BodyPosition);
            destination.BodyRotation = MirrorRotation(src.BodyRotation);
        }

        /// <summary>YZ 平面での鏡映（x の符号を反転）。</summary>
        public static Vector3 MirrorPosition(Vector3 p) => new Vector3(-p.x, p.y, p.z);

        /// <summary>YZ 平面での鏡映に対応する回転の変換（M R M。クォータニオンでは (x, −y, −z, w)）。</summary>
        public static Quaternion MirrorRotation(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

        /// <summary>キーの値と接線に符号を掛ける（符号が −1 でも、無限大の接線（Constant）はそのまま）。</summary>
        public static Key[] MirrorKeys(IReadOnlyList<Key> keys, float sign)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            var result = new Key[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                k.Value *= sign;
                if (!float.IsInfinity(k.InTangent)) k.InTangent *= sign;
                if (!float.IsInfinity(k.OutTangent)) k.OutTangent *= sign;
                result[i] = k;
            }
            return result;
        }

        /// <summary>
        /// キーの集合を反転する（P1-POSE-12 (c) の範囲反転の計算部分）。Humanoid のチャンネルは相手のチャンネルへ移す。
        /// Humanoid 以外のチャンネルは結果に含めない。
        /// </summary>
        public static Dictionary<ChannelId, Key[]> MirrorKeySets(IReadOnlyDictionary<ChannelId, IReadOnlyList<Key>> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var result = new Dictionary<ChannelId, Key[]>();
            foreach (var kv in source)
            {
                if (TryGetMirror(kv.Key, out var m, out float sign)) result[m] = MirrorKeys(kv.Value, sign);
            }
            return result;
        }
    }
}
