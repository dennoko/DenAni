# WP5b ハンドオフ: Phase 2 の機能の UI と Core の変更

WP5b では次の 3 つを行った。

- WP5a の機能に、WP4 の UI 拡張契約（`IPanelProvider`、`IToolbarItemProvider`、`ISceneTool`、`ISceneOverlay`）で UI を付けた。コードはすべて Features アセンブリ（`Scripts/Editor/Features/<機能>/UI`）にある。
- WP5a のハンドオフ §3 が求めた Core の変更（`OperationResult` の公開の生成メソッド、セッションを閉じる前の警告の拡張ポイント、変換器の共有）。
- テスト（`Tests/Editor/Features/FeatureUiTests.cs`、27 件）。

UI は機能を一通り操作できる最小限のもので、見た目は作り込んでいない。計算と変更は WP5a のオペレーションで行い、UI はそれを呼ぶだけにした。

## 1. 追加した UI

### 1.1 パネル（右側のタブ。標準のパネルの後ろに並ぶ）

| Id | Order | 出る条件 | 内容 |
|---|---|---|---|
| `denani.panel.layers`（`LayerPanel`） | 100 | セッションがある | 追加（空のレイヤー / クリップから。名前と合成モードを指定）、一覧（上の段を先に表示）、名前、モード、ウェイトのスライダー、ミュート、ソロ、加算の基準フレーム、上へ / 下へ、削除、「ここまで統合」、「仮ポーズをキー」、マスク（部位ごとのトグル、Humanoid 以外、除外パス）、「すべて統合」。レイヤーがあるときは「セッション内だけ」の注意を出す。 |
| `denani.panel.footIk`（`FootIkPanel`） | 110 | Humanoid | 生成のモード（しない / 保存時に自動 / 手動）、手のゴール。手動のときは「今すぐ再生成」と「古くなっている」の表示（`FootIkStaleTracker`）。 |
| `denani.panel.reduction`（`ReductionPanel`） | 120 | セッションがある | 誤差の上限（回転、位置（身長比 %）、スケール %、BlendShape、その他）、保護範囲の扱い、高精度の倍率、除外（目、顎、BlendShape）、対象（選択したトラックだけ、フレームの範囲）、プレビュー（削減前後のキー数とトラックごとの数。最大 40 行）、実行（1 件の Undo）。保護範囲（`denani.protected` のマーカー）の一覧・追加・削除。 |
| `denani.panel.onionSkin`（`OnionSkinPanel`） | 130 | セッションがある | ON/OFF、前後の数、間隔の単位（フレーム / キー）、間隔、色、不透明度、減衰、時間の予算。シェーダーが無ければ警告。 |
| `denani.panel.fbik`（`FbikPanel`） | 140 | Humanoid | 全身 IK ツールの ON/OFF、重心の表示、動かす部位、全身 IK の設定（反復回数、腰の追従、硬さ、手足の先を合わせる、足・手の固定、時間の予算）、接触の設定（床、床の高さ、シーンの Collider、レイヤー、体のカプセル、余白）。 |
| `denani.panel.playPreview`（`PlayPreviewPanel`） | 150 | セッションがある | 設定（ウォームアップ、ループ、範囲、速度）、開始・停止、状態とエラー、スクラブ（再生中だけ）。状態は 0.2 秒ごとに読む。 |
| `denani.panel.vrcChecks`（`VrcChecksPanel`） | 160 | VRC の検査器が登録されている（= VRC SDK がある） | VRC の検査をまとめて実行（PhysBone の Is Animated、WD の混在、エミュレーター）。Fix があれば修正ボタン。アバターの Animator のコントローラーの WD の集計。エミュレーターの一覧と「止めたものを戻す」。 |

### 1.2 Scene ツール・補助描画・ツールバー

