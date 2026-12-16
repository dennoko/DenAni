using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;

namespace Dennokoworks.DenAni.Editor.Features.VrcLink
{
    /// <summary>VRChat の手の形（Animator の GestureLeft / GestureRight の値と同じ並び）。</summary>
    public enum VrcGesture
    {
        Neutral = 0,
        Fist = 1,
        HandOpen = 2,
        Fingerpoint = 3,
        Victory = 4,
        RockNRoll = 5,
        HandGun = 6,
        ThumbsUp = 7,
    }

    /// <summary>
    /// Gesture の手の形のプリセット（P2-VRC-06）。VRChat の 8 つの手の形に対応する指の Muscle の値を作る。
    /// 指の値は UI の指のプリセット（<see cref="FingerPresets"/>）を土台にし、Neutral、RockNRoll、HandGun だけ指ごとに組み合わせる。
    /// 値は Unity の Muscle の正規化値で、左右で同じ。
    /// </summary>
    public static class GesturePresets
    {
        public static readonly VrcGesture[] All =
        {
            VrcGesture.Neutral, VrcGesture.Fist, VrcGesture.HandOpen, VrcGesture.Fingerpoint,
            VrcGesture.Victory, VrcGesture.RockNRoll, VrcGesture.HandGun, VrcGesture.ThumbsUp,
        };

        // 力を抜いた手（Neutral）。指は軽く曲げ、親指は中立
        private static readonly float[] s_RelaxedFinger = { -0.2f, 0f, -0.3f, -0.3f };
        private static readonly float[] s_RelaxedThumb = { 0f, 0f, 0f, 0f };
        // 伸ばした指（指差しの人差し指と同じ）
        private static readonly float[] s_Extended = { 0.9f, 0f, 0.9f, 0.9f };

        /// <summary>片手の指の Muscle の値（左右とも同じ値）。</summary>
        public static List<KeyValuePair<ChannelId, float>> GetValues(VrcGesture gesture, bool left)
        {
            var list = new List<KeyValuePair<ChannelId, float>>();
            for (int f = 0; f < FingerPresets.Fingers.Length; f++)
            {
                for (int s = 0; s < FingerPresets.Segments.Length; s++)
                {
                    if (!MuscleMap.TryGetIndexByClipName(FingerPresets.GetClipName(left, FingerPresets.Fingers[f], FingerPresets.Segments[s]), out int index)) continue;
                    list.Add(new KeyValuePair<ChannelId, float>(ChannelId.Muscle(index), Value(gesture, f, s)));
                }
            }
            return list;
        }

        /// <summary>両手の値（leftGesture / rightGesture のどちらかが null ならその手は含めない）。</summary>
        public static List<KeyValuePair<ChannelId, float>> GetValues(VrcGesture? leftGesture, VrcGesture? rightGesture)
        {
            var list = new List<KeyValuePair<ChannelId, float>>();
            if (leftGesture.HasValue) list.AddRange(GetValues(leftGesture.Value, true));
            if (rightGesture.HasValue) list.AddRange(GetValues(rightGesture.Value, false));
            return list;
        }

        /// <summary>指（0 = 親指 … 4 = 小指）と Muscle（0〜3）の値。</summary>
        public static float Value(VrcGesture gesture, int finger, int segment)
        {
            switch (gesture)
            {
                case VrcGesture.Neutral: return finger == 0 ? s_RelaxedThumb[segment] : s_RelaxedFinger[segment];
                case VrcGesture.Fist: return FingerPresets.GetValue(FingerPreset.Fist, finger, segment);
                case VrcGesture.HandOpen: return FingerPresets.GetValue(FingerPreset.Open, finger, segment);
                case VrcGesture.Fingerpoint: return FingerPresets.GetValue(FingerPreset.Point, finger, segment);
                case VrcGesture.Victory: return FingerPresets.GetValue(FingerPreset.Peace, finger, segment);
                case VrcGesture.ThumbsUp: return FingerPresets.GetValue(FingerPreset.ThumbsUp, finger, segment);
                case VrcGesture.RockNRoll:
                    // 親指は畳み、人差し指と小指を伸ばして、中指と薬指を曲げる
                    if (finger == 1 || finger == 4) return s_Extended[segment];
                    return FingerPresets.GetValue(FingerPreset.Fist, finger, segment);
                case VrcGesture.HandGun:
                    // 親指を立て、人差し指を伸ばして、残りを曲げる
                    if (finger == 0) return FingerPresets.GetValue(FingerPreset.ThumbsUp, finger, segment);
                    if (finger == 1) return s_Extended[segment];
                    return FingerPresets.GetValue(FingerPreset.Fist, finger, segment);
                default: return 0f;
            }
        }
    }
}
