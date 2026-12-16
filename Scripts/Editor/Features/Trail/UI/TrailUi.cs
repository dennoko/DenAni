using System;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Features.Common.UI;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.Features.Trail.UI
{
    /// <summary>
    /// 軌跡の状態（IM4）。<see cref="OnionSkin.UI.OnionSkinState"/> と同じ作り: 設定を持ち、有効な間はセッションの
    /// <see cref="TrailController"/> を 1 つ作って EditorApplication.update から Tick を呼ぶ。描画は <see cref="TrailOverlay"/>、
    /// キーの点のドラッグは SceneView.duringSceneGui から <see cref="TrailTool"/> が処理する。ON/OFF は SessionState に置き、ドメインリロードを越える。
    /// </summary>
    [InitializeOnLoad]
    public static class TrailState
    {
        private const string EnabledKey = "Dennokoworks.DenAni.Trail.Enabled";
        private static readonly TrailSettings s_Settings = new TrailSettings();
        private static readonly TrailTool s_Tool = new TrailTool();
        private static TrailController s_Controller;
        private static SessionRuntime s_ControllerRuntime;
        private static bool s_Hooked;

        static TrailState()
        {
            SessionHost.CurrentChanged += _ => ReleaseController();
            if (Enabled) Hook();
        }

        /// <summary>ON/OFF が変わったとき。</summary>
        public static event Action Changed;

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

        /// <summary>設定（変えたら <see cref="ApplySettings"/> を呼ぶ。Enabled は <see cref="Enabled"/> が優先する）。</summary>
        public static TrailSettings Settings => s_Settings;

        public static TrailController Controller => s_Controller;

        public static void ApplySettings()
        {
            s_Settings.Enabled = Enabled;
            s_Controller?.SetSettings(s_Settings);
        }

        public static TrailController EnsureController(SessionRuntime runtime)
        {
            if (!Enabled || runtime == null || runtime.Session == null)
            {
                ReleaseController();
                return null;
            }
            if (s_Controller != null && ReferenceEquals(s_ControllerRuntime, runtime)) return s_Controller;
            ReleaseController();
            s_Settings.Enabled = true;
            s_Controller = new TrailController(runtime, s_Settings);
            s_ControllerRuntime = runtime;
            return s_Controller;
        }

        public static void ReleaseController()
        {
            s_Tool.Release();
            s_Controller?.Dispose();
            s_Controller = null;
            s_ControllerRuntime = null;
        }

        /// <summary>Scene ビューに描く（Repaint のときに呼ぶ）。</summary>
        public static void Draw(SceneOverlayContext context)
        {
            if (!Enabled) return;
            var c = EnsureController(SessionService.CurrentRuntime);
            s_Tool.Draw(context, c);
        }

        private static void Hook()
        {
            if (s_Hooked) return;
            s_Hooked = true;
            EditorApplication.update += Update;
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void Unhook()
        {
            if (!s_Hooked) return;
            s_Hooked = false;
            EditorApplication.update -= Update;
            SceneView.duringSceneGui -= OnSceneGui;
        }

        private static void Update()
        {
            var runtime = SessionService.CurrentRuntime;
            if (runtime == null)
            {
                ReleaseController();
                return;
            }
            try
            {
                TrailSelection.Handle = IkToolState.Selected;
                EnsureController(runtime)?.Tick();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Enabled = false;
            }
        }

        private static void OnSceneGui(SceneView view)
        {
            var session = SessionService.Current;
            var runtime = SessionService.CurrentRuntime;
            if (!Enabled || session == null || runtime == null || !runtime.Lifecycle.IsActive || session.Avatar == null || !session.Avatar.IsAlive) return;
            try { s_Tool.OnSceneGui(view, session, runtime, s_Controller); }
            catch (ExitGUIException) { throw; }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    /// <summary>軌跡の描画（Scene ビューの補助描画）。</summary>
    [DenAniExtension(OverlayId, Order = 70)]
    public sealed class TrailOverlay : ISceneOverlay
    {
        public const string OverlayId = "denani.scene.trail";
        public string Id => OverlayId;
        public int Order => 70;
        public bool Enabled => TrailState.Enabled;

        public void Draw(SceneOverlayContext context) => TrailState.Draw(context);
    }

    /// <summary>ツールバーの軌跡の ON/OFF（オニオンスキンの隣）。</summary>
    [DenAniExtension(ItemId, Order = 110)]
    public sealed class TrailToolbarItem : IToolbarItemProvider
    {
        public const string ItemId = "denani.toolbar.trail";
        public string Id => ItemId;
        public ToolbarSection Section => ToolbarSection.Left;
        public int Order => 110;

        public VisualElement Create(PanelContext context)
        {
            var toggle = new ToolbarToggle
            {
                text = L10n.Get("features.trail.toggle"),
                value = TrailState.Enabled,
                tooltip = FeatureUi.TooltipOf("features.trail.toggle"),
            };
            toggle.RegisterValueChangedCallback(e => TrailState.Enabled = e.newValue);
            Action sync = () => toggle.SetValueWithoutNotify(TrailState.Enabled);
            TrailState.Changed += sync;
            context?.RegisterCleanup(() => TrailState.Changed -= sync);
            return toggle;
        }
    }

    /// <summary>軌跡の設定の UI（オニオンスキンのパネルの下に足す折りたたみ）。</summary>
    public static class TrailPanelSection
    {
        public static VisualElement Create(PanelContext context)
        {
            var s = TrailState.Settings;
            void Apply() => TrailState.ApplySettings();
            var fold = new Foldout { text = L10n.Get("features.trail.section"), value = TrailState.Enabled, tooltip = FeatureUi.TooltipOf("features.trail.section") };

            var enabled = FeatureUi.Toggle("features.trail.enabled", TrailState.Enabled, v => TrailState.Enabled = v);
            Action sync = () => enabled.SetValueWithoutNotify(TrailState.Enabled);
            TrailState.Changed += sync;
            context?.RegisterCleanup(() => TrailState.Changed -= sync);
            fold.Add(enabled);

            var targets = new EnumField(L10n.Get("features.trail.targets"), s.Targets) { tooltip = FeatureUi.TooltipOf("features.trail.targets") };
            targets.RegisterValueChangedCallback(e => { s.Targets = (TrailTargetMode)e.newValue; Apply(); });
            fold.Add(targets);
            var range = new EnumField(L10n.Get("features.trail.range"), s.Range) { tooltip = FeatureUi.TooltipOf("features.trail.range") };
            range.RegisterValueChangedCallback(e => { s.Range = (TrailRangeMode)e.newValue; Apply(); });
            fold.Add(range);
            fold.Add(FeatureUi.Int("features.trail.past", s.PastFrames, v => { s.PastFrames = Mathf.Clamp(v, 0, 1000); Apply(); }));
            fold.Add(FeatureUi.Int("features.trail.future", s.FutureFrames, v => { s.FutureFrames = Mathf.Clamp(v, 0, 1000); Apply(); }));
            fold.Add(FeatureUi.Toggle("features.trail.dots", s.ShowFrameDots, v => { s.ShowFrameDots = v; Apply(); }));
            fold.Add(FeatureUi.Toggle("features.trail.labels", s.ShowLabels, v => { s.ShowLabels = v; Apply(); }));
            fold.Add(FeatureUi.Toggle("features.trail.speedColor", s.SpeedColor, v => { s.SpeedColor = v; Apply(); }));
            fold.Add(Color("features.trail.lineColor", s.LineColor, c => { s.LineColor = c; Apply(); }));
            fold.Add(Color("features.trail.slowColor", s.SlowColor, c => { s.SlowColor = c; Apply(); }));
            fold.Add(Color("features.trail.fastColor", s.FastColor, c => { s.FastColor = c; Apply(); }));
            fold.Add(FeatureUi.Toggle("features.trail.editable", s.Editable, v => { s.Editable = v; Apply(); }));
            fold.Add(FeatureUi.Float("features.trail.budget", s.TimeBudgetMilliseconds, v => { s.TimeBudgetMilliseconds = Mathf.Max(0.5f, v); Apply(); }));
            return fold;
        }

        private static ColorField Color(string labelKey, Color value, Action<Color> onChanged)
        {
            var field = new ColorField(L10n.Get(labelKey)) { value = value, showAlpha = false, tooltip = FeatureUi.TooltipOf(labelKey) };
            field.RegisterValueChangedCallback(e => onChanged(e.newValue));
            return field;
        }
    }
}
