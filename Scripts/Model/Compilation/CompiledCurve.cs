using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using UnityEngine;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>コンパイルの診断の重さ。</summary>
    public enum DiagnosticSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    /// <summary>コンパイルの診断（警告など）。</summary>
    public sealed class CompileDiagnostic
    {
        public CompileDiagnostic(DiagnosticSeverity severity, string code, string message, ChannelId channel = default)
        {
            Severity = severity;
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
            Channel = channel;
        }

        public DiagnosticSeverity Severity { get; }
        /// <summary>機械可読なコード（ローカライズのキーにも使う。例: "compile.easeUnsupported"）。</summary>
        public string Code { get; }
        public string Message { get; }
        /// <summary>対象のチャンネル（無ければ無効な ChannelId）。</summary>
        public ChannelId Channel { get; }

        public override string ToString() => $"[{Severity}] {Code}: {Message}" + (Channel.IsValid ? $" ({Channel})" : "");
    }

    /// <summary>
    /// コンパイル済みのカーブ（不変）。保存できる形のエルミートカーブ。AnimationCurve への変換は Editor.Core の
    /// CompiledClipApplier だけが行う。
    /// </summary>
    public sealed class CompiledCurve
    {
        private static readonly CompileDiagnostic[] s_NoDiagnostics = Array.Empty<CompileDiagnostic>();
        private readonly Key[] m_Keys;
        private readonly CompileDiagnostic[] m_Diagnostics;

        /// <summary>カーブを作る。keys はコピーする（時刻順であること）。</summary>
        public CompiledCurve(ChannelId channel, IReadOnlyList<Key> keys, WrapMode preWrap, WrapMode postWrap, bool isPassthrough = false,
            IEnumerable<CompileDiagnostic> diagnostics = null)
        {
            if (!channel.IsValid) throw new ArgumentException("Invalid channel.", nameof(channel));
            Channel = channel;
            m_Keys = new Key[keys?.Count ?? 0];
            for (int i = 0; i < m_Keys.Length; i++) m_Keys[i] = keys[i];
            PreWrapMode = preWrap;
            PostWrapMode = postWrap;
            IsPassthrough = isPassthrough;
            m_Diagnostics = diagnostics != null ? new List<CompileDiagnostic>(diagnostics).ToArray() : s_NoDiagnostics;
        }

        /// <summary>トラックから作る。</summary>
        public static CompiledCurve FromTrack(IReadOnlyTrack track)
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            return new CompiledCurve(track.Channel, track.Curve.Keys, track.Curve.PreWrapMode, track.Curve.PostWrapMode, track.Passthrough);
        }

        public ChannelId Channel { get; }
        public IReadOnlyList<Key> Keys => m_Keys;
        public int Count => m_Keys.Length;
        public WrapMode PreWrapMode { get; }
        public WrapMode PostWrapMode { get; }
        /// <summary>保存時に書き換えないトラック（ClipWriter は触れない）。</summary>
        public bool IsPassthrough { get; }
        /// <summary>このカーブに付いた診断。</summary>
        public IReadOnlyList<CompileDiagnostic> Diagnostics => m_Diagnostics;

        /// <summary>評価する。</summary>
        public float Evaluate(float time) => CurveEvaluator.Evaluate(m_Keys, time, PreWrapMode, PostWrapMode);

        /// <summary>ステップ評価（キーの間は前のキーの値。<see cref="CurveEvaluator.EvaluateStep(IReadOnlyList{Key}, float, WrapMode, WrapMode)"/>）。</summary>
        public float EvaluateStep(float time) => CurveEvaluator.EvaluateStep(m_Keys, time, PreWrapMode, PostWrapMode);

        /// <summary>キーを差し替えたコピー（診断は引き継ぐ）。</summary>
        public CompiledCurve WithKeys(IReadOnlyList<Key> keys) =>
            new CompiledCurve(Channel, keys, PreWrapMode, PostWrapMode, IsPassthrough, m_Diagnostics);

        /// <summary>診断を加えたコピー。</summary>
        public CompiledCurve WithDiagnostic(CompileDiagnostic diagnostic)
        {
            var list = new List<CompileDiagnostic>(m_Diagnostics) { diagnostic };
            return new CompiledCurve(Channel, m_Keys, PreWrapMode, PostWrapMode, IsPassthrough, list);
        }

        /// <summary>
        /// すべてのキーを階段（Constant。接線 +∞）にしたコピー（ブロッキングのプレビュー用。UI_UX_PLAN.md §4.5）。
        /// Passthrough とキーの無いカーブは自分を返す。値と時刻は変えない。
        /// </summary>
        public CompiledCurve ToStepped()
        {
            if (IsPassthrough || m_Keys.Length == 0) return this;
            // すでに階段、またはキーが 1 つ（値が一定）なら同じインスタンスを返す。作業モードの切り替えで、
            // 変わらないカーブを比べ直したり書き直したりしない（IM10。値は変わらない）
            if (m_Keys.Length == 1 || IsAlreadyStepped()) return this;
            var keys = new Key[m_Keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var k = m_Keys[i];
                k.InTangent = float.PositiveInfinity;
                k.OutTangent = float.PositiveInfinity;
                k.LeftTangentMode = TangentMode.Constant;
                k.RightTangentMode = TangentMode.Constant;
                k.Broken = true;
                k.WeightedMode = WeightedMode.None;
                keys[i] = k;
            }
            return new CompiledCurve(Channel, keys, PreWrapMode, PostWrapMode, false, m_Diagnostics);
        }

        private bool IsAlreadyStepped()
        {
            for (int i = 0; i < m_Keys.Length; i++)
            {
                var k = m_Keys[i];
                if (!float.IsPositiveInfinity(k.InTangent) || !float.IsPositiveInfinity(k.OutTangent) ||
                    k.LeftTangentMode != TangentMode.Constant || k.RightTangentMode != TangentMode.Constant ||
                    !k.Broken || k.WeightedMode != WeightedMode.None) return false;
            }
            return true;
        }

        /// <summary>Curve に変換する（編集やテスト用）。</summary>
        public Curve ToCurve() => new Curve(m_Keys) { PreWrapMode = PreWrapMode, PostWrapMode = PostWrapMode };

        /// <summary>内容（チャンネル、キー、ラップモード、Passthrough、診断のコード）が一致するか。</summary>
        public bool ContentEquals(CompiledCurve other)
        {
            if (other == null) return false;
            if (ReferenceEquals(this, other)) return true;
            if (Channel != other.Channel || PreWrapMode != other.PreWrapMode || PostWrapMode != other.PostWrapMode || IsPassthrough != other.IsPassthrough) return false;
            if (m_Keys.Length != other.m_Keys.Length) return false;
            for (int i = 0; i < m_Keys.Length; i++) if (!m_Keys[i].Equals(other.m_Keys[i])) return false;
            if (m_Diagnostics.Length != other.m_Diagnostics.Length) return false;
            for (int i = 0; i < m_Diagnostics.Length; i++) if (m_Diagnostics[i].Code != other.m_Diagnostics[i].Code) return false;
            return true;
        }

        public override string ToString() => $"CompiledCurve({Channel}, {m_Keys.Length} keys)";
    }
}