| 種類 | Id | 内容 |
|---|---|---|
| `ISceneTool` | `denani.tool.fbik`（`FbikTool`、Order 100） | 全身 IK。両手・両足・腰・胸・頭のハンドルをクリックで選び、移動ハンドルで動かす。ドラッグ中は Interaction 層、離すと確定（Pending、オートキーならキー）。Esc で取り消す。 |
| `ISceneOverlay` | `denani.scene.onionSkin`（`OnionSkinOverlay`、Order 50） | オニオンスキンの描画（`OnionSkinState.Enabled` のとき）。 |
| `ISceneOverlay` | `denani.scene.fbikCenterOfMass`（`FbikCenterOfMassOverlay`、Order 60） | 重心と床への投影。体のカプセルが有効ならカプセルも描く。全身 IK ツールが有効なときだけ。 |
| `IToolbarItemProvider` | `denani.toolbar.onionSkin`（`OnionSkinToolbarItem`、Left、Order 100） | オニオンスキンの ON/OFF。 |

補助の型:

- `FeatureUi`（`Features.Common.UI`）: `Run(PanelContext, FeatureOperationResult)`（実行して、エラー → 警告 → 通知の順に 1 つ通知）、`SetExtension`（拡張データの設定を置き換える。JSON が同じなら何もしない）、入力欄の生成。
- `OnionSkinState`（静的、`[InitializeOnLoad]`）: 設定と ON/OFF（SessionState）を持ち、有効な間は今のセッションの `OnionSkinController` を 1 つ作って `EditorApplication.update` から `Tick` を呼ぶ。描画は補助描画から呼ぶ（コントローラーの `Attach` は使わない。二重に描かないため）。
- `FbikToolState`（静的）: セッションの `FbikController` を 1 つ持ち、設定の拡張データが変わったら `ApplySettings` する。Core の `HumanoidPoseService` が作り直されたら（中断・再開）コントローラーも作り直す。
- `ProtectedRanges`（`Features.Reduction`）: 保護範囲の `List` / `Add` / `Remove`（`SetMarkersCommand`、1 件の Undo）。
- `VrcCheckRunner`（`Features.VrcChecks`）: ID が `vrc.` で始まる `IValidator` を、対象の時点（Save → Export → Start の順に最初に当てはまるもの）で今の内容に対して実行する。`ScanAvatarAnimator` はアバターの Animator のコントローラーの WD を集計する（SDK に依存しない）。

文字列は `FeaturesL10n.RegisterUi`（日本語と英語）に足した。

## 2. Core の変更

### 2.1 `OperationResult` の公開の生成メソッド

`Scripts/Editor/Core/Operations/OperationResult.cs` に追加した（既存の internal のメソッドとプロパティはそのまま）。

- `Ok(command, committedChannels = null)`、`NoChange()`、`Error(key, params args)`、`NeedsConfirm(command, confirmationKey, params args)`
- `AddWarning(code, params args)`、`AddNotice(key)`（どちらも自分を返す）
- `ErrorArgs`、`Notices`、`ErrorMessage`（現在の言語で書式を埋めたもの）

`FeatureOperationResult` は Core の結果への薄いアダプターにした。

- `ToOperationResult()`: 警告は Warning の `ValidationIssue`、`AffectedChannels` は `CommittedChannels` に写す。
- 暗黙の変換 `OperationResult r = featureResult;`。そのため `PanelContext.Run(featureResult)` がそのまま使える。ただし `Executed` は変換したほうに立つので、Features の結果に記録したいときは `FeatureUi.Run` か `FeatureOperations.Run` を使う。
- `FeatureOperations.Run` は内部で `OperationRunner.Run` を呼ぶようにした。
- 公開 API（`Ok` / `NoChange` / `Error`、`Warnings` / `Notices` が文字列のリスト）は変えていないので、WP5a のテストはそのままコンパイルできる。

`PanelContext.Report` は `ErrorMessage`（引数付き）を出し、エラーも警告も無ければ最初の通知を出すようにした（UI アセンブリの変更）。

