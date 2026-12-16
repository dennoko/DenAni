using System;
using System.Collections.Generic;

namespace Dennokoworks.DenAni.Model.Document
{
    /// <summary>名前付きの ease（プリセット）。値は <see cref="KeyEase"/> の 4 点ベジェで、ドキュメントには ease の値だけを保存する。</summary>
    public readonly struct EasePreset
    {
        public EasePreset(string id, KeyEase ease)
        {
            Id = id;
            Ease = ease;
        }

        /// <summary>安定した識別子（ローカライズのキーは <c>ease.preset.{Id}</c>）。</summary>
        public string Id { get; }
        public KeyEase Ease { get; }
    }

    /// <summary>
    /// ease のプリセットの表（Blender / easings.net の名前付きカーブを 4 点ベジェにしたもの）。
    /// None はプリセットではなく「ease なし」（エルミートのまま）。Linear は区間を直線の時間で進める（接線の影響を受けない）。
    /// Bounce は 1 本のベジェでは再現できないので、行き過ぎて戻る形の近似。
    /// </summary>
    public static class EasePresets
    {
        public const string IdNone = "none";
        public const string IdLinear = "linear";
        public const string IdHold = "hold";

        private static readonly EasePreset[] s_All =
        {
            new EasePreset(IdLinear, KeyEase.CubicBezier(0f, 0f, 1f, 1f)),
            new EasePreset("inSine", KeyEase.CubicBezier(0.12f, 0f, 0.39f, 0f)),
            new EasePreset("outSine", KeyEase.CubicBezier(0.61f, 1f, 0.88f, 1f)),
            new EasePreset("inOutSine", KeyEase.CubicBezier(0.37f, 0f, 0.63f, 1f)),
            new EasePreset("inQuad", KeyEase.CubicBezier(0.11f, 0f, 0.5f, 0f)),
            new EasePreset("outQuad", KeyEase.CubicBezier(0.5f, 1f, 0.89f, 1f)),
            new EasePreset("inOutQuad", KeyEase.CubicBezier(0.45f, 0f, 0.55f, 1f)),
            new EasePreset("inCubic", KeyEase.CubicBezier(0.32f, 0f, 0.67f, 0f)),
            new EasePreset("outCubic", KeyEase.CubicBezier(0.33f, 1f, 0.68f, 1f)),
            new EasePreset("inOutCubic", KeyEase.CubicBezier(0.65f, 0f, 0.35f, 1f)),
            new EasePreset("inBack", KeyEase.CubicBezier(0.36f, 0f, 0.66f, -0.56f)),
            new EasePreset("outBack", KeyEase.CubicBezier(0.34f, 1.56f, 0.64f, 1f)),
            new EasePreset("inOutBack", KeyEase.CubicBezier(0.68f, -0.6f, 0.32f, 1.6f)),
            new EasePreset("inBounce", KeyEase.CubicBezier(0.5f, 0f, 0.7f, -0.6f)),
            new EasePreset("outBounce", KeyEase.CubicBezier(0.3f, 1.6f, 0.5f, 1f)),
            new EasePreset(IdHold, KeyEase.Hold),
        };

        /// <summary>メニューに並べるプリセット（Linear から Hold まで。None は含まない）。</summary>
        public static IReadOnlyList<EasePreset> All => s_All;

        /// <summary>id からプリセットの ease を得る（"none" は <see cref="KeyEase.None"/>）。</summary>
        public static bool TryGet(string id, out KeyEase ease)
        {
            ease = KeyEase.None;
            if (id == IdNone) return true;
            foreach (var p in s_All)
                if (p.Id == id) { ease = p.Ease; return true; }
            return false;
        }

        /// <summary>ease がプリセットのどれかと（制御点が 1e-3 以内で）一致するときその id。None は "none"。一致しなければ null（カスタム）。</summary>
        public static string FindId(KeyEase ease)
        {
            if (ease.IsNone) return IdNone;
            foreach (var p in s_All)
            {
                if (p.Ease.Kind != ease.Kind) continue;
                if (ease.Kind == EaseKind.Hold) return p.Id;
                if (Math.Abs(p.Ease.X1 - ease.X1) < 1e-3f && Math.Abs(p.Ease.Y1 - ease.Y1) < 1e-3f &&
                    Math.Abs(p.Ease.X2 - ease.X2) < 1e-3f && Math.Abs(p.Ease.Y2 - ease.Y2) < 1e-3f) return p.Id;
            }
            return null;
        }
    }
}
