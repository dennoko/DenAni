using Dennokoworks.DenAni.Editor.Core.Session;
using Dennokoworks.DenAni.Editor.Core.Settings;
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine.UIElements;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene ビューの「DenAni」オーバーレイ: ツール（<see cref="ISceneTool"/>）の切り替えとボーン表示の ON/OFF。
    /// セッションが無いときはボタンを無効にする。
    /// </summary>
    [Overlay(typeof(SceneView), "denani-tools", "DenAni", true)]
    public sealed class DenAniSceneOverlay : Overlay
    {
        private VisualElement m_Root;

        public override VisualElement CreatePanelContent()
        {
            m_Root = new VisualElement();
            m_Root.style.minWidth = 120;
            SceneToolHost.ActiveToolChanged += Rebuild;
            SessionHost.CurrentChanged += OnSessionChanged;
            m_Root.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                SceneToolHost.ActiveToolChanged -= Rebuild;
                SessionHost.CurrentChanged -= OnSessionChanged;
            });
            Rebuild();
            return m_Root;
        }

        private void OnSessionChanged(EditSession session) => Rebuild();

        private void Rebuild()
        {
            if (m_Root == null) return;
            m_Root.Clear();
            bool hasSession = SessionService.Current != null;
            string active = SceneToolHost.ActiveToolId;
            AddToolButton(string.Empty, UiText.Get("ui.tool.none"), active.Length == 0, hasSession);
            foreach (var tool in UiRegistry.GetSceneTools())
                AddToolButton(tool.Id, string.IsNullOrEmpty(tool.TitleKey) ? tool.Id : UiText.Get(tool.TitleKey), tool.Id == active, hasSession);
            var bones = new Toggle(UiText.Get("settings.showBones")) { value = DenAniUserPrefs.ShowBones };
            bones.RegisterValueChangedCallback(e =>
            {
                DenAniUserPrefs.ShowBones = e.newValue;
                SceneView.RepaintAll();
            });
            m_Root.Add(bones);
        }

        private void AddToolButton(string id, string text, bool selected, bool enabled)
        {
            var b = new Button(() => SceneToolHost.SetActiveTool(id)) { text = selected ? "[" + text + "]" : text };
            b.SetEnabled(enabled);
            m_Root.Add(b);
        }
    }
}
