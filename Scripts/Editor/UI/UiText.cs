using System;
using System.Collections.Generic;
using System.Text;
using Dennokoworks.DenAni.Editor.Core.Localization;
using UnityEditor;
using UnityEngine;
using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;

namespace Dennokoworks.DenAni.Editor.UI
{
    /// <summary>
    /// UI の文字列（日本語と英語）。Core の <see cref="L10n"/> に登録して使う（L10nTable は Core の内部なので、UI の分はここで足す）。
    /// <list type="bullet">
    /// <item>ウィンドウ、パネル、開始画面、Scene（ポーズツール、オーバーレイ、HUD。キーは "ui.scene.*"）の文字列をすべてここで登録する（R3 で SceneUiText から移した。キー名は変えていない）</item>
    /// <item>ツールチップの書式は「何をするか。補足（ショートカット: X）」（UI_UX_PLAN.md §4.9）。キーは "&lt;元のキー&gt;.tooltip"</item>
    /// <item>用語の説明は Core の用語集（"glossary.*"。<see cref="GlossaryTerms"/>）にあり、ツールチップの後ろに足す（<see cref="Term"/>、<see cref="WithTerms"/>）</item>
    /// </list>
    /// 用語の統一: キー登録（Set Key）、未登録の変更（unkeyed changes。説明では「仮ポーズ」も併記）、作業モード「ブロッキング / 仕上げ」（Blocking / Refine）、
    /// 右パネルのグループ「作る / 整える / 出力」（Create / Adjust / Output）、中割り（In-between）、ポーズツール（Pose tool）。
    /// </summary>
    public static class UiText
    {
        private static bool s_Registered;
        private static readonly List<string> s_SceneKeys = new List<string>();

        /// <summary>用語集の用語（"glossary.&lt;用語&gt;"。L10nTable に定義）。</summary>
        public static readonly string[] GlossaryTerms =
        {
            "pending", "setKey", "autoKey", "muscle", "tangentMode", "blocking", "refine", "inbetween",
            "writeDefaults", "playableLayers", "protectedRange", "keyLock",
        };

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

        /// <summary>Humanoid のボーンの表示名（"ui.bone.&lt;HumanBodyBones&gt;"）。</summary>
        public static string GetBoneName(HumanBodyBones bone) => Get("ui.bone." + bone);

        /// <summary>用語集の説明（今の言語）。</summary>
        public static string Term(string term) => L10n.Get(L10n.GlossaryPrefix + term);

        /// <summary>キーの文字列の後ろに用語集の説明を足す（今の言語）。</summary>
        public static string WithTerms(string key, params string[] terms)
        {
            EnsureRegistered();
            return L10n.GetWithTerms(key, terms);
        }

        /// <summary>Scene の文字列（"ui.scene.*"）のキー（テスト用）。</summary>
        internal static IReadOnlyList<string> SceneKeys
        {
            get
            {
                EnsureRegistered();
                return s_SceneKeys;
            }
        }

        [InitializeOnLoadMethod]
        public static void EnsureRegistered()
        {
            if (s_Registered) return;
            s_Registered = true;
            void R(string k, string ja, string en)
            {
                L10n.Register(k, ja, en);
                if (k.StartsWith("ui.scene.", StringComparison.Ordinal) && !s_SceneKeys.Contains(k)) s_SceneKeys.Add(k);
            }
            // ツールチップの後ろに用語集の説明を足して登録する
            void T(string k, string ja, string en, params string[] terms) =>
                R(k, L10n.WithTerms(ja, DenAniLanguage.Japanese, terms), L10n.WithTerms(en, DenAniLanguage.English, terms));

            RegisterBoneNames(R);
            RegisterWindowStrings(R, T);
            RegisterStartStrings(R, T);
            RegisterPanelStrings(R, T);
            RegisterSceneStrings(R, T);
            UiTextCurve.Register(R);
            UiTextEase.Register(R);
            UiTextLayerEdit.Register(R);
        }

        private delegate void Reg(string key, string ja, string en);
        private delegate void RegTip(string key, string ja, string en, params string[] terms);

        // ---------------- ウィンドウ（ツールバー、右パネル、タイムライン、カーブ、トランスポート、ステータスバー） ----------------

