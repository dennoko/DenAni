# IM9 / IM11 ハンドオフ: VRC 連携の拡張とレイヤーの UI 補完

IMPROVEMENT_PLAN.md の S5 段。IM9（P2-VRC-03〜07）と、IM11（P2-LAY-08〜11）のうち「ポーズブレンドの UI」「ミュート・ソロ・重みの表示」「平坦化の事前確認」を実装した。
IM11 の「レイヤーを選ぶとタイムラインとカーブビューがそのレイヤーのトラックを表示・編集する」「タイムラインでのレイヤー切り替え」は、`TimelineView.cs` / `CurveView.cs` を別担当が改修中のため行っていない。代わりに、つなぐためのロジックと契約（§3）を用意した。

## 1. IM9 VRC 連携の拡張

### 1.1 方針（SDK への依存）

VRC SDK が無くても動く部分は Editor.Core（`Core/Vrc/`）と Editor.Features に置いた。Editor.VRC（`DENANI_VRCSDK` のときだけコンパイルされる）には、SDK の型を読む候補の列挙だけがある（`Scripts/Editor/VRC/VrcLinkExtensions.cs`）。

| 機能 | SDK なし | SDK あり |
|---|---|---|
| コントローラーへの配置 | アバターの Animator のコントローラーと、手動で指定したコントローラー | 加えて Playable Layers（Base / Special）のコントローラーが候補に出る |
| パラメータ名の表示 | コントローラーの参照からの集計 | 加えて Expression Parameters の宣言との照合 |
| ループと終端、エモートの検査 | 動く | 同じ |
| 表情の開始、手の形 | 動く | 同じ |

拡張点（Core、`[DenAniExtension]` 付きの実装を ExtensionRegistry が拾う）:

- `IControllerCandidateProvider`（`Core/Vrc/ControllerAssignment.cs`）: 割り当て先の候補。Editor.VRC の `VrcControllerCandidateProvider` が実装。
- `IExpressionParametersProvider`（`Core/Vrc/ParameterUsage.cs`）: Expression Parameters の宣言。Editor.VRC の `VrcExpressionParametersProvider` が実装。
- `ILoopFitLauncher`（`Core/Vrc/ClipChecks.cs`）: IM8 の「ループ合わせ」から実装する（§1.4）。

### 1.2 コントローラーへの配置（P2-VRC-03）

`Core/Vrc/ControllerAssignment.cs`

| メンバー | 内容 |
|---|---|
| `ControllerCandidates.Collect(avatarRoot)` | 候補（拡張の候補 + アバターの Animator のコントローラー。重複なし） |
| `ControllerAssignment.ListLayers(controller)` / `ListStates(controller, layerIndex)` | レイヤー名とステート（サブステートマシンを含む。`ControllerStateRef`） |
| `AddState(controller, layerIndex, clip, stateName, backup, sessionId)` | 新規ステートを追加してクリップを割り当てる。Write Defaults は既存ステートの多数派に合わせる |
| `ReplaceClip(controller, state, clip, backup, sessionId)` | 既存ステートのクリップを差し替える。BlendTree のステートは差し替えない（`BlendTreeKey`） |
| `AssignmentResult` | `Success` / `ErrorKey` / `State` / `BackupPath` / `Added` / `PreviousMotion` |

- 変更の前にコントローラーのアセットを `BackupService.BackupFile`（`BackupReason.Manual`）でバックアップする。バックアップに失敗したら配置しない（`BackupFailedKey`）。メモリ上のコントローラー（アセットでない）はバックアップを飛ばす。
- 変更は `Undo.RecordObject`（コントローラー、ステートマシン、ステート）と `Undo.RegisterCreatedObjectUndo`（新規ステート）で Unity の Undo に載る。アセットの保存はしない（Unity の通常の保存に任せる）。
- クリップはアセットとして保存されている必要がある（`ClipNotAssetKey`）。遷移や条件は作らない。

### 1.3 パラメータ名の表示（P2-VRC-07）

