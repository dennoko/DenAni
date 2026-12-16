using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Operations
{
    /// <summary>
    /// チャンネル値の補間（IM6 の中割りと区間の取り込み、IM5 の左右反転後のブレンドで共有する Core 側のもの）。
    /// スカラーは線形補間、クォータニオンのグループ（RootQ、IK ゴールの Q、m_LocalRotation）は 4 成分がそろっていれば slerp
    /// （a と同じ半球にそろえる）。そろっていなければ成分ごとの線形補間。
    /// </summary>
    public static class ChannelBlend
    {
        /// <summary>channels のうち a と b の両方にある値を t（0 = a、1 = b）で補間して result に書く。</summary>
        public static void Interpolate(IEnumerable<ChannelId> channels, IReadOnlyChannelValues a, IReadOnlyChannelValues b, float t, ChannelValues result)
        {
            if (channels == null || a == null || b == null || result == null) return;
            var done = new HashSet<TrackGroupId>();
            var members = new List<ChannelId>(4);
            foreach (var ch in channels)
            {
                if (!a.TryGetValue(ch, out float va) || !b.TryGetValue(ch, out float vb)) continue;
                if (TrackGroupRules.TryClassify(ch, out var gid, out var kind, out _) && TrackGroupRules.IsQuaternionKind(kind))
                {
                    if (done.Contains(gid)) continue;
                    members.Clear();
                    if (TrackGroupRules.TryGetSiblings(ch, members) && members.Count == 4 && AllPresent(a, members) && AllPresent(b, members))
                    {
                        done.Add(gid);
                        var qa = Read(a, members);
                        var qb = Read(b, members);
                        var q = PoseMath.Slerp(qa, qb, t);
                        if (qa.x * q.x + qa.y * q.y + qa.z * q.z + qa.w * q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                        for (int i = 0; i < 4; i++) result.Set(members[i], q[i]);
                        continue;
                    }
                }
                result.Set(ch, va + (vb - va) * t);
            }
        }

        private static bool AllPresent(IReadOnlyChannelValues v, List<ChannelId> members)
        {
            foreach (var m in members) if (!v.TryGetValue(m, out _)) return false;
            return true;
        }

        private static Quaternion Read(IReadOnlyChannelValues v, List<ChannelId> members)
        {
            var q = new Quaternion(v[members[0]], v[members[1]], v[members[2]], v[members[3]]);
            if (q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f) return Quaternion.identity;
            return PoseMath.Normalize(q);
        }
    }
}