        private static void RegisterWindowStrings(Reg R, RegTip T)
        {
            R("ui.window.title", "DenAni", "DenAni");

            // ツールバー
            R("ui.toolbar.save", "保存", "Save");
            R("ui.toolbar.saveAs", "別名で保存", "Save As");
            R("ui.toolbar.autoSave", "自動保存", "Auto Save");
            R("ui.toolbar.autoKey", "オートキー", "Auto Key");
            R("ui.saveAs.title", "別名で保存", "Save As");
            R("ui.saveAs.message", "保存先を選んでください", "Choose where to save the clip.");
            R("ui.status.saved", "保存しました", "Saved.");
            R("ui.toolbar.clip.tooltip", "編集中のクリップ\n保存先: {0}\n編集のしかた: {1}", "Clip being edited\nPath: {0}\nEdit mode: {1}");
            R("ui.toolbar.clip.unsavedPath", "（まだ保存していません）", "(not saved yet)");
            R("ui.toolbar.saveState.tooltip", "保存の状態: {0}", "Save state: {0}");
            T("ui.toolbar.mode.blocking.tooltip", "作業モードをブロッキングにします（ショートカット: Tab で切り替え）",
                "Switch the work mode to Blocking (Shortcut: Tab toggles).", "blocking");
            T("ui.toolbar.mode.refine.tooltip", "作業モードを仕上げにします（ショートカット: Tab で切り替え）",
                "Switch the work mode to Refine (Shortcut: Tab toggles).", "refine");
            R("ui.toolbar.step", "階段", "Stepped");
            T("ui.toolbar.step.tooltip", "ON にすると、ブロッキングでキーの間を補間せず、前のキーのポーズのまま表示します。OFF（既定）なら補間して動きを確認できます。選んだ値は次のセッションにも使います",
                "When on, Blocking holds the previous key's pose between keys instead of interpolating. Off (default) interpolates so you can watch the motion. The choice is remembered for new sessions.", "blocking");
            R("ui.status.stepOn", "ブロッキング: 階段表示（キーの間は前のキーのまま）", "Blocking: stepped (holds the previous key between keys).");
            R("ui.status.stepOff", "ブロッキング: 補間して表示", "Blocking: interpolated between keys.");
            T("ui.toolbar.autoKey.tooltip", "オートキーの ON/OFF を切り替えます", "Turn Auto Key on or off.", "autoKey");
            R("ui.toolbar.undo.tooltip", "元に戻す。DenAni の編集の履歴を 1 つ戻します（ショートカット: Ctrl+Z）", "Undo the last DenAni edit (Shortcut: Ctrl+Z).");
            R("ui.toolbar.redo.tooltip", "やり直す。戻した編集をもう一度行います（ショートカット: Ctrl+Y）", "Redo the undone edit (Shortcut: Ctrl+Y).");
            R("ui.toolbar.save.tooltip", "クリップを保存します（ショートカット: DenAni ウィンドウで Ctrl+S）", "Save the clip (Shortcut: Ctrl+S in the DenAni window).");
            R("ui.toolbar.saveMenu.tooltip", "保存のその他の操作: 別名で保存、自動保存の ON/OFF", "More save options: Save As, Auto Save on/off.");
            R("ui.toolbar.more.tooltip", "その他: 履歴、バックアップ、設定、言語、セッションを閉じる", "More: history, backups, settings, language, close session.");
            R("ui.toolbar.settings", "設定", "Settings");
            R("ui.toolbar.language", "言語", "Language");
            R("ui.toolbar.language.auto", "自動（エディタに合わせる）", "Auto (follow the editor)");
            R("ui.toolbar.language.ja", "日本語", "Japanese");
            R("ui.toolbar.language.en", "English", "English");
            R("ui.toolbar.closeSession", "セッションを閉じる", "Close Session");
            R("features.onionSkin.toggle.tooltip", "オニオンスキン: 前後のフレームのポーズを半透明で重ねて表示します。設定は「整える」のオニオンスキンのタブ",
                "Onion skin: overlays the poses of nearby frames. Settings are in the Onion Skin tab under Adjust.");

            // 右パネル（グループ、タブ）
            R("ui.group.Create", "作る", "Create");
            R("ui.group.Refine", "整える", "Adjust");
            R("ui.group.Output", "出力", "Output");
            R("ui.group.Create.tooltip", "作る: ポーズ（全身図、選んだボーン、指）、IK、表情。ポーズを作ってキー登録するときに使います",
                "Create: Pose (body map, selected bones, fingers), IK, expressions. Use these while posing and keying.");
            R("ui.group.Refine.tooltip", "整える: キー削減、レイヤー、オニオンスキン、Foot IK、全身 IK。動きを整えるときに使います",
                "Adjust: key reduction, layers, onion skin, Foot IK, full-body IK. Use these while polishing the motion.");
            R("ui.group.Output.tooltip", "出力: 検査（検証と VRC チェック）、書き出し、再生確認。できたクリップを確かめて書き出します",
                "Output: checks (validation and VRC checks), export, play preview. Verify and export the finished clip.");
            R("ui.group.empty", "このグループで使えるパネルはありません", "No panels are available in this group.");
            R("ui.panel.utility.close.tooltip", "閉じて、グループのタブに戻ります", "Close and return to the group tabs.");
            R("ui.panel.pose", "ポーズ", "Pose");
            R("ui.panel.ik", "IK", "IK");
            R("ui.panel.blendShape", "表情", "Expressions");
            R("ui.panel.export", "書き出し", "Export");
            R("ui.panel.validation", "検査", "Checks");
            R("ui.panel.history", "履歴", "History");
            R("ui.panel.backup", "バックアップ", "Backups");
            R("ui.panel.pose.tooltip", "ポーズ: 全身図でボーンを選び、Muscle のスライダー、左右反転、指のプリセットで調整します",
                "Pose: pick bones on the body map and adjust them with Muscle sliders, mirroring and finger presets.");
            R("ui.panel.ik.tooltip", "IK: ポーズツールの IK の設定と、区間ピン留めベイク", "IK: IK settings of the Pose tool, and range pin bake.");
            R("ui.panel.blendShape.tooltip", "表情: BlendShape のスライダー", "Expressions: blend shape sliders.");
            R("ui.panel.export.tooltip", "書き出し: VRChat のレイヤー（Action、Gesture、FX）用にクリップを書き出します", "Export: write clips for VRChat layers (Action, Gesture, FX).");
            R("ui.panel.history.tooltip", "履歴: 操作の一覧。行をクリックするとその時点まで戻ります（⋮ から開く）", "History: the list of operations. Click a row to go back to that point (open from ⋮).");
            R("ui.panel.backup.tooltip", "バックアップ: 自動で取ったバックアップの復元、取り出し、削除（⋮ から開く）", "Backups: restore, extract or delete automatic backups (open from ⋮).");
            R("ui.panel.validation.tooltip", "検査: 保存時の検証と VRC チェックの結果", "Checks: save-time validation and VRC checks.");

            // 絞り込み
            R("ui.filter.humanoid", "Humanoid", "Humanoid");
            R("ui.filter.generic", "Generic", "Generic");
            R("ui.filter.selected", "選択のみ", "Selected");
            R("ui.filter.keyed", "キーありのみ", "Keyed");
            R("ui.filter.search.tooltip", "トラックを名前で絞り込みます", "Filter tracks by name.");
            R("ui.filter.humanoid.tooltip", "Humanoid（Muscle、Root）のトラックを表示します", "Show Humanoid (Muscle, Root) tracks.");
            R("ui.filter.generic.tooltip", "Generic（Transform、BlendShape など）のトラックを表示します", "Show Generic (Transform, blend shape, ...) tracks.");
            R("ui.filter.selected.tooltip", "選んだボーンとトラックだけを表示します", "Show only the selected bones and tracks.");
            R("ui.filter.keyed.tooltip", "キーのあるトラックだけを表示します", "Show only tracks that have keys.");

            // カーブ
            R("ui.curve.none", "トラックを選ぶとカーブを表示します", "Select a track to show its curve.");
            R("ui.curve.title", "カーブ", "Curves");
            R("ui.curve.collapse.tooltip", "カーブビューを閉じます。作業モードを切り替えると既定（ブロッキングは閉、仕上げは開）に戻ります",
                "Close the curve view. Switching the work mode restores the default (closed in Blocking, open in Refine).");
            R("ui.curve.expand.tooltip", "カーブビューを開きます。作業モードを切り替えると既定（ブロッキングは閉、仕上げは開）に戻ります",
                "Open the curve view. Switching the work mode restores the default (closed in Blocking, open in Refine).");
            T("ui.curve.plot.tooltip", "選んだトラックのカーブ（複数なら重ねて表示）。キーをドラッグして時間と値を動かし（Shift で縦横どちらかに拘束）、空き地をドラッグして矩形選択、クリックでそのフレームへ移動します。選んだキーの両側の丸をドラッグすると接線を直せます（Shift で重み）。右クリックで接線モード、ホイールで縦ズーム（Ctrl で横）、中ボタンでパン",
                "Curves of the selected tracks, overlaid. Drag keys to change time and value (Shift constrains to one axis), drag empty space to box-select, click to go to that frame. Drag the dots beside a selected key to edit its tangents (Shift for weights). Right-click for tangent modes; wheel zooms vertically (Ctrl: horizontally), middle button pans.", "tangentMode");

            // トランスポート
            R("ui.transport.loop", "ループ", "Loop");
            R("ui.transport.key", "キー登録", "Set Key");
            T("ui.transport.key.tooltip", "今のフレームにキー登録します。▼ で範囲を選べます（ショートカット: K、全身は Shift+K）",
                "Set a key at the current frame. Use ▼ for other scopes (Shortcut: K, whole body: Shift+K).", "setKey");
            R("ui.transport.discardPending", "未登録の変更を破棄（Esc）", "Discard unkeyed changes (Esc)");
            R("ui.transport.length.tooltip", "アニメーションの長さ（最後のフレーム番号）。数を入れて Enter で変更します",
                "Animation length (last frame number). Type a number and press Enter to change it.");
            R("ui.transport.first.tooltip", "先頭のフレームへ移動します", "Go to the first frame.");
            R("ui.transport.prevKey.tooltip", "前のキーへ移動します。仕上げでは選んだトラックのキー（ショートカット: Alt+,）",
                "Go to the previous key. In Refine, keys of the selected tracks (Shortcut: Alt+,).");
            R("ui.transport.prevFrame.tooltip", "1 フレーム戻ります（ショートカット: ,）", "Step back one frame (Shortcut: ,).");
            R("ui.transport.play.tooltip", "再生 / 停止（ショートカット: Space）", "Play / stop (Shortcut: Space).");
            R("ui.transport.nextFrame.tooltip", "1 フレーム進みます（ショートカット: .）", "Step forward one frame (Shortcut: .).");
            R("ui.transport.nextKey.tooltip", "次のキーへ移動します。仕上げでは選んだトラックのキー（ショートカット: Alt+.）",
                "Go to the next key. In Refine, keys of the selected tracks (Shortcut: Alt+.).");
            R("ui.transport.last.tooltip", "最後のフレームへ移動します", "Go to the last frame.");
            R("ui.transport.middle.tooltip", "前後のキーの中間のフレームへ移動します。中割りを入れる場所を決めるのに使います（ショートカット: /）",
                "Go to the frame halfway between the surrounding keys, where an in-between usually goes (Shortcut: /).");
            R("ui.transport.loop.tooltip", "ループ再生します", "Loop playback.");
            R("ui.transport.frame.tooltip", "今のフレーム。数を入れて Enter で移動します", "Current frame. Type a number and press Enter to jump.");
            R("ui.transport.keyWithCount", "キー登録 ({0})", "Set Key ({0})");
            R("ui.transport.keyMenu.tooltip", "キー登録の範囲を選ぶ、または未登録の変更を破棄します", "Choose the key scope, or discard unkeyed changes.");
            R("ui.transport.keyFullBody", "全身をキー登録（Shift+K）", "Key the whole body (Shift+K)");
            R("ui.transport.keySelection", "選んだボーンとトラックをキー登録", "Key the selected bones and tracks");

            // タイムライン
            R("ui.timeline.summary", "まとめ", "Summary");
            R("ui.timeline.summary.tooltip", "まとめ行: 表示しているすべてのトラックのキー。◆ をドラッグすると、その時刻のポーズ（全トラックのキー）をまとめて動かします",
                "Summary: keys of all shown tracks. Drag a ◆ to move the whole pose at that time.");
            R("ui.timeline.group.tooltip", "{0}: クリックでトラックを選択、左端の ▸ で開閉。◆ をドラッグするとこのグループのその時刻のキーをまとめて動かします",
                "{0}: click to select its tracks, ▸ to expand. Drag a ◆ to move this group's keys at that time.");
            R("ui.timeline.ruler.tooltip", "クリックかドラッグでフレームを移動。数字はキーの間のフレーム数。右クリックでフレームの挿入と削除。選んだキーの範囲の両端のつまみで伸縮",
                "Click or drag to scrub. Numbers show frames between keys. Right-click to insert or delete frames. Drag the handles at the ends of the selected keys to stretch.");
            R("ui.timeline.emptyGuide", "Scene でボーンの点をドラッグして回し（手足の立方体は IK で移動）、K でキー登録します",
                "In the Scene view, drag a bone's dot to rotate it (drag a hand/foot cube to move it with IK), then press K to set a key.");
            R("ui.timeline.insertFrames", "ここ（{0}F）にフレームを挿入…", "Insert frames here ({0}F)...");
            R("ui.timeline.insertFrames.prompt", "{0}F 以降のキーを後ろへずらすフレーム数", "Frames to insert at {0}F");
            R("ui.timeline.deleteFrames", "ここ（{0}F）からフレームを削除…", "Delete frames from here ({0}F)...");
            R("ui.timeline.deleteFrames.prompt", "{0}F から削除するフレーム数", "Frames to delete from {0}F");
            R("ui.timeline.keyHere", "ここ（{0}F）へキー登録", "Set key here ({0}F)");
            R("ui.timeline.prevKey", "前のキーへ（Alt+,）", "Previous key (Alt+,)");
            R("ui.timeline.nextKey", "次のキーへ（Alt+.）", "Next key (Alt+.)");
            R("ui.timeline.scaleSelection", "選んだキーの範囲を伸縮…", "Stretch selected keys...");
            R("ui.timeline.scaleSelection.prompt", "倍率（2 で 2 倍の長さ、0.5 で半分）", "Factor (2 = twice as long, 0.5 = half)");
            R("ui.prompt.ok", "OK", "OK");
            R("ui.prompt.ok.tooltip", "この値で実行します（Enter）", "Apply with this value (Enter).");
            R("ui.prompt.cancel", "キャンセル", "Cancel");
            R("ui.prompt.cancel.tooltip", "実行せずに閉じます（Esc）", "Close without applying (Esc).");
            R("ui.prompt.value.tooltip", "値を入れて Enter", "Type a value and press Enter.");

            // ステータスバーのヒント（次にすべき操作。ショートカットを含める）
            R("ui.hint.noSession", "Hierarchy でアバターを選び、「新しいクリップで始める」か「クリップを開く」を押します",
                "Select your avatar in the Hierarchy, then press Start with a New Clip or Open Clip.");
            R("ui.hint.suspended", "セッションは中断中です。中断の理由が終わると編集を続けられます", "The session is suspended. Editing resumes when the reason ends.");
            R("ui.hint.playing", "再生中: Space で停止", "Playing: press Space to stop.");
            R("ui.hint.pending", "未登録の変更 {0} 件: K でキー登録、Esc で破棄（Ctrl+Z で戻せます）", "{0} unkeyed change(s): K to set a key, Esc to discard (Ctrl+Z restores).");
            R("ui.hint.blocking", "ブロッキング: , . でフレームを移動し、ポーズを作って K でキー登録。Tab で仕上げへ",
                "Blocking: move with , and ., pose, then press K to set a key. Tab switches to Refine.");
            R("ui.hint.refine", "仕上げ: Alt+, Alt+. で前後のキーへ、/ でキーの中間へ。Tab でブロッキングへ",
                "Refine: Alt+, / Alt+. jump between keys, / goes halfway. Tab switches to Blocking.");
            R("ui.hint.refineBetween", "仕上げ: キーの間です。中割り（HUD かポーズタブ）で前後のポーズを混ぜ、K でキー登録",
                "Refine: between keys. Blend the neighbouring poses with the in-between slider (HUD or Pose tab), then press K.");
        }

