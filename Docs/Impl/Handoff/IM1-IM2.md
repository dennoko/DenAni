# IM1・IM2 ハンドオフ: カーブビューの本格化とドープシート編集の補完

IM1 でカーブビューを「複数カーブの重ね描き、接線ハンドル、接線モードのメニュー、キーの矩形選択と移動、数値入力、過剰な揺れの警告」に作り直した。
IM2 でドープシートに矩形選択、コピー&ペースト、複製、整列、反転、ループ複製、再生ヘッド基準の伸縮を足した。
編集の中身は `KeyOperations`（Core）にあり、UI は薄い。

## 1. 公開 API

### 1.1 Model（`Model/Viewport/ViewportState.cs`）

| 型・メンバー | 内容 |
|---|---|
| `CurveViewState`（`ViewportState.CurveView`） | カーブビューの表示の状態。選択とは別に保持する（ドメインリロードをまたぐ。ドキュメントには保存しない） |
| `.Pinned` / `SetPinned(tracks)` | 固定したトラック。空なら選択に従う |
| `.Hidden` / `SetHidden` / `ToggleHidden` | 凡例で非表示にしたトラック |
| `.Solo` / `ToggleSolo` / `ClearSolo` / `ResetVisibility` | ソロ（同じトラックをもう一度で解除） |
| `.Normalize` / `SetNormalize` | トラックごとの正規化表示 |
| `ResolveCandidates(doc, selection, list)` | 凡例の候補（固定、または選んだトラック + 選んだキーのトラック。非表示も含む。上限 `MaxVisibleTracks` = 32） |
| `ResolveVisible(doc, selection, list)` | 実際に描くトラック（候補から非表示を除き、ソロがあればそのトラックだけ） |
| `Changed` | 変わったとき |

### 1.2 `KeyOperations`（Editor.Core）

| メソッド | 内容 |
|---|---|
| `SetTangents(doc, keys, float? inSlope, float? outSlope, string interactionId = null, float? inWeight = null, float? outWeight = null)` | 接線の傾き（値/秒）を設定。指定した側は Free になる。Broken でないキーは左右が連動（片方だけ指定しても両側に入る）。両方を指定して値が違えば Broken になる。重みを指定するとその側が重み付きになる。同じ `interactionId` の連続実行は Undo 1 件にまとまる。NaN / 無限はエラー `op.invalidValue` |
| `Reverse(doc, keys)` | 選んだキーの範囲を時間方向に反転（両端の時刻は変わらない）。接線の左右と符号、重み、モードも入れ替える。2 キー未満なら何もしない |
| `Repeat(doc, keys, count)` | 範囲 [先頭, 末尾] を `count` 回、範囲の長さを周期として後ろへ貼る。継ぎ目は次のコピーの先頭のキーが前の末尾を置き換える。範囲の長さが 0 は `op.repeatZeroRange`、count < 1 は `op.repeatCount` |
| `MoveWithValue(doc, keys, deltaFrames, deltaValue, interactionId = null)` | 時間と値を同時に動かす（カーブビューのドラッグ） |

ラベルのキー: `cmd.setTangents`、`cmd.reverseKeys`、`cmd.repeatKeys`、`cmd.moveKeysValue`（`L10nTable` に追加）。

### 1.3 UI（Editor.UI.Window）

