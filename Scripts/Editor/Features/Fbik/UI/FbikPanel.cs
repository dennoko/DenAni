using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Colliders;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Fbik.UI
{
    /// <summary>
    /// 全身 IK と接触の設定のパネル（P2-FBIK、P2-COL。WP5b）: 全身 IK のツールの ON/OFF、重心の表示、
    /// 全身 IK の設定（<see cref="FbikSettingsExtension"/>）、接触の設定（<see cref="ContactSettingsExtension"/>）。
    /// 設定はドキュメントの拡張で、変更は 1 件ずつ履歴に残る（ジャーナルにも保存される）。
    /// </summary>
    [DenAniExtension(PanelId, Order = 140)]
    public sealed class FbikPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.fbik";

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Refine;
        public string TitleKey => "features.panel.fbik";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 140;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsHumanoid;

        /// <summary>全身 IK の設定を変える（今の設定の複製に change を当てて置き換える）。</summary>
        public static bool ChangeFbik(PanelContext context, Action<FbikSettingsExtension> change)
        {
            var doc = context?.Document;
            if (doc == null) return false;
            var s = doc.GetExtension<FbikSettingsExtension>()?.Clone() ?? new FbikSettingsExtension();
            change(s);
            return FeatureUi.SetExtension(context, FbikSettingsExtension.TypeIdValue, s);
        }

        /// <summary>接触の設定を変える。</summary>
        public static bool ChangeContacts(PanelContext context, Action<ContactSettingsExtension> change)
        {
            var doc = context?.Document;
            if (doc == null) return false;
            var s = doc.GetExtension<ContactSettingsExtension>()?.Clone() ?? new ContactSettingsExtension();
            change(s);
            return FeatureUi.SetExtension(context, ContactSettingsExtension.TypeIdValue, s);
        }

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context?.Session;
            if (session == null) return root;
            if (session.Avatar == null || !session.Avatar.IsHumanoid)
            {
                root.Add(FeatureUi.Help(L10n.Get("op.notHumanoid"), HelpBoxMessageType.Warning));
                return root;
            }

            var useTool = FeatureUi.Toggle("features.fbik.useTool", SceneToolHost.ActiveToolId == FbikTool.ToolId,
                v => SceneToolHost.SetActiveTool(v ? FbikTool.ToolId : string.Empty));
            Action sync = () => useTool.SetValueWithoutNotify(SceneToolHost.ActiveToolId == FbikTool.ToolId);
            SceneToolHost.ActiveToolChanged += sync;
            context.RegisterCleanup(() => SceneToolHost.ActiveToolChanged -= sync);
            root.Add(useTool);
            root.Add(FeatureUi.Toggle("features.fbik.showCom", FbikToolState.ShowCenterOfMass, v =>
            {
                FbikToolState.ShowCenterOfMass = v;
                UnityEditor.SceneView.RepaintAll();
            }));
            var effector = new EnumField(L10n.Get("features.fbik.effector"), FbikToolState.Selected) { tooltip = FeatureUi.TooltipOf("features.fbik.effector") };
            effector.RegisterValueChangedCallback(e => FbikToolState.Selected = (IkEffector)e.newValue);
            root.Add(effector);

            var settingsHost = new VisualElement();
            root.Add(settingsHost);
            void Build()
            {
                settingsHost.Clear();
                var doc = context.Document;
                if (doc == null) return;
                var f = doc.GetExtension<FbikSettingsExtension>() ?? new FbikSettingsExtension();
                settingsHost.Add(FeatureUi.Header("features.fbik.settings"));
                settingsHost.Add(FeatureUi.Int("features.fbik.iterations", f.Iterations, v => ChangeFbik(context, s => s.Iterations = Mathf.Clamp(v, 1, 200))));
                settingsHost.Add(FeatureUi.Float("features.fbik.rootLead", f.RootLead, v => ChangeFbik(context, s => s.RootLead = Mathf.Clamp01(v))));
                var stiffness = new EnumField(L10n.Get("features.fbik.stiffness"), f.Stiffness) { tooltip = FeatureUi.TooltipOf("features.fbik.stiffness") };
                stiffness.RegisterValueChangedCallback(e => ChangeFbik(context, s => s.Stiffness = (FbikStiffness)e.newValue));
                settingsHost.Add(stiffness);
                settingsHost.Add(FeatureUi.Toggle("features.fbik.twoBoneSnap", f.TwoBoneSnap, v => ChangeFbik(context, s => s.TwoBoneSnap = v)));
                settingsHost.Add(FeatureUi.Toggle("features.fbik.pinFeet", f.PinFeet, v => ChangeFbik(context, s => s.PinFeet = v)));
                settingsHost.Add(FeatureUi.Toggle("features.fbik.pinHands", f.PinHands, v => ChangeFbik(context, s => s.PinHands = v)));
                settingsHost.Add(FeatureUi.Float("features.fbik.budget", f.DragBudgetMilliseconds, v => ChangeFbik(context, s => s.DragBudgetMilliseconds = Mathf.Max(1f, v))));

                var c = doc.GetExtension<ContactSettingsExtension>() ?? new ContactSettingsExtension();
                settingsHost.Add(FeatureUi.Header("features.contacts.settings"));
                settingsHost.Add(FeatureUi.Toggle("features.contacts.useFloor", c.UseFloor, v => ChangeContacts(context, s => s.UseFloor = v)));
                settingsHost.Add(FeatureUi.Float("features.contacts.floorHeight", c.FloorHeight, v => ChangeContacts(context, s => s.FloorHeight = v)));
                settingsHost.Add(FeatureUi.Toggle("features.contacts.useSceneColliders", c.UseSceneColliders, v => ChangeContacts(context, s => s.UseSceneColliders = v)));
                var mask = new LayerMaskField(L10n.Get("features.contacts.layerMask"), c.LayerMask) { tooltip = FeatureUi.TooltipOf("features.contacts.layerMask") };
                mask.RegisterValueChangedCallback(e => ChangeContacts(context, s => s.LayerMask = e.newValue));
                settingsHost.Add(mask);
                settingsHost.Add(FeatureUi.Toggle("features.contacts.useBodyCapsules", c.UseBodyCapsules, v => ChangeContacts(context, s => s.UseBodyCapsules = v)));
                settingsHost.Add(FeatureUi.Float("features.contacts.margin", c.Margin, v => ChangeContacts(context, s => s.Margin = Mathf.Max(0f, v))));
            }
            string key = null;
            void Refresh()
            {
                var doc = context.Document;
                if (doc == null) return;
                var f = doc.GetExtension<FbikSettingsExtension>();
                var c = doc.GetExtension<ContactSettingsExtension>();
                string k = (f != null ? f.ToJson() : "-") + "|" + (c != null ? c.ToJson() : "-");
                if (k == key) return;
                key = k;
                Build();
            }
            context.Changed += change =>
            {
                if ((change & (PanelChange.Document | PanelChange.History)) != 0) Refresh();
            };
            Refresh();
            return root;
        }
    }
}
