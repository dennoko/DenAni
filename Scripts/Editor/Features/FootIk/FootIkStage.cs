using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Features.FootIk
{
    /// <summary>
    /// IK ゴールのカーブを生成するステージ（BakePhase.Derived / 0、Save と Export だけ。ARCHITECTURE.md §6.1 の唯一の WYSIWYG の例外）。
    /// ドキュメントの <see cref="FootIkSettingsExtension"/> が AutoOnSave のときだけ、確定した Muscle / Root（レイヤー合成の後）から
    /// 毎フレームの IK ゴールを作り、ドキュメントの IK ゴールのトラックを置き換える。
    /// <para>
    /// 姿勢変換器はドキュメントに結び付けて解決する（<see cref="Bind"/> → <see cref="SolverResolver"/>。既定は今のセッションの
    /// アバターの <see cref="FootIkAvatarService"/>）。見つからなければ何もせず、診断 "footik.noSolver" を出す。
    /// ステージ自体は状態を持たない（全セッションで共有する）。
    /// </para>
    /// </summary>
    [DenAniExtension("features.footIk", Order = 0)]
    public sealed class FootIkStage : IBakeStage
    {
        public const string NoSolverCode = "footik.noSolver";
        public const string FailedCode = "footik.failed";

        private sealed class Holder
        {
            public IFootIkGoalSolver Solver;
        }

        private static readonly ConditionalWeakTable<IReadOnlyClipDocument, Holder> s_Bindings = new ConditionalWeakTable<IReadOnlyClipDocument, Holder>();

        /// <summary>
        /// <see cref="Bind"/> されていないドキュメントの変換器の解決（既定: 今のセッションのドキュメントなら、そのアバターの FootIkAvatarService）。
        /// </summary>
        public static Func<IReadOnlyClipDocument, IFootIkGoalSolver> SolverResolver { get; set; } = DefaultResolve;

        /// <summary>ドキュメントに変換器を結び付ける（テストや、セッション以外でのコンパイル用）。Dispose で外す。</summary>
        public static IDisposable Bind(IReadOnlyClipDocument document, IFootIkGoalSolver solver)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            s_Bindings.Remove(document);
            s_Bindings.Add(document, new Holder { Solver = solver });
            return new Unbinder(document);
        }

        /// <summary>ドキュメントの変換器を求める（無ければ null）。</summary>
        public static IFootIkGoalSolver Resolve(IReadOnlyClipDocument document)
        {
            if (document == null) return null;
            if (s_Bindings.TryGetValue(document, out var h)) return h.Solver;
            try { return SolverResolver?.Invoke(document); }
            catch (Exception e)
            {
                Debug.LogException(e);
                return null;
            }
        }

        private static IFootIkGoalSolver DefaultResolve(IReadOnlyClipDocument document)
        {
            var session = SessionService.Current;
            if (session == null || !ReferenceEquals(session.Document, document)) return null;
            return session.Avatar?.GetService<FootIkAvatarService>()?.Solver;
        }

        public BakePhase Phase => BakePhase.Derived;
        public int OrderInPhase => 0;
        public bool RunsIn(CompileMode mode) => mode != CompileMode.Preview;

        public void MapDirty(CompileState state, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut)
        {
            var ext = state.Document.GetExtension<FootIkSettingsExtension>();
            var changes = state.Changes;
            bool extChanged = !state.IsFullCompile && Contains(changes.Extensions, FootIkSettingsExtension.TypeIdValue);
            if (ext == null && !extChanged) return;
            bool regenerate = state.IsFullCompile || extChanged || changes.IsFullReset || changes.LengthChanged;
            if (!regenerate)
            {
                foreach (var ch in dirtyIn)
                {
                    if (ch.IsHumanoid) { regenerate = true; break; }
                }
            }
            if (regenerate) dirtyOut.UnionWith(FootIkGenerator.AllGoalChannels);
        }

        public void Execute(CompileState state, IReadOnlyCollection<ChannelId> dirty)
        {
            var ext = state.Document.GetExtension<FootIkSettingsExtension>();
            if (ext == null || ext.Mode != FootIkGenerationMode.AutoOnSave) return;

            var targets = new List<ChannelId>();
            var dirtySet = dirty as ISet<ChannelId> ?? new HashSet<ChannelId>(dirty);
            foreach (var g in FootIkGenerator.GetGoals(ext.IncludeHands))
                foreach (var ch in FootIkGenerator.GoalChannels(g))
                    if (dirtySet.Contains(ch)) targets.Add(ch);
            if (targets.Count == 0) return;

            var solver = Resolve(state.Document);
            if (solver == null)
            {
                state.AddDiagnostic(new CompileDiagnostic(DiagnosticSeverity.Info, NoSolverCode, "No humanoid pose converter is available; IK goal curves were not generated."));
                return;
            }

            float? Evaluate(ChannelId ch, float t) => state.TryGet(ch, out var c) && c.Count > 0 ? c.Evaluate(t) : (float?)null;
            Dictionary<ChannelId, Key[]> keys;
            try { keys = FootIkGenerator.Generate(Evaluate, state.Document.FrameRate, state.Document.LengthFrames, solver, ext.IncludeHands); }
            catch (Exception e)
            {
                Debug.LogException(e);
                keys = null;
            }
            if (keys == null)
            {
                state.AddDiagnostic(new CompileDiagnostic(DiagnosticSeverity.Warning, FailedCode, "Failed to generate IK goal curves."));
                return;
            }
            foreach (var ch in targets)
            {
                if (!keys.TryGetValue(ch, out var k)) continue;
                state.Set(new CompiledCurve(ch, k, WrapMode.ClampForever, WrapMode.ClampForever));
            }
        }

        private static bool Contains(IReadOnlyCollection<string> set, string value)
        {
            if (set == null) return false;
            foreach (var s in set) if (s == value) return true;
            return false;
        }

        private sealed class Unbinder : IDisposable
        {
            private IReadOnlyClipDocument m_Document;

            public Unbinder(IReadOnlyClipDocument document) { m_Document = document; }

            public void Dispose()
            {
                if (m_Document == null) return;
                s_Bindings.Remove(m_Document);
                m_Document = null;
            }
        }
    }

    /// <summary>
    /// アバターに付随する FootIk の変換器（Humanoid のアバターだけ）。セッションの開始・再開で作られ、中断・終了で破棄される。
    /// </summary>
    public sealed class FootIkAvatarService : IAvatarService
    {
        /// <summary>ownsConverter が true なら、破棄のときに変換器も破棄する（共有の変換器を使うなら false）。</summary>
        public FootIkAvatarService(IHumanoidPoseConverter converter, float humanScale, bool ownsConverter = true)
        {
            Solver = new ConverterFootIkGoalSolver(converter, humanScale, ownsConverter);
            OwnsConverter = ownsConverter;
        }

        /// <summary>自分で作った変換器か（false なら Core の HumanoidPoseService と共有している）。</summary>
        public bool OwnsConverter { get; }

        public ConverterFootIkGoalSolver Solver { get; private set; }

        public void Dispose()
        {
            Solver?.Dispose();
            Solver = null;
        }
    }

    /// <summary><see cref="FootIkAvatarService"/> のファクトリ（ExtensionRegistry に自動登録される）。</summary>
    [DenAniExtension("features.footIk.service", Order = 100)]
    public sealed class FootIkAvatarServiceFactory : IAvatarServiceFactory
    {
        public Type ServiceType => typeof(FootIkAvatarService);

        public bool IsSupported(AvatarContext avatar) => avatar != null && avatar.IsHumanoid && avatar.Animator != null && avatar.AvatarAsset != null;

        /// <summary>
        /// サービスを作る。Core の <see cref="HumanoidPoseService"/>（Order 0 で先に作られる）があれば、その変換器を共有する（WP5b）。
        /// 無ければ自分で作る。
        /// </summary>
        public IAvatarService Create(AvatarContext avatar)
        {
            var shared = avatar.GetService<HumanoidPoseService>();
            if (shared != null && !shared.IsDisposed) return new FootIkAvatarService(shared.Converter, avatar.HumanScale, ownsConverter: false);
            var converter = ProxyPoseConverter.Create(avatar.Animator);
            try { return new FootIkAvatarService(converter, avatar.HumanScale); }
            catch
            {
                converter.Dispose();
                throw;
            }
        }
    }
}
