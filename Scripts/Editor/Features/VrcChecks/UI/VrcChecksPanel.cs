using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.VrcChecks.UI
{
    /// <summary>
    /// VRC のチェックのパネル（WP5b、IM9）: PhysBone の Is Animated の範囲、Write Defaults の混在、エミュレーターの状態、
    /// ループと終端、エモート用の検査（基準のポーズ付き）。
    /// 検査は VRC モジュールの検査器とクリップの検査器（<see cref="VrcCheckRunner"/>）で、Fix があれば修正ボタンを出す（Unity の Undo に記録される）。
    /// VRC SDK が無いプロジェクトでも、クリップの検査器（ループ、エモート）があるので出る（<see cref="IsAvailable"/>）。
    /// </summary>
    [DenAniExtension(PanelId, Order = 160)]
    public sealed class VrcChecksPanel : IPanelProvider, IPanelCategory, IEmbeddedPanel
    {
        public const string PanelId = "denani.panel.vrcChecks";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Output;
        /// <summary>「検査」タブ（検証のパネル）の中に並べる。</summary>
        public string HostPanelId => "denani.panel.validation";
        public string TitleKey => "features.panel.vrcChecks";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 160;
        public bool IsAvailable(EditSession session) => session != null && VrcCheckRunner.HasChecks;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context?.Session;
            if (session == null) return root;
            if (!VrcCheckRunner.HasVrcModule) root.Add(FeatureUi.Help(L10n.Get("features.vrc.noModule"), HelpBoxMessageType.Info));

            // 検査
            root.Add(FeatureUi.Header("features.vrc.checks"));
            var issues = new VisualElement();
            root.Add(FeatureUi.Button("features.vrc.run", () =>
            {
                issues.Clear();
                List<ValidationIssue> list;
                try { list = VrcCheckRunner.Run(context.Session); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    issues.Add(FeatureUi.Help(e.Message, HelpBoxMessageType.Error));
                    return;
                }
                if (list.Count == 0) issues.Add(new Label(L10n.Get("features.vrc.noIssues")));
                foreach (var issue in list) issues.Add(IssueRow(context, issue));
            }));
            root.Add(issues);

            // ループとエモート（SDK に依存しない）
            root.Add(FeatureUi.Header("features.vrc.clipChecks"));
            var refClip = new ObjectField(L10n.Get("features.vrc.emoteReference")) { objectType = typeof(AnimationClip), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.vrc.emoteReference") };
            var refTime = new FloatField(L10n.Get("features.vrc.emoteReferenceTime")) { value = 0f, tooltip = FeatureUi.TooltipOf("features.vrc.emoteReferenceTime") };
            var clipIssues = new VisualElement();
            root.Add(refClip);
            root.Add(refTime);
            root.Add(FeatureUi.Button("features.vrc.clipChecksRun", () => RunClipChecks(context, clipIssues, refClip.value as AnimationClip, refTime.value)));
            root.Add(clipIssues);

            // Write Defaults（アバターの Animator のコントローラー。SDK に依存しない）
            root.Add(FeatureUi.Header("features.vrc.wd"));
            var wd = new VisualElement();
            root.Add(FeatureUi.Button("features.vrc.wdScan", () =>
            {
                wd.Clear();
                var report = VrcCheckRunner.ScanAvatarAnimator(context.Session?.Avatar?.Root);
                if (report == null)
                {
                    wd.Add(new Label(L10n.Get("features.vrc.wdNoController")));
                    return;
                }
                wd.Add(new Label(L10n.Format("features.vrc.wdSummary", report.OnCount, report.OffCount)));
                if (report.IsMixed)
                    foreach (var e in report.Minority) wd.Add(new Label("  " + e));
            }));
            root.Add(wd);

            // エミュレーター
            root.Add(FeatureUi.Header("features.vrc.emulators"));
            var emu = new VisualElement();
            root.Add(emu);
            void RefreshEmulators()
            {
                emu.Clear();
                List<Behaviour> active;
                try { active = EmulatorDetector.FindInScenes(); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    active = new List<Behaviour>();
                }
                if (active.Count == 0) emu.Add(new Label(L10n.Get("features.vrc.noEmulators")));
                foreach (var b in active) emu.Add(new Label($"{b.GetType().Name} ({b.gameObject.name})"));
                int suppressed = EmulatorSuppressor.Load().Count;
                if (suppressed > 0)
                {
                    emu.Add(new Label(L10n.Format("features.vrc.suppressed", suppressed)));
                    emu.Add(FeatureUi.Button("features.vrc.restoreEmulators", () =>
                    {
                        EmulatorSuppressor.Restore();
                        RefreshEmulators();
                    }));
                }
            }
            root.Add(FeatureUi.Button("features.vrc.refresh", RefreshEmulators));
            RefreshEmulators();
            return root;
        }

        /// <summary>ループとエモートの検査を実行して一覧に出す（基準のクリップがあれば、エモートの先頭と末尾をそのポーズと比べる）。</summary>
        private static void RunClipChecks(PanelContext context, VisualElement list, AnimationClip reference, float referenceTime)
        {
            list.Clear();
            var session = context.Session;
            if (session == null) return;
            try
            {
                var compiled = session.Compiler.Compile(CompileMode.Save);
                var vctx = new ValidationContext(ValidationStage.Save)
                {
                    AvatarRoot = session.Avatar?.Root,
                    Avatar = session.Avatar,
                    Clip = session.TargetClip,
                    Compiled = compiled,
                    OwnAnimationModeActive = true,
                };
                var issues = ValidationRunner.Run(new IValidator[] { new LoopEndValidator() }, vctx);
                var options = new EmoteCheckOptions();
                if (reference != null) options.ReferencePose = PoseBlend.SampleClip(reference, Mathf.Max(0f, referenceTime), session.Avatar?.Root);
                issues.AddRange(EmoteCheckIssues.Build(EmoteChecks.Analyze(compiled, options), "clipcheck.emote", options));
                if (issues.Count == 0) list.Add(new Label(L10n.Get("features.vrc.noIssues")));
                foreach (var issue in issues) list.Add(IssueRow(context, issue));
                if (!HasCode(issues, LoopChecks.MismatchCode)) return;
                // 「ループ合わせ」（IM8）へ誘導する（実装があるときだけ）
                var channels = new List<ChannelId>();
                foreach (var d in LoopChecks.Analyze(compiled).Mismatches) channels.Add(d.Channel);
                foreach (var launcher in ExtensionRegistry.GetAll<ILoopFitLauncher>())
                {
                    var l = launcher;
                    var b = new Button(() => l.Launch(session, channels)) { text = L10n.Get(l.LabelKey), tooltip = L10n.Get("features.vrc.loopFit.tooltip") };
                    list.Add(b);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                list.Add(FeatureUi.Help(e.Message, HelpBoxMessageType.Error));
            }
        }

        private static bool HasCode(List<ValidationIssue> issues, string code)
        {
            foreach (var i in issues) if (i.Code == code) return true;
            return false;
        }

        private static VisualElement IssueRow(PanelContext context, ValidationIssue issue)
        {
            var type = issue.Severity == ValidationSeverity.Error ? HelpBoxMessageType.Error
                : issue.Severity == ValidationSeverity.Warning ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info;
            var box = FeatureUi.Help(issue.Message, type);
            box.style.flexGrow = 1;
            if (issue.Context != null) box.RegisterCallback<ClickEvent>(_ => EditorGUIUtility.PingObject(issue.Context));
            if (issue.Channel.IsValid)
            {
                box.RegisterCallback<ClickEvent>(_ =>
                {
                    var session = context.Session;
                    if (session != null && session.Document.TryGetTrackByChannel(issue.Channel, out var t))
                        session.Viewport.Selection.SetTracks(new List<TrackId> { t.Id });
                });
            }
            var row = FeatureUi.Row(box);
            row.style.flexWrap = Wrap.NoWrap;
            if (issue.Fix != null)
            {
                row.Add(FeatureUi.Button("features.vrc.fix", () =>
                {
                    try
                    {
                        issue.Fix();
                        context.Notify(L10n.Get("features.vrc.fixed"));
                    }
                    catch (Exception e) { Debug.LogException(e); }
                }));
            }
            return row;
        }
    }
}
