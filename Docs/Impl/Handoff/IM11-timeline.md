# IM11 ハンドオフ（統合）: タイムライン・カーブビューのレイヤー編集、ウェイトのカーブ、ポーズ集のブレンド入力元

IM9-IM11.md §3.4 の契約（`IEditLayerTarget`）を、タイムラインとカーブビューにつないだ。あわせて、時間で変わるウェイト、ポーズ集をポーズブレンドの入力元にすること、イーズとレイヤー平坦化の整合を確認した。Unity 実機での確認は未実施（ビルドのみ。VRC あり / `--no-vrc` とも `RESULT: OK`）。

## 1. レイヤー編集の仕組み（影のドキュメント）

既存のキー操作（`KeyOperations`、`KeyEditCommands`、`TimelineCommands`、イーズ、接線、カーブビューのドラッグ）は、すべて「ドキュメントのトラックと `TrackId`」を前提にしている。操作ごとにレイヤー版を作る代わりに、次の方式にした。

- `UI/Window/LayerEditView.cs`（新規）
  - `LayerEditView.Document(session)`: ベース（ID 0）ならセッションのドキュメントそのもの。レイヤーを編集中は、そのレイヤーのカーブを通常のトラックとして並べた「見せるだけのドキュメント」（影）。`TrackId` はチャンネルごとに固定（セッション内で最初に見たときに割り当て、以後変わらない）なので、キーの選択は編集をまたいで保たれる。実ドキュメントの `Revision` と編集対象が同じ間は同じインスタンス。
  - `LayerEditView.Run(context, result)` / `PanelContext.RunEdit(result)`: 影に対して作った結果を、レイヤーへのコマンドに変換して実行する。影の複製にコマンドを適用して差分を取り、変わったチャンネルごとに `IEditLayerTarget.SetCurve` を呼び、`CompositeCommand` 1 つにまとめる（操作 ID も引き継ぐ）。1 操作 1 Undo、ドラッグは同じ interactionId でまとまる。ベースのときは `PanelContext.Run` と同じ。
  - 確認が必要な結果（`NeedsConfirmation`）は未対応（失敗にする）。ビューのヒント（選択の復元）は引き継がない。
- `PanelContext`（`UI/Extensibility/UiContexts.cs`、共有）に追加: `EditDocument`、`IsEditingLayer`、`RunEdit`。編集対象のレイヤーが変わったら（削除でベースに戻る場合を含む）トラックとキーの選択を外し、`PanelChange.Document` を通知する。
- 切り替えたとき、タイムラインのトラック一覧、キーの帯、カーブビュー、イーズのパネルは `EditDocument` を読む（`session.Document` から差し替え）。
- 効く操作（ベースと同じ操作、1 Undo）: キーの移動（ドラッグ、矢印）、削除、コピー・貼り付け、複製、整列、反転、ループ複製、伸縮、接線（モード、ハンドル）、Broken、イーズ（パネルとメニュー）、キーの値と時刻の入力、ポーズの列の移動（まとめ行のドラッグ）。
- 効かない（無効表示）: 「フレームの挿入」「フレームの削除」（ベース専用。レイヤー編集中は右クリックメニューで無効）。ほかのパネル（Scene の HUD、キー間の移動、軌跡など）は従来どおりベースを見る。
- キー登録（K / 右クリックの「ここへキー登録」）は、レイヤー編集中は `TimelineCommands.KeyToLayer`: 仮ポーズがあればそれを、無ければ選んだトラックの今の値を、編集中のレイヤーの現在フレームのキーにする（`IEditLayerTarget.SetKeys`、1 Undo）。Additive やウェイト 1 未満のレイヤーでは「レイヤー自身の値で打った」旨を通知する。

## 2. UI の置き場と優先度

