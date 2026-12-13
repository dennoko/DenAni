using UnityEditor;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI.Scene
{
    /// <summary>
    /// Scene のポーズツール、オーバーレイ、タイムライン HUD の文字列（日本語と英語。キーは "ui.scene." で始まる）。
    /// <see cref="UiText"/> とは別に、Core の <see cref="L10n"/> へ登録する。使う前に <see cref="EnsureRegistered"/> を呼ぶ（<see cref="Get"/> と <see cref="Format"/> は自分で呼ぶ）。
    /// ツールチップの書式は「何をするか。補足（ショートカット: X）」（UI_UX_PLAN.md §4.9）。
    /// </summary>
    public static class SceneUiText
    {
        private static bool s_Registered;

        /// <summary>キーの文字列（未登録なら登録してから引く）。</summary>
        public static string Get(string key)
        {
            EnsureRegistered();
            return L10n.Get(key);
        }

        /// <summary>書式付きの文字列。</summary>
        public static string Format(string key, params object[] args)
        {
            EnsureRegistered();
            return L10n.Format(key, args);
        }

        /// <summary>登録した全キー（テスト用）。</summary>
        public static readonly System.Collections.Generic.List<string> Keys = new System.Collections.Generic.List<string>();

        [InitializeOnLoadMethod]
        public static void EnsureRegistered()
        {
            if (s_Registered) return;
            s_Registered = true;
            void R(string k, string ja, string en)
            {
                L10n.Register(k, ja, en);
                if (!Keys.Contains(k)) Keys.Add(k);
            }

            // ---- ポーズツール ----
            R("ui.scene.tool.pose", "ポーズ", "Pose");
            R("ui.scene.tool.pose.tooltip",
                "ボーンをクリックで選択、点からドラッグで回転、手足の立方体をドラッグで IK 移動します。右クリックでメニュー、ダブルクリックで部位を選択（ショートカット: K でキー登録）",
                "Click a bone to select it, drag from its dot to rotate, drag a hand/foot cube to move it with IK. Right-click for a menu, double-click to select the body part (Shortcut: K to key)");

            // ---- オーバーレイ ----
            R("ui.scene.overlay.poseTool", "ポーズツール", "Pose Tool");
            R("ui.scene.overlay.poseTool.tooltip",
                "Scene でボーンを回し、手足を IK で動かすツールを有効にします。セッションを始めると自動で有効になります",
                "Turns on the tool for rotating bones and moving hands and feet with IK in the Scene view. It turns on automatically when a session starts");
            R("ui.scene.overlay.showBones", "ボーンを表示", "Show Bones");
            R("ui.scene.overlay.showBones.tooltip",
                "ボーンの線を表示します。色は状態を表します（赤: 未登録の変更、黄の縁: 今のフレームにキー、橙: 選択中）",
                "Shows the bone lines. Colors show the state (red: unkeyed changes, yellow rim: key on this frame, orange: selected)");
            R("ui.scene.overlay.details", "詳細ハンドル", "Detail Handles");
            R("ui.scene.overlay.details.tooltip",
                "肘・膝のポール、注視点、腰の IK ハンドルを常に表示します。オフでも Alt を押している間は表示されます",
                "Always shows the elbow/knee poles, the look-at target and the hips IK handle. When off, they show while Alt is held");
            R("ui.scene.overlay.otherTools", "その他のツール", "Other Tools");
            R("ui.scene.overlay.tool.tooltip", "{0} を有効にします。もう一度押すとポーズツールに戻ります", "Turns on {0}. Press again to return to the Pose tool");
            R("ui.scene.overlay.noSession", "DenAni のセッションがありません", "No DenAni session");

            // ---- ホバーの表示 ----
            R("ui.scene.state.keyed", "キーあり", "Keyed");
            R("ui.scene.state.pending", "未登録の変更", "Unkeyed change");
            R("ui.scene.state.none", "キーなし", "No key");
            R("ui.scene.state.locked", "ロック中", "Locked");
            R("ui.scene.hover.ik", "{0}（IK: ドラッグで移動）", "{0} (IK: drag to move)");
            R("ui.scene.ik.LeftHand", "左手", "Left Hand");
            R("ui.scene.ik.RightHand", "右手", "Right Hand");
            R("ui.scene.ik.LeftFoot", "左足", "Left Foot");
            R("ui.scene.ik.RightFoot", "右足", "Right Foot");
            R("ui.scene.ik.LeftElbow", "左肘のポール", "Left Elbow Pole");
            R("ui.scene.ik.RightElbow", "右肘のポール", "Right Elbow Pole");
            R("ui.scene.ik.LeftKnee", "左膝のポール", "Left Knee Pole");
            R("ui.scene.ik.RightKnee", "右膝のポール", "Right Knee Pole");
            R("ui.scene.ik.LookAt", "注視点", "Look-At");
            R("ui.scene.ik.Hips", "腰（IK）", "Hips (IK)");

            // ---- 部位 ----
            R("ui.scene.part.Root", "ルート", "Root");
            R("ui.scene.part.Body", "体幹", "Body");
            R("ui.scene.part.Head", "頭", "Head");
            R("ui.scene.part.LeftArm", "左腕", "Left Arm");
            R("ui.scene.part.RightArm", "右腕", "Right Arm");
            R("ui.scene.part.LeftLeg", "左脚", "Left Leg");
            R("ui.scene.part.RightLeg", "右脚", "Right Leg");
            R("ui.scene.part.LeftFingers", "左手の指", "Left Fingers");
            R("ui.scene.part.RightFingers", "右手の指", "Right Fingers");
            R("ui.scene.part.IkGoals", "IK ゴール", "IK Goals");

            // ---- 右クリックのメニュー ----
            R("ui.scene.menu.reset", "このボーンをリセット", "Reset This Bone");
            R("ui.scene.menu.mirror", "反対側へ反転コピー（{0} → {1}）", "Mirror to the Other Side ({0} → {1})");
            R("ui.scene.menu.mirrorUnavailable", "反対側へ反転コピー", "Mirror to the Other Side");
            R("ui.scene.menu.selectPart", "部位を選択（{0}）", "Select Body Part ({0})");
            R("ui.scene.menu.selectPartUnavailable", "部位を選択", "Select Body Part");
            R("ui.scene.menu.deleteKey", "今のフレームのこのボーンのキーを削除", "Delete This Bone's Keys on This Frame");
            R("ui.scene.menu.copyPose", "ポーズをコピー（選んだ部位） Ctrl+C", "Copy Pose (Selected Parts) Ctrl+C");
            R("ui.scene.menu.pastePose", "ポーズを貼り付け Ctrl+V", "Paste Pose Ctrl+V");

            // ---- 通知 ----
            R("ui.scene.notice.poseCopied", "ポーズをコピーしました（{0} チャンネル）", "Copied the pose ({0} channels).");
            R("ui.scene.notice.boneReset", "{0} をリセットしました（未登録の変更。K でキー登録）", "Reset {0} (unkeyed change. Press K to key).");
            R("ui.scene.notice.nothingToCopy", "コピーするボーンを選んでください", "Select bones to copy.");

            // ---- タイムライン HUD ----
            R("ui.scene.hud.noSession", "DenAni のセッションがありません", "No DenAni session");
            R("ui.scene.hud.first.tooltip", "先頭のフレームへ移動します", "Go to the first frame");
            R("ui.scene.hud.prevKey.tooltip", "前のキーへ移動します。仕上げでは選んだボーンのキーが対象です（ショートカット: Alt+,）",
                "Go to the previous key. In Refine, the selected bones' keys are used (Shortcut: Alt+,)");
            R("ui.scene.hud.prevFrame.tooltip", "1 フレーム前へ移動します（ショートカット: ,）", "Go back one frame (Shortcut: ,)");
            R("ui.scene.hud.play.tooltip", "再生します（ショートカット: Space）", "Play (Shortcut: Space)");
            R("ui.scene.hud.stop.tooltip", "再生を止めます（ショートカット: Space）", "Stop (Shortcut: Space)");
            R("ui.scene.hud.nextFrame.tooltip", "1 フレーム後へ移動します（ショートカット: .）", "Go forward one frame (Shortcut: .)");
            R("ui.scene.hud.nextKey.tooltip", "次のキーへ移動します。仕上げでは選んだボーンのキーが対象です（ショートカット: Alt+.）",
                "Go to the next key. In Refine, the selected bones' keys are used (Shortcut: Alt+.)");
            R("ui.scene.hud.last.tooltip", "末尾のフレームへ移動します", "Go to the last frame");
            R("ui.scene.hud.middle", "中間へ", "Middle");
            R("ui.scene.hud.middle.tooltip", "前後のキーのちょうど中間のフレームへ移動します。細分化の起点です（ショートカット: /）",
                "Go to the frame halfway between the surrounding keys. The starting point for breakdowns (Shortcut: /)");
            R("ui.scene.hud.scrub.tooltip",
                "クリックかドラッグでフレームを移動します。◆ はキーの位置です（仕上げでは選んだボーンのキー、無ければ全体）。◆ をクリックするとそのキーへ移動します",
                "Click or drag to change the frame. ◆ marks keys (in Refine, the selected bones' keys, otherwise all). Click a ◆ to jump to that key");
            R("ui.scene.hud.frame", "{0} / {1}F", "{0} / {1}F");
            R("ui.scene.hud.frame.tooltip", "今のフレーム / クリップの長さ（フレーム）", "Current frame / clip length (frames)");
            R("ui.scene.hud.key", "● キー登録 (K)", "● Key (K)");
            R("ui.scene.hud.key.tooltip",
                "未登録の変更を今のフレームにキーとして確定します。無ければ選んだボーン（無ければ全身）の今の値をキーにします。Shift+クリックで全身をキーにします（ショートカット: K / Shift+K）",
                "Keys the unkeyed changes on this frame. If there are none, keys the selected bones (or the whole body). Shift+click keys the whole body (Shortcut: K / Shift+K)");
            R("ui.scene.hud.pending", "未登録 {0}", "Unkeyed {0}");
            R("ui.scene.hud.pending.tooltip", "未登録の変更（仮ポーズ）があるボーンの数です。K でキー登録、Esc で破棄します（Ctrl+Z で戻せます）",
                "Number of bones with unkeyed changes (temporary pose). Press K to key them or Esc to discard (Ctrl+Z restores)");
            R("ui.scene.hud.blocking", "ブロッキング", "Blocking");
            R("ui.scene.hud.blocking.tooltip",
                "要所のポーズを作る工程です。キーの間は前のポーズを保って表示し、K は全身をキーにします（ショートカット: Tab で切り替え）",
                "For making key poses. Between keys the previous pose is held, and K keys the whole body (Shortcut: Tab toggles)");
            R("ui.scene.hud.refine", "仕上げ", "Refine");
            R("ui.scene.hud.refine.tooltip",
                "キーの間を詰める工程です。通常の補間で表示し、K は変更したところだけをキーにします。キーの間では中割りスライダーが出ます（ショートカット: Tab で切り替え）",
                "For refining the motion between keys. Normal interpolation, and K keys only what changed. The breakdown slider appears between keys (Shortcut: Tab toggles)");
            R("ui.scene.hud.inbetween", "中割り", "Breakdown");
            R("ui.scene.hud.inbetween.tooltip",
                "前のキーのポーズと次のキーのポーズを混ぜます（0% で前のキー、100% で次のキー）。離すと確定します。オートキーが OFF なら未登録の変更になります",
                "Blends between the previous and next key poses (0% = previous, 100% = next). Applied on release; with Auto Key off it becomes an unkeyed change");
            R("ui.scene.hud.inbetween.range", "{0}F ← → {1}F", "{0}F ← → {1}F");
        }
    }
}
