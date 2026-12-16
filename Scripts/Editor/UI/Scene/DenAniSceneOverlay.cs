using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;
using UnityEngine.UIElements;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene ビューの「DenAni」オーバーレイ（UI_UX_PLAN.md §4.1）。
    /// <list type="bullet">
    /// <item>主: ポーズツールの ON/OFF のトグル 1 つ</item>
    /// <item>補助: ボーンを表示、詳細ハンドル（ポール、注視点、腰の IK）</item>
    /// <item>詳細: その他のツール（全身 IK など、ポーズツール以外の <see cref="ISceneTool"/>）を小さく下に並べる</item>
    /// </list>
    /// セッションが無いときは操作を無効にして 1 行の案内を出す。
    /// </summary>
    [Overlay(typeof(SceneView), "denani-tools", "DenAni", true)]
    public sealed class DenAniSceneOverlay : Overlay, ITransientOverlay
    {
        /// <summary>DenAni のウィンドウを開いていないときは Scene ビューに出さない。</summary>
        public bool visible => Window.DenAniWindow.IsOpen;

        private VisualElement m_Root;

        public override VisualElement CreatePanelContent()
        {
            SceneUiText.EnsureRegistered();
            m_Root = new VisualElement { name = "denani-scene-overlay" };
            m_Root.style.minWidth = 140;
            SceneToolHost.ActiveToolChanged += Rebuild;
            SessionHost.CurrentChanged += OnSessionChanged;
            DenAniUserPrefs.Changed += OnPrefsChanged;
            L10n.Changed += Rebuild;
            m_Root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                SceneToolHost.ActiveToolChanged -= Rebuild;
                SessionHost.CurrentChanged -= OnSessionChanged;
                DenAniUserPrefs.Changed -= OnPrefsChanged;
                L10n.Changed -= Rebuild;
            });
            Rebuild();
            return m_Root;
        }

        private void OnSessionChanged(EditSession session) => Rebuild();

        private void OnPrefsChanged(string key) => Rebuild();

        private void Rebuild()
        {
            if (m_Root == null) return;
            Build(m_Root, SessionService.Current != null);
        }

        /// <summary>中身を組み立てる（テストではパネルの外で呼ぶ）。</summary>
        public static void Build(VisualElement root, bool hasSession)
        {
            root.Clear();
            string active = SceneToolHost.ActiveToolId;

            // 主: ポーズツール
            var pose = new Toggle(SceneUiText.Get("ui.scene.overlay.poseTool"))
            {
                value = active == PoseTool.ToolId,
                tooltip = SceneUiText.Get("ui.scene.overlay.poseTool.tooltip"),
            };
            pose.style.unityFontStyleAndWeight = FontStyle.Bold;
            pose.RegisterValueChangedCallback(e => SceneToolHost.SetActiveTool(e.newValue ? PoseTool.ToolId : string.Empty));
            pose.SetEnabled(hasSession);
            root.Add(pose);

            // 補助: 表示
            var bones = new Toggle(SceneUiText.Get("ui.scene.overlay.showBones"))
            {
                value = DenAniUserPrefs.ShowBones,
                tooltip = SceneUiText.Get("ui.scene.overlay.showBones.tooltip"),
            };
            bones.RegisterValueChangedCallback(e =>
            {
                DenAniUserPrefs.ShowBones = e.newValue;
                SceneView.RepaintAll();
            });
            root.Add(bones);
            var details = new Toggle(SceneUiText.Get("ui.scene.overlay.details"))
            {
                value = DenAniUserPrefs.ShowIkDetails,
                tooltip = SceneUiText.Get("ui.scene.overlay.details.tooltip"),
            };
            details.RegisterValueChangedCallback(e =>
            {
                DenAniUserPrefs.ShowIkDetails = e.newValue;
                SceneView.RepaintAll();
            });
            root.Add(details);

            // 詳細: その他のツール
            var others = new List<ISceneTool>();
            foreach (var tool in UiRegistry.GetSceneTools())
                if (tool.Id != PoseTool.ToolId) others.Add(tool);
            if (others.Count > 0)
            {
                var header = new Label(SceneUiText.Get("ui.scene.overlay.otherTools"));
                header.style.marginTop = 4;
                header.style.fontSize = 10;
                header.style.opacity = 0.7f;
                root.Add(header);
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.flexWrap = Wrap.Wrap;
                foreach (var tool in others)
                {
                    string id = tool.Id;
                    string title = string.IsNullOrEmpty(tool.TitleKey) ? id : UiText.Get(tool.TitleKey);
                    bool selected = id == active;
                    var b = new Button(() => SceneToolHost.SetActiveTool(SceneToolHost.ActiveToolId == id ? PoseTool.ToolId : id))
                    {
                        text = title,
                        tooltip = SceneUiText.Format("ui.scene.overlay.tool.tooltip", title),
                    };
                    b.style.fontSize = 10;
                    b.style.paddingLeft = 4;
                    b.style.paddingRight = 4;
                    if (selected) b.style.backgroundColor = UiColors.WithAlpha(UiColors.Accent, 0.6f);
                    b.SetEnabled(hasSession);
                    row.Add(b);
                }
                root.Add(row);
            }

            if (!hasSession)
            {
                var hint = new Label(SceneUiText.Get("ui.scene.overlay.noSession"));
                hint.style.fontSize = 10;
                hint.style.opacity = 0.7f;
                hint.style.marginTop = 2;
                root.Add(hint);
            }
        }
    }
}