| 場所 | 内容 | 優先度 |
|---|---|---|
| タイムライン上部（絞り込みの下）の「レイヤー」バー | ベース / 各レイヤーのチップ（クリックで切り替え。寄与しないレイヤーは薄く、ウェイトを併記、ウェイトのカーブがあれば「~」）、各レイヤーの M（ミュート）と S（ソロ） | 補助（アイコン） |
| 同バー、編集中のレイヤー | ウェイトのスライダー（ドラッグ中は 1 Undo）、◆（現在フレームにウェイトのキー）、×（ウェイトのカーブを消して固定値に戻す）、Additive / ウェイト 1 未満の注意書き | 補助 |
| トラック一覧の最上段「レイヤーのウェイト」グループ | ウェイトのカーブ（仮想チャンネル。通常のトラックと同じにキーの移動・イーズ・接線を編集できる。カーブビューにも出る） | 詳細 |

レイヤーが 1 つも無いときは、バーは出ない（従来と同じ）。レイヤーの追加・削除・統合・マスク・モードは従来どおり「レイヤー」パネル。

## 3. 時間で変わるウェイト（重みのカーブ）

実装した（小さかったので）。互換を保つ追加のみ。

- `LayerProperties`: `WeightCurve`（キーが無ければ null）、`HasWeightCurve`、`WeightAt(time)`、`IsWeightZero`、`WithWeightCurve(curve)`。コンストラクタに末尾の省略可能引数 `weightCurve`。`Weight`（固定値）はカーブが無いときの値で、カーブがあるときは使わない。値は 0..1 にクランプして評価。
- `LayerBlender`: `LayerContribution.WeightAt(t)`、`IsFullWeight`。スカラー、クォータニオンとも、フレームごとにそのフレームのウェイトで合成する。Override ウェイト 1 の直接コピーは「ウェイトのカーブが無く、固定値が 1」のときだけ。
- `LayerSetExtension`: `IsEffective` は `IsWeightZero` を見る（カーブの全キーが 0 以下なら寄与しない）。ジャーナルの JSON は `weightPreWrap` / `weightPostWrap` / `weightKeys`（キーは既存のトラックと同じ 15 個の整数）を追加。古い JSON（フィールド無し）は固定のウェイトとして読め、スキーマ版は 1 のまま。新しい JSON を古いコードが読んでも、無視されるだけ（ウェイトのカーブは失われる）。
- 保存・書き出しは `LayerFlattenStage` が合成結果だけを書くので、プレビューと保存結果は同じ。
- `EditLayerTargets.WeightChannel`（Core。バインディングのチャンネル `DenAni.LayerWeight/weight`）: 編集対象がレイヤーのとき `GetChannels` / `TryGetCurve` に出て、`SetCurve` / `SetKeys` がレイヤーのウェイトのカーブへの書き込みになる（キーを全部消すと固定のウェイトに戻る）。ドキュメントのトラックにはならない。
- `IEditLayerTarget` に追加: `SetMuted`、`SetSolo`、`SetWeight`、`GetWeightAt`。`EditLayerInfo.HasWeightCurve`。

## 4. ポーズ集をポーズブレンドの入力元に

`Features/PoseLibrary/PoseLibraryBlendSource.cs`（`[DenAniExtension("features.poseBlend.poseLibrary")]`、Order 30）。レイヤーパネルのポーズブレンドの入力元に「ポーズ集」が出る。ポーズの一覧は `PoseLibraryOperations.Scan`（設定の保存先フォルダ）、値は `PoseLibraryApply.Prepare` の `plan.Values`（アバターに合わせたもの）。入力欄に、ポーズの選択、再読み込み、左右反転。文字列は `PoseLibraryL10n.Register` に追加（ja / en、ツールチップあり）。

## 5. イーズとレイヤーの平坦化（確認結果）

- `LayerBlender` の評価はすべて `CurveEvaluator`（`Curve.Evaluate` / `CompiledCurve.Evaluate`）を通るので、ベースとレイヤーのキーの `Key.Ease` は合成のサンプリングで反映される。`LayerFlattenStage`（LayerFlatten）は `EaseBakeStage`（Derived）より前なので、ベースのキーはイーズ付きのまま入力される。
- 合成後（サンプリング済み）のカーブにはイーズは残らない（全フレームのキーになる）。単独のレイヤーの直接コピー（ベースが無く Override ウェイト 1）は、イーズ付きのキーのまま出力して `EaseBakeStage` が焼く。どちらもプレビューと保存で同じ経路。
- 不一致は見つからなかったので、コードの修正は無し。テストを追加（`Tests/Editor/Features/LayerWeightCurveTests.cs`）。
- 既知の差: Hold のイーズ（階段）と合成のサンプリングが重なると、跳びが 1 フレームの傾きになる（フレーム間隔のサンプリングのため）。

