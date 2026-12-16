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
        /// <summary>
        /// このスナップショットを作ったときの姿勢の署名（<see cref="IOnionSkinSignatureSource"/>）。0 は「署名なし」で、世代が変わったら必ず作り直す。
        /// 編集のあとで署名が同じなら、BakeMesh をやり直さずに使い回す（IM10）。
        /// </summary>
        public ulong Signature { get; set; }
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
        // 世代が変わったあと、まだ姿勢の署名を確かめていないフレーム（TryGet / Contains では「無い」扱い）
        private readonly HashSet<int> m_Stale = new HashSet<int>();

        /// <summary>キャッシュの内容が対応する世代番号。</summary>
        public long Revision { get; private set; } = long.MinValue;

        public int Count => m_Snapshots.Count;

        /// <summary>
        /// 世代番号が違えば全部捨てる（keepStale が true なら、捨てずに「古い」印を付ける。
        /// <see cref="TryGetStale"/> と <see cref="Refresh"/> で署名が同じものだけ復活させる）。変わったら true。
        /// </summary>
        public bool Validate(long revision, bool keepStale = false)
        {
            if (revision == Revision) return false;
            if (keepStale)
            {
                foreach (var f in m_Snapshots.Keys) m_Stale.Add(f);
            }
            else Clear();
            Revision = revision;
            return true;
        }

        /// <summary>新しい（古い印の無い）スナップショット。</summary>
        public bool TryGet(int frame, out OnionSkinSnapshot snapshot)
        {
            if (m_Stale.Contains(frame)) { snapshot = null; return false; }
            return m_Snapshots.TryGetValue(frame, out snapshot);
        }

        public bool Contains(int frame) => m_Snapshots.ContainsKey(frame) && !m_Stale.Contains(frame);

        /// <summary>古い印の付いたスナップショット。</summary>
        public bool TryGetStale(int frame, out OnionSkinSnapshot snapshot)
        {
            if (m_Stale.Contains(frame) && m_Snapshots.TryGetValue(frame, out snapshot)) return true;
            snapshot = null;
            return false;
        }

        /// <summary>古い印を外す（今の世代でも同じ姿勢だと確かめたとき）。</summary>
        public void Refresh(int frame) => m_Stale.Remove(frame);

        public void Put(OnionSkinSnapshot snapshot)
        {
            if (snapshot == null) return;
            if (m_Snapshots.TryGetValue(snapshot.Frame, out var old) && !ReferenceEquals(old, snapshot)) old.Dispose();
            m_Snapshots[snapshot.Frame] = snapshot;
            m_Stale.Remove(snapshot.Frame);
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
                m_Stale.Remove(f);
            }
            return remove.Count;
        }

        public void Clear()
        {
            foreach (var s in m_Snapshots.Values) s.Dispose();
            m_Snapshots.Clear();
            m_Stale.Clear();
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
    /// 姿勢の署名を作れる <see cref="IOnionSkinSampler"/>（IM10）。世代が変わったとき、そのフレームの姿勢が変わっていなければ
    /// BakeMesh をやり直さずにキャッシュを使い回すために、Updater が署名を比べる。
    /// </summary>
    public interface IOnionSkinSignatureSource
    {
        /// <summary>frame の姿勢の署名（0 以外）。作れない（署名で同一と言い切れない）ときは false。BakeMesh はしない。</summary>
        bool TryGetSignature(int frame, out ulong signature);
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
            var signatures = m_Sampler as IOnionSkinSignatureSource;
            m_Cache.Validate(revision, signatures != null);
            if (plan == null || plan.Count == 0)
            {
                m_Cache.Retain(null);
                IsComplete = true;
                return 0;
            }
            var keep = new HashSet<int>();
            foreach (var g in plan) keep.Add(g.Frame);
            m_Cache.Retain(keep);

            // 世代が変わっても姿勢が同じフレームは作り直さない（編集のあったフレームだけ BakeMesh する）
            if (signatures != null)
            {
                foreach (var g in plan)
                {
                    if (!m_Cache.TryGetStale(g.Frame, out var old)) continue;
                    if (old.Signature != 0UL && signatures.TryGetSignature(g.Frame, out var sig) && sig == old.Signature) m_Cache.Refresh(g.Frame);
                }
            }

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
