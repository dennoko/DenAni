using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>
    /// DocumentCompiler の出力（不変）。保存できる形のエルミートカーブの集合と、クリップの設定・イベント。
    /// プレビュー用クリップ、上書き保存、書き出しは必ずこれを使う。
    /// </summary>
    public sealed class CompiledClip
    {
        private readonly Dictionary<ChannelId, CompiledCurve> m_Curves;
        private readonly HashSet<ChannelId> m_Changed;
        private readonly List<CompileDiagnostic> m_GlobalDiagnostics;
        private List<ChannelId> m_SortedChannels;
        private List<CompileDiagnostic> m_AllDiagnostics;

        internal CompiledClip(IReadOnlyClipDocument document, CompileMode mode, Dictionary<ChannelId, CompiledCurve> curves,
            HashSet<ChannelId> changed, bool isFullRebuild, List<CompileDiagnostic> globalDiagnostics)
        {
            Mode = mode;
            FrameRate = document.FrameRate;
            LengthFrames = document.LengthFrames;
            LengthSeconds = document.LengthSeconds;
            Settings = document.Settings;
            Events = new List<AnimationEventData>(document.Events);
            ObjectReferenceTracks = new List<ObjectReferenceTrack>(document.ObjectReferenceTracks);
            Revision = document.Revision;
            m_Curves = curves;
            m_Changed = changed ?? new HashSet<ChannelId>();
            IsFullRebuild = isFullRebuild;
            m_GlobalDiagnostics = globalDiagnostics ?? new List<CompileDiagnostic>();
        }

        private CompiledClip(CompiledClip source, Dictionary<ChannelId, CompiledCurve> curves, bool isStepped)
        {
            Mode = source.Mode;
            FrameRate = source.FrameRate;
            LengthFrames = source.LengthFrames;
            LengthSeconds = source.LengthSeconds;
            Settings = source.Settings;
            Events = source.Events;
            ObjectReferenceTracks = source.ObjectReferenceTracks;
            Revision = source.Revision;
            m_Curves = curves;
            m_Changed = source.m_Changed;
            IsFullRebuild = source.IsFullRebuild;
            m_GlobalDiagnostics = source.m_GlobalDiagnostics;
            IsStepped = isStepped;
        }

        /// <summary>
        /// すべてのカーブを階段（<see cref="CompiledCurve.ToStepped"/>）にしたコピー（ブロッキングのプレビュー用。UI_UX_PLAN.md §4.5）。
        /// 保存や書き出しには使わないこと。convert を渡すと、カーブごとの変換をそれに任せる（キャッシュ用）。
        /// 設定、イベント、<see cref="ChangedChannels"/>、<see cref="IsFullRebuild"/> は元のものを引き継ぐ。
        /// </summary>
        public CompiledClip WithStepInterpolation(Func<CompiledCurve, CompiledCurve> convert = null)
        {
            var curves = new Dictionary<ChannelId, CompiledCurve>(m_Curves.Count);
            foreach (var kv in m_Curves)
            {
                var c = kv.Value;
                curves[kv.Key] = c.IsPassthrough ? c : (convert != null ? convert(c) : c.ToStepped()) ?? c;
            }
            return new CompiledClip(this, curves, true);
        }

        /// <summary>階段にしたプレビュー用のコピーか（<see cref="WithStepInterpolation"/>）。</summary>
        public bool IsStepped { get; }

        public CompileMode Mode { get; }
        public float FrameRate { get; }
        public int LengthFrames { get; }
        public float LengthSeconds { get; }
        public ClipSettingsData Settings { get; }
        public IReadOnlyList<AnimationEventData> Events { get; }
        /// <summary>ObjectReference カーブ（Passthrough。そのまま書き戻す）。</summary>
        public IReadOnlyList<ObjectReferenceTrack> ObjectReferenceTracks { get; }
        /// <summary>コンパイルしたときのドキュメントの世代番号。</summary>
        public long Revision { get; }

        public IReadOnlyDictionary<ChannelId, CompiledCurve> Curves => m_Curves;
        public int Count => m_Curves.Count;

        /// <summary>ChannelId の順に並べたチャンネル（決定的な出力順）。</summary>
        public IReadOnlyList<ChannelId> Channels
        {
            get
            {
                if (m_SortedChannels == null)
                {
                    m_SortedChannels = new List<ChannelId>(m_Curves.Keys);
                    m_SortedChannels.Sort();
                }
                return m_SortedChannels;
            }
        }

        /// <summary>前回のコンパイルから変わった（作り直した、または消えた）チャンネル。全再構築では全チャンネル。</summary>
        public IReadOnlyCollection<ChannelId> ChangedChannels => m_Changed;

        /// <summary>全再構築の結果か（false なら差分コンパイル）。</summary>
        public bool IsFullRebuild { get; }

        /// <summary>カーブに付いた診断とコンパイル全体の診断。</summary>
        public IReadOnlyList<CompileDiagnostic> Diagnostics
        {
            get
            {
                if (m_AllDiagnostics == null)
                {
                    m_AllDiagnostics = new List<CompileDiagnostic>(m_GlobalDiagnostics);
                    foreach (var ch in Channels) m_AllDiagnostics.AddRange(m_Curves[ch].Diagnostics);
                }
                return m_AllDiagnostics;
            }
        }

        public bool TryGetCurve(ChannelId channel, out CompiledCurve curve) => m_Curves.TryGetValue(channel, out curve);
        public bool Contains(ChannelId channel) => m_Curves.ContainsKey(channel);

        /// <summary>カーブと設定が一致するか（Mode、Revision、ChangedChannels は比べない）。</summary>
        public bool ContentEquals(CompiledClip other, List<string> differences = null)
        {
            if (other == null) { differences?.Add("other is null"); return false; }
            bool ok = true;
            void Diff(string s) { ok = false; differences?.Add(s); }

            if (!FrameRate.Equals(other.FrameRate)) Diff("frameRate");
            if (LengthFrames != other.LengthFrames) Diff("length");
            if (!Settings.Equals(other.Settings)) Diff("settings");
            if (Events.Count != other.Events.Count) Diff("events.count");
            else for (int i = 0; i < Events.Count; i++) if (!Events[i].Equals(other.Events[i])) Diff($"events[{i}]");

            foreach (var kv in m_Curves)
            {
                if (!other.m_Curves.TryGetValue(kv.Key, out var oc)) Diff($"missing in other: {kv.Key}");
                else if (!kv.Value.ContentEquals(oc)) Diff($"curve differs: {kv.Key}");
            }
            foreach (var key in other.m_Curves.Keys)
                if (!m_Curves.ContainsKey(key)) Diff($"extra in other: {key}");
            return ok;
        }
    }
}
