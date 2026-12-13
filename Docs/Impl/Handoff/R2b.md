# R2b ハンドオフ: UX5（ウィンドウの整理）と UX4 のタイムライン側の UI

## 1. 追加したもの

### 1.1 ツールバー（§4.7、C-08）

`[クリップ名] ● │ [ブロッキング | 仕上げ] [オートキー] │ ↶ ↷ │（右寄せ）[拡張の項目] [保存] [▼] [⋮]`

- **クリップ名**: ツールチップに保存先と編集のしかた（直接 / 派生 / 新規）を出す。
- **●（`denani-save-state`）**: 保存の状態を色とツールチップで出す（`SaveIndicator`）。
  - 保存済み = 緑、保存待ち = 黄（Keyed）、未保存 = 赤（Pending）、自動保存の停止中 = 橙（Selected）、中断中 = 灰（Locked。理由もツールチップに出す）。
- **作業モード**: 2 つの ToolbarToggle で切り替える。`SetWorkMode` のあと `RequestSample` を呼び、通知を出す。WorkModeChanged で同期する。
- **▼**: 別名で保存…、自動保存（チェック付き）。
- **⋮**: 履歴、バックアップ（右パネルに開く）、設定…（`Preferences/DenAni`）、言語（自動 / 日本語 / English。`DenAniUserPrefs.Language`）、セッションを閉じる。
- **拡張の項目**（`IToolbarItemProvider`）: Left、Right の順に、右寄せの領域の [保存] の左に並ぶ（`ToolbarSection` のドキュメントを更新した）。
- すべてのボタンとトグルにツールチップを付けた。書式は「何をするか。補足（ショートカット: X）」。

### 1.2 右パネルのグループ（§4.7、§8、C-07）

- `Scripts/Editor/UI/Extensibility/UiContracts.cs` に次を追加した。
  - `enum PanelCategory { Create, Refine, Output, Utility }`
  - `IPanelCategory`（任意。実装しないパネルは Refine）
  - `IEmbeddedPanel { string HostPanelId }`（ほかのパネルのタブの中に縦に並べる）
- `UiRegistry` に次を追加した: `GetCategory(panel)`、`GetPanels(category, session, filterAvailable)`、`GetHostPanelId(panel)`。
- `PanelTabs`（Window）は、グループのタブを作る純粋な関数。
  - Utility は常に空。
  - 埋め込みのパネルは、ホストが同じグループにあればホストのタブに入り、無ければ自分のタブになる。
- 割り当て:

| グループ | パネル |
|---|---|
| 作る | ポーズ、IK、表情（BlendShape） |
| 整える | 削減、レイヤー、オニオンスキン、Foot IK、全身 IK |
| 仕上げ | 検査（検証 + VRC チェック）、書き出し、再生確認 |
| その他（タブにしない） | 履歴、バックアップ。⋮ から開き、右パネルに出す（× で閉じる） |

- VRC チェック（`VrcChecksPanel`）は `IEmbeddedPanel` で検証のタブに入る。VRC SDK が無いときは `IsAvailable` が false なので、検証だけになる。パネルの ID は変えていない。
- 書き出しの `Order` を 30 から 45 に変えた。検査（40）の後にするため。
- 選択は SessionState に保存する。
  - `…Window.SelectedGroup`
  - `…Window.SelectedPanel.<グループ>`（グループごとのタブ）
  - `…Window.UtilityPanel`
- `DenAniWindow` の公開 API:
  - `SelectedGroup`、`SelectedPanelId`、`UtilityPanelId`、`CurrentTabIds`
  - `SelectGroup`、`SelectPanel`（そのパネルのグループへ移る。埋め込みならホストのタブ、Utility なら `OpenUtilityPanel`）
  - `OpenUtilityPanel`、`CloseUtilityPanel`
  - `IsCurveOpen`、`SetCurveOpen`
  - `Timeline`、`RebuildFor(session, runtime)`（テスト用）
- グループの見出しには、中身を説明するツールチップを付けた。タブのツールチップは `TitleKey + ".tooltip"` があればそれ、無ければ題名。

### 1.3 ポーズタブ（§4.7、C-09、C-10）

上から順に次のとおり。

1. **全身図**（`BodyMapView`、`BodyMapLayout`、`BodyMapSelection`）
   - 正面図。各ボーンを点のボタンにした。割り当ての無い任意のボーンは出さない。
   - 色は `UiColors.ForBone` と `BoneStateQuery` で決める。
   - クリックで選択（`ViewportState.Selection` を変えるので、Scene とタイムラインに連動する）、Shift+クリックで追加・解除。
   - 部位の見出し（体幹、頭、左腕、右腕、左脚、右脚、左手指、右手指）をクリックすると、部位をまとめて選ぶ。
   - 指は手の横の拡大図に置いた。並びは [右手の拡大図][全身][左手の拡大図]。
