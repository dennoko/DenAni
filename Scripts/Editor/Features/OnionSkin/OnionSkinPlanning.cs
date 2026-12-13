using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.OnionSkin
{
    /// <summary>残像のフレームの選び方。</summary>
    public enum OnionSkinStepMode
    {
        /// <summary>現在フレームから <see cref="OnionSkinSettings.Step"/> フレームおき。</summary>
        Frames = 0,
        /// <summary>前後のキーのフレーム。</summary>
        Keys = 1,
    }

    /// <summary>オニオンスキンの設定（P2-ONI-01。UI のツールバーで編集。セッションの外の表示設定）。</summary>
    [Serializable]
    public sealed class OnionSkinSettings
    {
        public bool Enabled;
        /// <summary>過去の残像の数。</summary>
        public int PastCount = 2;
        /// <summary>未来の残像の数。</summary>
        public int FutureCount = 2;
        public OnionSkinStepMode StepMode = OnionSkinStepMode.Frames;
        /// <summary>Frames のときの間隔（フレーム）。</summary>
        public int Step = 2;
        /// <summary>過去の残像の色（既定は青）。</summary>
        public Color PastColor = new Color(0.25f, 0.5f, 1f, 1f);
        /// <summary>未来の残像の色（既定はオレンジ）。</summary>
        public Color FutureColor = new Color(1f, 0.55f, 0.15f, 1f);
        /// <summary>最も近い残像の不透明度。</summary>
        public float BaseAlpha = 0.35f;
        /// <summary>1 つ離れるごとに掛ける不透明度の倍率。</summary>
        public float Falloff = 0.6f;
        /// <summary>1 回の更新で残像の作成に使ってよい時間（ミリ秒）。</summary>
        public float TimeBudgetMilliseconds = 4f;

        public OnionSkinSettings Clone() => (OnionSkinSettings)MemberwiseClone();
    }

    /// <summary>描く残像 1 つ。</summary>
    public readonly struct OnionSkinGhost : IEquatable<OnionSkinGhost>
    {
        public OnionSkinGhost(int frame, int offset, Color color)
        {
            Frame = frame;
            Offset = offset;
            Color = color;
        }

        public int Frame { get; }
        /// <summary>現在フレームからの順番（過去は負、未来は正。-1 / +1 が最も近い）。</summary>
        public int Offset { get; }
        /// <summary>色（a が不透明度）。</summary>
        public Color Color { get; }

        public bool Equals(OnionSkinGhost other) => Frame == other.Frame && Offset == other.Offset && Color == other.Color;
        public override bool Equals(object obj) => obj is OnionSkinGhost o && Equals(o);
        public override int GetHashCode() => Frame * 397 ^ Offset;
        public override string ToString() => $"Ghost(f{Frame}, {Offset:+0;-0}, a={Color.a:0.###})";
    }

    /// <summary>残像のフレームと色を決める（純粋な計算）。</summary>
    public static class OnionSkinPlanner
    {
        /// <summary>
        /// 残像の一覧（近い順に、過去 → 未来）。範囲 0..lengthFrames の外と、現在フレームと重なるものは除く。
        /// keyFrames は StepMode.Keys のときのキーのフレーム（昇順。null なら Frames として扱う）。
        /// </summary>
        public static List<OnionSkinGhost> Plan(int currentFrame, int lengthFrames, OnionSkinSettings settings, IReadOnlyList<int> keyFrames = null)
        {
            var result = new List<OnionSkinGhost>();
            if (settings == null) return result;
            lengthFrames = Math.Max(0, lengthFrames);
            var used = new HashSet<int> { currentFrame };
            bool byKeys = settings.StepMode == OnionSkinStepMode.Keys && keyFrames != null;
            int step = Math.Max(1, settings.Step);

            for (int dir = -1; dir <= 1; dir += 2)
            {
                int count = Math.Max(0, dir < 0 ? settings.PastCount : settings.FutureCount);
                var baseColor = dir < 0 ? settings.PastColor : settings.FutureColor;
                int found = 0;
                int frame = currentFrame;
                int keyCursor = byKeys ? StartIndex(keyFrames, currentFrame, dir) : 0;
                while (found < count)
                {
                    if (byKeys)
                    {
                        if (keyCursor < 0 || keyCursor >= keyFrames.Count) break;
                        frame = keyFrames[keyCursor];
                        keyCursor += dir;
                    }
                    else frame += dir * step;
                    if (frame < 0 || frame > lengthFrames) break;
                    if (!used.Add(frame)) continue;
                    found++;
                    float alpha = Mathf.Clamp01(settings.BaseAlpha * Mathf.Pow(Mathf.Clamp01(settings.Falloff), found - 1));
                    result.Add(new OnionSkinGhost(frame, dir * found, new Color(baseColor.r, baseColor.g, baseColor.b, alpha)));
                }
            }
            return result;
        }

        /// <summary>keyFrames の中で、currentFrame より前（dir=-1）または後（dir=+1）の最も近い位置。</summary>
        private static int StartIndex(IReadOnlyList<int> keyFrames, int currentFrame, int dir)
        {
            if (dir < 0)
            {
                for (int i = keyFrames.Count - 1; i >= 0; i--) if (keyFrames[i] < currentFrame) return i;
                return -1;
            }
            for (int i = 0; i < keyFrames.Count; i++) if (keyFrames[i] > currentFrame) return i;
            return keyFrames.Count;
        }
    }
}
