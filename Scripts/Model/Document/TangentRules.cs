using System;
using System.Collections.Generic;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>
    /// 接線モードから接線を計算する規則（Unity の AnimationUtility.UpdateTangentsFromMode を再現する）。
    /// <list type="bullet">
    /// <item>Linear: 隣のキーへの傾き（端の外側は変更しない）</item>
    /// <item>ClampedAuto: 端のキーは 0。中間のキーは、前後の値の差の符号が異なる（極値）か一方が 0 なら 0。
    ///   そうでなければ前後のキーを結ぶ傾き（時間で重み付けした中心差分）を、オーバーシュートしないように
    ///   左右の区間の傾きの 3 倍以下に制限したもの</item>
    /// <item>Auto（旧来）: 端のキーは隣のキーへの傾き。中間のキーは左右の区間の傾きの単純平均（AnimationCurve.SmoothTangents(i, 0) と同じ）</item>
    /// <item>Free: 左右とも Free で Broken でなければ out = in</item>
    /// <item>Constant: 接線を +∞ にする</item>
    /// </list>
    /// 片側だけが Auto 系でも、左右の両方の接線を更新する（Unity と同じ）。
    /// Unity の実装はネイティブで非公開のため、ClampedAuto / Auto の中間キーの式は公開仕様と挙動からの再構成である。
    /// Unity との一致はテスト（AnimationUtility との比較）で確かめる。
    /// </summary>
    public static class TangentRules
    {
        /// <summary>
        /// index のキーの接線をモードに従って更新する。includeFree が false なら Free の規則（out = in）を適用しない。
        /// </summary>
        public static void UpdateTangents(IList<Key> keys, int index, bool includeFree = true)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            if (index < 0 || index >= keys.Count) return;

            var key = keys[index];
            var left = key.LeftTangentMode;
            var right = key.RightTangentMode;
            int n = keys.Count;

            if (left == TangentMode.Linear && index >= 1)
                key.InTangent = LinearTangent(keys[index], keys[index - 1]);
            if (right == TangentMode.Linear && index + 1 < n)
                key.OutTangent = LinearTangent(keys[index], keys[index + 1]);

            // Auto 系は片側だけでも左右の両方を書き換える（Unity と同じ。Unity 上の比較テストで確認）
            if (left == TangentMode.ClampedAuto || right == TangentMode.ClampedAuto)
            {
                float t = ClampedAutoTangent(keys, index);
                key.InTangent = t;
                key.OutTangent = t;
            }

            if (left == TangentMode.Auto || right == TangentMode.Auto)
            {
                float t = AutoTangent(keys, index);
                key.InTangent = t;
                key.OutTangent = t;
            }

            if (includeFree && left == TangentMode.Free && right == TangentMode.Free && !key.Broken)
                key.OutTangent = key.InTangent;

            if (left == TangentMode.Constant) key.InTangent = float.PositiveInfinity;
            if (right == TangentMode.Constant) key.OutTangent = float.PositiveInfinity;

            keys[index] = key;
        }

        /// <summary>index とその前後 1 つのキーを更新する（キーの追加・移動・値の変更の後に使う）。</summary>
        public static void UpdateTangentsAround(IList<Key> keys, int index, bool includeFree = true)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            for (int i = index - 1; i <= index + 1; i++) UpdateTangents(keys, i, includeFree);
        }

        /// <summary>すべてのキーを更新する。</summary>
        public static void UpdateAllTangents(IList<Key> keys, bool includeFree = true)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            for (int i = 0; i < keys.Count; i++) UpdateTangents(keys, i, includeFree);
        }

        /// <summary>2 つのキーを結ぶ傾き（時間差がほぼ 0 なら 0）。</summary>
        public static float LinearTangent(Key from, Key to)
        {
            float dt = from.Time - to.Time;
            if (Approximately(dt, 0f)) return 0f;
            return (from.Value - to.Value) / dt;
        }

        /// <summary>ClampedAuto の接線。</summary>
        public static float ClampedAutoTangent(IList<Key> keys, int index)
        {
            int n = keys.Count;
            if (n < 2 || index <= 0 || index >= n - 1) return 0f;

            var prev = keys[index - 1];
            var key = keys[index];
            var next = keys[index + 1];
            float dt1 = key.Time - prev.Time;
            float dt2 = next.Time - key.Time;
            float dv1 = key.Value - prev.Value;
            float dv2 = next.Value - key.Value;
            if (dt1 <= 0f || dt2 <= 0f) return 0f;
            // 極値、または片側が平坦ならフラットにする（オーバーシュートしない）
            if (dv1 * dv2 <= 0f) return 0f;

            float m1 = dv1 / dt1;
            float m2 = dv2 / dt2;
            float slope = (next.Value - prev.Value) / (dt1 + dt2);
            // エルミートの制御点（重み 1/3）が隣の値を超えないように制限する
            float limit = 3f * Math.Min(Math.Abs(m1), Math.Abs(m2));
            if (Math.Abs(slope) > limit) slope = Math.Sign(slope) * limit;
            return slope;
        }

        /// <summary>Auto（旧来）の接線。端のキーは隣のキーへの傾き（AnimationCurve.SmoothTangents と同じ）。</summary>
        public static float AutoTangent(IList<Key> keys, int index)
        {
            int n = keys.Count;
            if (n < 2 || index < 0 || index >= n) return 0f;
            if (index == 0) return SafeSlope(keys[1].Value - keys[0].Value, keys[1].Time - keys[0].Time);
            if (index == n - 1) return SafeSlope(keys[n - 1].Value - keys[n - 2].Value, keys[n - 1].Time - keys[n - 2].Time);
            var prev = keys[index - 1];
            var key = keys[index];
            var next = keys[index + 1];
            float m1 = SafeSlope(key.Value - prev.Value, key.Time - prev.Time);
            float m2 = SafeSlope(next.Value - key.Value, next.Time - key.Time);
            return 0.5f * m1 + 0.5f * m2;
        }

        private static float SafeSlope(float dv, float dt) => Approximately(dt, 0f) ? 0f : dv / dt;

        // UnityEngine.Mathf.Approximately と同じ判定
        private static bool Approximately(float a, float b)
        {
            return Math.Abs(b - a) < Math.Max(1E-06f * Math.Max(Math.Abs(a), Math.Abs(b)), float.Epsilon * 8f);
        }
    }
}
