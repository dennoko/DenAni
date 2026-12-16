using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Model.Compilation
{
    /// <summary>差分コンパイルと全コンパイルの一致の検査結果。</summary>
    public sealed class CompileConsistencyReport
    {
        internal CompileConsistencyReport(CompileMode mode, List<string> differences)
        {
            Mode = mode;
            Differences = differences;
        }

        public CompileMode Mode { get; }
        public bool IsConsistent => Differences.Count == 0;
        public IReadOnlyList<string> Differences { get; }

        public override string ToString() => IsConsistent ? $"{Mode}: consistent" : $"{Mode}: {Differences.Count} differences: {string.Join("; ", Differences)}";
    }

    /// <summary>
    /// ClipDocument から CompiledClip を作る唯一の経路。ステージを BakePhase → OrderInPhase の順に実行する。
    /// <para>
    /// 差分コンパイル: <see cref="NotifyChanged"/> で ChangeSet を受け取って蓄積し、次の <see cref="Compile"/> で
    /// 変わったチャンネルだけを各ステージの MapDirty で伝播させて作り直す。キャッシュはモードごと・ステージごとの出力で持つ。
    /// 全体の置き換え（IsFullReset）やフレームレートの変更では全コンパイルする。
    /// </para>
    /// </summary>
    public sealed class DocumentCompiler
    {
        private sealed class ModeCache
        {
            public List<Dictionary<ChannelId, CompiledCurve>> Outputs;
            public ChangeSet Pending = new ChangeSet();
            public CompiledClip Last;
        }

        private readonly IReadOnlyClipDocument m_Document;
        private readonly List<IBakeStage> m_Stages;
        private readonly Dictionary<CompileMode, ModeCache> m_Caches = new Dictionary<CompileMode, ModeCache>();

        /// <summary>ステージの一覧を指定して作る（並べ替えと検査をする）。</summary>
        public DocumentCompiler(IReadOnlyClipDocument document, IEnumerable<IBakeStage> stages)
        {
            m_Document = document ?? throw new ArgumentNullException(nameof(document));
            m_Stages = OrderStages(stages);
        }

        /// <summary>標準ステージ（SourceStage、EaseBakeStage、FinalizeStage）に additionalStages を加えて作る。</summary>
        public static DocumentCompiler CreateDefault(IReadOnlyClipDocument document, IEnumerable<IBakeStage> additionalStages = null)
        {
            var stages = new List<IBakeStage> { new SourceStage(), new EaseBakeStage(), new FinalizeStage() };
            if (additionalStages != null) stages.AddRange(additionalStages);
            return new DocumentCompiler(document, stages);
        }

        /// <summary>
        /// ステージを BakePhase → OrderInPhase の順に並べる。未定義のフェーズ、同じフェーズでの順序の重複、null は ArgumentException。
        /// </summary>
        public static List<IBakeStage> OrderStages(IEnumerable<IBakeStage> stages)
        {
            if (stages == null) throw new ArgumentNullException(nameof(stages));
            var list = new List<IBakeStage>();
            var seen = new Dictionary<(BakePhase, int), IBakeStage>();
            foreach (var s in stages)
            {
                if (s == null) throw new ArgumentException("Stage must not be null.", nameof(stages));
                if (!Enum.IsDefined(typeof(BakePhase), s.Phase))
                    throw new ArgumentException($"Stage {s.GetType().Name} has undefined phase {(int)s.Phase}.", nameof(stages));
                var key = (s.Phase, s.OrderInPhase);
                if (seen.TryGetValue(key, out var other))
                    throw new ArgumentException($"Stages {other.GetType().Name} and {s.GetType().Name} share phase {s.Phase} order {s.OrderInPhase}.", nameof(stages));
                seen[key] = s;
                list.Add(s);
            }
            list.Sort((a, b) =>
            {
                int c = a.Phase.CompareTo(b.Phase);
                return c != 0 ? c : a.OrderInPhase.CompareTo(b.OrderInPhase);
            });
            return list;
        }

        public IReadOnlyClipDocument Document => m_Document;
        /// <summary>実行順のステージ。</summary>
        public IReadOnlyList<IBakeStage> Stages => m_Stages;

        /// <summary>モードのキャッシュがあるか。</summary>
        public bool HasCache(CompileMode mode) => m_Caches.TryGetValue(mode, out var c) && c.Outputs != null;

        /// <summary>ドキュメントの変更を知らせる（全モードの保留中の変更に加える）。</summary>
        public void NotifyChanged(ChangeSet changes)
        {
            if (changes == null || changes.IsEmpty) return;
            foreach (CompileMode mode in Enum.GetValues(typeof(CompileMode)))
                GetCache(mode).Pending.UnionWith(changes);
        }

        /// <summary>すべてのキャッシュを捨てる（次の Compile は全コンパイル）。</summary>
        public void InvalidateAll()
        {
            m_Caches.Clear();
        }

        /// <summary>コンパイルする（キャッシュがあれば差分、無ければ全コンパイル）。</summary>
        public CompiledClip Compile(CompileMode mode)
        {
            var cache = GetCache(mode);
            var pending = cache.Pending;
            bool needFull = cache.Outputs == null || pending.IsFullReset || pending.FrameRateChanged;
            if (needFull) return CompileFull(mode);

            if (pending.IsEmpty && cache.Last != null && cache.Last.Revision == m_Document.Revision)
            {
                // 変更なし。カーブは前回と同じで、変わったチャンネルは空
                var unchanged = new CompiledClip(m_Document, mode, cache.Last.RawCurves(), new HashSet<ChannelId>(), false, new List<CompileDiagnostic>());
                cache.Last = unchanged;
                return unchanged;
            }

            var stages = ActiveStages(mode);
            var diagnostics = new List<CompileDiagnostic>();
            var state = new CompileState(m_Document, mode, pending, diagnostics);
            var newOutputs = new List<Dictionary<ChannelId, CompiledCurve>>(stages.Count);
            var dirty = new HashSet<ChannelId>(pending.Channels);
            var empty = new Dictionary<ChannelId, CompiledCurve>();

            for (int k = 0; k < stages.Count; k++)
            {
                var stage = stages[k];
                var input = k == 0 ? empty : newOutputs[k - 1];
                state.SetCurves(input);
                var dirtyOut = new HashSet<ChannelId>(dirty);
                stage.MapDirty(state, dirty, dirtyOut);

                var work = new Dictionary<ChannelId, CompiledCurve>(cache.Outputs[k]);
                foreach (var ch in dirtyOut)
                {
                    if (input.TryGetValue(ch, out var c)) work[ch] = c;
                    else work.Remove(ch);
                }
                state.SetCurves(work);
                stage.Execute(state, dirtyOut);
                newOutputs.Add(work);
                dirty = dirtyOut;
            }

            var final = newOutputs.Count > 0 ? newOutputs[newOutputs.Count - 1] : new Dictionary<ChannelId, CompiledCurve>();
            cache.Outputs = newOutputs;
            cache.Pending = new ChangeSet();
            var result = new CompiledClip(m_Document, mode, final, dirty, false, diagnostics);
            cache.Last = result;
            return result;
        }

        /// <summary>キャッシュを使わずに全コンパイルし、結果をキャッシュに入れる。</summary>
        public CompiledClip CompileFull(CompileMode mode)
        {
            var cache = GetCache(mode);
            var previous = cache.Last;
            var final = CompileFullInternal(mode, out var outputs, out var diagnostics);
            var changed = new HashSet<ChannelId>(final.Keys);
            if (previous != null) foreach (var ch in previous.Curves.Keys) changed.Add(ch);
            var result = new CompiledClip(m_Document, mode, final, changed, true, diagnostics);
            cache.Outputs = outputs;
            cache.Pending = new ChangeSet();
            cache.Last = result;
            return result;
        }

        private Dictionary<ChannelId, CompiledCurve> CompileFullInternal(CompileMode mode,
            out List<Dictionary<ChannelId, CompiledCurve>> outputs, out List<CompileDiagnostic> diagnostics)
        {
            var stages = ActiveStages(mode);
            diagnostics = new List<CompileDiagnostic>();
            var state = new CompileState(m_Document, mode, null, diagnostics);
            outputs = new List<Dictionary<ChannelId, CompiledCurve>>(stages.Count);
            var dirty = new HashSet<ChannelId>();
            foreach (var t in m_Document.Tracks) dirty.Add(t.Channel);
            var input = new Dictionary<ChannelId, CompiledCurve>();

            foreach (var stage in stages)
            {
                state.SetCurves(input);
                var dirtyOut = new HashSet<ChannelId>(dirty);
                stage.MapDirty(state, dirty, dirtyOut);
                var work = new Dictionary<ChannelId, CompiledCurve>(input);
                state.SetCurves(work);
                stage.Execute(state, dirtyOut);
                outputs.Add(work);
                input = work;
                dirty = dirtyOut;
            }
            return input;
        }

        /// <summary>
        /// デバッグ用: 現在の差分コンパイルの結果と、キャッシュを使わない全コンパイルの結果が一致するかを調べる。
        /// このコンパイラのキャッシュは差分コンパイルで更新されるが、全コンパイルの結果では置き換えない。
        /// </summary>
        public CompileConsistencyReport VerifyIncrementalMatchesFull(CompileMode mode)
        {
            var incremental = Compile(mode);
            var fullCurves = CompileFullInternal(mode, out _, out var diagnostics);
            var full = new CompiledClip(m_Document, mode, fullCurves, null, true, diagnostics);
            var differences = new List<string>();
            incremental.ContentEquals(full, differences);
            return new CompileConsistencyReport(mode, differences);
        }

        private List<IBakeStage> ActiveStages(CompileMode mode)
        {
            var list = new List<IBakeStage>(m_Stages.Count);
            foreach (var s in m_Stages) if (s.RunsIn(mode)) list.Add(s);
            return list;
        }

        private ModeCache GetCache(CompileMode mode)
        {
            if (!m_Caches.TryGetValue(mode, out var c))
            {
                c = new ModeCache();
                m_Caches[mode] = c;
            }
            return c;
        }
    }

    internal static class CompiledClipInternals
    {
        internal static Dictionary<ChannelId, CompiledCurve> RawCurves(this CompiledClip clip)
        {
            var d = new Dictionary<ChannelId, CompiledCurve>(clip.Count);
            foreach (var kv in clip.Curves) d[kv.Key] = kv.Value;
            return d;
        }
    }
}