### 2.2 セッションを閉じる前の警告（`ISessionCloseGuard`）

`Scripts/Editor/Core/Session/SessionCloseGuards.cs` を追加した。

- 拡張ポイント `ISessionCloseGuard.GetWarnings(session, reason)`: 知らせたいことのローカライズキーを返す。`[DenAniExtension]` で登録する。
- `SessionCloseGuards.Collect` / `Confirm(session, reason, prompt)`。
  - 確認を出すのは、ライフサイクルのポリシーで未保存の確認をする理由（`User`、`SwitchTarget`）のときだけ。
  - 警告はまとめて 1 回のダイアログにする（`ISessionPrompt.Confirm`、`dialog.closeWarning.*`）。
- `SessionService.Close(reason)` と、`SessionService.Start` で既存のセッションを閉じるとき（`ForceCloseExisting` でない場合）に、未保存の確認の前に呼ぶ。キャンセルすると閉じない。
- Features の実装 `LayerCloseGuard`（`features.layers.closeGuard`）: `LayerOperations.HasLayers` なら `layers.closeWarning` を返す。Core は Features を参照しない。
- `layers.closeWarning` の文言は「保存した合成結果はクリップに残ります」に直した（閉じる時点で未保存のこともあるため）。

### 2.3 変換器の共有

- `FootIkAvatarServiceFactory.Create`: Core の `HumanoidPoseService`（Order 0 で先に作られる）があれば、その変換器を共有する（`FootIkAvatarService.OwnsConverter = false`）。無ければ今までどおり自分で作る。
- `FbikController.CreateForSession`: `HumanoidPoseService` があって `Rig` があれば、その変換器と `RigDescriptor` を共有する（`Service`、`UsesService`）。
- どちらも、共有した変換器は破棄しない（破棄は `HumanoidPoseService` が行う）。
- `FbikController.GetEffectorPositions` を追加した（ハンドルの表示用）。

## 3. 設計からの逸脱と理由

1. **VRC のパネルは Features に置いた**（`Features/VrcChecks`）。VRC アセンブリは UI を参照しないので `IPanelProvider` を実装できない（asmdef は変えていない）。
   - パネルは VRC の検査器を `ExtensionRegistry` 経由で呼ぶだけなので、VRC SDK を参照しない。
   - 検査器が無ければ（SDK が無ければ）パネルは出ない。
2. **削減は「ダイアログ」ではなくパネルにした**。UI Toolkit の C# だけで組むためと、プレビューを見ながら設定を変えられるため。
3. **既存の検査パネルは保存時の検査だけを実行する**（WP4）。そのため、Start / Export の時点の VRC の検査（WD、エミュレーター）は、VRC のパネルで実行する。
4. **全身 IK の座標**: ハンドルの位置は WP4 の IK ツールと同じく `ToolContext.WorkspaceToWorld` / `WorldToWorkspace` で変換した。全身 IK の床の高さはワールドの y なので、アバターのルートの親に回転や移動があると床がずれる（通常はルートの親が無いので一致する）。
5. **オニオンスキンの描画**: `OnionSkinController.Attach` は使わず、Scene の補助描画（`SceneToolHost`）から描く。セッションが Active のときだけ描かれる。
6. **レイヤーのマスクの部位名**は enum の名前（`ObjectNames.NicifyVariableName`）で表示し、ローカライズしていない。
7. **asmdef は変更していない**。新しい `[SerializeReference]` の型は無いので `SerializeReferenceTypes.txt` は変えていない。

## 4. 未実装・制限事項

- レイヤー:
  - レイヤーのカーブの編集（`SetLayerCurve`）と、ポーズのブレンド（`PoseBlend`）の UI は無い。
  - タイムラインはベースのトラックだけを表示する。
  - 「仮ポーズをキー」は、加算やウェイト 1 未満のレイヤーでは注意を出す（値はレイヤー自身の値として書く）。