        // ---------------- 開始画面 ----------------

        private static void RegisterStartStrings(Reg R, RegTip T)
        {
            R("ui.target.title", "アニメーションの編集を始める", "Start Animating");
            R("ui.target.avatar", "アバター", "Avatar");
            R("ui.target.avatar.tooltip", "編集するアバター（Animator のあるオブジェクト）。Hierarchy で選ぶと自動で入ります。子のオブジェクトを選んでもアバターのルートになります",
                "The avatar to animate (an object with an Animator). Selecting it in the Hierarchy fills this in; selecting a child uses the avatar root.");
            R("ui.target.avatarHint", "Hierarchy でアバターを選ぶと、ここに自動で入ります", "Select your avatar in the Hierarchy and it appears here.");
            R("ui.target.newClip", "新しいクリップで始める", "Start with a New Clip");
            R("ui.target.newClip.tooltip", "空のクリップを作って編集を始めます。保存先: {0}（詳細設定で変えられます）",
                "Create an empty clip and start editing. Path: {0} (change it under Advanced).");
            R("ui.target.openSection", "既存のクリップを編集", "Edit an existing clip");
            R("ui.target.fromController", "コントローラーのクリップ", "Clips in controllers");
            R("ui.target.fromController.tooltip", "アバターの Animator のコントローラー（VRChat の Playable Layers を含む）にあるクリップから選びます",
                "Pick a clip from the avatar's Animator controllers (including VRChat Playable Layers).");
            R("ui.target.clip", "クリップ", "Clip");
            R("ui.target.clip.tooltip", "編集するクリップ。Project からドラッグするか、右の ⊙ で選びます", "The clip to edit. Drag it from the Project window or pick it with ⊙.");
            R("ui.target.open", "クリップを開く", "Open Clip");
            R("ui.target.open.tooltip", "選んだクリップの編集を始めます。編集のしかた: {0}（詳細設定で変えられます）",
                "Start editing the chosen clip. Edit mode: {0} (change it under Advanced).");
            R("ui.target.advanced", "詳細設定", "Advanced");
            R("ui.target.mode", "編集のしかた", "Edit mode");
            R("ui.target.mode.tooltip", "既存のクリップの編集のしかたです。直接: 元のクリップを変えます（始めるときにバックアップを取ります）。派生: 複製したクリップを編集し、元のクリップは変えません",
                "How an existing clip is edited. Directly: changes the original clip (a backup is taken at the start). Derived copy: edits a duplicate and leaves the original unchanged.");
            R("ui.target.mode.Direct", "直接編集（元のクリップを変更）", "Edit directly (modify the clip)");
            R("ui.target.mode.Derived", "派生クリップを作って編集", "Edit a derived copy");
            R("ui.target.mode.NewClip", "新しいクリップ", "New clip");
            R("ui.target.derivedPath", "派生クリップの保存先", "Derived clip path");
            R("ui.target.derivedPath.tooltip", "派生クリップを作る場所です。空なら元のクリップと同じフォルダに「元の名前 + 接尾辞」で作ります",
                "Where the derived copy is created. Empty means next to the original, named with the suffix from Project Settings.");
            R("ui.target.newPath", "新しいクリップの保存先", "New clip path");
            R("ui.target.newPath.tooltip", "新しいクリップを作る場所です。同じ名前があれば番号を付けます", "Where the new clip is created. A number is added if the name is taken.");
            R("ui.target.autoDerived", "このクリップは直接編集できないため、派生クリップを作って編集します", "This clip cannot be edited directly, so a derived copy will be edited.");
            R("ui.target.checks", "開始前の検査", "Start checks");
            R("ui.target.issuesNone", "問題はありません", "No issues.");
            R("ui.target.recover", "前回のセッションを復旧できます", "A previous session can be recovered");
            R("ui.target.recover.tooltip", "DenAni が正しく閉じられなかったときの作業です。復旧すると、最後に記録した状態から編集を続けます",
                "Work from a session that did not close properly. Recovering resumes editing from the last recorded state.");
            R("ui.target.recoverButton", "復旧", "Recover");
            R("ui.target.recoverButton.tooltip", "このセッションを復旧して編集を続けます（アバターとクリップは自動で探します）",
                "Recover this session and continue editing (the avatar and clip are found automatically).");
        }

