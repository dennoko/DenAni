using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>全身図のどの図に置くか。</summary>
    public enum BodyMapRegion
    {
        /// <summary>全身（手指以外）。</summary>
        Body = 0,
        /// <summary>左手の拡大図。</summary>
        LeftHand = 1,
        /// <summary>右手の拡大図。</summary>
        RightHand = 2,
    }

    /// <summary>
    /// 全身図（P1-POSE-10、11。UI_UX_PLAN.md §4.7）の点の配置の表（データ）。
    /// <list type="bullet">
    /// <item>正面図で、アバターと向かい合わせに描く: アバターの左（Left*）は画面の右側（x &gt; 0.5）</item>
    /// <item>座標は図ごとの正規化座標（x は左 → 右、y は上 → 下、どちらも 0〜1）。ピクセルは <see cref="GetCanvasSize"/> を掛ける</item>
    /// <item>手指は全身図の手の横に置く小さな拡大図（左手の図は全身図の右、右手の図は左）</item>
    /// <item>左右対称: Right* の点は Left* の点の x を 1 - x にしたもの</item>
    /// </list>
    /// </summary>
    public static class BodyMapLayout
    {
        /// <summary>全身図の大きさ（ピクセル）。</summary>
        public static readonly Vector2 BodyCanvas = new Vector2(150f, 240f);
        /// <summary>手の拡大図の大きさ（ピクセル）。</summary>
        public static readonly Vector2 HandCanvas = new Vector2(68f, 72f);
        /// <summary>全身図の点の直径（ピクセル）。</summary>
        public const float BodyDotSize = 10f;
        /// <summary>手の拡大図の点の直径（ピクセル）。</summary>
        public const float HandDotSize = 8f;

        // 全身図: 左側（アバターの左 = 画面の右）と中心のボーンをピクセルで書き、右側は鏡に映して作る
        private static readonly (HumanBodyBones bone, float x, float y)[] s_BodyPixels =
        {
            (HumanBodyBones.Head, 75f, 18f),
            (HumanBodyBones.LeftEye, 88f, 12f),
            (HumanBodyBones.Jaw, 75f, 32f),
            (HumanBodyBones.Neck, 75f, 46f),
            (HumanBodyBones.LeftShoulder, 90f, 54f),
            (HumanBodyBones.UpperChest, 75f, 62f),
            (HumanBodyBones.Chest, 75f, 78f),
            (HumanBodyBones.Spine, 75f, 94f),
            (HumanBodyBones.Hips, 75f, 112f),
            (HumanBodyBones.LeftUpperArm, 104f, 62f),
            (HumanBodyBones.LeftLowerArm, 116f, 88f),
            (HumanBodyBones.LeftHand, 128f, 112f),
            (HumanBodyBones.LeftUpperLeg, 88f, 122f),
            (HumanBodyBones.LeftLowerLeg, 92f, 168f),
            (HumanBodyBones.LeftFoot, 95f, 212f),
            (HumanBodyBones.LeftToes, 101f, 228f),
        };

        // 左手の拡大図（手首が下、指先が上。親指は体の中心の側 = 画面の左）
        private static readonly (string finger, float x, float y1, float y2, float y3, float dx)[] s_LeftHandFingers =
        {
            // 親指は斜めに並べる（x は付け根、dx は 1 節ごとの横のずれ）
            ("Thumb", 12f, 54f, 42f, 30f, -3.5f),
            ("Index", 20f, 38f, 25f, 12f, 0f),
            ("Middle", 33f, 36f, 22f, 8f, 0f),
            ("Ring", 46f, 38f, 25f, 12f, 0f),
            ("Little", 59f, 44f, 33f, 22f, 0f),
        };

        private static readonly Dictionary<HumanBodyBones, (BodyMapRegion region, Vector2 position)> s_Table = Build();

        /// <summary>部位の並び（見出しの順）。</summary>
        public static readonly HumanPart[] Parts =
        {
            HumanPart.Body, HumanPart.Head, HumanPart.LeftArm, HumanPart.RightArm,
            HumanPart.LeftLeg, HumanPart.RightLeg, HumanPart.LeftFingers, HumanPart.RightFingers,
        };

        /// <summary>表に載っているボーン（HumanBodyBones の順。LastBone を除く全部）。</summary>
        public static IEnumerable<HumanBodyBones> Bones
        {
            get
            {
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                    if (s_Table.ContainsKey((HumanBodyBones)i)) yield return (HumanBodyBones)i;
            }
        }

        /// <summary>ボーンの図と正規化座標。表に無ければ false。</summary>
        public static bool TryGet(HumanBodyBones bone, out BodyMapRegion region, out Vector2 normalized)
        {
            if (s_Table.TryGetValue(bone, out var e))
            {
                region = e.region;
                normalized = e.position;
                return true;
            }
            region = BodyMapRegion.Body;
            normalized = default;
            return false;
        }

        /// <summary>図の大きさ（ピクセル）。</summary>
        public static Vector2 GetCanvasSize(BodyMapRegion region) => region == BodyMapRegion.Body ? BodyCanvas : HandCanvas;

        /// <summary>図の点の直径（ピクセル）。</summary>
        public static float GetDotSize(BodyMapRegion region) => region == BodyMapRegion.Body ? BodyDotSize : HandDotSize;

        /// <summary>部位に属する、表のボーン（HumanBodyBones の順）。</summary>
        public static List<HumanBodyBones> GetBonesOfPart(HumanPart part)
        {
            var list = new List<HumanBodyBones>();
            foreach (var b in Bones)
            {
                HumanPart p;
                try { p = MuscleMap.GetPartOfBone(b); }
                catch (ArgumentOutOfRangeException) { continue; }
                if (p == part) list.Add(b);
            }
            return list;
        }

        private static Dictionary<HumanBodyBones, (BodyMapRegion, Vector2)> Build()
        {
            var table = new Dictionary<HumanBodyBones, (BodyMapRegion, Vector2)>();
            foreach (var (bone, x, y) in s_BodyPixels)
            {
                var p = new Vector2(x / BodyCanvas.x, y / BodyCanvas.y);
                table[bone] = (BodyMapRegion.Body, p);
                var mirror = MuscleMap.GetMirrorBone(bone);
                if (mirror != bone) table[mirror] = (BodyMapRegion.Body, new Vector2(1f - p.x, p.y));
            }
            string[] segments = { "Proximal", "Intermediate", "Distal" };
            foreach (var (finger, x, y1, y2, y3, dx) in s_LeftHandFingers)
            {
                float[] ys = { y1, y2, y3 };
                for (int s = 0; s < 3; s++)
                {
                    var p = new Vector2((x + dx * s) / HandCanvas.x, ys[s] / HandCanvas.y);
                    var left = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), "Left" + finger + segments[s]);
                    var right = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), "Right" + finger + segments[s]);
                    table[left] = (BodyMapRegion.LeftHand, p);
                    table[right] = (BodyMapRegion.RightHand, new Vector2(1f - p.x, p.y));
                }
            }
            return table;
        }
    }
}