`ParameterUsageFinder.Find(controller, clip, declared)`: コントローラーの中でクリップを使うステート（BlendTree の中を含む）について、そのステートに入る遷移（ステート間、Any State、Entry）の条件、Motion Time / Speed / Mirror / Cycle Offset のパラメータ、BlendTree のパラメータを集める。`FormatMemo` でメモ欄の文章にする。VRChat の組み込みパラメータ（`GestureLeft` など）は注記が付く。`declared` を渡すと Expression Parameters の宣言の有無も注記する。検査ではなく補助情報で、検査結果にはならない。

### 1.4 ループと終端、エモート用の検査（P2-VRC-04、05）

`Core/Vrc/ClipChecks.cs`（計算。`CompiledClip` だけを読む）と `Features/VrcChecks/ClipCheckValidators.cs`（`IValidator`）。

| 検査器 | ID | 対象 | 内容 |
|---|---|---|---|
| `LoopEndValidator` | `clipcheck.loop` | Save、Export、Manual | `loopTime` が有効で先頭と末尾が違う（`clipcheck.loop.mismatch`、Warning。`Channel` に最も差の大きいチャンネル）。`loopTime` 有効で Humanoid なのに `loopBlend`（Loop Pose）が無効（Info）。`loopTime` が無効だが先頭と末尾が一致していて動きがある（Info） |
| `EmoteValidator` | `clipcheck.emote` | Manual のみ | Hips（RootT）の移動量、足の滑り（IK ゴールの接地区間）、先頭と末尾のポーズ |

- 先頭と末尾の比較では RootT の X/Z（水平移動）と RootQ は見ない（移動はあってよいため）。差の許容は `PoseDiff.Tolerance`（チャンネルの種類ごと）。
- 足の滑りは、保存モードのコンパイル結果に足の IK ゴールのカーブがあるときだけ調べる（Foot IK が `AutoOnSave` なら出る。無ければ `EmoteReport.FootChecked` が false で、何も言わない）。接地は「足ごとの最低の高さ + `ContactHeight`」で判定する。
- `ValidationStage.Manual`（新規、Core の `Validation.cs`）: 保存・書き出し・開始では自動で実行せず、VRC チェックのパネルの実行だけで動く。エモートの検査は Action レイヤーのエモートかどうかが分からないので、自動にしていない。
- **IM8 への誘導**: 検査結果のコード `LoopChecks.MismatchCode`（`"clipcheck.loop.mismatch"`）と、`LoopChecks.Analyze(compiled).Mismatches`（差のあるチャンネルと差の大きさ）が入口。`ILoopFitLauncher`（`LabelKey`、`Launch(session, channels)`）を `[DenAniExtension]` 付きで実装すると、VRC チェックのパネルの「ループとエモートを検査」の結果に、差があるときだけそのボタンが出て、差のあるチャンネルが渡される。
- `VrcCheckRunner`: 検査器の ID の接頭辞に `clipcheck.` を足した（`vrc.` と合わせて対象）。`HasVrcModule` は従来どおり `vrc.` の検査器の有無。新しい `HasChecks` は「実行できる検査器があるか」で、VRC チェックのパネルの `IsAvailable` はこれを使う（SDK が無くてもパネルが出る）。`ChooseStage` は Save → Export → Start → Manual の順。

### 1.5 表情の開始と手の形（P2-VRC-06）

| 型 | 内容 |
|---|---|
| `ExpressionStart`（`Features/VrcLink/ExpressionStart.cs`） | `ListSources(avatarRoot)`（BlendShape を持つメッシュと名前）、`Filter`、`Build(session, source, selected)`（選んだ BlendShape のトラックを作り、現在フレームのキーにする。値は仮ポーズ → 評価値 → アバターの初期値の順） |
| `GesturePresets`（`Features/VrcLink/GesturePresets.cs`） | VRChat の 8 つの手の形（Neutral、Fist、HandOpen、Fingerpoint、Victory、RockNRoll、HandGun、ThumbsUp）の指の Muscle の値。Fist、HandOpen、Fingerpoint、Victory、ThumbsUp は既存の `FingerPresets` を使い、Neutral、RockNRoll、HandGun は指ごとに組み合わせる |

開始画面（`TargetSelectView`）には手を入れていない。「表情クリップの開始」は、新規クリップで開始したあと BlendShape タブの「VRC 表情・手の形」で行う（BlendShape の一覧から選んで現在フレームにキー）。

