using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Operations;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Trail
{
    /// <summary>軌跡を描く範囲の決め方。</summary>
    public enum TrailRangeMode
    {
        /// <summary>現在フレームの前後 N フレーム。</summary>
        Around = 0,
        /// <summary>クリップ全体。</summary>
        All = 1,
    }

    /// <summary>軌跡を出す対象の決め方。</summary>
    public enum TrailTargetMode
    {
        /// <summary>選んでいるもの（IK エフェクタ、またはボーン）だけ。</summary>
        Selected = 0,
        /// <summary>手首、足首、頭、Hips（Humanoid）をすべて。</summary>
        AllLimbs = 1,
    }

    /// <summary>Humanoid の軌跡の対象（手首、足首、頭、Hips）。</summary>
    public enum TrailBone
    {
        Hips = 0,
        Head = 1,
        LeftHand = 2,
        RightHand = 3,
        LeftFoot = 4,
        RightFoot = 5,
    }

    /// <summary>軌跡の設定（セッションの外の表示設定。オニオンスキンの設定と同じパネルで編集する）。</summary>
    [Serializable]
    public sealed class TrailSettings
    {
        public bool Enabled;
        public TrailRangeMode Range = TrailRangeMode.Around;
        public TrailTargetMode Targets = TrailTargetMode.Selected;
        /// <summary>Around のとき、現在フレームより前に出すフレーム数。</summary>
        public int PastFrames = 20;
        /// <summary>Around のとき、現在フレームより後に出すフレーム数。</summary>
        public int FutureFrames = 20;
        /// <summary>フレームごとの小さな点（等間隔なので、間隔で速さが分かる）。</summary>
        public bool ShowFrameDots = true;
        /// <summary>キーのフレームの番号。</summary>
        public bool ShowLabels = true;
        /// <summary>速度を色で表すか（遅い = 青、速い = 赤）。</summary>
        public bool SpeedColor;
        public Color LineColor = new Color(1f, 0.8f, 0.25f, 1f);
        public Color SlowColor = new Color(0.2f, 0.45f, 1f, 1f);
        public Color FastColor = new Color(1f, 0.2f, 0.15f, 1f);
        /// <summary>キーの点のドラッグで IK 移動してキーを更新できるか。</summary>
        public bool Editable = true;
        /// <summary>1 回の更新で軌跡の作成に使ってよい時間（ミリ秒）。</summary>
        public float TimeBudgetMilliseconds = 3f;

        public TrailSettings Clone() => (TrailSettings)MemberwiseClone();
    }

    /// <summary>軌跡の対象 1 つ（Humanoid の部位、または Generic のボーン）。</summary>
    public readonly struct TrailTarget : IEquatable<TrailTarget>
    {
        private TrailTarget(bool humanoid, TrailBone bone, string path)
        {
            IsHumanoid = humanoid;
            Bone = bone;
            Path = path ?? string.Empty;
        }

        public static TrailTarget ForHumanoid(TrailBone bone) => new TrailTarget(true, bone, null);
        public static TrailTarget ForGeneric(string path) => new TrailTarget(false, TrailBone.Hips, path);

        public bool IsHumanoid { get; }
        public TrailBone Bone { get; }
        /// <summary>Generic のボーンのアバターのルートからのパス。</summary>
        public string Path { get; }

        /// <summary>キャッシュのキー。</summary>
        public string Key => IsHumanoid ? "h:" + Bone : "g:" + Path;

        public bool Equals(TrailTarget other) => IsHumanoid == other.IsHumanoid && Bone == other.Bone && Path == other.Path;
        public override bool Equals(object obj) => obj is TrailTarget t && Equals(t);
        public override int GetHashCode() => Key.GetHashCode();
    }

    /// <summary>1 つの対象の、フレームごとのワールド位置。<see cref="Generation"/> が <see cref="TrailCache.Generation"/> と違うフレームは古い（描くが作り直す）。</summary>
    public sealed class TrailLine
    {
        public TrailLine(TrailTarget target, int length)
        {
            Target = target;
            Resize(length);
        }

        public TrailTarget Target { get; }
        public Vector3[] Points { get; private set; }
        /// <summary>フレームごとの世代（-1 = 未計算）。</summary>
        public int[] Generation { get; private set; }

        public int Length => Points.Length;

        public void Resize(int length)
        {
            length = Math.Max(1, length);
            if (Points != null && Points.Length == length) return;
            var points = new Vector3[length];
            var gen = new int[length];
            for (int i = 0; i < length; i++) gen[i] = -1;
            if (Points != null)
            {
                int n = Math.Min(Points.Length, length);
                Array.Copy(Points, points, n);
                Array.Copy(Generation, gen, n);
            }
            Points = points;
            Generation = gen;
        }

        /// <summary>何か値がある（古くてもよい）か。</summary>
        public bool HasValue(int frame) => frame >= 0 && frame < Generation.Length && Generation[frame] >= 0;

        public void Set(int frame, Vector3 point, int generation)
        {
            if (frame < 0 || frame >= Points.Length) return;
            Points[frame] = point;
            Generation[frame] = generation;
        }

        /// <summary>frame を作り直す印を付ける（値は残すので、作り直すまで古い値で描かれる。世代 0 は最新にならない）。</summary>
        public void MarkStale(int frame)
        {
            if (frame >= 0 && frame < Generation.Length && Generation[frame] > 0) Generation[frame] = 0;
        }
    }

    /// <summary>
    /// 軌跡のキャッシュ（対象 → <see cref="TrailLine"/>）。オニオンスキンのキャッシュと同じく、ドキュメントの世代番号が変わったら
    /// 無効にする。ただし値は捨てず、<see cref="Generation"/> を進めて「古い」印にする（作り直す間も線を描き続け、ドラッグを妨げない）。
    /// </summary>
    public sealed class TrailCache
    {
        private readonly Dictionary<string, TrailLine> m_Lines = new Dictionary<string, TrailLine>();

        /// <summary>キャッシュの内容が対応するドキュメントの世代番号。</summary>
        public long Revision { get; private set; } = long.MinValue;

        /// <summary>今の世代（これと同じ <see cref="TrailLine.Generation"/> の値が最新）。</summary>
        public int Generation { get; private set; } = 1;

        public int Count => m_Lines.Count;

        /// <summary>世代番号が違えば全部「古い」にする。変わったら true。</summary>
        public bool Validate(long revision)
        {
            if (revision == Revision) return false;
            Revision = revision;
            Invalidate();
            return true;
        }

        /// <summary>全部「古い」にする（ドキュメントの置き換えなど）。</summary>
        public void Invalidate() => Generation++;

        public TrailLine GetOrCreate(TrailTarget target, int length)
        {
            if (!m_Lines.TryGetValue(target.Key, out var line))
            {
                line = new TrailLine(target, length);
                m_Lines[target.Key] = line;
            }
            else if (line.Length < length) line.Resize(length);
            return line;
        }

        public bool TryGet(TrailTarget target, out TrailLine line) => m_Lines.TryGetValue(target.Key, out line);

        /// <summary>keep に無い対象を捨てる。</summary>
        public void Retain(ICollection<string> keep)
        {
            var remove = new List<string>();
            foreach (var k in m_Lines.Keys) if (keep == null || !keep.Contains(k)) remove.Add(k);
            foreach (var k in remove) m_Lines.Remove(k);
        }

        /// <summary>frame が最新でないか。</summary>
        public bool NeedsFrame(TrailLine line, int frame) => frame >= line.Length || line.Generation[frame] != Generation;

        public void Clear()
        {
            m_Lines.Clear();
            Revision = long.MinValue;
        }
    }

    /// <summary>軌跡の計算（Scene にもセッションにも依存しない純粋な関数）。</summary>
    public static class TrailPlanning
    {
        /// <summary>描く範囲（0..lengthFrames に収める）。</summary>
        public static void GetRange(TrailSettings settings, int currentFrame, int lengthFrames, out int start, out int end)
        {
            lengthFrames = Math.Max(0, lengthFrames);
            if (settings == null || settings.Range == TrailRangeMode.All)
            {
                start = 0;
                end = lengthFrames;
                return;
            }
            start = Math.Max(0, currentFrame - Math.Max(0, settings.PastFrames));
            end = Math.Min(lengthFrames, currentFrame + Math.Max(0, settings.FutureFrames));
            if (end < start) end = start;
        }

        /// <summary>start..end のフレームを current に近い順に並べる（current が範囲外なら近い端から）。</summary>
        public static List<int> OrderFrames(int start, int end, int current)
        {
            var result = new List<int>(Math.Max(0, end - start + 1));
            if (end < start) return result;
            int c = Math.Max(start, Math.Min(end, current));
            result.Add(c);
            for (int d = 1; c - d >= start || c + d <= end; d++)
            {
                if (c - d >= start) result.Add(c - d);
                if (c + d <= end) result.Add(c + d);
            }
            return result;
        }

        /// <summary>範囲の中で、どれかの線が最新でないフレームを、current に近い順に最大 limit 個。</summary>
        public static List<int> StaleFrames(TrailCache cache, IReadOnlyList<TrailLine> lines, int start, int end, int current, int limit = int.MaxValue)
        {
            var result = new List<int>();
            if (cache == null || lines == null || lines.Count == 0) return result;
            foreach (int f in OrderFrames(start, end, current))
            {
                bool need = false;
                for (int i = 0; i < lines.Count && !need; i++) need = cache.NeedsFrame(lines[i], f);
                if (!need) continue;
                result.Add(f);
                if (result.Count >= limit) break;
            }
            return result;
        }

        /// <summary>
        /// 各フレームの速さ（m/s。中央差分、端は片側）。points[start..end] を対象にし、範囲外の要素は 0。
        /// </summary>
        public static float[] Speeds(IReadOnlyList<Vector3> points, int start, int end, float frameRate)
        {
            var speeds = new float[points != null ? points.Count : 0];
            if (points == null || frameRate <= 0f) return speeds;
            start = Math.Max(0, start);
            end = Math.Min(points.Count - 1, end);
            for (int f = start; f <= end; f++)
            {
                int a = Math.Max(start, f - 1);
                int b = Math.Min(end, f + 1);
                if (b <= a) continue;
                speeds[f] = Vector3.Distance(points[a], points[b]) / (b - a) * frameRate;
            }
            return speeds;
        }

        /// <summary>範囲の速さの最大（色の正規化に使う。ほぼ動かない軌跡で色が暴れないよう下限を持つ）。</summary>
        public static float MaxSpeed(IReadOnlyList<float> speeds, int start, int end, float floor = 0.05f)
        {
            float max = floor;
            if (speeds == null) return max;
            start = Math.Max(0, start);
            end = Math.Min(speeds.Count - 1, end);
            for (int f = start; f <= end; f++) if (speeds[f] > max) max = speeds[f];
            return max;
        }

        /// <summary>速さ → 色（0 = slow、max 以上 = fast）。</summary>
        public static Color SpeedColor(float speed, float maxSpeed, Color slow, Color fast)
        {
            float t = maxSpeed > 1e-6f ? Mathf.Clamp01(speed / maxSpeed) : 0f;
            return Color.Lerp(slow, fast, t);
        }

        /// <summary>
        /// 画面上の点のうち、マウスに最も近いものの番号（radius ピクセル以内。pickable が false のものは除く。無ければ -1）。
        /// </summary>
        public static int PickNearest(IReadOnlyList<Vector2> screen, IReadOnlyList<bool> pickable, Vector2 mouse, float radius)
        {
            int best = -1;
            float bestDist = radius;
            for (int i = 0; i < screen.Count; i++)
            {
                if (pickable != null && !pickable[i]) continue;
                float d = Vector2.Distance(screen[i], mouse);
                if (d <= bestDist)
                {
                    bestDist = d;
                    best = i;
                }
            }
            return best;
        }

        // ---- 対象 ----

        /// <summary>Humanoid のボーン（<see cref="HumanBodyBones"/> の値）→ 軌跡の対象。手首、足首、頭、Hips 以外は false。</summary>
        public static bool TryGetBone(int humanBone, out TrailBone bone)
        {
            switch ((HumanBodyBones)humanBone)
            {
                case HumanBodyBones.Hips: bone = TrailBone.Hips; return true;
                case HumanBodyBones.Head: bone = TrailBone.Head; return true;
                case HumanBodyBones.LeftHand: bone = TrailBone.LeftHand; return true;
                case HumanBodyBones.RightHand: bone = TrailBone.RightHand; return true;
                case HumanBodyBones.LeftFoot: bone = TrailBone.LeftFoot; return true;
                case HumanBodyBones.RightFoot: bone = TrailBone.RightFoot; return true;
                default: bone = TrailBone.Hips; return false;
            }
        }

        /// <summary>IK ハンドル → 軌跡の対象（手首、足首、Hips のハンドルだけ）。</summary>
        public static bool TryGetBone(IkHandle handle, out TrailBone bone)
        {
            switch (handle)
            {
                case IkHandle.LeftHand: bone = TrailBone.LeftHand; return true;
                case IkHandle.RightHand: bone = TrailBone.RightHand; return true;
                case IkHandle.LeftFoot: bone = TrailBone.LeftFoot; return true;
                case IkHandle.RightFoot: bone = TrailBone.RightFoot; return true;
                case IkHandle.Hips: bone = TrailBone.Hips; return true;
                default: bone = TrailBone.Hips; return false;
            }
        }

        /// <summary>ドラッグで IK 移動できる対象の IK ハンドル（頭は IK の位置ハンドルが無いので false）。</summary>
        public static bool TryGetHandle(TrailBone bone, out IkHandle handle)
        {
            switch (bone)
            {
                case TrailBone.LeftHand: handle = IkHandle.LeftHand; return true;
                case TrailBone.RightHand: handle = IkHandle.RightHand; return true;
                case TrailBone.LeftFoot: handle = IkHandle.LeftFoot; return true;
                case TrailBone.RightFoot: handle = IkHandle.RightFoot; return true;
                case TrailBone.Hips: handle = IkHandle.Hips; return true;
                default: handle = IkHandle.Hips; return false;
            }
        }

        /// <summary>対象の位置に効くボーン（そのボーンの Muscle のキーが軌跡のキーの点になる。Root は常に含める）。</summary>
        public static HumanBodyBones[] RelevantBones(TrailBone bone)
        {
            switch (bone)
            {
                case TrailBone.Hips: return Array.Empty<HumanBodyBones>();
                case TrailBone.Head:
                    return new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head };
                case TrailBone.LeftHand:
                    return new[]
                    {
                        HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.LeftShoulder,
                        HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                    };
                case TrailBone.RightHand:
                    return new[]
                    {
                        HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.RightShoulder,
                        HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
                    };
                case TrailBone.LeftFoot:
                    return new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot };
                default:
                    return new[] { HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot };
            }
        }

        /// <summary>Generic のボーンの位置に効くトラックのパスか（そのボーン自身か祖先。ルートは空文字）。</summary>
        public static bool AffectsPath(string trackPath, string bonePath)
        {
            trackPath = trackPath ?? string.Empty;
            bonePath = bonePath ?? string.Empty;
            if (trackPath.Length == 0) return true;
            return bonePath == trackPath || bonePath.StartsWith(trackPath + "/", StringComparison.Ordinal);
        }

        /// <summary>全対象のうち、画面に出すもの（Humanoid の手首、足首、頭、Hips）。</summary>
        public static readonly TrailBone[] AllLimbs =
        {
            TrailBone.Hips, TrailBone.Head, TrailBone.LeftHand, TrailBone.RightHand, TrailBone.LeftFoot, TrailBone.RightFoot,
        };
    }

    /// <summary>1 フレームの位置を計算して線に書き込む（Humanoid は作業領域、Generic はプレビューのサンプリング）。</summary>
    public interface ITrailFrameSampler
    {
        /// <summary>frame の位置を、lines のうち最新でないものに書く（cache.Generation で）。</summary>
        void SampleFrame(int frame, IReadOnlyList<TrailLine> lines, TrailCache cache);

        /// <summary>一連の SampleFrame の後に呼ぶ（Generic はプレビューを現在フレームに戻す）。</summary>
        void EndBatch();
    }

    /// <summary>
    /// 時間の予算の中で、最新でないフレームを作り直す（<c>OnionSkinUpdater</c> と同じ方式。現在フレームに近い順、最低 1 フレーム）。
    /// 時計は差し替えられる（テスト用）。
    /// </summary>
    public sealed class TrailUpdater
    {
        private readonly ITrailFrameSampler m_Sampler;
        private readonly Func<double> m_Clock;
        private static readonly System.Diagnostics.Stopwatch s_Watch = System.Diagnostics.Stopwatch.StartNew();

        public TrailUpdater(ITrailFrameSampler sampler, Func<double> clockMilliseconds = null)
        {
            m_Sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
            m_Clock = clockMilliseconds ?? (() => s_Watch.Elapsed.TotalMilliseconds);
        }

        /// <summary>範囲のすべてのフレームが最新か（最後の Update の結果）。</summary>
        public bool IsComplete { get; private set; } = true;

        /// <summary>作ったフレームの数を返す。</summary>
        public int Update(TrailCache cache, IReadOnlyList<TrailLine> lines, int start, int end, int current, float budgetMilliseconds)
        {
            var stale = TrailPlanning.StaleFrames(cache, lines, start, end, current);
            if (stale.Count == 0)
            {
                IsComplete = true;
                return 0;
            }
            double t0 = m_Clock();
            int made = 0;
            try
            {
                foreach (int f in stale)
                {
                    if (made > 0 && m_Clock() - t0 >= budgetMilliseconds) break;
                    m_Sampler.SampleFrame(f, lines, cache);
                    made++;
                }
            }
            finally
            {
                if (made > 0) m_Sampler.EndBatch();
            }
            IsComplete = made >= stale.Count;
            return made;
        }
    }
}
