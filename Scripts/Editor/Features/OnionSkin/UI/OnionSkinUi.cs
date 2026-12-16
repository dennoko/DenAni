using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.OnionSkin.UI
{
    /// <summary>
    /// オニオンスキンの状態（WP5b）。設定を持ち、有効な間はセッションの <see cref="OnionSkinController"/> を 1 つ作って
    /// EditorApplication.update から Tick を呼ぶ。描画は <see cref="OnionSkinOverlay"/>（SceneToolHost の補助描画）が行う
    /// （コントローラーの Attach は使わない。二重に描かないため）。ON/OFF は SessionState に置き、ドメインリロードを越える。
    /// </summary>
    [InitializeOnLoad]
    public static class OnionSkinState
    {
        private const string EnabledKey = "Dennokoworks.DenAni.OnionSkin.Enabled";
        private static readonly OnionSkinSettings s_Settings = new OnionSkinSettings();
        private static OnionSkinController s_Controller;
        private static SessionRuntime s_ControllerRuntime;
        private static bool s_Hooked;

        static OnionSkinState()
        {
            SessionHost.CurrentChanged += _ => ReleaseController();
            if (Enabled) Hook();
        }

        /// <summary>ON/OFF が変わったとき。</summary>
        public static event Action Changed;

        /// <summary>有効か。</summary>
        public static bool Enabled
        {
            get => SessionState.GetBool(EnabledKey, false);
            set
            {
                if (Enabled == value) return;
                SessionState.SetBool(EnabledKey, value);
                if (value) Hook();
                else
                {
                    Unhook();
                    ReleaseController();
                }
                ApplySettings();
                Changed?.Invoke();
                SceneView.RepaintAll();
            }
        }

        /// <summary>設定（変えたら <see cref="ApplySettings"/> を呼ぶ）。Enabled は <see cref="Enabled"/> が優先する。</summary>
        public static OnionSkinSettings Settings => s_Settings;

        /// <summary>今のコントローラー（無効、セッションが無いときは null）。</summary>
        public static OnionSkinController Controller => s_Controller;

        /// <summary>設定をコントローラーに反映する。</summary>
        public static void ApplySettings()
        {
            s_Settings.Enabled = Enabled;
            s_Controller?.SetSettings(s_Settings);
        }

        /// <summary>今のセッションのコントローラー（無ければ作る。無効、セッションが無ければ null）。</summary>
        public static OnionSkinController EnsureController(SessionRuntime runtime)
        {
            if (!Enabled || runtime == null)
            {
                ReleaseController();
                return null;
            }
            if (s_Controller != null && ReferenceEquals(s_ControllerRuntime, runtime)) return s_Controller;
            ReleaseController();
            s_Settings.Enabled = true;
            s_Controller = new OnionSkinController(runtime, s_Settings);
            s_ControllerRuntime = runtime;
            return s_Controller;
        }

        /// <summary>コントローラーを破棄する（残像のメッシュも破棄する）。</summary>
        public static void ReleaseController()
        {
            s_Controller?.Dispose();
            s_Controller = null;
            s_ControllerRuntime = null;
        }

        /// <summary>Scene ビューに描く（Repaint のときに呼ぶ）。</summary>
        public static void Draw(Camera camera)
        {
            if (!Enabled || camera == null) return;
            var c = EnsureController(SessionService.CurrentRuntime);
            c?.Draw(camera);
        }

        private static void Hook()
        {
            if (s_Hooked) return;
            s_Hooked = true;
            EditorApplication.update += Update;
        }

        private static void Unhook()
        {
            if (!s_Hooked) return;
            s_Hooked = false;
            EditorApplication.update -= Update;
        }

        private static void Update()
        {
            var runtime = SessionService.CurrentRuntime;
            if (runtime == null)
            {
                ReleaseController();
                return;
            }
            try { EnsureController(runtime)?.Tick(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                Enabled = false;
            }
        }
    }

    /// <summary>オニオンスキンの描画（Scene ビューの補助描画）。</summary>
    [DenAniExtension(OverlayId, Order = 50)]
    public sealed class OnionSkinOverlay : ISceneOverlay
    {
        public const string OverlayId = "denani.scene.onionSkin";
        public string Id => OverlayId;
        public int Order => 50;
        public bool Enabled => OnionSkinState.Enabled;

        public void Draw(SceneOverlayContext context)
        {
            var view = context?.SceneView;
            if (view != null) OnionSkinState.Draw(view.camera);
        }
    }

    /// <summary>ツールバーのオニオンスキンの ON/OFF（P2-ONI-01）。</summary>
    [DenAniExtension(ItemId, Order = 100)]
    public sealed class OnionSkinToolbarItem : IToolbarItemProvider
    {
        public const string ItemId = "denani.toolbar.onionSkin";
        public string Id => ItemId;
        public ToolbarSection Section => ToolbarSection.Left;
        public int Order => 100;

        public VisualElement Create(PanelContext context)
        {
            var toggle = new ToolbarToggle
            {
                text = L10n.Get("features.onionSkin.toggle"),
                value = OnionSkinState.Enabled,
                tooltip = Dennokoworks.DenAni.Editor.UI.UiText.Get("features.onionSkin.toggle.tooltip"),
            };
            toggle.RegisterValueChangedCallback(e => OnionSkinState.Enabled = e.newValue);
            Action sync = () => toggle.SetValueWithoutNotify(OnionSkinState.Enabled);
            OnionSkinState.Changed += sync;
            context?.RegisterCleanup(() => OnionSkinState.Changed -= sync);
            return toggle;
        }
    }

    /// <summary>オニオンスキンの設定のパネル。</summary>
    [DenAniExtension(PanelId, Order = 130)]
    public sealed class OnionSkinPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.onionSkin";
        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Refine;
        public string TitleKey => "features.panel.onionSkin";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 130;
        public bool IsAvailable(EditSession session) => session != null;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var s = OnionSkinState.Settings;
            void Apply() => OnionSkinState.ApplySettings();

            var enabled = FeatureUi.Toggle("features.onionSkin.enabled", OnionSkinState.Enabled, v => OnionSkinState.Enabled = v);
            Action sync = () => enabled.SetValueWithoutNotify(OnionSkinState.Enabled);
            OnionSkinState.Changed += sync;
            context?.RegisterCleanup(() => OnionSkinState.Changed -= sync);
            root.Add(enabled);
            root.Add(FeatureUi.Int("features.onionSkin.past", s.PastCount, v => { s.PastCount = Mathf.Clamp(v, 0, 10); Apply(); }));
            root.Add(FeatureUi.Int("features.onionSkin.future", s.FutureCount, v => { s.FutureCount = Mathf.Clamp(v, 0, 10); Apply(); }));
            var stepMode = new EnumField(L10n.Get("features.onionSkin.stepMode"), s.StepMode) { tooltip = FeatureUi.TooltipOf("features.onionSkin.stepMode") };
            stepMode.RegisterValueChangedCallback(e => { s.StepMode = (OnionSkinStepMode)e.newValue; Apply(); });
            root.Add(stepMode);
            root.Add(FeatureUi.Int("features.onionSkin.step", s.Step, v => { s.Step = Math.Max(1, v); Apply(); }));
            var past = new ColorField(L10n.Get("features.onionSkin.pastColor")) { value = s.PastColor, showAlpha = false, tooltip = FeatureUi.TooltipOf("features.onionSkin.pastColor") };
            past.RegisterValueChangedCallback(e => { s.PastColor = e.newValue; Apply(); });
            root.Add(past);
            var future = new ColorField(L10n.Get("features.onionSkin.futureColor")) { value = s.FutureColor, showAlpha = false, tooltip = FeatureUi.TooltipOf("features.onionSkin.futureColor") };
            future.RegisterValueChangedCallback(e => { s.FutureColor = e.newValue; Apply(); });
            root.Add(future);
            root.Add(FeatureUi.Float("features.onionSkin.alpha", s.BaseAlpha, v => { s.BaseAlpha = Mathf.Clamp01(v); Apply(); }));
            root.Add(FeatureUi.Float("features.onionSkin.falloff", s.Falloff, v => { s.Falloff = Mathf.Clamp01(v); Apply(); }));
            root.Add(FeatureUi.Float("features.onionSkin.budget", s.TimeBudgetMilliseconds, v => { s.TimeBudgetMilliseconds = Mathf.Max(0.5f, v); Apply(); }));
            if (OnionSkinRenderer.Material == null)
                root.Add(FeatureUi.Help(L10n.Get("features.onionSkin.noShader"), HelpBoxMessageType.Warning));
            root.Add(Trail.UI.TrailPanelSection.Create(context)); // 軌跡（IM4）の設定は同じパネルにまとめる
            return root;
        }
    }
}