        // ---------------- パネル（ポーズ、IK、表情、書き出し、検査、履歴、バックアップ） ----------------

        private static void RegisterPanelStrings(Reg R, RegTip T)
        {
            // ポーズ
            R("ui.pose.mirrorPose", "ポーズを左右反転", "Mirror Pose");
            R("ui.pose.copy", "ポーズをコピー", "Copy Pose");
            R("ui.pose.paste", "ポーズを貼り付け", "Paste Pose");
            R("ui.pose.resetPart", "0 に戻す", "Reset");
            R("ui.pose.mirrorFrom", "反対側から反転コピー", "Mirror from other side");
            R("ui.pose.selectTracks", "トラックを選択", "Select Tracks");
            R("ui.pose.fingers", "指の一括操作", "Fingers");
            R("ui.pose.fingers.curlLeft", "左手の握り", "Left curl");
            R("ui.pose.fingers.curlRight", "右手の握り", "Right curl");
            R("ui.pose.fingers.spreadLeft", "左手の開き", "Left spread");
            R("ui.pose.fingers.spreadRight", "右手の開き", "Right spread");
            R("ui.pose.mirrorRange", "キー範囲を左右反転", "Mirror Key Range");
            R("ui.pose.rangeStart", "開始", "Start");
            R("ui.pose.rangeEnd", "終了", "End");
            R("ui.pose.selected", "選んだボーン", "Selected bones");
            R("ui.pose.selected.none", "全身図か Scene でボーンをクリックすると、ここにそのボーンの Muscle のスライダーが出ます", "Click a bone on the body map or in the Scene view to show its Muscle sliders here.");
            R("ui.pose.selected.more", "ほか {0} 本（スライダーは先頭の 4 本だけ出します）", "{0} more (sliders are shown for the first 4 bones only).");
            R("ui.pose.selected.hips", "腰の移動と回転は Scene のハンドルで操作します", "Move and rotate the hips with the handles in the Scene view.");
            R("ui.pose.selected.noMuscles", "このボーンには Muscle がありません", "This bone has no muscles.");
            T("ui.pose.muscle.tooltip", "Muscle の値（-1〜1）。ドラッグ中はプレビューだけ、離すと確定します（オートキー ON ならキー登録、OFF なら未登録の変更）",
                "Muscle value (-1 to 1). Dragging previews; releasing applies it (sets a key with Auto Key on, otherwise an unkeyed change).", "muscle");
            R("ui.pose.common", "よく使う操作", "Common actions");
            R("ui.pose.resetSelectedPart", "部位をリセット", "Reset part");
            R("ui.pose.plantLeft", "左足を接地", "Plant left foot");
            R("ui.pose.plantLeft.tooltip", "左足首を地面と平行にし、足の裏を地面の高さに置きます（脚を IK で曲げます。地面はアバターの位置の高さ）。脚を選んで G でも同じです",
                "Levels the left foot with the ground and puts its sole at ground height (bends the leg with IK; the ground is at the avatar's position). Same as G with a leg bone selected.");
            R("ui.pose.plantRight", "右足を接地", "Plant right foot");
            R("ui.pose.plantRight.tooltip", "右足首を地面と平行にし、足の裏を地面の高さに置きます（脚を IK で曲げます。地面はアバターの位置の高さ）。脚を選んで G でも同じです",
                "Levels the right foot with the ground and puts its sole at ground height (bends the leg with IK; the ground is at the avatar's position). Same as G with a leg bone selected.");
            R("ui.pose.groundBody", "高さを地面に合わせる", "Ground the body");
            R("ui.pose.groundBody.tooltip", "いちばん低い足の裏が地面の高さになるように、ポーズを変えずに全身を上下に動かします（ショートカット: Shift+G）",
                "Moves the whole body up or down, without changing the pose, so the lowest sole touches the ground (Shortcut: Shift+G).");
            R("ui.pose.resetSelectedPart.tooltip", "選んだボーンの部位の Muscle を 0 に戻します", "Reset the muscles of the selected bones' parts to 0.");
            R("ui.pose.mirrorToOther", "反対側へ反転コピー", "Mirror to other side");
            R("ui.pose.mirrorToOther.tooltip", "選んだ部位（左腕など）のポーズを左右反転して反対側へ写します", "Copy the selected part's pose (e.g. left arm) to the opposite side, mirrored.");
            R("ui.pose.mirrorPose.tooltip", "今のフレームのポーズ全体を左右反転します（ショートカット: M）", "Mirror the whole pose at the current frame (Shortcut: M).");
            R("ui.pose.copy.tooltip", "今のフレームのポーズをコピーします", "Copy the pose at the current frame.");
            R("ui.pose.paste.tooltip", "コピーしたポーズを今のフレームに貼り付けます（オートキー ON ならキー登録）", "Paste the copied pose at the current frame (sets keys with Auto Key on).");
            R("ui.pose.inbetween", "中割り", "In-between");
            T("ui.pose.inbetween.tooltip", "前のキーのポーズ（0）と次のキーのポーズ（1）を混ぜます。選んだボーン（無ければ全身）が対象です",
                "Blends the previous key's pose (0) with the next key's pose (1). Applies to the selected bones (or the whole body).", "inbetween");
            R("ui.pose.inbetween.unavailable", "中割りは、仕上げモードで前後にキーがあるフレームで使えます", "The in-between slider works in Refine mode on a frame between two keys.");
            R("ui.pose.fingers.curlLeft.tooltip", "左手の指をまとめて曲げ伸ばしします（-1 で握る、1 で伸ばす）", "Curl or straighten all left fingers (-1 = curled, 1 = straight).");
            R("ui.pose.fingers.curlRight.tooltip", "右手の指をまとめて曲げ伸ばしします（-1 で握る、1 で伸ばす）", "Curl or straighten all right fingers (-1 = curled, 1 = straight).");
            R("ui.pose.fingers.spreadLeft.tooltip", "左手の指の開きをまとめて変えます", "Spread all left fingers.");
            R("ui.pose.fingers.spreadRight.tooltip", "右手の指の開きをまとめて変えます", "Spread all right fingers.");
            R("ui.pose.presets.left", "左手", "Left");
            R("ui.pose.presets.right", "右手", "Right");
            R("ui.pose.preset.Open", "パー", "Open");
            R("ui.pose.preset.Fist", "グー", "Fist");
            R("ui.pose.preset.Point", "指差し", "Point");
            R("ui.pose.preset.Peace", "ピース", "Peace");
            R("ui.pose.preset.ThumbsUp", "サムズアップ", "Thumbs up");
            R("ui.pose.preset.tooltip", "{1}を「{0}」の形にします（オートキー ON ならキー登録）", "Set the {1} hand to \"{0}\" (sets keys with Auto Key on).");
            R("ui.pose.details", "詳細（部位ごとの全 Muscle、キー範囲の反転）", "Details (all muscles per part, mirror key range)");
            R("ui.pose.rangeStart.tooltip", "左右反転する範囲の最初のフレーム", "First frame of the range to mirror.");
            R("ui.pose.rangeEnd.tooltip", "左右反転する範囲の最後のフレーム", "Last frame of the range to mirror.");
            R("ui.pose.mirrorRange.tooltip", "範囲の中の左右のキーを入れ替えて反転します", "Swap and mirror the left and right keys in the range.");
            R("ui.pose.resetPart.tooltip", "この部位の Muscle を 0 に戻します", "Reset this part's muscles to 0.");
            R("ui.pose.selectTracks.tooltip", "この部位のトラックをタイムラインで選びます", "Select this part's tracks in the timeline.");
            R("ui.pose.mirrorFrom.tooltip", "反対側の部位のポーズを左右反転してこの部位へ写します", "Copy the opposite part's pose onto this part, mirrored.");

            // 全身図と部位（Scene の部位の名前 "ui.scene.part.*" も同じ文言にする）
            foreach (var (part, ja, en) in s_PartNames)
            {
                R("ui.part." + part, ja, en);
                R("ui.scene.part." + part, ja, en);
            }
            R("ui.pin.pin", "ピン止め（位置と角度を固定）", "Pin (lock position and rotation)");
            R("ui.pin.pinPosition", "ピン止め（位置を固定）", "Pin (lock position)");
            R("ui.pin.clearAll", "すべてのピン止めを解除", "Unpin all");
            R("ui.pin.unsupported", "ピン止めは手首・足首・肘・膝・腰で使えます", "Pinning works on wrists, ankles, elbows, knees and hips");
            R("ui.bodymap.part.tooltip", "{0}のボーンをまとめて選びます。Shift+クリックで選択に追加", "Select all bones of {0}. Shift+click adds to the selection.");
            R("ui.bodymap.bone.tooltip", "{0}: クリックで選択、Shift+クリックで追加・解除、右クリックでピン止め。色: 赤 = 未登録の変更、黄 = このフレームにキー、橙 = 選択中",
                "{0}: click to select, Shift+click to add or remove. Colors: red = unkeyed change, yellow = key on this frame, orange = selected.");

            // IK
            R("ui.ik.tool", "Scene のポーズツールを使う", "Use the Pose tool in the Scene view");
            R("ui.ik.tool.tooltip", "Scene でボーンを回し、手足の立方体をドラッグして IK で動かすポーズツールを有効にします。セッションを始めると自動で有効になります",
                "Turn on the Pose tool, which rotates bones and moves hands and feet with IK in the Scene view. It turns on automatically when a session starts.");
            R("ui.ik.useRotation", "手足の回転も合わせる", "Match hand/foot rotation");
            R("ui.ik.useRotation.tooltip", "IK で手足を動かすとき、手首・足首の回転も IK のゴールに合わせます", "When moving a hand or foot with IK, also match the wrist/ankle rotation to the goal.");
            R("ui.ik.pinFeet", "腰の移動で両足を固定", "Pin feet when moving hips");
            R("ui.ik.pinFeet.tooltip", "腰を動かすときに足の位置を固定します", "Keep the feet in place while moving the hips.");
            R("ui.ik.pinHands", "腰の移動で両手を固定", "Pin hands when moving hips");
            R("ui.ik.pinHands.tooltip", "腰を動かすときに手の位置を固定します", "Keep the hands in place while moving the hips.");
            R("ui.ik.lookAtEyes", "注視で目も向ける", "Look-at also turns eyes");
            R("ui.ik.lookAtEyes.tooltip", "注視点を動かすとき、頭に加えて目も向けます", "When moving the look-at target, aim the eyes as well as the head.");
            R("ui.ik.swivel", "肘・膝の向き", "Swivel");
            R("ui.ik.swivel.tooltip", "IK で手足を動かすときの肘・膝の向きの決め方です。KeepCurrent: 今曲がっている向きを保つ。Natural: 体の自然な曲げ方向を使う",
                "How the elbow/knee direction is chosen during IK. KeepCurrent: keeps the current bend. Natural: uses the body's natural bend direction.");
            R("ui.ik.lookAtDistance", "注視点の距離", "Look-at distance");
            R("ui.ik.lookAtDistance.tooltip", "注視点のハンドルを頭からどれだけ前に置くか（m）", "How far in front of the head the look-at handle is placed (m).");
            R("ui.ik.unavailable", "このアバターでは IK を使えません", "IK is not available for this avatar.");
            R("ui.ik.bake", "区間ピン留めベイク", "Range Pin Bake");
            R("ui.ik.bake.start", "開始フレーム", "Start frame");
            R("ui.ik.bake.start.tooltip", "ベイクする区間の最初のフレーム", "First frame of the range to bake.");
            R("ui.ik.bake.end", "終了フレーム", "End frame");
            R("ui.ik.bake.end.tooltip", "ベイクする区間の最後のフレーム", "Last frame of the range to bake.");
            R("ui.ik.bake.reference", "基準フレーム", "Reference frame");
            R("ui.ik.bake.reference.tooltip", "手足の位置をこのフレームの位置に固定します", "The hands/feet are pinned where they are at this frame.");
            R("ui.ik.bake.step", "間隔", "Step");
            R("ui.ik.bake.step.tooltip", "キーを打つ間隔（フレーム）。1 なら毎フレーム", "Frames between baked keys. 1 bakes every frame.");
            R("ui.ik.bake.pinRotation", "回転も固定", "Pin rotation");
            R("ui.ik.bake.effector.tooltip", "区間ピン留めベイクで固定する部位", "Effector to pin during the range bake.");
            R("ui.ik.bake.pinRotation.tooltip", "位置に加えて回転も固定します", "Pin rotation as well as position.");
            R("ui.ik.bake.run", "ベイク", "Bake");
            T("ui.ik.bake.run.tooltip", "区間の各フレームで、基準フレームの位置に選んだ部位を固定してキーを打ちます（Undo 1 件）。区間は保護区間になります",
                "Keys each frame in the range so the chosen effectors stay where they are at the reference frame (one undo step). The range becomes a protected range.", "protectedRange");
            R("ui.ik.bake.progress", "区間ピン留めベイク中…", "Baking...");
            R("ui.ik.bake.done", "ベイクしました", "Baked.");
            R("ui.ik.effector.LeftHand", "左手", "Left hand");
            R("ui.ik.effector.RightHand", "右手", "Right hand");
            R("ui.ik.effector.LeftFoot", "左足", "Left foot");
            R("ui.ik.effector.RightFoot", "右足", "Right foot");

            // BlendShape（表情）
            R("ui.bs.none", "BlendShape を持つメッシュがありません", "No meshes with blend shapes.");
            R("ui.bs.search.tooltip", "BlendShape を名前で絞り込みます（開いているメッシュの中）", "Filter blend shapes by name (in the expanded meshes).");
            R("ui.bs.slider.tooltip", "BlendShape の値（0〜100）。ドラッグ中はプレビューだけ、離すと確定します（オートキー ON ならキー登録、OFF なら未登録の変更）",
                "Blend shape value (0 to 100). Dragging previews; releasing applies it (sets a key with Auto Key on, otherwise an unkeyed change).");

            // 書き出し
            R("ui.export.profile", "プロファイル", "Profile");
            T("ui.export.profile.tooltip", "どのレイヤー用に書き出すかを選びます。レイヤーに合わないチャンネルは検査で知らせます",
                "Choose which layer to export for. Channels that do not fit the layer are reported by the checks.", "playableLayers");
            R("ui.export.folder", "フォルダ", "Folder");
            R("ui.export.folder.tooltip", "書き出すフォルダ（Assets から始まるパス）", "Folder to export to (a path starting with Assets).");
            R("ui.export.baseName", "ファイル名", "Base name");
            R("ui.export.baseName.tooltip", "書き出すファイルの名前。プロファイルの接尾辞（_Action など）が付きます", "Name of the exported file. The profile suffix (such as _Action) is appended.");
            R("ui.export.excludeForeign", "対象外のチャンネルを除く", "Exclude foreign channels");
            R("ui.export.excludeForeign.tooltip", "レイヤーに入れられないチャンネルを、エラーにせずに除いて書き出します", "Drop channels that do not belong in the layer instead of failing.");
            R("ui.export.browse", "選択…", "Browse...");
            R("ui.export.browse.tooltip", "書き出すフォルダを選びます（プロジェクトの中だけ）", "Choose the export folder (inside the project only).");
            R("ui.export.run", "書き出し", "Export");
            R("ui.export.run.tooltip", "検査してから書き出します。編集中のクリップは変えません", "Check and export. The clip being edited is not changed.");
            R("ui.export.done", "{0} 個のファイルを書き出しました", "Wrote {0} file(s).");

            // 検査
            R("ui.validation.run", "検査を実行", "Run Validation");
            R("ui.validation.run.tooltip", "保存のときと同じ検査を今の内容で行います", "Run the save-time checks on the current contents.");
            R("ui.validation.none", "問題はありません", "No issues.");
            R("ui.validation.fix", "修正", "Fix");
            R("ui.validation.fix.tooltip", "この問題を自動で直します", "Fix this issue automatically.");
            R("ui.validation.issue.tooltip", "クリックすると、そのトラックをタイムラインで選びます", "Click to select the track in the timeline.");
            R("ui.validation.notices", "通知", "Notices");

            // 履歴
            R("ui.history.initial", "（最初の状態）", "(Initial state)");
            R("ui.history.list.tooltip", "行をクリックすると、その操作の後の状態まで戻す・進めます（Ctrl+Z / Ctrl+Y と同じ履歴）",
                "Click a row to undo or redo up to that edit (the same history as Ctrl+Z / Ctrl+Y).");

            // バックアップ
            R("ui.backup.refresh", "更新", "Refresh");
            R("ui.backup.refresh.tooltip", "バックアップの一覧を読み直します", "Reload the list of backups.");
            R("ui.backup.restore", "復元", "Restore");
            R("ui.backup.restore.tooltip", "このバックアップで編集中のクリップを置き換えます（Undo の履歴は消えます。置き換える前の状態もバックアップします）",
                "Replace the clip being edited with this backup (clears the undo history; the current state is backed up first).");
            R("ui.backup.extract", "別ファイルに取り出す", "Extract");
            R("ui.backup.extract.tooltip", "このバックアップを新しいクリップとして保存します。編集中のクリップは変えません", "Save this backup as a new clip. The clip being edited is not changed.");
            R("ui.backup.delete", "削除", "Delete");
            R("ui.backup.delete.tooltip", "このバックアップを削除します", "Delete this backup.");
            R("ui.backup.confirmRestore", "このバックアップで編集中のクリップを置き換えます。Undo の履歴は消えます。よろしいですか？", "Replace the clip being edited with this backup? The undo history will be cleared.");
            R("ui.backup.confirmDelete", "このバックアップを削除しますか？", "Delete this backup?");
            R("ui.backup.none", "バックアップはありません", "No backups.");
            R("ui.backup.restored", "復元しました", "Restored.");
        }

