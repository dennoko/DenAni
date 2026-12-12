using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>
    /// ステージが読み書きする作業用の状態。チャンネル → コンパイル済みカーブの集合と、コンパイルの文脈を持つ。
    /// </summary>
    public sealed class CompileState
    {
        private Dictionary<ChannelId, CompiledCurve> m_Curves;
        private readonly List<CompileDiagnostic> m_Diagnostics;

        internal CompileState(IReadOnlyClipDocument document, CompileMode mode, ChangeSet changes, List<CompileDiagnostic> diagnostics)
        {
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Mode = mode;
            Changes = changes;
            m_Diagnostics = diagnostics ?? new List<CompileDiagnostic>();
            m_Curves = new Dictionary<ChannelId, CompiledCurve>();
        }

        public IReadOnlyClipDocument Document { get; }
        public CompileMode Mode { get; }
        /// <summary>差分コンパイルの元になった変更。全コンパイルでは null。</summary>
        public ChangeSet Changes { get; }
        /// <summary>全コンパイルか。</summary>
        public bool IsFullCompile => Changes == null;

        /// <summary>現在のチャンネルの集合（MapDirty では前の段の出力、Execute では作業中の出力）。</summary>
        public IReadOnlyDictionary<ChannelId, CompiledCurve> Curves => m_Curves;
        public IEnumerable<ChannelId> Channels => m_Curves.Keys;

        public bool Contains(ChannelId channel) => m_Curves.ContainsKey(channel);
        public bool TryGet(ChannelId channel, out CompiledCurve curve) => m_Curves.TryGetValue(channel, out curve);
        public CompiledCurve Get(ChannelId channel) => m_Curves.TryGetValue(channel, out var c) ? c : null;

        /// <summary>チャンネルの出力を設定する。</summary>
        public void Set(CompiledCurve curve)
        {
            if (curve == null) throw new ArgumentNullException(nameof(curve));
            m_Curves[curve.Channel] = curve;
        }

        /// <summary>チャンネルを出力から除く。</summary>
        public bool Remove(ChannelId channel) => m_Curves.Remove(channel);

        /// <summary>
        /// このコンパイルの実行に関する診断を加える。チャンネルに結び付く診断は CompiledCurve.WithDiagnostic で
        /// カーブに付けること（差分コンパイルで、作り直さないチャンネルの診断も保たれるように）。
        /// </summary>
        public void AddDiagnostic(CompileDiagnostic diagnostic)
        {
            if (diagnostic != null) m_Diagnostics.Add(diagnostic);
        }

        internal void SetCurves(Dictionary<ChannelId, CompiledCurve> curves) => m_Curves = curves;
        internal Dictionary<ChannelId, CompiledCurve> RawCurves => m_Curves;
    }
}
