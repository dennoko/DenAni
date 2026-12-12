using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>ドキュメントのトラックを作業用の集合へ写す標準ステージ（Source / 0）。</summary>
    public sealed class SourceStage : IBakeStage
    {
        public BakePhase Phase => BakePhase.Source;
        public int OrderInPhase => 0;
        public bool RunsIn(CompileMode mode) => true;

        public void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut)
        {
            dirtyOut.UnionWith(dirtyIn);
        }

        public void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty)
        {
            foreach (var ch in dirty)
            {
                if (state.Document.TryGetTrackByChannel(ch, out var track)) state.Set(CompiledCurve.FromTrack(track));
                else state.Remove(ch);
            }
        }
    }

    /// <summary>
    /// 出力を正規化する標準ステージ（Finalize / 0）。
    /// <list type="bullet">
    /// <item>Constant の強制: GameObject の m_IsActive（と <see cref="ConstantProperties"/>）は全キーを Constant にする</item>
    /// <item>Euler の角度連続化: localEulerAngles* の各成分で、隣のキーとの差が 180° を超えないよう 360° の倍数を足す</item>
    /// <item>クォータニオンの符号連続化: RootQ、IK ゴールの Q、m_LocalRotation で、前のキーとの内積が負なら 4 成分の符号を反転する
    ///   （4 成分のキーの時刻が揃っていないときは警告して何もしない）</item>
    /// <item>KeyEase が None 以外のキー: エラーにせず、Phase 3 で対応する旨の警告を付けてエルミートのまま通す</item>
    /// </list>
    /// 値を変えたキーで、接線モードが自動（Auto / ClampedAuto / Linear）のものは接線を計算し直す。Free の接線は保つ
    /// （クォータニオンの符号反転では Free の接線も反転する）。Passthrough のカーブには触れない。
    /// 段の前に処理を挟みたいときは、Finalize フェーズで負の OrderInPhase を使う（例: Phase 3 の ease → エルミート変換）。
    /// </summary>
    public sealed class FinalizeStage : IBakeStage
    {
        public const string EaseUnsupportedCode = "compile.easeUnsupported";
        public const string QuaternionMisalignedCode = "compile.quaternionKeysMisaligned";

        /// <summary>Constant 補間を強制する GameObject のプロパティ。</summary>
        public static readonly IReadOnlyList<string> ConstantProperties = new[] { "m_IsActive" };

        public BakePhase Phase => BakePhase.Finalize;
        public int OrderInPhase => 0;
        public bool RunsIn(CompileMode mode) => true;

        public void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut)
        {
            dirtyOut.UnionWith(dirtyIn);
            var siblings = new List<ChannelId>(4);
            foreach (var ch in dirtyIn)
            {
                if (!TrackGroupRules.TryClassify(ch, out _, out var kind, out _) || !TrackGroupRules.IsQuaternionKind(kind)) continue;
                siblings.Clear();
                if (TrackGroupRules.TryGetSiblings(ch, siblings)) dirtyOut.UnionWith(siblings);
            }
        }

        public void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty)
        {
            var processedGroups = new HashSet<TrackGroupId>();
            var siblings = new List<ChannelId>(4);
            foreach (var ch in dirty)
            {
                if (!state.TryGet(ch, out var curve) || curve.IsPassthrough) continue;

                bool grouped = TrackGroupRules.TryClassify(ch, out var groupId, out var kind, out _);
                if (grouped && TrackGroupRules.IsQuaternionKind(kind))
                {
                    if (!processedGroups.Add(groupId)) continue;
                    siblings.Clear();
                    TrackGroupRules.TryGetSiblings(ch, siblings);
                    ProcessQuaternionGroup(state, siblings);
                    continue;
                }

                var result = curve;
                if (IsConstantForced(ch)) result = ForceConstant(result);
                else if (grouped && kind == TrackGroupKind.Euler) result = UnwrapEuler(result);
                result = CheckEase(result);
                if (!ReferenceEquals(result, curve)) state.Set(result);
            }
        }

        private static bool IsConstantForced(ChannelId ch)
        {
            if (ch.Kind != ChannelKind.Binding || !ch.Binding.IsGameObject) return false;
            foreach (var p in ConstantProperties) if (ch.Binding.PropertyName == p) return true;
            return false;
        }

        /// <summary>全キーを Constant にする。</summary>
        public static CompiledCurve ForceConstant(CompiledCurve curve)
        {
            bool changed = false;
            var keys = new Key[curve.Count];
            for (int i = 0; i < keys.Length; i++)
            {
                var k = curve.Keys[i];
                var n = k;
                n.LeftTangentMode = TangentMode.Constant;
                n.RightTangentMode = TangentMode.Constant;
                n.Broken = true;
                n.InTangent = float.PositiveInfinity;
                n.OutTangent = float.PositiveInfinity;
                n.WeightedMode = UnityEngine.WeightedMode.None;
                if (!n.Equals(k)) changed = true;
                keys[i] = n;
            }
            return changed ? curve.WithKeys(keys) : curve;
        }

        /// <summary>Euler の角度を連続化する（隣のキーとの差を ±180° 以内にする）。</summary>
        public static CompiledCurve UnwrapEuler(CompiledCurve curve)
        {
            if (curve.Count < 2) return curve;
            var keys = new Key[curve.Count];
            keys[0] = curve.Keys[0];
            bool changed = false;
            for (int i = 1; i < keys.Length; i++)
            {
                var k = curve.Keys[i];
                double diff = k.Value - (double)keys[i - 1].Value;
                double turns = Math.Round(diff / 360.0, MidpointRounding.AwayFromZero);
                if (Math.Abs(diff) > 180.0 && turns != 0)
                {
                    k.Value = (float)(k.Value - turns * 360.0);
                    changed = true;
                }
                keys[i] = k;
            }
            if (!changed) return curve;
            TangentRules.UpdateAllTangents(keys, includeFree: false);
            return curve.WithKeys(keys);
        }

        private static CompiledCurve CheckEase(CompiledCurve curve)
        {
            foreach (var k in curve.Keys)
            {
                if (!k.Ease.IsNone)
                {
                    return curve.WithDiagnostic(new CompileDiagnostic(DiagnosticSeverity.Warning, EaseUnsupportedCode,
                        "KeyEase is not supported until Phase 3. The curve is compiled as Hermite.", curve.Channel));
                }
            }
            return curve;
        }

        private static void ProcessQuaternionGroup(CompileState state, List<ChannelId> members)
        {
            var curves = new CompiledCurve[members.Count];
            int present = 0;
            for (int i = 0; i < members.Count; i++)
            {
                if (state.TryGet(members[i], out curves[i]) && !curves[i].IsPassthrough) present++;
                else curves[i] = null;
            }
            if (present == 0) return;

            // ease の警告は各成分に付ける
            for (int i = 0; i < curves.Length; i++)
            {
                if (curves[i] == null) continue;
                var checkedCurve = CheckEase(curves[i]);
                if (!ReferenceEquals(checkedCurve, curves[i])) { curves[i] = checkedCurve; state.Set(checkedCurve); }
            }

            if (present != members.Count || !KeysAligned(curves))
            {
                // 成分が欠けているか時刻が揃っていない: 連続化できない
                for (int i = 0; i < curves.Length; i++)
                {
                    if (curves[i] == null || curves[i].Count < 2) continue;
                    state.Set(curves[i].WithDiagnostic(new CompileDiagnostic(DiagnosticSeverity.Warning, QuaternionMisalignedCode,
                        "Quaternion components are incomplete or their key times are not aligned; sign continuity was not applied.", curves[i].Channel)));
                }
                return;
            }

            int count = curves[0].Count;
            if (count < 2) return;
            var keys = new Key[curves.Length][];
            for (int c = 0; c < curves.Length; c++)
            {
                keys[c] = new Key[count];
                for (int i = 0; i < count; i++) keys[c][i] = curves[c].Keys[i];
            }

            bool changed = false;
            for (int i = 1; i < count; i++)
            {
                double dot = 0;
                for (int c = 0; c < curves.Length; c++) dot += (double)keys[c][i - 1].Value * keys[c][i].Value;
                if (dot < 0)
                {
                    changed = true;
                    for (int c = 0; c < curves.Length; c++)
                    {
                        var k = keys[c][i];
                        k.Value = -k.Value;
                        if (!float.IsInfinity(k.InTangent)) k.InTangent = -k.InTangent;
                        if (!float.IsInfinity(k.OutTangent)) k.OutTangent = -k.OutTangent;
                        keys[c][i] = k;
                    }
                }
            }
            if (!changed) return;
            for (int c = 0; c < curves.Length; c++)
            {
                TangentRules.UpdateAllTangents(keys[c], includeFree: false);
                state.Set(curves[c].WithKeys(keys[c]));
            }
        }

        private static bool KeysAligned(CompiledCurve[] curves)
        {
            int count = curves[0].Count;
            for (int c = 1; c < curves.Length; c++)
            {
                if (curves[c].Count != count) return false;
                for (int i = 0; i < count; i++)
                    if (Math.Abs(curves[c].Keys[i].Time - curves[0].Keys[i].Time) > 1e-6f) return false;
            }
            return true;
        }
    }
}