        private static readonly (string part, string ja, string en)[] s_PartNames =
        {
            ("Root", "ルート", "Root"),
            ("Body", "体幹", "Torso"),
            ("Head", "頭", "Head"),
            ("LeftArm", "左腕", "Left arm"),
            ("RightArm", "右腕", "Right arm"),
            ("LeftLeg", "左脚", "Left leg"),
            ("RightLeg", "右脚", "Right leg"),
            ("LeftFingers", "左手指", "Left fingers"),
            ("RightFingers", "右手指", "Right fingers"),
            ("IkGoals", "IK ゴール", "IK goals"),
        };

        // ---------------- Scene（ポーズツール、オーバーレイ、タイムライン HUD） ----------------

        private static void RegisterSceneStrings(Reg R, RegTip T)
        {
            // ポーズツール
            R("ui.scene.tool.pose", "ポーズ", "Pose");
            Scene.SceneIkStrings.Register((k, ja, en) => R(k, ja, en)); // IK の回転操作（IM7）

            // オーバーレイ
            R("ui.scene.overlay.poseTool", "ポーズツール", "Pose Tool");
            R("ui.scene.overlay.poseTool.tooltip",
                "Scene でボーンを回し、手足を IK で動かすツールを有効にします。ボーンの点をクリックで選択、ドラッグで回転、手足の立方体をドラッグで IK 移動、右クリックでメニュー。セッションを始めると自動で有効になります",
                "Turn on the tool for posing in the Scene view: click a bone's dot to select it, drag it to rotate, drag a hand/foot cube to move it with IK, right-click for a menu. It turns on automatically when a session starts.");
            R("ui.scene.overlay.showBones", "ボーンを表示", "Show Bones");
            R("ui.scene.overlay.showBones.tooltip",
                "ボーンの線を表示します。色は状態を表します（赤: 未登録の変更、黄の縁: 今のフレームにキー、橙: 選択中）",
                "Show the bone lines. Colors show the state (red: unkeyed change, yellow rim: key on this frame, orange: selected).");
            R("ui.scene.overlay.details", "詳細ハンドル", "Detail Handles");
            R("ui.scene.overlay.details.tooltip",
                "肘・膝のポール、注視点、腰の IK ハンドルを常に表示します。オフでも Alt を押している間は表示されます",
                "Always show the elbow/knee poles, the look-at target and the hips IK handle. When off, they show while Alt is held.");
            R("ui.scene.overlay.otherTools", "その他のツール", "Other Tools");
            R("ui.scene.overlay.tool.tooltip", "{0} を有効にします。もう一度押すとポーズツールに戻ります", "Turn on {0}. Press again to return to the Pose tool.");
            R("ui.scene.overlay.noSession", "セッションがありません。dennokoworks > DenAni でアバターを選んで始めます",
                "No session. Open dennokoworks > DenAni and pick your avatar to start.");

            // ホバーの表示
            R("ui.scene.state.keyed", "キーあり", "Keyed");
            R("ui.scene.state.pending", "未登録の変更", "Unkeyed change");
            R("ui.scene.state.none", "キーなし", "No key");
            R("ui.scene.state.locked", "ロック中", "Locked");
            R("ui.scene.hover.ik", "{0}（IK: ドラッグで移動）", "{0} (IK: drag to move)");
            R("ui.scene.ik.LeftHand", "左手", "Left hand");
            R("ui.scene.ik.RightHand", "右手", "Right hand");
            R("ui.scene.ik.LeftFoot", "左足", "Left foot");
            R("ui.scene.ik.RightFoot", "右足", "Right foot");
            R("ui.scene.ik.LeftElbow", "左肘のポール", "Left elbow pole");
            R("ui.scene.ik.RightElbow", "右肘のポール", "Right elbow pole");
            R("ui.scene.ik.LeftKnee", "左膝のポール", "Left knee pole");
            R("ui.scene.ik.RightKnee", "右膝のポール", "Right knee pole");
            R("ui.scene.ik.LookAt", "注視点", "Look-at target");
            R("ui.scene.ik.Hips", "腰（IK）", "Hips (IK)");

            // 右クリックのメニュー
            R("ui.scene.menu.reset", "このボーンをリセット", "Reset This Bone");
            R("ui.scene.menu.mirror", "反対側へ反転コピー（{0} → {1}）", "Mirror to the Other Side ({0} → {1})");
            R("ui.scene.menu.mirrorUnavailable", "反対側へ反転コピー", "Mirror to the Other Side");
            R("ui.scene.menu.selectPart", "部位を選択（{0}）", "Select Body Part ({0})");
            R("ui.scene.menu.selectPartUnavailable", "部位を選択", "Select Body Part");
            R("ui.scene.menu.plantLeft", "左足を接地（地面と平行に） G", "Plant Left Foot (Level with Ground) G");
            R("ui.scene.menu.plantRight", "右足を接地（地面と平行に） G", "Plant Right Foot (Level with Ground) G");
            R("ui.scene.menu.groundBody", "全身の高さを地面に合わせる Shift+G", "Ground the Body Shift+G");
            R("ui.scene.menu.deleteKey", "今のフレームのこのボーンのキーを削除", "Delete This Bone's Keys on This Frame");
            R("ui.scene.menu.copyPose", "ポーズをコピー（選んだ部位） Ctrl+C", "Copy Pose (Selected Parts) Ctrl+C");
            R("ui.scene.menu.pastePose", "ポーズを貼り付け Ctrl+V", "Paste Pose Ctrl+V");

            // 通知
            R("ui.scene.notice.poseCopied", "ポーズをコピーしました（{0} チャンネル）", "Copied the pose ({0} channels).");
            R("ui.scene.notice.boneReset", "{0} をリセットしました（未登録の変更。K でキー登録）", "Reset {0} (unkeyed change; press K to set a key).");
            R("ui.scene.notice.nothingToCopy", "コピーするボーンを選んでください", "Select bones to copy.");

            // タイムライン HUD
            R("ui.scene.hud.noSession", "セッションがありません。dennokoworks > DenAni でアバターを選んで始めます",
                "No session. Open dennokoworks > DenAni and pick your avatar to start.");
            R("ui.scene.hud.first.tooltip", "先頭のフレームへ移動します", "Go to the first frame.");
            R("ui.scene.hud.prevKey.tooltip", "前のキーへ移動します。仕上げでは選んだボーンのキーが対象です（ショートカット: Alt+,）",
                "Go to the previous key. In Refine, the selected bones' keys are used (Shortcut: Alt+,).");
            R("ui.scene.hud.prevFrame.tooltip", "1 フレーム前へ移動します（ショートカット: ,）", "Go back one frame (Shortcut: ,).");
            R("ui.scene.hud.play.tooltip", "再生します（ショートカット: Space）", "Play (Shortcut: Space).");
            R("ui.scene.hud.stop.tooltip", "再生を止めます（ショートカット: Space）", "Stop (Shortcut: Space).");
            R("ui.scene.hud.nextFrame.tooltip", "1 フレーム後へ移動します（ショートカット: .）", "Go forward one frame (Shortcut: .).");
            R("ui.scene.hud.nextKey.tooltip", "次のキーへ移動します。仕上げでは選んだボーンのキーが対象です（ショートカット: Alt+.）",
                "Go to the next key. In Refine, the selected bones' keys are used (Shortcut: Alt+.).");
            R("ui.scene.hud.last.tooltip", "最後のフレームへ移動します", "Go to the last frame.");
            R("ui.scene.hud.middle", "中間へ", "Middle");
            R("ui.scene.hud.middle.tooltip", "前後のキーのちょうど中間のフレームへ移動します。中割りを入れる場所を決めるのに使います（ショートカット: /）",
                "Go to the frame halfway between the surrounding keys, where an in-between usually goes (Shortcut: /).");
            R("ui.scene.hud.scrub.tooltip",
                "クリックかドラッグでフレームを移動します。◆ はキーの位置です（仕上げでは選んだボーンのキー、無ければ全体）。◆ をクリックするとそのキーへ移動します",
                "Click or drag to change the frame. ◆ marks keys (in Refine, the selected bones' keys, otherwise all). Click a ◆ to jump to that key.");
            R("ui.scene.hud.frame", "{0} / {1}F", "{0} / {1}F");
            R("ui.scene.hud.frame.tooltip", "今のフレーム / クリップの長さ（フレーム）", "Current frame / clip length (frames).");
            R("ui.scene.hud.key", "● キー登録 (K)", "● Set Key (K)");
            T("ui.scene.hud.key.tooltip",
                "今のフレームにキー登録します。未登録の変更があればそれを、無ければ選んだボーン（無ければ全身）の今の値をキーにします。Shift+クリックで全身（ショートカット: K / Shift+K）",
                "Set a key at the current frame: the unkeyed changes if any, otherwise the selected bones (or the whole body). Shift+click keys the whole body (Shortcut: K / Shift+K).", "setKey");
            R("ui.scene.hud.pending", "未登録 {0}", "Unkeyed {0}");
            T("ui.scene.hud.pending.tooltip", "未登録の変更があるボーンの数です。K でキー登録、Esc で破棄します",
                "Number of bones with unkeyed changes. Press K to set a key or Esc to discard.", "pending");
            R("ui.scene.hud.blocking", "ブロッキング", "Blocking");
            T("ui.scene.hud.blocking.tooltip", "作業モードをブロッキングにします（ショートカット: Tab で切り替え）",
                "Switch the work mode to Blocking (Shortcut: Tab toggles).", "blocking");
            R("ui.scene.hud.refine", "仕上げ", "Refine");
            T("ui.scene.hud.refine.tooltip", "作業モードを仕上げにします（ショートカット: Tab で切り替え）",
                "Switch the work mode to Refine (Shortcut: Tab toggles).", "refine");
            R("ui.scene.hud.step", "階段", "Stepped");
            T("ui.scene.hud.step.tooltip", "ON にすると、ブロッキングでキーの間を補間せず、前のキーのポーズのまま表示します。OFF（既定）なら補間して動きを確認できます",
                "When on, Blocking holds the previous key's pose between keys instead of interpolating. Off (default) interpolates so you can watch the motion.", "blocking");
            R("ui.scene.hud.inbetween", "中割り", "In-between");
            T("ui.scene.hud.inbetween.tooltip",
                "前のキーのポーズ（0%）と次のキーのポーズ（100%）を混ぜます。離すと確定します（オートキー OFF なら未登録の変更）。Esc で取り消し",
                "Blends the previous key's pose (0%) with the next key's pose (100%). Applied on release (an unkeyed change with Auto Key off). Esc cancels.", "inbetween");
            R("ui.scene.hud.inbetween.range", "{0}F ← → {1}F", "{0}F ← → {1}F");
        }

