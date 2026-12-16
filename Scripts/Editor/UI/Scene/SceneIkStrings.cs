using System;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>IM7（IK の回転操作）の Scene の文字列。<see cref="UiText"/> の登録から呼ぶ。</summary>
    internal static class SceneIkStrings
    {
        public static void Register(Action<string, string, string> r)
        {
            r("ui.scene.menu.ikSpace", "ハンドルの空間", "Handle Space");
            r("ui.scene.menu.ikSpace.follow", "Unity のピボットの向きに従う", "Follow Unity's Pivot Rotation");
            r("ui.scene.menu.ikSpace.local", "ローカル（手首・足首の向き）", "Local (Wrist / Ankle Orientation)");
            r("ui.scene.menu.ikSpace.world", "ワールド", "World");
            r("ui.scene.menu.ikSpace.object", "オブジェクト基準: {0}（選択中）", "Object: {0} (Selected)");
            r("ui.scene.menu.ikSpace.objectNone", "オブジェクト基準（Hierarchy で選んでください）", "Object (Select One in the Hierarchy)");
            r("ui.scene.menu.distributeTwist", "回転のねじれを前腕・下腿へ分配", "Distribute Twist to Forearm / Lower Leg");
        }
    }
}
