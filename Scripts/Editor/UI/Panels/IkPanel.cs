using System;
using System.Threading;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Editor.UI.Scene;
using Dennokoworks.DenAni.IK.Solvers;
using Dennokoworks.DenAni.Model.Extensions;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Panels
{
    /// <summary>
    /// IK のパネル（P1-IK-01〜08）: Scene ビューのポーズツール（IK を含む）の切り替えと IK の設定、区間ピン留めベイク。
    /// </summary>
    [DenAniExtension("denani.panel.ik", Order = 10)]
    public sealed class IkPanel : IPanelProvider, IPanelCategory
    {
        public const string PanelId = "denani.panel.ik";
        private static readonly IkEffector[] s_Effectors = { IkEffector.LeftHand, IkEffector.RightHand, IkEffector.LeftFoot, IkEffector.RightFoot };

        public string Id => PanelId;
        /// <summary>右パネルのグループ（UI_UX_PLAN.md §4.7）。</summary>
        public PanelCategory Category => PanelCategory.Create;
        public string TitleKey => "ui.panel.ik";
        public PanelPlacement Placement => PanelPlacement.Right;
        public int Order => 10;
        public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsHumanoid;

        public VisualElement Create(PanelContext context)
        {
            var root = new VisualElement();
            var session = context.Session;
            if (session == null) return root;
            var service = context.Humanoid;
            if (service == null || service.Rig == null)
            {
                root.Add(new HelpBox(UiText.Get("ui.ik.unavailable"), HelpBoxMessageType.Warning));
                return root;
            }

            var settings = IkToolState.Settings;
            var useTool = new Toggle(UiText.Get("ui.ik.tool")) { value = SceneToolHost.ActiveToolId == IkTool.ToolId, tooltip = UiText.Get("ui.ik.tool.tooltip") };
            useTool.RegisterValueChangedCallback(e => SceneToolHost.SetActiveTool(e.newValue ? IkTool.ToolId : string.Empty));
            Action sync = () => useTool.SetValueWithoutNotify(SceneToolHost.ActiveToolId == IkTool.ToolId);
            SceneToolHost.ActiveToolChanged += sync;
            context.RegisterCleanup(() => SceneToolHost.ActiveToolChanged -= sync);
            root.Add(useTool);
            root.Add(BoolField("ui.ik.useRotation", settings.UseRotation, v => settings.UseRotation = v));
            root.Add(BoolField("ui.ik.pinFeet", settings.PinFeet, v => settings.PinFeet = v));
            root.Add(BoolField("ui.ik.pinHands", settings.PinHands, v => settings.PinHands = v));
            root.Add(BoolField("ui.ik.lookAtEyes", settings.LookAtEyes, v => settings.LookAtEyes = v));
            var swivel = new EnumField(UiText.Get("ui.ik.swivel"), settings.Swivel) { tooltip = UiText.Get("ui.ik.swivel.tooltip") };
            swivel.RegisterValueChangedCallback(e => settings.Swivel = (SwivelMode)e.newValue);
            root.Add(swivel);
            var distance = new FloatField(UiText.Get("ui.ik.lookAtDistance")) { value = settings.LookAtDistance, tooltip = UiText.Get("ui.ik.lookAtDistance.tooltip") };
            distance.RegisterValueChangedCallback(e => settings.LookAtDistance = Math.Max(0.05f, e.newValue));
            root.Add(distance);

            // 区間ピン留めベイク
            root.Add(PanelUtil.Header(UiText.Get("ui.ik.bake")));
            int length = session.Document.LengthFrames;
            var start = new IntegerField(UiText.Get("ui.ik.bake.start")) { value = 0, tooltip = UiText.Get("ui.ik.bake.start.tooltip") };
            var end = new IntegerField(UiText.Get("ui.ik.bake.end")) { value = length, tooltip = UiText.Get("ui.ik.bake.end.tooltip") };
            var reference = new IntegerField(UiText.Get("ui.ik.bake.reference")) { value = context.CurrentFrame, tooltip = UiText.Get("ui.ik.bake.reference.tooltip") };
            var step = new IntegerField(UiText.Get("ui.ik.bake.step")) { value = 1, tooltip = UiText.Get("ui.ik.bake.step.tooltip") };
            root.Add(start);
            root.Add(end);
            root.Add(reference);
            root.Add(step);
            var effectors = new Toggle[s_Effectors.Length];
            var row = PanelUtil.Row();
            for (int i = 0; i < s_Effectors.Length; i++)
            {
                effectors[i] = new Toggle(UiText.Get("ui.ik.effector." + s_Effectors[i])) { value = i >= 2, tooltip = UiText.Get("ui.ik.bake.effector.tooltip") };
                row.Add(effectors[i]);
            }
            root.Add(row);
            var pinRotation = new Toggle(UiText.Get("ui.ik.bake.pinRotation")) { value = true, tooltip = UiText.Get("ui.ik.bake.pinRotation.tooltip") };
            root.Add(pinRotation);
            root.Add(new Button(() =>
            {
                var request = new RangePinBakeRequest
                {
                    StartFrame = start.value,
                    EndFrame = end.value,
                    ReferenceFrame = reference.value,
                    Step = Math.Max(1, step.value),
                    PinRotation = pinRotation.value,
                    Swivel = settings.Swivel,
                };
                for (int i = 0; i < s_Effectors.Length; i++) if (effectors[i].value) request.Effectors.Add(s_Effectors[i]);
                RunBake(context, request);
            }) { text = UiText.Get("ui.ik.bake.run"), tooltip = UiText.Get("ui.ik.bake.run.tooltip") });
            return root;
        }

        private static Toggle BoolField(string key, bool value, Action<bool> set)
        {
            var t = new Toggle(UiText.Get(key)) { value = value, tooltip = UiText.Get(key + ".tooltip") };
            t.RegisterValueChangedCallback(e => set(e.newValue));
            return t;
        }

        /// <summary>進捗とキャンセルを出しながらベイクする。</summary>
        public static OperationResult RunBake(PanelContext context, RangePinBakeRequest request)
        {
            var session = context.Session;
            if (session == null) return null;
            using (var cts = new CancellationTokenSource())
            {
                var progress = new ProgressBarReporter(UiText.Get("ui.ik.bake.progress"), cts);
                try
                {
                    var result = RangePinBakeOperation.Run(session, request, progress, cts.Token);
                    if (result.Success && result.HasCommand) context.Notify(UiText.Get("ui.ik.bake.done"));
                    context.Report(result);
                    return result;
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
            }
        }

        /// <summary>同期の処理から直接呼ばれる進捗の表示（Progress&lt;T&gt; は非同期に投げるので使わない）。</summary>
        private sealed class ProgressBarReporter : IProgress<float>
        {
            private readonly string m_Title;
            private readonly CancellationTokenSource m_Cts;

            public ProgressBarReporter(string title, CancellationTokenSource cts)
            {
                m_Title = title;
                m_Cts = cts;
            }

            public void Report(float value)
            {
                if (EditorUtility.DisplayCancelableProgressBar(m_Title, $"{value * 100f:F0}%", value)) m_Cts.Cancel();
            }
        }
    }
}