        // ---------------- ボーンの名前 ----------------

        private static readonly (string name, string ja)[] s_FingerNames =
        {
            ("Thumb", "親指"), ("Index", "人差し指"), ("Middle", "中指"), ("Ring", "薬指"), ("Little", "小指"),
        };

        private static readonly (string name, string ja)[] s_FingerSegments =
        {
            ("Proximal", "付け根"), ("Intermediate", "中"), ("Distal", "先"),
        };

        private static readonly (string name, string ja)[] s_BoneNames =
        {
            ("Hips", "腰"), ("Spine", "背骨"), ("Chest", "胸"), ("UpperChest", "上胸"), ("Neck", "首"), ("Head", "頭"),
            ("Jaw", "顎"), ("Eye", "目"), ("Shoulder", "肩"), ("UpperArm", "上腕"), ("LowerArm", "前腕"), ("Hand", "手首"),
            ("UpperLeg", "太もも"), ("LowerLeg", "すね"), ("Foot", "足首"), ("Toes", "つま先"),
        };

        /// <summary>ボーンの名前（ja: 左上腕、左 人差し指（付け根）。en: Left Upper Arm）を登録する。</summary>
        private static void RegisterBoneNames(Reg r)
        {
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                string name = ((HumanBodyBones)i).ToString();
                string side = string.Empty, rest = name;
                if (name.StartsWith("Left", StringComparison.Ordinal)) { side = "左"; rest = name.Substring(4); }
                else if (name.StartsWith("Right", StringComparison.Ordinal)) { side = "右"; rest = name.Substring(5); }
                string ja = null;
                foreach (var (f, fja) in s_FingerNames)
                {
                    if (!rest.StartsWith(f, StringComparison.Ordinal)) continue;
                    foreach (var (seg, sja) in s_FingerSegments)
                        if (rest == f + seg) ja = side + " " + fja + "（" + sja + "）";
                }
                if (ja == null)
                    foreach (var (b, bja) in s_BoneNames)
                        if (rest == b) ja = side + bja;
                r("ui.bone." + name, ja ?? name, Nicify(name));
            }
        }

        private static string Nicify(string name)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i])) sb.Append(' ');
                sb.Append(name[i]);
            }
            return sb.ToString();
        }
    }
}