## 2. UI の置き場と優先度

UI_UX_PLAN の優先度（主 = Scene かショートカット、補助 = 右クリックかアイコン、詳細 = 折りたたみやメニュー）に照らして、これらはすべて「詳細」（パネルの中の操作）。

| 場所 | 内容 | 追加したもの |
|---|---|---|
| 出力グループ「書き出し」タブの中 | コントローラーへ配置、使うパラメータ | `VrcLinkPanel`（`denani.panel.vrcLink`、埋め込み、Order 165） |
| 作成グループ「BlendShape」タブの中 | 表情クリップの開始、Gesture の手の形 | `VrcExpressionPanel`（`denani.panel.vrcExpression`、埋め込み、Order 25） |
| 出力グループ「検査」タブの VRC チェック | ループとエモートの検査（基準のクリップ付き） | `VrcChecksPanel` にセクションを追加 |
| 仕上げグループ「レイヤー」タブ | 合成の表示（行ごとの状態、ウェイトのバー、要約、ソロ全解除）、ポーズブレンド、平坦化の事前確認 | `LayerPanel` の変更と `PoseBlendSection`、`FlattenPreviewSection` |

文字列は `Features/VrcLink/VrcLinkL10n.cs`（ja / en。Core の分は `Core/Vrc/VrcLinkCoreL10n.cs`）。`FeaturesL10n.RegisterAll` から 1 行で呼ぶ。ボタン・トグル・主な入力欄とパネルのタブにはツールチップがある。

## 3. IM11 レイヤーの UI 補完

### 3.1 合成の表示（P2-LAY-10）

`LayerStatus`（`Features/Layers/LayerStatus.cs`）: `KindOf(ext, layer)` が状態（`Active` / `Muted` / `SoloElsewhere` / `ZeroWeight`）を返し、`CountActive`、`CountSolo`、`BuildInfos`（UI に渡す `EditLayerInfo` の一覧）がある。レイヤーパネルの行に、状態の文字（寄与するか、しない理由）、ウェイトの細いバー、寄与しないときの薄い表示を付けた。一覧の上に「合成: 寄与 n / 全 m、ソロ k」の要約と、ソロがあるときの「ソロをすべて解除」（1 回の Undo）を置いた。ミュート、ソロ、ウェイトの操作は従来のとおり行の中。重みの「カーブ」は未実装（§5）。

### 3.2 ポーズブレンドの UI（P2-LAY-09）

- `PoseBlendPreview`（`Features/Layers/PoseBlendPreview.cs`）: `Begin(session, other, mask)`（基準 = 今のポーズ）、`Update(session, weight)`（基準と other を混ぜ直して仮ポーズへ。**ウェイトを往復しても積み重ならない**）、`Cancel`（触ったチャンネルの仮ポーズを元に戻す）、`Commit`（現在のフレームのキーにして仮ポーズから外す）、`Keep`（仮ポーズのまま確定）。フレームが変わると `Update` が false を返してプレビューを破棄する。計算は既存の `PoseBlend.Blend`。
- `PoseBlendSection`（レイヤーのパネルの折りたたみ）: 入力元の選択、ウェイトのスライダー、部位マスク（レイヤーのマスクと同じ部位と「Humanoid 以外」）、「プレビュー / キーにする / 仮ポーズのまま確定 / 取り消す」。
- **入力元の拡張点** `IPoseBlendSource`（`Features/Layers/PoseBlendSources.cs`）: `Id`、`LabelKey`、`Order`、`IsAvailable(session)`、`CreateInput(context)`（パネルごとの入力欄 `IPoseBlendInput` を作る。欄は `Root` と `TrySample(out pose, out errorKey)`）。標準は「別のフレーム」「別のクリップのフレーム」「コピーしたポーズ」。**IM5 のポーズライブラリは、`IPoseBlendSource` を実装して `[DenAniExtension("…", Order = 0)]` を付ければ選択肢に出る**（実装のインスタンスは共有なので、状態は `IPoseBlendInput` に持つ。`LabelKey` とその `.tooltip` を登録する）。

### 3.3 平坦化の事前確認（P2-LAY-11）

