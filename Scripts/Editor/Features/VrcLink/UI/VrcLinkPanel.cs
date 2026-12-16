using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Vrc;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Panels;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.VrcLink.UI
{
    /// <summary>
    /// VRC 連携のパネル（IM9。書き出しのタブの中）: クリップを AnimatorController のステートへ配置する（新規ステート / 既存ステートの差し替え。
    /// コントローラーのバックアップと Undo 付き）と、クリップが使うパラメータの名前の表示。配置は VRC SDK が無くても動く
    /// （SDK があれば Playable Layers のコントローラーが候補に出る）。計算と変更は <see cref="ControllerAssignment"/> と <see cref="ParameterUsageFinder"/>。
    /// </summary>
    [DenAniExtension(PanelId, Order = 165)]
    public sealed class VrcLinkPanel : IPanelProvider, IPanelCategory, IEmbeddedPanel
    {
        public const string PanelId = "denani.panel.vrcLink";

        public string Id => PanelId;
        public PanelCategory Category => PanelCategory.Output;
        /// <summary>「書き出し」タブの中に並べる。</summary>
        public string HostPanelId => ExportPanel.PanelId;
        public string TitleKey => "features.panel.vrcLink";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 165;
        public bool IsAvailable(EditSession session) => session != null;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context?.Session;
            if (session == null) return root;
            var avatarRoot = session.Avatar?.Root;

            // ---- コントローラーへの配置 ----
            root.Add(FeatureUi.Header("features.vrcLink.assign"));
            var clipField = new ObjectField(L10n.Get("features.vrcLink.clip")) { objectType = typeof(AnimationClip), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.vrcLink.clip") };
            clipField.SetValueWithoutNotify(session.TargetClip);
            root.Add(clipField);

            var controllers = new DropdownField(L10n.Get("features.vrcLink.controller")) { tooltip = FeatureUi.TooltipOf("features.vrcLink.controller") };
            root.Add(controllers);
            var manual = new ObjectField(L10n.Get("features.vrcLink.controllerManual")) { objectType = typeof(AnimatorController), allowSceneObjects = false, tooltip = FeatureUi.TooltipOf("features.vrcLink.controllerManual") };
            root.Add(manual);
            var layers = new DropdownField(L10n.Get("features.vrcLink.layer")) { tooltip = FeatureUi.TooltipOf("features.vrcLink.layer") };
            root.Add(layers);
            var states = new DropdownField(L10n.Get("features.vrcLink.state")) { tooltip = FeatureUi.TooltipOf("features.vrcLink.state") };
            root.Add(states);
            var stateName = new TextField(L10n.Get("features.vrcLink.stateName")) { tooltip = FeatureUi.TooltipOf("features.vrcLink.stateName") };
            root.Add(stateName);
            var result = new VisualElement();

            var candidates = new List<ControllerCandidate>();
            var stateRefs = new List<ControllerStateRef>();
            string newStateLabel = L10n.Get("features.vrcLink.newState");

            AnimatorController CurrentController() => manual.value as AnimatorController ?? (controllers.index >= 0 && controllers.index < candidates.Count ? candidates[controllers.index].Controller : null);

            void RefreshStates()
            {
                stateRefs.Clear();
                var choices = new List<string> { newStateLabel };
                var ac = CurrentController();
                if (ac != null)
                {
                    stateRefs.AddRange(ControllerAssignment.ListStates(ac, Math.Max(0, layers.index)));
                    foreach (var s in stateRefs)
                        choices.Add(string.IsNullOrEmpty(s.MotionName) ? s.Path : s.Path + "  [" + s.MotionName + "]");
                }
                states.choices = choices;
                states.index = 0;
            }

            void RefreshLayers()
            {
                var ac = CurrentController();
                var names = ac != null ? ControllerAssignment.ListLayers(ac) : new List<string>();
                layers.choices = names;
                layers.index = names.Count > 0 ? 0 : -1;
                RefreshStates();
            }

            void RefreshControllers()
            {
                candidates.Clear();
                candidates.AddRange(ControllerCandidates.Collect(avatarRoot));
                var labels = new List<string>();
                foreach (var c in candidates) labels.Add(c.Label);
                controllers.choices = labels;
                controllers.index = labels.Count > 0 ? 0 : -1;
                RefreshLayers();
            }

            controllers.RegisterValueChangedCallback(_ => RefreshLayers());
            manual.RegisterValueChangedCallback(_ => RefreshLayers());
            layers.RegisterValueChangedCallback(_ => RefreshStates());
            states.RegisterValueChangedCallback(_ =>
            {
                bool isNew = states.index <= 0;
                stateName.style.display = isNew ? DisplayStyle.Flex : DisplayStyle.None;
            });

            root.Add(FeatureUi.Row(
                FeatureUi.Button("features.vrcLink.refresh", RefreshControllers),
                FeatureUi.Button("features.vrcLink.assignButton", () =>
                {
                    result.Clear();
                    var clip = clipField.value as AnimationClip;
                    var ac = CurrentController();
                    int layerIndex = Math.Max(0, layers.index);
                    AssignmentResult r;
                    if (states.index <= 0) r = ControllerAssignment.AddState(ac, layerIndex, clip, stateName.value, null, session.SessionId);
                    else r = ControllerAssignment.ReplaceClip(ac, stateRefs[states.index - 1].State, clip, null, session.SessionId);
                    if (!r.Success)
                    {
                        result.Add(FeatureUi.Help(L10n.Format(r.ErrorKey, r.ErrorArgs), HelpBoxMessageType.Error));
                        return;
                    }
                    string message = L10n.Format(r.Added ? "features.vrcLink.added" : "features.vrcLink.replaced", r.State.name, ac.name);
                    result.Add(FeatureUi.Help(message, HelpBoxMessageType.Info));
                    if (!string.IsNullOrEmpty(r.BackupPath)) result.Add(new Label(L10n.Format("features.vrcLink.backup", r.BackupPath)));
                    context.Notify(message);
                    RefreshStates();
                })));
            root.Add(result);
            root.Add(FeatureUi.Help(L10n.Get("features.vrcLink.assignNote"), HelpBoxMessageType.Info));

            // ---- パラメータ ----
            root.Add(FeatureUi.Header("features.vrcLink.params"));
            var memo = new TextField(L10n.Get("features.vrcLink.paramsMemo")) { multiline = true, isReadOnly = true, tooltip = FeatureUi.TooltipOf("features.vrcLink.paramsMemo") };
            memo.style.minHeight = 60;
            root.Add(FeatureUi.Button("features.vrcLink.paramsRun", () =>
            {
                var ac = CurrentController();
                var clip = clipField.value as AnimationClip;
                if (ac == null || clip == null)
                {
                    memo.value = L10n.Get("features.vrcLink.paramsNeed");
                    return;
                }
                var declared = CollectDeclared(avatarRoot);
                var usages = ParameterUsageFinder.Find(ac, clip, declared);
                memo.value = usages.Count == 0 ? L10n.Get("features.vrcLink.paramsNone") : ParameterUsageFinder.FormatMemo(usages, L10n.Get);
            }));
            root.Add(memo);

            RefreshControllers();
            return root;
        }

        /// <summary>Expression Parameters の宣言（VRC モジュールが無ければ null）。</summary>
        public static List<ExpressionParameterInfo> CollectDeclared(UnityEngine.GameObject avatarRoot)
        {
            var providers = ExtensionRegistry.GetAll<IExpressionParametersProvider>();
            if (providers.Count == 0) return null;
            var list = new List<ExpressionParameterInfo>();
            foreach (var p in providers)
            {
                try { list.AddRange(p.GetParameters(avatarRoot)); }
                catch (Exception e) { Debug.LogException(e); }
            }
            return list;
        }
    }
}