2. **選んだボーン**: 選んだボーン（先頭の 4 本まで）の Muscle のスライダーを `MuscleMap` から自動で作る。選択が変わると作り直す。Hips は「Scene のハンドルで操作します」と出す。
3. **よく使う操作**
   - 今のフレームを左右反転、コピー、貼り付け、部位をリセット、反対側へ反転コピー（選んだ部位）。
   - その下に中割りのスライダー（`InbetweenOperation`）。仕上げモードで、前後にキーがあるときだけ有効。
4. **指**: 左右の曲げと開き（既存のスライダー）と、プリセット（パー、グー、指差し、ピース、サムズアップ）。値の表は `FingerPresets` に分けた。
5. **詳細**（Foldout。既定は閉じる）: 部位ごとの全 Muscle（部位名をローカライズした）と、キー範囲の左右反転。

### 1.4 タイムライン、カーブビュー、トランスポート（§4.5、§4.6、C-14、C-12）

- **まとめ行**（`TrackRowKind.Summary`、`TrackListModel.ShowSummary`）
  - 先頭に、表示しているすべてのトラックのキーをまとめた行を出す。
  - 太字で「◆」を付け、ひし形は少し大きく黄色にした。
  - クリックしてもトラックの選択は変えない。
- **キーのドラッグ**
  - まとめ行またはグループの行で、ちょうど 1 つの列（その時刻のその行のキー全部）だけを選んでドラッグしたときは、`MovePoseColumnOperation`（その行のメンバーのトラック）で動かす。移動先の列を選び直す。
  - それ以外は `KeyOperations.Move`（`TimelineCommands.MoveSelectedKeys`。動かしたキーを選び直す）。
  - 判定は `TimelineCommands.IsWholeColumnSelected`。
- **右クリック**（ルーラーと行）: `TimelineMenu.Build` が項目を作る（テストできる）。
  - ここにフレームを挿入…（数を尋ねる。既定 5）
  - ここからフレームを削除…（既定 5）
  - ここへキー登録（そのフレームへ移ってから `Key`）
  - 前のキーへ、次のキーへ
  - 選んだキーの範囲を伸縮…（倍率を尋ねる）
- **数の入力**: PopupWindow ではなく、タイムラインの上に出る入力欄（`InlinePrompt`）にした。Enter で確定、Esc で取り消し。
- **範囲の伸縮**: 両方を作った。
  - ルーラーの下端に、選んだキーの範囲（2 フレーム以上）の帯と、両端のつまみを出す。つまみをドラッグして離すと、反対の端を支点に `KeyOperations.Scale` で伸縮する（`ComputeStretchFactor` = 新しい幅 / 元の幅）。
  - メニューの「選んだキーの範囲を伸縮…」は、範囲の始まりの端を支点にする。
- **ルーラーの間隔の数字**: キーの間のフレーム数を出す。対象は選んだトラックのキー、無ければ全体。間隔が 22px より狭い組は出さない（`RulerIntervals`）。
- **空の状態のガイド**: キーが 1 つも無ければ、ドープシートの中央に「Scene でボーンをクリックして回し、K でキーを登録します」と出す。
- **カーブビュー**: ▸ / ▾ の見出しで開閉する。閉じたときは分割をやめて、タイムラインだけを置く（`TwoPaneSplitView.CollapseChild` は配置の前だと効かないことがあるため）。
- **トランスポート**
  - アイコンは `EditorGUIUtility.IconContent`（`Animation.FirstKey` / `PrevKey` / `NextKey` / `LastKey` / `Animation.Play` / `PauseButton`）。2022.3 の UnityEditor の DLL に名前があることは確認した。読めなければ文字の記号に戻す（`UiIcons`）。
  - 前後のキーへ、中間へ（◆/◆）を追加した。
  - キー登録は 1 つの主ボタン（`transport-key`）にした。アクセント色で、未登録の変更があれば件数を出す。
  - その横の ▼ で、全身をキー / 選んだボーンとトラックをキー / 未登録の変更を破棄。
  - 作業モードはトランスポートに出さない。
- **ステータスバー**: 純粋な関数 `StatusHints.GetHint` が、次の操作のヒントを出す。
  - 優先順位: セッション無し > 中断中 > 再生中 > 未登録の変更 > キーが無い > 作業モードごと（仕上げでキーの間なら中割りの案内）。
  - 通知は 4 秒の間ヒントより優先する（`StatusHints.Choose`）。500ms ごとに更新する。

### 1.5 その他

