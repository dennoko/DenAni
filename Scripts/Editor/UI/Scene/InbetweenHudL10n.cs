using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>HUD の中割りの「対象の部位」（IM6）の文字列。<see cref="UiText.EnsureRegistered"/> から呼ぶ。</summary>
    internal static class InbetweenHudL10n
    {
        public static void Register()
        {
            void R(string k, string ja, string en) => L10n.Register(k, ja, en);
            R("ui.scene.hud.inbetween.parts", "対象", "Targets");
            R("ui.scene.hud.inbetween.parts.tooltip",
                "中割りの対象の部位を選びます。腕だけ、脚だけ、表情だけを中割りできます（* は一部だけ選んでいる印です）。選んだトラックがあればその中だけが対象です",
                "Choose which parts the in-between affects, e.g. only arms, only legs or only the face (* means a subset). If tracks are selected, only those are affected.");
            R("ui.scene.hud.inbetween.part.torso", "体幹・頭（Hips を含む）", "Torso / Head (incl. Hips)");
            R("ui.scene.hud.inbetween.part.arms", "腕", "Arms");
            R("ui.scene.hud.inbetween.part.legs", "脚", "Legs");
            R("ui.scene.hud.inbetween.part.fingers", "手指", "Fingers");
            R("ui.scene.hud.inbetween.part.expression", "表情（BlendShape）", "Expression (BlendShape)");
            R("ui.scene.hud.inbetween.part.other", "その他（Generic のボーンなど）", "Other (Generic bones, ...)");
            R("ui.scene.hud.inbetween.part.all", "すべて", "All");
        }
    }
}