`LayerFlattenPreview.Compute(document, compiled, settings, context)`（`Features/Layers/FlattenPreview.cs`）: レイヤーが絡むチャンネルについて、ベースのキー数（`KeysBefore`）、合成後のキー数（`KeysAfter`。コンパイル結果から読む）、増えた数（`Increase`）、チャンネルごとの変化（`Channels`。増加の多い順）、キー削減（既定の設定）をかけた後の見込み（`KeysAfterReduction`。合成後のカーブから一時ドキュメントを作って `ReduceOperation.Preview` を実行）、提案するか（`SuggestReduction`: 増えていて、減らせる見込みが 1 割以上）。ドキュメントは変えない。`FlattenPreviewSection`（折りたたみ「平坦化の事前確認」）の「キー数を確認」で表示する。

### 3.4 編集対象のレイヤーと、タイムライン側につなぐもの（今回はロジックだけ）

タイムライン、カーブビュー（Editor.UI）は Features を参照できないので、契約を Core に置いた（`Core/Session/EditLayerTarget.cs`）。実装は `Features/Layers/LayerEditTarget.cs`（`[DenAniExtension]` のファクトリ `LayerEditTargetFactory`）。

```csharp
var target = EditLayerTargets.Get(session);   // セッションごとに 1 つ。実装が無ければ null
```

| メンバー | 内容 |
|---|---|
| `ActiveLayerId` / `IsBase` | 編集しているレイヤー。0 = ベースレイヤー（ドキュメントのトラックそのもの） |
| `Layers` | `EditLayerInfo` の一覧（下の段から）: `Id`、`Name`、`Weight`、`Muted`、`Solo`、`Effective`、`Additive`、`TrackCount` |
| `Changed` | 編集対象のレイヤーが変わったとき、レイヤーの一覧・状態が変わったとき（編集対象が削除されたら自動でベースに戻って発火） |
| `SetActiveLayer(id)` | 切り替える（0 でベース。存在しない ID もベース） |
| `GetChannels()` / `TryGetCurve(channel, out curve)` | 編集対象のレイヤー（ベースならドキュメントのトラック）のチャンネルとカーブ |
| `SetCurve(channel, curve, interactionId)` | 1 チャンネルのカーブを置き換える `OperationResult`（レイヤーは `LayerOperations.SetLayerCurve`、ベースは `SetKeysCommand` / `AddTrackCommand`）。`OperationRunner.Run(session, result)` で実行する。`interactionId` が同じ連続操作（ドラッグ）は 1 つの Undo にまとまる |
| `SetKeys(values, time, interactionId)` | 現在時刻にキーを打つ（レイヤーは `LayerOperations.SetLayerKeys`、ベースは `CommitOverridesOperation`） |

**`TimelineView` / `CurveView` 側でやること**:

1. 開くときと `PanelContext` の寄せ集めのイベント（`Changed` と、`target.Changed`）で `EditLayerTargets.Get(context.Session)` を購読する。
2. 表示するトラック（行）の元を、`target.IsBase` ならこれまでどおり `session.Document.Tracks`、そうでなければ `target.GetChannels()` / `target.TryGetCurve(...)` にする。キーの描画・選択は `IReadOnlyCurve` だけで足りる。
3. キーの移動・追加・削除・接線の変更は、結果の `Curve` を作って `target.SetCurve(channel, curve, interactionId)` を呼び、`OperationRunner.Run` で実行する（ベースのときは、これまでの `KeyOperations` の経路でもよい）。
4. タイムラインのレイヤー切り替えは `target.Layers`（`Effective`、ミュート、ソロ、ウェイトで色分けできる）と `SetActiveLayer`。ミュート・ソロ・ウェイトの変更は `LayerOperations.SetMuted` / `SetSolo` / `SetWeight` を呼ぶ必要があるが、これは Features なので、UI から直接は呼べない。UI が変更するときは、レイヤーのパネル（Features）に任せるか、同じ種類の契約（`IEditLayerTarget` への追加）を足す。
5. 編集対象がベース以外のときは、レイヤーのトラックの値は「レイヤー自身の値」で、Additive やウェイト 1 未満では合成後の見た目と一致しない。レイヤーのパネルの `layers.commitNonOverrideWarning` と同じ注意を表示すること。

