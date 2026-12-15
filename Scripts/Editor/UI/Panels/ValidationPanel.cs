using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// 検査結果のパネル（ARCHITECTURE.md §11.1）: 保存時の検査器（<see cref="IValidator"/>）を今の内容で実行した結果、
    /// 最後の保存の結果、セッションの通知を一覧にする。チャンネルのある項目はクリックでそのトラックを選び、Fix があれば修正ボタンを出す。
    /// </summary>
    [DenAniExtension("denani.panel.validation", Order = 40)]
    public sealed class ValidationPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.validation";
        private static readonly List<ValidationIssue> s_Notices = new List<ValidationIssue>();
        private static SessionRuntime s_Subscribed;

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Output;
        public string TitleKey => "ui.panel.validation";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 40;
        public bool IsAvailable(EditSession session) => session != null;

        /// <summary>保存時の検査を今の内容で実行する。</summary>
        public static List<ValidationIssue> RunSaveValidators(EditSession session)
        {
            var compiled = session.Compiler.Compile(CompileMode.Save);
            var ctx = new ValidationContext(ValidationStage.Save)
            {
                AvatarRoot = session.Avatar?.Root,
                Avatar = session.Avatar,
                Clip = session.TargetClip,
                Compiled = compiled,
            };
            var validators = new List<IValidator>();
            foreach (var v in ExtensionRegistry.GetAll<IValidator>()) validators.Add(v);
            return ValidationRunner.Run(validators, ctx);
        }

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            if (session == null) return root;
            SubscribeNotices(context.Runtime);
            var list = new VisualElement();
            void Show(List<ValidationIssue> issues)
            {
                list.Clear();
                if (issues.Count == 0) list.Add(new Label(UiText.Get("ui.validation.none")));
                foreach (var issue in issues) list.Add(IssueRow(context, issue));
                var last = context.Runtime?.LastSave;
                if (last != null && last.Issues.Count > 0)
                {
                    list.Add(PanelUtil.Header(UiText.Get("ui.toolbar.save")));
                    foreach (var issue in last.Issues) list.Add(IssueRow(context, issue));
                }
                if (s_Notices.Count > 0)
                {
                    list.Add(PanelUtil.Header(UiText.Get("ui.validation.notices")));
                    for (int i = s_Notices.Count - 1; i >= 0; i--) list.Add(IssueRow(context, s_Notices[i]));
                }
            }
            root.Add(new Button(() =>
            {
                try { Show(RunSaveValidators(session)); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    list.Clear();
                    list.Add(new HelpBox(e.Message, HelpBoxMessageType.Error));
                }
            }) { text = UiText.Get("ui.validation.run"), tooltip = UiText.Get("ui.validation.run.tooltip") });
            root.Add(list);
            Show(new List<ValidationIssue>());
            return root;
        }

        private static void SubscribeNotices(SessionRuntime runtime)
        {
            if (runtime == null || s_Subscribed == runtime) return;
            if (s_Subscribed != null) s_Subscribed.Notified -= OnNotified;
            s_Notices.Clear();
            s_Subscribed = runtime;
            runtime.Notified += OnNotified;
        }

        private static void OnNotified(ValidationIssue issue)
        {
            if (issue == null) return;
            s_Notices.Add(issue);
            if (s_Notices.Count > 50) s_Notices.RemoveAt(0);
        }

        private static VisualElement IssueRow(PanelContext context, ValidationIssue issue)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            var box = ExportPanel.IssueBox(issue);
            box.style.flexGrow = 1;
            row.Add(box);
            if (issue.Channel.IsValid)
            {
                box.tooltip = UiText.Get("ui.validation.issue.tooltip");
                box.RegisterCallback<ClickEvent>(_ =>
                {
                    var session = context.Session;
                    if (session != null && session.Document.TryGetTrackByChannel(issue.Channel, out var t))
                        session.Viewport.Selection.SetTracks(new List<TrackId> { t.Id });
                });
            }
            if (issue.Fix != null)
            {
                row.Add(new Button(() =>
                {
                    try { issue.Fix(); }
                    catch (Exception e) { Debug.LogException(e); }
                }) { text = UiText.Get("ui.validation.fix"), tooltip = UiText.Get("ui.validation.fix.tooltip") });
            }
            return row;
        }
    }
}
