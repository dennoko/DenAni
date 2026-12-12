using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Evaluation;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>カーブの読み取り専用ビュー。</summary>
    public interface IReadOnlyCurve
    {
        IReadOnlyList<Key> Keys { get; }
        int Count { get; }
        Key this[int index] { get; }
        WrapMode PreWrapMode { get; }
        WrapMode PostWrapMode { get; }
        float Evaluate(float time);
        int FindKeyIndex(float time, float tolerance = Curve.DefaultTimeTolerance);
        Curve Clone();
        Key[] ToArray();
        bool ContentEquals(IReadOnlyCurve other);
    }

    /// <summary>
    /// 1 本のカーブ（時間順に並んだキーとラップモード）。
    /// キーの追加・削除・置換は接線を自動では再計算しない。編集の後に <see cref="UpdateTangentsAround"/> などを呼ぶ
    /// （Unity の Animation ウィンドウと同じく、編集したキーの周囲だけを更新するのが基本）。
    /// </summary>
    [Serializable]
    public sealed class Curve : IReadOnlyCurve
    {
        /// <summary>同じ時刻とみなす既定の許容差（秒）。</summary>
        public const float DefaultTimeTolerance = 1e-5f;

        [SerializeField] private List<Key> m_Keys = new List<Key>();
        [SerializeField] private WrapMode m_PreWrapMode = WrapMode.ClampForever;
        [SerializeField] private WrapMode m_PostWrapMode = WrapMode.ClampForever;

        public Curve() { }

        /// <summary>キーから作る（時刻で安定ソートする）。</summary>
        public Curve(IEnumerable<Key> keys)
        {
            SetKeys(keys);
        }

        private List<Key> KeyList => m_Keys ?? (m_Keys = new List<Key>());

        public IReadOnlyList<Key> Keys => KeyList;
        public int Count => KeyList.Count;
        public Key this[int index] => KeyList[index];
        public WrapMode PreWrapMode { get => m_PreWrapMode; set => m_PreWrapMode = value; }
        public WrapMode PostWrapMode { get => m_PostWrapMode; set => m_PostWrapMode = value; }

        /// <summary>Unity の AnimationCurve.Evaluate と同じ規則で評価する。</summary>
        public float Evaluate(float time) => CurveEvaluator.Evaluate(this, time);

        /// <summary>時刻が tolerance 以内のキーのインデックス。無ければ -1。</summary>
        public int FindKeyIndex(float time, float tolerance = DefaultTimeTolerance)
        {
            var keys = KeyList;
            int lo = 0, hi = keys.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                float t = keys[mid].Time;
                if (Math.Abs(t - time) <= tolerance)
                {
                    // 許容差内で最も近いものを探す
                    int best = mid;
                    for (int i = mid - 1; i >= 0 && Math.Abs(keys[i].Time - time) <= tolerance; i--)
                        if (Math.Abs(keys[i].Time - time) < Math.Abs(keys[best].Time - time)) best = i;
                    for (int i = mid + 1; i < keys.Count && Math.Abs(keys[i].Time - time) <= tolerance; i++)
                        if (Math.Abs(keys[i].Time - time) < Math.Abs(keys[best].Time - time)) best = i;
                    return best;
                }
                if (t < time) lo = mid + 1;
                else hi = mid - 1;
            }
            return -1;
        }

        /// <summary>key を挿入する位置（同じ時刻のキーの後ろ）。</summary>
        private int UpperBound(float time)
        {
            var keys = KeyList;
            int lo = 0, hi = keys.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (keys[mid].Time <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        /// <summary>キーを追加する。同じ時刻（許容差内）にキーがあれば追加せず -1 を返す（AnimationCurve.AddKey と同じ）。</summary>
        public int AddKey(Key key, float tolerance = DefaultTimeTolerance)
        {
            ValidateKey(key);
            if (FindKeyIndex(key.Time, tolerance) >= 0) return -1;
            int index = UpperBound(key.Time);
            KeyList.Insert(index, key);
            return index;
        }

        /// <summary>キーを追加する。同じ時刻にキーがあれば置き換える。戻り値はキーのインデックス。</summary>
        public int SetKey(Key key, float tolerance = DefaultTimeTolerance)
        {
            ValidateKey(key);
            int existing = FindKeyIndex(key.Time, tolerance);
            if (existing >= 0)
            {
                KeyList[existing] = key;
                return existing;
            }
            int index = UpperBound(key.Time);
            KeyList.Insert(index, key);
            return index;
        }

        /// <summary>
        /// index のキーを置き換える（時刻が変われば並べ替える）。移動先に別のキーがあれば、時刻は元のまま値などだけを置き換える
        /// （AnimationCurve.MoveKey と同じ）。戻り値は新しいインデックス。
        /// </summary>
        public int MoveKey(int index, Key key, float tolerance = DefaultTimeTolerance)
        {
            ValidateKey(key);
            var keys = KeyList;
            if ((uint)index >= keys.Count) throw new ArgumentOutOfRangeException(nameof(index));
            int collide = FindKeyIndex(key.Time, tolerance);
            if (collide >= 0 && collide != index)
            {
                key.Time = keys[index].Time;
            }
            keys.RemoveAt(index);
            int newIndex = UpperBound(key.Time);
            keys.Insert(newIndex, key);
            return newIndex;
        }

        /// <summary>index のキーを削除する。</summary>
        public void RemoveKey(int index)
        {
            if ((uint)index >= KeyList.Count) throw new ArgumentOutOfRangeException(nameof(index));
            KeyList.RemoveAt(index);
        }

        /// <summary>条件に合うキーをすべて削除し、削除した数を返す。</summary>
        public int RemoveKeys(Predicate<Key> match)
        {
            if (match == null) throw new ArgumentNullException(nameof(match));
            return KeyList.RemoveAll(match);
        }

        /// <summary>キーをすべて置き換える（時刻で安定ソートする。同じ時刻のキーも残す）。</summary>
        public void SetKeys(IEnumerable<Key> keys)
        {
            var list = KeyList;
            list.Clear();
            if (keys == null) return;
            foreach (var k in keys)
            {
                ValidateKey(k);
                list.Add(k);
            }
            StableSortByTime(list);
        }

        public void Clear() => KeyList.Clear();

        /// <summary>index のキーの接線をモードに従って更新する。</summary>
        public void UpdateTangents(int index, bool includeFree = true) => TangentRules.UpdateTangents(KeyList, index, includeFree);

        /// <summary>index とその前後のキーの接線を更新する。</summary>
        public void UpdateTangentsAround(int index, bool includeFree = true) => TangentRules.UpdateTangentsAround(KeyList, index, includeFree);

        /// <summary>すべてのキーの接線を更新する（AnimationUtility.UpdateTangentsFromMode(curve) 相当）。</summary>
        public void UpdateAllTangents(bool includeFree = true) => TangentRules.UpdateAllTangents(KeyList, includeFree);

        /// <summary>index のキーの左右の接線モードを設定し、周囲の接線を更新する。</summary>
        public void SetTangentModes(int index, TangentMode left, TangentMode right)
        {
            var keys = KeyList;
            if ((uint)index >= keys.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var k = keys[index];
            k.LeftTangentMode = left;
            k.RightTangentMode = right;
            keys[index] = k;
            UpdateTangentsAround(index);
        }

        public Curve Clone()
        {
            var c = new Curve { m_PreWrapMode = m_PreWrapMode, m_PostWrapMode = m_PostWrapMode };
            c.KeyList.AddRange(KeyList);
            return c;
        }

        public Key[] ToArray() => KeyList.ToArray();

        /// <summary>キーとラップモードが完全に一致するか。</summary>
        public bool ContentEquals(IReadOnlyCurve other)
        {
            if (other == null) return false;
            if (ReferenceEquals(this, other)) return true;
            if (other.PreWrapMode != m_PreWrapMode || other.PostWrapMode != m_PostWrapMode) return false;
            if (other.Count != Count) return false;
            for (int i = 0; i < Count; i++)
                if (!KeyList[i].Equals(other[i])) return false;
            return true;
        }

        private static void ValidateKey(Key key)
        {
            if (float.IsNaN(key.Time) || float.IsInfinity(key.Time))
                throw new ArgumentException("Key time must be finite.", nameof(key));
        }

        private static void StableSortByTime(List<Key> list)
        {
            bool sorted = true;
            for (int i = 1; i < list.Count && sorted; i++) sorted = list[i - 1].Time <= list[i].Time;
            if (sorted) return;
            // OrderBy は安定ソート
            var ordered = System.Linq.Enumerable.ToList(System.Linq.Enumerable.OrderBy(list, k => k.Time));
            list.Clear();
            list.AddRange(ordered);
        }

        public override string ToString() => $"Curve({Count} keys)";
    }
}
