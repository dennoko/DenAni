using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>指のポーズのプリセット（P1-POSE-09）。</summary>
    public enum FingerPreset
    {
        /// <summary>開き（パー）。</summary>
        Open = 0,
        /// <summary>グー。</summary>
        Fist = 1,
        /// <summary>指差し（人差し指だけ伸ばす）。</summary>
        Point = 2,
        /// <summary>ピース（人差し指と中指を伸ばして開く）。</summary>
        Peace = 3,
        /// <summary>サムズアップ（親指だけ伸ばす）。</summary>
        ThumbsUp = 4,
    }

    /// <summary>
    /// 指のプリセットの値（データ）。指ごとに Muscle の 4 つ（1 Stretched、Spread、2 Stretched、3 Stretched）の値を持つ。
    /// 値は Unity の Muscle の正規化値（-1〜1）。Stretched は負で曲げ、正で伸ばす。Spread は正で指の間を開く。
    /// 左右で同じ値を使う（指の Muscle の反転の符号は正）。
    /// </summary>
    public static class FingerPresets
    {
        /// <summary>指の名前（Muscle のクリップ名の中の名前）。</summary>
        public static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" };
        /// <summary>1 本の指の Muscle（クリップ名の末尾）。</summary>
        public static readonly string[] Segments = { "1 Stretched", "Spread", "2 Stretched", "3 Stretched" };

        /// <summary>プリセットの一覧（UI の並び順）。</summary>
        public static readonly FingerPreset[] All = { FingerPreset.Open, FingerPreset.Fist, FingerPreset.Point, FingerPreset.Peace, FingerPreset.ThumbsUp };

        // 指ごとの値（1 Stretched, Spread, 2 Stretched, 3 Stretched）
        private static readonly float[] s_ThumbOpen = { 0.4f, 0.5f, 0.5f, 0.5f };
        private static readonly float[] s_ThumbFolded = { -0.5f, -0.4f, -0.5f, -0.6f };
        private static readonly float[] s_ThumbUp = { 0.6f, 0.6f, 0.8f, 0.8f };
        private static readonly float[] s_FingerOpen = { 0.9f, 0f, 0.9f, 0.9f };
        private static readonly float[] s_FingerCurled = { -0.7f, 0f, -0.95f, -0.9f };

        private static readonly Dictionary<FingerPreset, float[][]> s_Values = new Dictionary<FingerPreset, float[][]>
        {
            // Thumb, Index, Middle, Ring, Little
            [FingerPreset.Open] = new[]
            {
                s_ThumbOpen, new[] { 0.9f, 0.6f, 0.9f, 0.9f }, new[] { 0.9f, 0.2f, 0.9f, 0.9f },
                new[] { 0.9f, -0.2f, 0.9f, 0.9f }, new[] { 0.9f, -0.6f, 0.9f, 0.9f },
            },
            [FingerPreset.Fist] = new[] { s_ThumbFolded, s_FingerCurled, s_FingerCurled, s_FingerCurled, s_FingerCurled },
            [FingerPreset.Point] = new[] { s_ThumbFolded, s_FingerOpen, s_FingerCurled, s_FingerCurled, s_FingerCurled },
            [FingerPreset.Peace] = new[]
            {
                s_ThumbFolded, new[] { 0.9f, 0.8f, 0.9f, 0.9f }, new[] { 0.9f, -0.8f, 0.9f, 0.9f }, s_FingerCurled, s_FingerCurled,
            },
            [FingerPreset.ThumbsUp] = new[] { s_ThumbUp, s_FingerCurled, s_FingerCurled, s_FingerCurled, s_FingerCurled },
        };

        /// <summary>Muscle のクリップ名（例: "LeftHand.Index.1 Stretched"）。</summary>
        public static string GetClipName(bool left, string finger, string segment) =>
            (left ? "LeftHand." : "RightHand.") + finger + "." + segment;

        /// <summary>プリセットの指（0〜4）と Muscle（0〜3）の値。</summary>
        public static float GetValue(FingerPreset preset, int finger, int segment)
        {
            if (!s_Values.TryGetValue(preset, out var fingers)) throw new ArgumentOutOfRangeException(nameof(preset));
            return fingers[finger][segment];
        }

        /// <summary>片手のプリセットのチャンネルと値（クリップ名が見つからない Muscle は飛ばす）。</summary>
        public static List<KeyValuePair<ChannelId, float>> GetValues(FingerPreset preset, bool left)
        {
            var list = new List<KeyValuePair<ChannelId, float>>();
            for (int f = 0; f < Fingers.Length; f++)
            {
                for (int s = 0; s < Segments.Length; s++)
                {
                    if (!MuscleMap.TryGetIndexByClipName(GetClipName(left, Fingers[f], Segments[s]), out int index)) continue;
                    list.Add(new KeyValuePair<ChannelId, float>(ChannelId.Muscle(index), GetValue(preset, f, s)));
                }
            }
            return list;
        }
    }
}