- 削減のプレビューは、トラックごとのキー数だけを表示する（カーブの重ね表示は無い）。
- オニオンスキンの設定と ON/OFF は、エディタのセッション中だけ保つ（ON/OFF だけはドメインリロードを越える）。
- 全身 IK:
  - ハンドルは移動だけ（回転は無い）。
  - ハンドルの位置は、毎回プレビューのコンパイル結果から計算する（Layout と Repaint のとき）。
  - 重心の表示は毎回の再描画で姿勢を評価する。
- Play プレビュー:
  - パネルの設定はエディタのセッション中だけ保つ。
  - Play Mode 中のウィンドウの再構築でパネルを開き直すと、設定は既定に戻ることがある（ドメインリロード）。
- 設定の拡張データ（FootIk、全身 IK、接触）の変更は、1 回ごとに履歴に 1 件残る。

## 5. Unity 上で確認してほしい点

1. **テストを実行してほしい**: `Tests/Editor/Features/FeatureUiTests.cs`（27 件）と、既存のテスト（特に `UiTests.StandardPanelsAndTimeline_CanBeBuilt`。新しいパネルも作る）。
2. **パネル**: ウィンドウの右側に「レイヤー」「Foot IK」（Humanoid）「キー削減」「オニオンスキン」「全身 IK・接触」（Humanoid）「Play プレビュー」「VRC チェック」（VRC SDK があるとき）のタブが出ること。
3. **レイヤー**:
   - 追加、削除、並べ替え、ミュート、ソロ、モード、マスクで、プレビューが変わること。
   - ウェイトのスライダーのドラッグが履歴の 1 件にまとまること（`PointerDown` を `TrickleDown` で拾っている）。
   - レイヤーがある状態でツールバーの「閉じる」を押すと、レイヤーが失われる旨の確認が出ること。キャンセルで閉じないこと。
   - 別のクリップを開くときも、同じ確認が出ること。
4. **キー削減**: プレビューの数と実行後のキー数が一致すること。保護範囲の追加と削除が Undo できること。
5. **オニオンスキン**:
   - ツールバーの「オニオン」で残像が出ること。
   - 設定の変更が反映されること。
   - フレームを動かしたときに作り直されること。
   - ビルトインと URP の両方で描けること（WP5a の確認事項と同じ）。
6. **全身 IK**:
   - Scene の「DenAni」オーバーレイか全身 IK のパネルでツールを選び、ハンドルのドラッグで全身が動くこと。
   - 離したときに確定し、Esc で取り消せること。
   - 重心と床の投影が出ること。
   - 接触（床、シーンの Collider）の設定が効くこと。
   - Play Mode の前後（中断・再開）の後も、ツールが動くこと（共有の変換器を作り直す）。
7. **Foot IK**: 手動モードで「今すぐ再生成」がキーを書き、その後に姿勢を変えると「古くなっている」が出ること。
8. **Play プレビュー**:
   - 開始で Play Mode に入り、状態の表示が進むこと。
   - 停止で戻ること。
   - スクラブが効くこと。
9. **VRC チェック**:
   - PhysBone の警告の「修正」が Unity の Undo で戻せること。
   - WD の集計、エミュレーターの一覧と「止めたものを戻す」。
10. **変換器の共有**: FootIk の保存時の生成と全身 IK が、`HumanoidPoseService` の変換器で正しく動くこと（以前は別々の `ProxyPoseConverter` を作っていた）。

## 6. ビルド確認の結果

- `python BuildCheck~/buildcheck.py --tag wp5b` → RESULT: OK
- `python BuildCheck~/buildcheck.py --tag wp5b-novrc --no-vrc` → RESULT: OK
- Unity エディタでは実行していない（テストはコンパイルだけを確認した）。
- アーキテクチャの規則:
  - 純ロジック層は変えていない。
  - UI は Features / VRC を参照していない。Core は UI / Features を参照していない。
  - `UNITY_6000` は使っていない。