- `PanelUtil.BindSlider` は、パネルから外れたら購読をやめ、戻ったら購読し直して値を更新する。
- `PanelUtil.MakeButton(text, tooltip, onClick)` を追加した。
- `UiText.GetBoneName(HumanBodyBones)` を追加した。キーは `ui.bone.<名前>`（例: 左上腕、左 人差し指（付け根））。R2a の HUD も使う。
- IK パネルのトグルとボタンにツールチップを付けた。

## 2. 仕様上の判断

- **全身図の左右**: アバターの左が画面の右（向かい合って見る）。左手の拡大図は画面の右側に置き、親指を体の中心の側（画面の左）にした。
- **作業モードの連動**（`WorkModeViewRules`）
  - ブロッキングはトラックを畳み（まとめ行とグループの行が中心）、カーブビューを閉じる。仕上げはトラックを展開し、カーブビューを開く。
  - ユーザーが手で開閉したら、次に作業モードを切り替えるまではその選択を優先する。切り替えたら既定に戻す。
  - カーブビューのユーザーの選択は SessionState（-1 = 選択なし / 0 / 1）に保存するので、ウィンドウの作り直し（言語の切り替えなど）でも残る。
  - トラックの開閉は TimelineView の中の状態なので、ウィンドウを作り直すと作業モードの既定に戻る。
- **ViewHint**: Undo / Redo のときだけ、ヒントのキーの選択を反映する（`ViewHintApplier`）。ドキュメントに無いキーは除く。時刻のヒントは反映しない。フレームの移動は未登録の変更の自動破棄を起こすため。
- **名前の重なり**: 右パネルのグループ「仕上げ」（Output）と、作業モードの「仕上げ」（Refine）が同じ言葉になっている。英語は Finish / Refine で別。R3 で「出力」などに変えるか決めてほしい。
- **オニオンスキンのトグル**: `ToolbarSection.Left` のまま（FeatureUiTests が Left を確かめている）。どちらの区分も右寄せの領域に並ぶので、見た目は変わらない。
- **パネルの題名**: `ui.panel.blendShape` を「表情 / Expressions」、`ui.panel.export` を「書き出し / Export」、`ui.panel.validation` の英語を「Checks」に変えた。
- **キー登録のボタンの文言**: 「キー」から「キー登録」に変えた。破棄は「未登録の変更を破棄（Esc）」。

## 3. 未実装・制限事項

- 全身図の点の位置は固定の表。体型には合わせない。
- 選んだボーンのスライダーは 4 本までにした。それより多いと「ほか n 本」と出す。
- 中割りのスライダーは Humanoid だけ（R1 の `InbetweenOperation` の範囲）。
- 指のプリセットの値は目安。Muscle の符号（-1 が握る側、Spread の正負）は Unity で確かめていない。
- 埋め込み以外のパネル（整える・仕上げの各 Features のパネル、書き出し、表情）のボタンとトグルの一部には、まだツールチップが無い。テストで確かめているのは、ツールバー、トランスポート、グループとタブ、タイムライン、ポーズタブ。
- タイムラインのルーラーとキーの帯は、時刻が変わるたびに間隔の数字を作り直す。キーが非常に多いクリップでは重いかもしれない。
- トランスポートの再生 / 停止のアイコンは、時刻の変化（`PanelChange.Time`）で切り替える。停止しても時刻の変化が来ない場合は、次の変化まで古いアイコンのままになる。

## 4. Unity 上で確認してほしい点

1. **見た目**
   - ツールバーが 1 行に収まるか。狭いウィンドウでは右寄せの項目が押し出されないか。
   - ● の色、作業モードの 2 つのトグルの見え方。
2. **狭いウィンドウ**: 右パネルが 220px のとき、グループの 3 つのボタンとタブ（折り返し）、全身図（右手 68 + 全身 150 + 左手 68 + 余白で約 300px）がどう見えるか。必要ならパネルの最小幅を見直す。
3. **全身図の配置**: 点が人の形に見えるか。腕、脚、指の線、目と顎の位置、左右が向かい合わせになっているか。
4. **全身図の色**: 未登録の変更 = 赤、キーあり = 黄、選択 = 橙。Scene のボーンの色と一致しているか。
5. **指のプリセット**: グー、パー、指差し、ピース、サムズアップが期待した形になるか（とくに親指と Spread の向き）。
6. **カーブビューの開閉**: ▸ / ▾ を押したとき、ブロッキングと仕上げを切り替えたときに、分割の高さが不自然にならないか。
7. **タイムライン**
   - まとめ行の ◆ をドラッグすると、全トラックのポーズの列が動くか。
   - 右クリックのメニューと、数の入力欄が出るか。
   - ルーラーの間隔の数字と、伸縮のつまみが見やすいか。
