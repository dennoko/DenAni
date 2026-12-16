using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.Layers
{
    /// <summary>あるチャンネル（またはクォータニオンのグループ）に寄与する 1 つのレイヤー。</summary>
    public readonly struct LayerContribution
    {
        public LayerContribution(AnimationLayer layer, IReadOnlyCurve curve)
        {
            Layer = layer;
            Curve = curve;
        }

        public AnimationLayer Layer { get; }
        /// <summary>スカラーのチャンネルのカーブ（グループの合成では null）。</summary>
        public IReadOnlyCurve Curve { get; }
        public LayerBlendMode Mode => Layer.Properties.Mode;
        /// <summary>固定のウェイト（ウェイトのカーブがあるときは <see cref="WeightAt"/> を使う）。</summary>
        public float Weight => Layer.Properties.Weight;
        /// <summary>time でのウェイト（カーブがあれば評価値）。</summary>
        public float WeightAt(float time) => Layer.Properties.WeightAt(time);
        /// <summary>ウェイトが全時刻で 1（Override の直接コピーが許される）か。</summary>
        public bool IsFullWeight => !Layer.Properties.HasWeightCurve && Layer.Properties.Weight >= 1f;
    }

    /// <summary>
    /// レイヤーの合成の計算（ARCHITECTURE.md §14.1）。LayerFlattenStage（コンパイラ）と MergeLayersOperation が同じ計算を使うので、
    /// プレビュー・保存・統合の結果は一致する。
    /// <list type="bullet">
    /// <item>スカラー: Override は base + (layer − base) × w、Additive は base + w × (layer(t) − layer(ref))</item>
    /// <item>クォータニオンのグループ（RootQ、IK ゴールの Q、m_LocalRotation）: Override は slerp(base, layer, w)、
    ///   Additive は base × (ref⁻¹ × layer)^w</item>
    /// <item>1 つのレイヤー（ベースか、ベースの無いチャンネルでウェイト 1 の Override のレイヤー 1 つ）だけが影響するなら元のキーをそのまま使う。
    ///   それ以外はクリップの fps で 0 フレームから終端（とキーの最後）まで全フレームをサンプリングする（P2-LAY-04）</item>
    /// <item>ベースに無いチャンネルのベースの値は既定値（Muscle・位置は 0、クォータニオンの w とスケールは 1、
    ///   それ以外のバインディングは最初に寄与するレイヤーの参照時刻の値）</item>
    /// </list>
    /// </summary>
    public static class LayerBlender
    {
        /// <summary>
        /// チャンネルに寄与するレイヤーを下から順に集める。include を省略すると <see cref="LayerSetExtension.IsEffective"/> で選ぶ。
        /// </summary>
        public static int GetContributors(LayerSetExtension layers, ChannelId channel, List<LayerContribution> result, Predicate<AnimationLayer> include = null)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (layers == null) return 0;
            int before = result.Count;
            foreach (var layer in layers.Layers)
            {
                if (include != null ? !include(layer) : !layers.IsEffective(layer)) continue;
                if (!layer.Properties.Mask.Includes(channel)) continue;
                if (layer.TryGetCurve(channel, out var curve) && curve.Count > 0) result.Add(new LayerContribution(layer, curve));
            }
            return result.Count - before;
        }

        /// <summary>
        /// クォータニオンのグループ（members は x, y, z, w の順）に寄与するレイヤーを集める。グループのどれかの成分のカーブを持ち、
        /// マスクが含むレイヤーが対象。
        /// </summary>
        public static int GetGroupContributors(LayerSetExtension layers, IReadOnlyList<ChannelId> members, List<LayerContribution> result, Predicate<AnimationLayer> include = null)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (layers == null || members == null || members.Count == 0) return 0;
            int before = result.Count;
            foreach (var layer in layers.Layers)
            {
                if (include != null ? !include(layer) : !layers.IsEffective(layer)) continue;
                if (!layer.Properties.Mask.Includes(members[0])) continue;
                bool any = false;
                foreach (var m in members)
                    if (layer.TryGetCurve(m, out var c) && c.Count > 0) { any = true; break; }
                if (any) result.Add(new LayerContribution(layer, null));
            }
            return result.Count - before;
        }

        /// <summary>1 つのレイヤーを base に重ねた値（スカラー）。</summary>
        public static float ApplyScalar(float baseValue, in LayerContribution c, float time)
        {
            float w = c.WeightAt(time);
            float v = c.Curve.Evaluate(time);
            if (c.Mode == LayerBlendMode.Additive)
            {
                float r = c.Curve.Evaluate(c.Layer.Properties.AdditiveReferenceTime);
                return baseValue + w * (v - r);
            }
            return baseValue + (v - baseValue) * w;
        }

        /// <summary>1 つのレイヤーを base に重ねた回転。</summary>
        public static Quaternion ApplyRotation(Quaternion baseValue, Quaternion layerValue, Quaternion layerReference, LayerBlendMode mode, float weight)
        {
            if (mode == LayerBlendMode.Additive)
            {
                var delta = PoseMath.Mul(PoseMath.Inverse(PoseMath.Normalize(layerReference)), PoseMath.Normalize(layerValue));
                if (delta.w < 0f) delta = PoseMath.Negate(delta);
                return PoseMath.Normalize(PoseMath.Mul(baseValue, PoseMath.Fraction(delta, weight)));
            }
            return PoseMath.Slerp(baseValue, layerValue, weight);
        }

        /// <summary>
        /// ベースに無いチャンネルの既定値。Muscle と位置は 0、クォータニオンの w とスケールは 1、それ以外のバインディングは fallback
        /// （最初に寄与するレイヤーの参照時刻の値）。
        /// </summary>
        public static float DefaultValue(ChannelId channel, float fallback = 0f)
        {
            switch (channel.Kind)
            {
                case ChannelKind.Muscle:
                    return 0f;
                case ChannelKind.Root:
                case ChannelKind.IkGoal:
                    return channel.Component == PoseComponent.QW ? 1f : 0f;
                case ChannelKind.Binding:
                {
                    var p = channel.Binding.PropertyName ?? string.Empty;
                    if (channel.Binding.IsTransform)
                    {
                        if (p.StartsWith("m_LocalScale.", StringComparison.Ordinal)) return 1f;
                        if (p == "m_LocalRotation.w") return 1f;
                        if (p.StartsWith("m_LocalRotation.", StringComparison.Ordinal)) return 0f;
                    }
                    return fallback;
                }
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// スカラーのチャンネルを合成したカーブを作る。baseCurve はベース（無ければ null）。寄与が無ければ baseCurve を返す。
        /// </summary>
        public static CompiledCurve BlendScalar(ChannelId channel, CompiledCurve baseCurve, IReadOnlyList<LayerContribution> contributors,
            float frameRate, int lengthFrames)
        {
            if (contributors == null || contributors.Count == 0) return baseCurve;
            var first = contributors[0];
            if (baseCurve == null && contributors.Count == 1 && first.Mode == LayerBlendMode.Override && first.IsFullWeight)
                return new CompiledCurve(channel, first.Curve.Keys, first.Curve.PreWrapMode, first.Curve.PostWrapMode);

            int last = LastFrame(lengthFrames, frameRate, baseCurve?.Keys, contributors);
            float fallback = baseCurve == null ? first.Curve.Evaluate(first.Layer.Properties.AdditiveReferenceTime) : 0f;
            float def = DefaultValue(channel, fallback);
            bool stepped = baseCurve != null ? IsStepped(baseCurve.Keys) : IsStepped(first.Curve.Keys);

            var keys = new Key[last + 1];
            for (int f = 0; f <= last; f++)
            {
                float t = FrameMath.FrameToTime(f, frameRate);
                float v = baseCurve != null ? baseCurve.Evaluate(t) : def;
                for (int i = 0; i < contributors.Count; i++) v = ApplyScalar(v, contributors[i], t);
                keys[f] = stepped ? ConstantKey(t, v) : new Key(t, v);
            }
            if (!stepped) TangentRules.UpdateAllTangents(keys);
            var pre = baseCurve?.PreWrapMode ?? first.Curve.PreWrapMode;
            var post = baseCurve?.PostWrapMode ?? first.Curve.PostWrapMode;
            return new CompiledCurve(channel, keys, pre, post);
        }

        /// <summary>
        /// クォータニオンのグループ（members は x, y, z, w の順の 4 チャンネル）を合成する。baseCurves はベースの各成分（無ければ null）。
        /// 寄与が無ければ null を返す（何もしない）。結果は 4 成分のカーブ（members と同じ順）。
        /// </summary>
        public static CompiledCurve[] BlendQuaternionGroup(IReadOnlyList<ChannelId> members, IReadOnlyList<CompiledCurve> baseCurves,
            IReadOnlyList<LayerContribution> contributors, float frameRate, int lengthFrames)
        {
            if (members == null || members.Count != 4) throw new ArgumentException("A quaternion group needs 4 members.", nameof(members));
            if (contributors == null || contributors.Count == 0) return null;
            bool baseMissing = true;
            for (int i = 0; i < 4; i++) if (baseCurves != null && baseCurves[i] != null) baseMissing = false;

            var first = contributors[0];
            if (baseMissing && contributors.Count == 1 && first.Mode == LayerBlendMode.Override && first.IsFullWeight)
            {
                var direct = new CompiledCurve[4];
                bool complete = true;
                for (int i = 0; i < 4; i++)
                {
                    if (first.Layer.TryGetCurve(members[i], out var c) && c.Count > 0)
                        direct[i] = new CompiledCurve(members[i], c.Keys, c.PreWrapMode, c.PostWrapMode);
                    else complete = false;
                }
                if (complete) return direct;
            }

            int last = lengthFrames;
            for (int i = 0; i < 4; i++)
            {
                if (baseCurves?[i] != null) last = Math.Max(last, LastKeyFrame(baseCurves[i].Keys, frameRate));
                foreach (var c in contributors)
                    if (c.Layer.TryGetCurve(members[i], out var lc)) last = Math.Max(last, LastKeyFrame(lc.Keys, frameRate));
            }
            last = Math.Max(0, last);

            var keys = new Key[4][];
            for (int i = 0; i < 4; i++) keys[i] = new Key[last + 1];
            for (int f = 0; f <= last; f++)
            {
                float t = FrameMath.FrameToTime(f, frameRate);
                Quaternion q = baseMissing ? PoseMath.Identity : EvaluateBaseQuaternion(baseCurves, t);
                foreach (var c in contributors)
                {
                    var layer = c.Layer;
                    Quaternion lv = EvaluateLayerQuaternion(i => layer.TryGetCurve(members[i], out var lc) && lc.Count > 0 ? lc : null, t);
                    Quaternion lr = c.Mode == LayerBlendMode.Additive
                        ? EvaluateLayerQuaternion(i => layer.TryGetCurve(members[i], out var lc) && lc.Count > 0 ? lc : null, layer.Properties.AdditiveReferenceTime)
                        : PoseMath.Identity;
                    q = ApplyRotation(q, lv, lr, c.Mode, c.WeightAt(t));
                }
                q = PoseMath.Normalize(q);
                keys[0][f] = new Key(t, q.x);
                keys[1][f] = new Key(t, q.y);
                keys[2][f] = new Key(t, q.z);
                keys[3][f] = new Key(t, q.w);
            }

            var result = new CompiledCurve[4];
            for (int i = 0; i < 4; i++)
            {
                TangentRules.UpdateAllTangents(keys[i]);
                WrapMode pre = WrapMode.ClampForever, post = WrapMode.ClampForever;
                if (baseCurves?[i] != null) { pre = baseCurves[i].PreWrapMode; post = baseCurves[i].PostWrapMode; }
                result[i] = new CompiledCurve(members[i], keys[i], pre, post);
            }
            return result;
        }

        private static Quaternion EvaluateBaseQuaternion(IReadOnlyList<CompiledCurve> curves, float t)
        {
            var c = new float[4];
            for (int i = 0; i < 4; i++)
            {
                var curve = curves[i];
                c[i] = curve != null && curve.Count > 0 ? curve.Evaluate(t) : (i == 3 ? 1f : 0f);
            }
            return NormalizeOrIdentity(new Quaternion(c[0], c[1], c[2], c[3]));
        }

        private static Quaternion EvaluateLayerQuaternion(Func<int, IReadOnlyCurve> curves, float t)
        {
            var c = new float[4];
            for (int i = 0; i < 4; i++)
            {
                var curve = curves(i);
                c[i] = curve != null ? CurveEvaluator.Evaluate(curve, t) : (i == 3 ? 1f : 0f);
            }
            return NormalizeOrIdentity(new Quaternion(c[0], c[1], c[2], c[3]));
        }

        private static Quaternion NormalizeOrIdentity(Quaternion q)
        {
            double len = Math.Sqrt((double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w);
            if (len < 1e-8 || double.IsNaN(len)) return PoseMath.Identity;
            return PoseMath.Normalize(q);
        }

        /// <summary>すべてのキーが右側 Constant（階段状）か。</summary>
        public static bool IsStepped(IReadOnlyList<Key> keys)
        {
            if (keys == null || keys.Count == 0) return false;
            foreach (var k in keys) if (k.RightTangentMode != TangentMode.Constant && !float.IsInfinity(k.OutTangent)) return false;
            return true;
        }

        private static Key ConstantKey(float t, float v) =>
            new Key(t, v, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true);

        private static int LastFrame(int lengthFrames, float frameRate, IReadOnlyList<Key> baseKeys, IReadOnlyList<LayerContribution> contributors)
        {
            int last = Math.Max(0, lengthFrames);
            if (baseKeys != null) last = Math.Max(last, LastKeyFrame(baseKeys, frameRate));
            foreach (var c in contributors) if (c.Curve != null) last = Math.Max(last, LastKeyFrame(c.Curve.Keys, frameRate));
            return last;
        }

        private static int LastKeyFrame(IReadOnlyList<Key> keys, float frameRate)
        {
            if (keys == null || keys.Count == 0) return 0;
            double f = FrameMath.TimeToFrame(keys[keys.Count - 1].Time, frameRate);
            return Math.Max(0, (int)Math.Ceiling(f - 1e-3));
        }
    }
}