## 7. ファイル一覧

Core（変更・新規）:

- `Scripts/Editor/Core/Operations/OperationResult.cs`（変更: 公開の生成メソッド、`ErrorArgs`、`Notices`、`ErrorMessage`）
- `Scripts/Editor/Core/Session/SessionCloseGuards.cs`（新規）
- `Scripts/Editor/Core/Session/SessionService.cs`（変更: `Close` と `Start` で閉じる前の警告）
- `Scripts/Editor/Core/Localization/L10nTable.cs`（変更: `op.failed`、`dialog.closeWarning.*`）

UI（変更）:

- `Scripts/Editor/UI/Extensibility/UiContexts.cs`（`PanelContext.Report`）

Features（変更）:

- `Scripts/Editor/Features/Common/FeatureOperationResult.cs`（アダプター）
- `Scripts/Editor/Features/FootIk/FootIkStage.cs`（変換器の共有）
- `Scripts/Editor/Features/Fbik/FbikController.cs`（変換器の共有、`GetEffectorPositions`）
- `Scripts/Editor/Features/FeaturesL10n.cs`（UI の文字列）

Features（新規）:

- `Scripts/Editor/Features/Common/UI/FeatureUi.cs`
- `Scripts/Editor/Features/Layers/LayerCloseGuard.cs`
- `Scripts/Editor/Features/Layers/UI/LayerPanel.cs`
- `Scripts/Editor/Features/FootIk/UI/FootIkPanel.cs`
- `Scripts/Editor/Features/Reduction/ProtectedRanges.cs`
- `Scripts/Editor/Features/Reduction/UI/ReductionPanel.cs`
- `Scripts/Editor/Features/OnionSkin/UI/OnionSkinUi.cs`（`OnionSkinState`、`OnionSkinOverlay`、`OnionSkinToolbarItem`、`OnionSkinPanel`）
- `Scripts/Editor/Features/Fbik/UI/FbikTool.cs`（`FbikToolState`、`FbikTool`、`FbikCenterOfMassOverlay`）
- `Scripts/Editor/Features/Fbik/UI/FbikPanel.cs`
- `Scripts/Editor/Features/PlayPreview/UI/PlayPreviewPanel.cs`
- `Scripts/Editor/Features/VrcChecks/VrcCheckRunner.cs`
- `Scripts/Editor/Features/VrcChecks/UI/VrcChecksPanel.cs`

テスト（新規）:

- `Tests/Editor/Features/FeatureUiTests.cs`（27 件）

| クラス | 件数 | 内容 |
|---|---|---|
| `FeatureUiRegistrationTests` | 5 | 新しいパネル・ツール・補助描画・ツールバーが UiRegistry で見つかり、順序が正しい。タイトルの文字列（日英）。セッションが無いときは出ない。 |
| `FeatureUiSessionTests` | 10 | すべての新しいパネルが Generic のセッションで例外なく作れる（レイヤーとマーカーがある場合も）。レイヤーのパネルの行がドキュメントに追従する。マスクとパスの補助。選択だけの削減の絞り込み。全身 IK と接触の設定がコマンドになる。FootIk のモード。Generic では全身 IK を作らない。オニオンスキンのトグルと補助描画。VRC の検査の時点の選び方。 |
| `ProtectedRangesTests` | 2 | 保護範囲の追加と削除（1 件の Undo、ほかのマーカーを保つ）、不正な入力。 |
| `SessionCloseGuardTests` | 5 | レイヤーのガードの登録。レイヤーがあるときだけ確認し、答えに従う。対話的でない理由では確認しない。失敗するガードを飛ばし、重複を除く。 |
| `OperationResultFactoryTests` | 5 | 生成メソッド、`OperationRunner` の実行条件、Features の結果からの変換、`PanelContext.Run` での実行と通知、FootIk のサービスが変換器を共有する。 |