8. **トランスポートのアイコン**: 組み込みアイコンが出るか（出なければ文字に戻る）。Pro / Personal のスキンで見えるか。
9. **言語の切り替え**: ⋮ > 言語 で、ウィンドウがその言語で作り直されるか。

## 5. テスト

| ファイル | クラス | 内容 |
|---|---|---|
| `Tests/Editor/UI/PanelR2bTests.cs` | `PanelCategoryTests` | 各パネルのグループ、未実装は Refine、Utility はタブにならない、検査のタブ（検証 + VRC チェック）、埋め込みのホストが無いとき |
| 同上 | `BodyMapLayoutTests` | 全ボーンが図の中にある、重ならない、左右対称と向き、部位、ボーン名の登録 |
| 同上 | `FingerPresetTests` | 値が -1〜1、片手の 20 チャンネル、部位 |
| 同上 | `PoseTabTests` | 全身図のクリック（Shift で追加・解除）、部位の選択、割り当ての無いボーンを出さない、トラックの選択、選んだボーンのスライダー、中割りの有効・無効、プリセットの適用、ポーズタブのツールチップ |
| `Tests/Editor/UI/WindowR2bTests.cs` | `WindowRuleTests` | ステータスのヒントの優先順位、通知の優先、作業モードの規則、保存の状態の色と説明、ルーラーの間隔、伸縮の倍率 |
| 同上 | `TimelineR2bTests` | まとめ行の列の移動と Undo、右クリックの挿入と削除、ここへキー登録、前後のキー、範囲の伸縮、中間へ、まとめ行とモードの連動、空の状態のガイド、ViewHint、数の入力欄 |
| 同上 | `DenAniWindowR2bTests` | セッションの有無で組み立て、グループの切り替えでタブが変わる、その他のパネル、カーブビューの開閉の規則、ツールバー・トランスポート・タブ・タイムライン・全身図のツールチップ |
| `Tests/Editor/UI/UiTests.cs`（変更） | — | 標準パネルの順（検査が書き出しの前）、タイムラインの行（まとめ行を含めて 3 行。ブロッキングで作る） |

テストは Unity 上で未実行。コンパイルだけを確かめ、内容は読んで確認した。

## 6. ビルド確認の結果

- `python BuildCheck~/buildcheck.py --tag r2b`: RESULT: OK
- `python BuildCheck~/buildcheck.py --tag r2bn --no-vrc`: RESULT: OK

## 7. ファイル一覧

### 新規

| 種類 | ファイル |
|---|---|
| UI | `Scripts/Editor/UI/Panels/BodyMapLayout.cs`、`BodyMapSelection.cs`、`BodyMapView.cs`、`FingerPresets.cs` |
| UI | `Scripts/Editor/UI/Window/PanelTabs.cs`、`WindowRules.cs`、`UiIcons.cs` |
| テスト | `Tests/Editor/UI/PanelR2bTests.cs`、`WindowR2bTests.cs` |
| 文書 | `Docs/Impl/Handoff/R2b.md` |

### 変更

| 種類 | ファイル |
|---|---|
| UI | `Window/DenAniWindow.cs`（作り直し）、`Window/TimelineView.cs`（`TimelineMenu`、`InlinePrompt`、`TimelineCommands` の追加）、`Window/TransportBar.cs`（作り直し）、`Window/TrackListModel.cs` |
| UI | `Panels/PosePanel.cs`（作り直し）、`Panels/PanelUtil.cs`、`Panels/IkPanel.cs`、`BlendShapePanel.cs`、`ExportPanel.cs`、`ValidationPanel.cs`、`HistoryPanel.cs`、`BackupPanel.cs` |
| UI | `Extensibility/UiContracts.cs`、`Extensibility/UiRegistry.cs`、`UiText.cs` |
| Features | `Fbik/UI/FbikPanel.cs`、`FootIk/UI/FootIkPanel.cs`、`Layers/UI/LayerPanel.cs`、`Reduction/UI/ReductionPanel.cs`、`OnionSkin/UI/OnionSkinUi.cs`、`PlayPreview/UI/PlayPreviewPanel.cs`、`VrcChecks/UI/VrcChecksPanel.cs`（どれも `IPanelCategory` の追加。オニオンスキンはトグルのツールチップも） |
| テスト | `Tests/Editor/UI/UiTests.cs` |

- Core と Model は変更していない。
- `Scripts/Editor/UI/Scene/`、`FbikTool.cs`、`DenAniUserPrefs.cs`、`DenAniSettingsProvider.cs` は変更していない。
- asmdef は変更していない。`.meta` は作っていない。