## 4. 共有ファイルへの変更

| ファイル | 変更 |
|---|---|
| `Core/Extensibility/Validation.cs` | `ValidationStage.Manual = 8`（`All` には含めない。自動実行しない検査） |
| `Features/FeaturesL10n.cs` | `RegisterAll` に `VrcLink.VrcLinkL10n.RegisterAll()` を 1 行 |
| `Features/VrcChecks/VrcCheckRunner.cs` | 接頭辞に `clipcheck.`、`HasChecks`、`ChooseStage` に Manual |
| `Features/VrcChecks/UI/VrcChecksPanel.cs` | `IsAvailable` を `HasChecks` に、「ループとエモートの検査」のセクションを追加 |
| `Features/Layers/UI/LayerPanel.cs` | 合成の表示（行の状態、バー、要約、ソロ解除）と、ポーズブレンド、平坦化の事前確認の折りたたみを追加 |

`TimelineView.cs`、`CurveView.cs`、`KeyOperations.cs`、`ViewportState.cs`、開始画面（`TargetSelectView.cs`）、IK、ポーズライブラリには触れていない。新しい `[SerializeReference]` の型、Bake ステージ、DocumentExtension は無い（ArchitectureTests への影響なし）。

## 5. 制限・未実装

- 重みの「カーブ」（時間で変わるウェイト）は無い（今のウェイトは 1 つの値）。
- レイヤーを選んだときのタイムライン・カーブビューの表示と編集、タイムラインでのレイヤー切り替えは、§3.4 の契約だけ（UI は別担当の改修のあとに接続する）。
- 配置は、ステートの追加と既存ステートのクリップの差し替えだけ。遷移、パラメータ、レイヤーの新規作成はしない。VRC SDK があっても Playable Layers の「Default」（カスタマイズなし）のレイヤーは候補に出ない（SDK のデフォルトのコントローラーは編集できないため）。
- 足の滑りの検査は、足の IK ゴールのカーブがあるときだけ（Foot IK を `Off` にしていて、ドキュメントにも IK ゴールが無いと調べられない）。接地の判定は高さだけ。
- エモートの検査の閾値（Hips の移動 0.3 / 0.5、接地の高さ 0.03、滑り 0.03、先頭・末尾のポーズの差 = 許容の 3 倍）は `EmoteCheckOptions` の既定値で、UI からは変えられない。
- 開始画面から直接「表情クリップを始める」導線は無い（新規クリップで開始してから、BlendShape タブで始める）。
- ループの検査で、RootQ（向き）と RootT の水平移動は比較に入れていない。

## 6. Unity で確認してほしい点

- VRC SDK あり / なしの両方で、書き出しタブの「VRC 連携」が出ること。SDK ありでは Playable Layers（`customizeAnimationLayers` が有効なもの）のコントローラーが候補に出ること。
- 配置: 新規ステートの追加、既存ステートのクリップの差し替え、Ctrl+Z で戻ること、バックアップのファイル（`BackupPath`。バックアップ設定のルートの下）ができること。Write Defaults が既存の多数派に合うこと。
- 「パラメータを調べる」の結果（遷移の条件、Speed、BlendTree）と、Expression Parameters の宣言の有無の注記。
- VRC チェックの「ループとエモートを検査」: Loop Time を有効にしたクリップで先頭と末尾がずれているとき警告が出ること。Foot IK の自動生成が有効なとき、接地中に動く足が「足が滑っています」と出ること。基準のクリップ（Locomotion の待機など）を指定したときの先頭・末尾の警告。
- BlendShape タブの「VRC 表情・手の形」: 絞り込み、選択、キーを打つ（キーが追加されること）、手の形が左右の指に入ること、VRChat 上の見た目が Fist / Victory / RockNRoll / HandGun で自然か（値は目安）。
- レイヤーのパネル: 行の状態表示（ミュート、ソロの外、ウェイト 0）、ウェイトのバー、要約、ソロの全解除。ポーズブレンド: スライダーを往復しても値が積み重ならないこと、フレームを動かすとプレビューが破棄されること、「キーにする」が 1 回の Undo で戻ること。平坦化の事前確認: 統合した実際のキー数と近いこと。