## 6. 性能のキャッシュ鍵（IM10 の注意への対応）

- ルーラーのラベルのキャッシュ鍵に、編集中のレイヤー（`LayerEditView.CacheSalt`）を追加。
- カーブの縦軸フィットのキャッシュ鍵に、表示しているドキュメントのインスタンス（影のドキュメントは再作成されるので世代が変わる）を追加。

## 7. 変更・追加したファイル

- 追加: `Scripts/Editor/UI/Window/LayerEditView.cs`、`Scripts/Editor/UI/UiTextLayerEdit.cs`、`Scripts/Editor/Features/PoseLibrary/PoseLibraryBlendSource.cs`、`Tests/Editor/Features/LayerWeightCurveTests.cs`
- 共有ファイルへの変更（小さな差分）: `Core/Session/EditLayerTarget.cs`（契約の追加）、`UI/Extensibility/UiContexts.cs`（`PanelContext`）、`UI/UiText.cs`（登録 1 行）、`UI/Window/TimelineView.cs`、`CurveView.cs`、`CurveInputHandler.cs`、`CurveViewModel.cs`、`EasePanel.cs`、`KeyEditCommands.cs`、`TrackListModel.cs`（`session.Document` から `EditDocument` への差し替え、レイヤーバー、ウェイトのトラックの分類）、`Features/Layers/*`（ウェイトのカーブ、`LayerEditTarget`）、`Features/PoseLibrary/PoseLibraryL10n.cs`。
- 新しい `[SerializeReference]` の型、Bake ステージ、DocumentExtension は無い（ArchitectureTests への影響なし）。

## 8. 制限・未実装

- 編集対象の切り替えは Scene に出していない（タイムラインのバーのみ）。Scene のツールで動かした仮ポーズは、K（またはキー登録）でレイヤーのキーになるが、Scene の表示はつねに合成後の結果。
- レイヤー編集中も、ドープシートの「キー間の移動」「軌跡」「Scene の HUD」などは、ベースのキーを見る。
- 影のドキュメントはレイヤーのカーブだけ（イベント、マーカー、オブジェクト参照は無い）。ロックされたトラックの概念は無い（レイヤーのトラックにロックは無い）。
- ウェイトのカーブのキーの値の範囲は 0..1 にクランプして評価するが、キーの値自体はクランプしない（行き過ぎたキーも保持）。
- 確認が必要な操作（長さの変更など）はレイヤー編集では未対応。

## 9. Unity で確認してほしい点

1. レイヤーを追加してタイムラインのバーが出ること。チップの切り替えでトラック一覧とカーブビューがレイヤーの中身になり、ベースに戻すと元の表示になること。選択が切り替えで外れること。
2. レイヤー編集中のキーの移動（ドラッグ）、削除、Ctrl+C / V / D、接線、イーズが 1 回の Ctrl+Z で戻ること。ベースに戻って合成後の見た目が変わっていること。
3. M / S / ウェイトのスライダー（ドラッグ 1 Undo）。◆でウェイトのキーが打てて、「レイヤーのウェイト」グループにトラックが出て、時刻でウェイトが変わりプレビューに反映されること。×で固定値に戻ること。キーを全部消しても固定値に戻ること。
4. レイヤーを削除したとき（編集中のレイヤー）、自動でベースに戻りバーが更新されること。
5. 保存した .anim が、プレビューと同じ見た目（ウェイトのカーブ、イーズ付きのレイヤーのキー）になること。
6. レイヤーのパネルのポーズブレンドの入力元に「ポーズ集」が出て、ポーズを選んで混ぜられること。
7. セッションを閉じて開き直す、またはジャーナルの復元（クラッシュ復帰）で、ウェイトのカーブが残ること。
