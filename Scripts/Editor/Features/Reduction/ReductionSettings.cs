using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Reduction
{
    /// <summary>保護範囲（タグ denani.protected のマーカー）の扱い（P2-RED-03）。</summary>
    public enum ProtectedRangeMode
    {
        /// <summary>範囲内のキーは削除せず、範囲内のカーブも変えない。</summary>
        Skip = 0,
        /// <summary>範囲内は誤差の上限を <see cref="ReductionSettings.HighPrecisionFactor"/> 倍にして削減する。</summary>
        HighPrecision = 1,
    }

    /// <summary>キー削減の設定（P2-RED-01〜03）。UI（削減ダイアログ）で編集する。</summary>
    [Serializable]
    public sealed class ReductionSettings
    {
        /// <summary>回転の誤差の上限（度。Muscle、クォータニオン、オイラー角）。</summary>
        public float RotationToleranceDegrees = 0.5f;
        /// <summary>位置の誤差の上限（アバターの身長に対する比。0.005 = 0.5%）。</summary>
        public float PositionToleranceRatio = 0.005f;
        /// <summary>スケールの誤差の上限（比。0.005 = 0.5%）。</summary>
        public float ScaleToleranceRatio = 0.005f;
        /// <summary>BlendShape の誤差の上限（0〜100 の値で）。</summary>
        public float BlendShapeTolerance = 0.5f;
        /// <summary>それ以外のプロパティの誤差の上限（値の単位）。</summary>
        public float GenericTolerance = 0.001f;

        public ProtectedRangeMode ProtectedMode = ProtectedRangeMode.Skip;
        /// <summary>HighPrecision のときの誤差の上限の倍率。</summary>
        public float HighPrecisionFactor = 0.1f;

        /// <summary>目の Muscle を除外する（P2-RED-02 の既定）。</summary>
        public bool ExcludeEyes = true;
        /// <summary>顎の Muscle を除外する。</summary>
        public bool ExcludeJaw = true;
        /// <summary>BlendShape（表情）を除外する。</summary>
        public bool ExcludeBlendShapes = true;
        /// <summary>個別に除外するチャンネル。</summary>
        public List<ChannelId> ExcludedChannels = new List<ChannelId>();

        /// <summary>対象のトラックを絞る（null なら全部。選択中のトラックだけを削減するときに使う）。シリアライズしない。</summary>
        [NonSerialized] public Predicate<IReadOnlyTrack> TrackFilter;
        /// <summary>削除してよいキーの時刻の範囲（null なら全体）。範囲外のキーは残す。</summary>
        public bool UseTimeRange;
        public float RangeStart;
        public float RangeEnd;

        public static ReductionSettings Default => new ReductionSettings();

        public ReductionSettings Clone()
        {
            var c = (ReductionSettings)MemberwiseClone();
            c.ExcludedChannels = new List<ChannelId>(ExcludedChannels ?? new List<ChannelId>());
            return c;
        }

        /// <summary>チャンネルを除外するか（トラックの種類による既定の除外と個別の除外）。</summary>
        public bool IsExcluded(ChannelId channel)
        {
            if (ExcludedChannels != null && ExcludedChannels.Contains(channel)) return true;
            if (channel.Kind == ChannelKind.Muscle)
            {
                var bone = MuscleMap.GetBone(channel.Index);
                if (ExcludeEyes && (bone == HumanBodyBones.LeftEye || bone == HumanBodyBones.RightEye)) return true;
                if (ExcludeJaw && bone == HumanBodyBones.Jaw) return true;
            }
            if (channel.Kind == ChannelKind.Binding && ExcludeBlendShapes && channel.Binding.IsBlendShape) return true;
            return false;
        }
    }

    /// <summary>誤差の単位の換算に使うアバターの情報。</summary>
    public sealed class ReductionContext
    {
        /// <summary>アバターの身長（m。位置の誤差の基準）。</summary>
        public float AvatarHeight = 1.5f;
        /// <summary>RootT・IK ゴールの T の 1 単位の長さ（m。= humanScale）。</summary>
        public float HumanScale = 1f;

        public static ReductionContext Default => new ReductionContext();

        /// <summary>セッションのアバターから作る（Head ボーンの高さ ÷ 0.93 を身長とみなす。取れなければ humanScale × 1.8）。</summary>
        public static ReductionContext FromAvatar(AvatarContext avatar)
        {
            var c = new ReductionContext();
            if (avatar == null) return c;
            float hs = avatar.HumanScale;
            if (hs > 0f && !float.IsInfinity(hs)) c.HumanScale = hs;
            c.AvatarHeight = c.HumanScale * 1.8f;
            var animator = avatar.Animator;
            if (animator != null && avatar.IsHumanoid && avatar.Root != null)
            {
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                if (head != null)
                {
                    float h = (head.position.y - avatar.Root.transform.position.y) / 0.93f;
                    if (h > 0.05f) c.AvatarHeight = h;
                }
            }
            return c;
        }

        /// <summary>Muscle の 1 単位の角度（度。既定の可動域の大きいほう）。</summary>
        public static float MuscleDegreesPerUnit(int muscle)
        {
            float a = Mathf.Abs(MuscleMap.GetDefaultMin(muscle));
            float b = Mathf.Abs(MuscleMap.GetDefaultMax(muscle));
            float d = Mathf.Max(a, b);
            return d > 0f ? d : 1f;
        }
    }
}
