using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Editor.Features.OnionSkin
{
    /// <summary>1 フレームの姿勢のメッシュ（ベイクしたメッシュとワールド行列）。</summary>
    public sealed class OnionSkinSnapshot : IDisposable
    {
        public readonly struct Entry
        {
            public Entry(Mesh mesh, Matrix4x4 matrix, bool owned)
            {
                Mesh = mesh;
                Matrix = matrix;
                Owned = owned;
            }

            public Mesh Mesh { get; }
            public Matrix4x4 Matrix { get; }
            /// <summary>このスナップショットが作ったメッシュか（Dispose で破棄する）。</summary>
            public bool Owned { get; }
        }

        private readonly List<Entry> m_Entries = new List<Entry>();

        public OnionSkinSnapshot(int frame) { Frame = frame; }

        public int Frame { get; }
        public IReadOnlyList<Entry> Entries => m_Entries;
        public bool IsDisposed { get; private set; }

        public void Add(Mesh mesh, Matrix4x4 matrix, bool owned)
        {
            if (mesh == null) return;
            m_Entries.Add(new Entry(mesh, matrix, owned));
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            foreach (var e in m_Entries)
                if (e.Owned && e.Mesh != null) Object.DestroyImmediate(e.Mesh);
            m_Entries.Clear();
        }
    }

    /// <summary>
    /// 残像のキャッシュ（フレーム → スナップショット）。ドキュメントの世代番号（と、アバターの姿勢に影響する外部の変化）が変わったら
    /// 全部捨てる（<see cref="Validate"/>）。
    /// </summary>
    public sealed class OnionSkinCache : IDisposable
    {
        private readonly Dictionary<int, OnionSkinSnapshot> m_Snapshots = new Dictionary<int, OnionSkinSnapshot>();

        /// <summary>キャッシュの内容が対応する世代番号。</summary>
        public long Revision { get; private set; } = long.MinValue;

        public int Count => m_Snapshots.Count;

        /// <summary>世代番号が違えば全部捨てる。捨てたら true。</summary>
        public bool Validate(long revision)
        {
            if (revision == Revision) return false;
            Clear();
            Revision = revision;
            return true;
        }

        public bool TryGet(int frame, out OnionSkinSnapshot snapshot) => m_Snapshots.TryGetValue(frame, out snapshot);

        public bool Contains(int frame) => m_Snapshots.ContainsKey(frame);

        public void Put(OnionSkinSnapshot snapshot)
        {
            if (snapshot == null) return;
            if (m_Snapshots.TryGetValue(snapshot.Frame, out var old) && !ReferenceEquals(old, snapshot)) old.Dispose();
            m_Snapshots[snapshot.Frame] = snapshot;
        }

        /// <summary>keep に無いフレームを捨てる（メモリを抑える）。</summary>
        public int Retain(ICollection<int> keep)
        {
            var remove = new List<int>();
            foreach (var f in m_Snapshots.Keys) if (keep == null || !keep.Contains(f)) remove.Add(f);
            foreach (var f in remove)
            {
                m_Snapshots[f].Dispose();
                m_Snapshots.Remove(f);
            }
            return remove.Count;
        }

        public void Clear()
        {
            foreach (var s in m_Snapshots.Values) s.Dispose();
            m_Snapshots.Clear();
        }

        public void Dispose()
        {
            Clear();
            Revision = long.MinValue;
        }
    }

    /// <summary>1 フレームの残像を作る。</summary>
    public interface IOnionSkinSampler
    {
        /// <summary>frame の姿勢のスナップショットを作る（作れなければ null）。</summary>
        OnionSkinSnapshot Capture(int frame);

        /// <summary>一連の Capture の後に呼ぶ（プレビューを現在フレームに戻す）。</summary>
        void EndCapture();
    }

    /// <summary>
    /// 時間の予算の中で、足りない残像を作る（P2-ONI-01 の「エディタが重くならない」）。1 回の <see cref="Update"/> で、
    /// 予算を超えるまで（最低 1 つ）作る。時計は差し替えられる（テスト用）。
    /// </summary>
    public sealed class OnionSkinUpdater
    {
        private readonly OnionSkinCache m_Cache;
        private readonly IOnionSkinSampler m_Sampler;
        private readonly Func<double> m_ClockMilliseconds;

        public OnionSkinUpdater(OnionSkinCache cache, IOnionSkinSampler sampler, Func<double> clockMilliseconds = null)
        {
            m_Cache = cache ?? throw new ArgumentNullException(nameof(cache));
            m_Sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
            m_ClockMilliseconds = clockMilliseconds ?? DefaultClock;
        }

        private static readonly Stopwatch s_Watch = Stopwatch.StartNew();
        private static double DefaultClock() => s_Watch.Elapsed.TotalMilliseconds;

        /// <summary>今の計画のすべての残像がキャッシュにあるか（最後の Update の結果）。</summary>
        public bool IsComplete { get; private set; }

        /// <summary>
        /// 計画の残像のうちキャッシュに無いものを、近い順に作る。revision はドキュメントの世代番号（変わればキャッシュを捨てる）。
        /// 作った数を返す。
        /// </summary>
        public int Update(IReadOnlyList<OnionSkinGhost> plan, long revision, float budgetMilliseconds)
        {
            m_Cache.Validate(revision);
            if (plan == null || plan.Count == 0)
            {
                m_Cache.Retain(null);
                IsComplete = true;
                return 0;
            }
            var keep = new HashSet<int>();
            foreach (var g in plan) keep.Add(g.Frame);
            m_Cache.Retain(keep);

            // 近い順（|Offset| の小さい順）
            var order = new List<OnionSkinGhost>(plan);
            order.Sort((a, b) => Math.Abs(a.Offset).CompareTo(Math.Abs(b.Offset)));

            double start = m_ClockMilliseconds();
            int made = 0;
            bool pending = false;
            try
            {
                foreach (var g in order)
                {
                    if (m_Cache.Contains(g.Frame)) continue;
                    if (made > 0 && m_ClockMilliseconds() - start >= budgetMilliseconds)
                    {
                        pending = true;
                        break;
                    }
                    var snap = m_Sampler.Capture(g.Frame);
                    made++;
                    if (snap != null) m_Cache.Put(snap);
                    else m_Cache.Put(new OnionSkinSnapshot(g.Frame));
                }
            }
            finally
            {
                if (made > 0) m_Sampler.EndCapture();
            }
            IsComplete = !pending;
            return made;
        }
    }
}
