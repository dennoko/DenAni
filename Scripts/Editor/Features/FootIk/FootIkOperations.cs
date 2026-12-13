using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;

namespace Dennokoworks.DenAni.Editor.Features.FootIk
{
    /// <summary>FootIk の操作（P2-FIK-01〜03）。UI は設定パネル（FootIk の項目）と、Manual モードの「再生成」ボタンから呼ぶ。</summary>
    public static class FootIkOperations
    {
        public const string BakeLabelKey = "cmd.footik.bake";
        public const string NoSolverKey = "footik.noSolver";
        public const string FailedKey = "footik.failed";

        /// <summary>ドキュメントの設定（無ければ null = 生成しない）。</summary>
        public static FootIkSettingsExtension GetSettings(IReadOnlyClipDocument document) => document?.GetExtension<FootIkSettingsExtension>();

        /// <summary>設定を変えるコマンド（null を渡すと拡張を消す = 生成しない）。</summary>
        public static FeatureOperationResult SetSettings(IReadOnlyClipDocument document, FootIkSettingsExtension settings)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            var current = GetSettings(document);
            if (current == null && settings == null) return FeatureOperationResult.NoChange();
            if (current != null && settings != null && current.Mode == settings.Mode && current.IncludeHands == settings.IncludeHands)
                return FeatureOperationResult.NoChange();
            return FeatureOperationResult.Ok(SetExtensionCommand.Create(document, FootIkSettingsExtension.TypeIdValue, settings));
        }

        /// <summary>
        /// IK ゴールのカーブを今の姿勢（プレビューのコンパイル結果 = レイヤー合成後）から生成して、ドキュメントのトラックに書くコマンドを作る
        /// （Manual モードの再生成。モードに関係なく使える）。solver を省略すると <see cref="FootIkStage.Resolve"/> で求める。
        /// ロック中のトラックは書き換えず Warnings に入れる。
        /// </summary>
        public static FeatureOperationResult BuildBake(IReadOnlyClipDocument document, CompiledClip compiled, IFootIkGoalSolver solver = null, bool? includeHands = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (compiled == null) throw new ArgumentNullException(nameof(compiled));
            solver = solver ?? FootIkStage.Resolve(document);
            if (solver == null) return FeatureOperationResult.Error(NoSolverKey);
            bool hands = includeHands ?? GetSettings(document)?.IncludeHands ?? false;

            float? Evaluate(ChannelId ch, float t) => compiled.TryGetCurve(ch, out var c) && c.Count > 0 ? c.Evaluate(t) : (float?)null;
            var keys = FootIkGenerator.Generate(Evaluate, document.FrameRate, document.LengthFrames, solver, hands);
            if (keys == null) return FeatureOperationResult.Error(FailedKey);

            var composite = new CompositeCommand(BakeLabelKey);
            var setKeys = new SetKeysCommand(BakeLabelKey);
            var result = FeatureOperationResult.Ok(composite);
            var channels = new List<ChannelId>(keys.Keys);
            channels.Sort();
            foreach (var ch in channels)
            {
                result.AffectedChannels.Add(ch);
                if (document.TryGetTrackByChannel(ch, out var track))
                {
                    if (track.Locked || track.Passthrough)
                    {
                        if (!result.Warnings.Contains(Layers.LayerOperations.LockedTrackKey)) result.Warnings.Add(Layers.LayerOperations.LockedTrackKey);
                        continue;
                    }
                    setKeys.Add(document, track.Id, keys[ch]);
                }
                else composite.Add(new AddTrackCommand(ch, new Curve(keys[ch])));
            }
            if (!setKeys.IsEmpty) composite.Add(setKeys);
            return composite.IsEmpty ? FeatureOperationResult.NoChange() : result;
        }

        /// <summary>セッションで再生成を実行する（プレビューのコンパイル結果から）。</summary>
        public static FeatureOperationResult Bake(EditSession session)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            var r = BuildBake(session.Document, session.Compiler.Compile(CompileMode.Preview));
            FeatureOperations.Run(session, r);
            return r;
        }
    }

    /// <summary>
    /// Manual モードで、IK ゴールの生成の後に Muscle / Root が変わったか（「IK ゴールが古い」表示。P2-FIK-03）を追跡する。
    /// セッションの DocumentChanged を購読する。シリアライズしない（ドメインリロードで「古くない」に戻る）。
    /// </summary>
    public sealed class FootIkStaleTracker : IDisposable
    {
        private EditSession m_Session;

        public FootIkStaleTracker(EditSession session)
        {
            m_Session = session ?? throw new ArgumentNullException(nameof(session));
            m_Session.DocumentChanged += OnChanged;
        }

        /// <summary>生成の後に姿勢が変わったか。</summary>
        public bool IsStale { get; private set; }

        /// <summary>状態が変わったときに呼ばれる。</summary>
        public event Action StaleChanged;

        /// <summary>生成した直後に呼ぶ（古くない状態に戻す）。</summary>
        public void MarkFresh() => SetStale(false);

        /// <summary>変更が IK ゴールの元になる姿勢に影響するか。</summary>
        public static bool AffectsGoals(ChangeSet changes)
        {
            if (changes == null) return false;
            if (changes.IsFullReset || changes.LengthChanged) return true;
            foreach (var ch in changes.Channels)
                if (ch.Kind == ChannelKind.Muscle || ch.Kind == ChannelKind.Root) return true;
            foreach (var ext in changes.Extensions)
                if (ext == Layers.LayerSetExtension.TypeIdValue) return true;
            return false;
        }

        private void OnChanged(DocumentChangedEventArgs e)
        {
            if (m_Session == null) return;
            var settings = FootIkOperations.GetSettings(m_Session.Document);
            if (settings == null || settings.Mode != FootIkGenerationMode.Manual) return;
            if (e.Command is CompositeCommand c && c.LabelKey == FootIkOperations.BakeLabelKey) { SetStale(false); return; }
            if (AffectsGoals(e.Changes)) SetStale(true);
        }

        private void SetStale(bool value)
        {
            if (IsStale == value) return;
            IsStale = value;
            StaleChanged?.Invoke();
        }

        public void Dispose()
        {
            if (m_Session != null) m_Session.DocumentChanged -= OnChanged;
            m_Session = null;
        }
    }
}