| 型 | 役割 |
|---|---|
| `CurveView` | 要素の組み立てと描画だけ。ツールバー（フィット、正規化、固定、選んだキーのフレームと値の入力）、凡例、プロット |
| `CurveViewModel` | 状態: 表示するトラック（`Tracks`: 色、値の対応 `Map`、`Track`）、凡例の候補、縦軸（`Axis`、`FitMode`）、選んだキーの接線ハンドル（`Handles`）、ドラッグ中のプレビュー（`Drag`、`DragFrames`、`DragDisplayValue`、`Marquee`）。`Update(document, viewport, plotSize)` を描画とポインター押下のたびに呼ぶ |
| `CurveInputHandler` | 入力: ポインター、ホイール、キー、メニュー（`BuildMenu()`、`BuildTangentMenu()`）。編集は `KeyEditCommands` / `KeyOperations` を `PanelContext` 経由で呼ぶ |
| `CurveViewMath` | 純粋な計算: `CurveAxis`（値 ⇄ y）、`TrackValueMap`（正規化）、`HandleOffset` / `SlopeFromHandle` / `WeightFromHandle`、`IsOvershoot`、`NearestPoint` ほか |
| `KeyEditCommands` | ドープシートとカーブビューが共有するキー編集（`CopySelected`、`PasteAtPlayhead`、`DuplicateSelected`、`SnapSelected`、`ReverseSelected`、`RepeatSelected`、`ScaleAboutPlayhead`、`DeleteSelected`、`MoveSelectedWithValue`、`SetTangentMode`、`SetBroken`、`SetKeyValue`）。操作後に選択を選び直す |
| `KeyEditShortcuts.Attach(host, context, requestDuplicate)` | Ctrl+C / V / D を、フォーカスのある要素だけに付ける（KeyDown と Unity の Copy / Paste / Duplicate コマンドの両方。二重実行を防ぐ） |
| `DopeSheetMath` | 矩形選択の計算（`KeysInRect`、`Combine`） |
| `UiTextCurve`（`Editor.UI`） | IM1・IM2 の文字列。`UiText.EnsureRegistered` から 1 行で呼ぶ |
| `UiColors.CurveSeries` / `ForCurve(i)` / `CurveOvershoot` / `CurveHandle` | カーブビューの色 |

## 2. 操作と優先度（UI_UX_PLAN の分類）

### カーブビュー

| 操作 | 優先度 |
|---|---|
| キーのクリック、ドラッグ移動（Shift で縦横に拘束）、矩形選択（Shift で追加、Ctrl で反転）、接線ハンドルのドラッグ、F、Delete | 主（ショートカットと直接操作） |
| 右クリックのメニュー（接線モード、フィット、正規化、コピー、貼り付け、複製、整列、反転、繰り返し）、Shift+T の接線モードのメニュー | 補助 |
| 凡例（チェック = 表示、名前 = ソロ）、フィット、正規化、固定、数値入力欄 | 補助（アイコンとツールバー） |
| 重みのドラッグ（Shift+ハンドル）、中ボタン / Alt+ドラッグのパン、ホイールの縦ズーム | 詳細 |

- 表示するトラック: 選んだトラックと、選んだキーのトラック。グループの行を選ぶとそのグループ全体が重なる。
- 縦軸: 既定は自動フィット。F で選んだキーにフィット（キーが無ければ全体）、Home で自動に戻す。ホイール、パンで手動になる。
- 正規化: Muscle は元から -1〜1 なのでそのまま。それ以外はキーの値の範囲が -1〜1 になる。正規化中に複数のトラックのキーを縦に動かすと、つかんだキーのトラックの値の差を全部のキーに同じ量だけ加える。
- 過剰な揺れ: Muscle の値が -1〜1 を越えた部分を赤で重ね、±1 の線を赤く出す。

### ドープシート

| 操作 | 内容 |
|---|---|
| 空き地のドラッグ | 矩形選択。行（上下）とフレーム（左右）の両方向。Shift で追加、Ctrl で反転。クリックだけなら従来どおりフレーム移動と行の選択 |
| Ctrl+C / Ctrl+V / Ctrl+D | コピー、再生ヘッドへ貼り付け、ずらし量を尋ねて複製（既定は選択範囲の長さ）。タイムラインかカーブビューにフォーカスがあるときだけ |
| 右クリック | 再生ヘッド基準で伸縮、コピー、貼り付け、複製、整列、反転、繰り返し（既存の項目の後ろに追加） |
| ルーラーの端のつまみ | 既存（選択範囲の伸縮）。IM2 の「ドラッグ用のつまみ」はこれを使う |

## 3. 拡張の入口（IM3、IM10 の担当へ）

- **IM3（区間のイーズのパネル）**: `CurveView.OverlayHost`（プロットの全面に重なる要素。既定はポインターを受けない。パネルは `pickingMode = Position` にして `position: absolute` で置く）にパネルを足す。
  区間の選択は、`CurveInputHandler.PointerDownHook`（左ボタンを押したとき、既定の処理より先に呼ばれる。true で既定の処理を止める）で拾う。
  描画の追加は `CurveView.Drawing`（`Painter2D` と `CurveViewModel` を渡す。再生ヘッドの後に呼ばれる）。座標は `CurveViewModel.Axis`（値 ⇄ y）、`Scale`、`Fps`、`Tracks[i].Map` から。
  Reverse は区間の `Key.Ease` を入れ替えていない（IM3 で `Reverse` のイーズの扱いを足すこと）。
- **IM10（描画の間引き、仮想化）**: カーブは `CurveView.Draw` の 1 か所で `curve.Evaluate` を `CurveViewModel.SampleStepPixels`（既定 2px）刻みで呼ぶ。トラックごとのキャッシュを足すならここ。
  `CurveViewModel.Update` は描画のたびと、ポインターを押したときに呼ばれ、候補の解決、値の対応、縦軸のフィット（全トラックを 8px 刻みで評価）を行う。重いのはここ。表示の上限は `CurveViewState.MaxVisibleTracks`（32）。
  ドープシートは `TimelineView.KeyStrip.Draw`（行ごと）と `DopeSheetMath.KeysInRect`（矩形選択は全メンバーのキーを走査）。

## 4. 制限・未実装

- 重み付きの接線（Shift+ハンドル）は、Unity のカーブとの一致を確認していない。Unity で確認してほしい。
- カーブビューのキーのドラッグは、離したときに 1 件のコマンドにする（ドラッグ中はキーの位置だけがプレビューで、カーブの形は変わらない）。接線のドラッグは、ドラッグ中も実行してカーブを更新する（interactionId で Undo 1 件）。
- 接線のハンドルは、選んだキーが 64 個を超えると出さない。Constant（傾きが無限）のハンドルは出さない。
- ハンドルを編集すると、その側（Broken でなければ両側）が Free になる。
- ドープシートの Ctrl+D のずらし量の入力は正の数のみ（`KeyOperations.Duplicate` は負も扱える）。
- 「まとめ行の選択ならポーズ全体」のコピーは、まとめ行を選ぶとその列の全キーが選択されるので、通常のコピーで同じ結果になる（専用の経路は無い）。
- Scene のポーズのコピー（PoseTool）は変更していない。Ctrl+C / V / D は DenAni ウィンドウ内の `TimelineView` / `CurveView` にフォーカスがあるときだけ働く。
- `ViewHint`（キーの選択のヒント）は Undo / Redo のときだけ反映される既存の仕組みのまま。新しい操作は操作の直後に選択を選び直す。

## 5. Unity で確認してほしい点

1. 3 本以上のカーブを選ぶと重なって出るか。凡例のチェックとソロ、固定、正規化。
2. 接線ハンドルをドラッグしてカーブが変わり、Ctrl+Z 1 回で戻るか。Broken のキーでは左右が別々に動くか。
3. 接線モードを切り替えて保存したクリップを Unity の Animation ウィンドウで開き、カーブが一致するか。
4. Muscle が -1〜1 を越えると赤くなるか。
5. Ctrl+C / V / D が、タイムラインとカーブビューにフォーカスがあるときだけ効き、Scene の操作と衝突しないか（Unity の Edit メニューの Copy / Paste / Duplicate のコマンドでも二重に実行されないか）。
6. 右クリックのメニューが出るか。Shift+T の接線メニュー（`GenericDropdownMenu`）の位置。
7. ドープシートの矩形選択（空き地のドラッグ、Shift、Ctrl、行をまたぐ選択、スクロールしたとき）。

## 6. テスト

`Tests/Editor/UI/CurveViewTests.cs`: `SetTangents`、`Reverse`、`Repeat`、`MoveWithValue`、`CurveViewState`、`CurveViewMath`、`DopeSheetMath`。
