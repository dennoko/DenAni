# IM4 ハンドオフ: 軌跡（Motion Trail）

IMPROVEMENT_PLAN.md §3 の IM4（軌跡の表示、速度の色、キーの点のドラッグ編集、キャッシュ）を実装した。Q3 の推奨に従い、ドラッグ編集は `IkDragOperation` に委ねる。

## 1. 何を作ったか

| 項目 | 内容 | UI の優先度 |
|---|---|---|
| 軌跡の表示 | 選んだ部位のワールド位置を、前後 N フレームかクリップ全体でサンプリングして折れ線で描く。フレームごとの小さな点（等間隔なので間隔で速さが分かる）、キーのフレームに大きな点と番号、今のフレームに輪と番号 | 主（Scene）。ON/OFF はツールバー「軌跡」 |
| 対象 | Humanoid: 手首、足首、頭、Hips。選んだ IK エフェクタ、または選んだボーン。「AllLimbs」で 6 つすべて。Generic: 選んだボーンの Transform のワールド位置 | 補助（設定） |
| 速度の色 | 遅い = 青、速い = 赤（色は設定で変えられる）。速さは中央差分、範囲内の最大で正規化 | 詳細（折りたたみ） |
| ドラッグ編集 | キーの点を押してドラッグ → そのフレームへ移動して `IkDragOperation` で IK 移動、離すとキーを更新（1 ドラッグ 1 Undo、Esc で取り消し）。ドラッグ中は線がついてくる。クリックだけならそのフレームへ移動 | 主（Scene） |
| 設定 | 既存の「オニオンスキン」パネルの下に折りたたみ「軌跡」を追加 | 詳細 |

## 2. 公開 API（`Dennokoworks.DenAni.Editor.Features.Trail`）

- `TrailSettings`（Enabled、Range = Around / All、Targets = Selected / AllLimbs、PastFrames、FutureFrames、ShowFrameDots、ShowLabels、SpeedColor、LineColor / SlowColor / FastColor、Editable、TimeBudgetMilliseconds）。
- `TrailTarget`（`ForHumanoid(TrailBone)` / `ForGeneric(path)`、`Key`）、`TrailBone`（Hips、Head、LeftHand、RightHand、LeftFoot、RightFoot）。
- `TrailLine`（`Points[frame]`、`Generation[frame]`）、`TrailCache`（`Validate(revision)`、`Invalidate()`、`GetOrCreate`、`NeedsFrame`）。
- `TrailPlanning`（純粋）: `GetRange`、`OrderFrames`（現在フレームに近い順）、`StaleFrames`、`Speeds`、`MaxSpeed`、`SpeedColor`、`PickNearest`、`TryGetBone`、`TryGetHandle`、`RelevantBones`、`AffectsPath`。
- `ITrailFrameSampler` / `TrailUpdater`（時間の予算つきの作り直し。`OnionSkinUpdater` と同じ形）。
- `TrailController`（セッションごと。`Tick()`、`Lines`、`GetKeyFrames(target)`、`Invalidate()`）。
- UI（`...Trail.UI`）: `TrailState`（ON/OFF は SessionState、コントローラーの生成と破棄、`duringSceneGui` で入力）、`TrailOverlay`（`ISceneOverlay`、Order 70）、`TrailToolbarItem`（Order 110）、`TrailPanelSection`（`OnionSkinPanel` が末尾に足す）、`TrailTool`（描画と入力）。

## 3. キャッシュと作り直しの仕組み（IM10 向け）

- **データ**: 対象ごとに `TrailLine`。クリップ全長（LengthFrames + 1）の `Vector3[]` とフレームごとの世代 `int[]`（-1 = 未計算）。
- **無効化**: `TrailCache.Validate(doc.Revision)` と `EditSession.DocumentChanged` / `DocumentReplaced` で `Generation` を 1 つ進める。値は捨てない（古い値のまま描き続け、作り直した順に差し替わる）ので、ドラッグ後に線が消えない。
- **作り直し**: `TrailController.Tick`（EditorApplication.update、`TrailState` が呼ぶ）。範囲内で世代が古いフレームを、現在フレームに近い順に、`TimeBudgetMilliseconds`（既定 3 ms、最低 1 フレーム）までサンプリングする（`TrailUpdater`）。残りは次の Tick。
- **Humanoid のサンプリング**: `HumanoidPoseSampling.SampleInto`（`session.CreateSampler()`、作業モードに従う）→ 1 つの `ArrayPoseWorkspace` を使い回して `MusclesToWorkspace` → ボーンのワールド位置。アバターの Transform には触れない（プレビューを動かさない）。1 フレームの計算は全対象で共有。
- **現在フレームの点だけ別扱い**: Pending と Interaction の仮ポーズを重ねて、`ChannelOverrideBuffer.Changed` のたびに即座に作り直す（IK ドラッグ中に線がついてくる。1 フレーム 1 サンプルなので軽い）。現在フレームが動いたら、前のフレームの点を「古い」にして仮ポーズ抜きで作り直す。
- **Generic**: `PreviewDriver.Sample`（オニオンスキンと同じ）でフレームを動かして Transform を読み、バッチの最後に `SampleNow` で戻す。再生中とプレビュー OFF のときは作り直しを待つ。現在フレームは動かさず、今の Transform を読む。
- **キーの点**: `GetKeyFrames(target)`（Humanoid は Root と対象に効くボーンの Muscle、Generic は対象と祖先の Transform トラック）。世代が変わるまで使い回す。
- **ボトルネックの目安**: 全体表示（All）で 1 フレーム 1 回の Muscle → ワークスペース変換。長いクリップは数 Tick で埋まる。点の描画は範囲 400 フレームまでフレームの点を出す。

## 4. 制限・未実装

- 頭と Generic のボーンは表示と、クリックでのフレーム移動だけ（IK の位置ハンドルが無い）。ドラッグ編集は手首・足首・Hips。
- 現在フレームの点は、IK のエフェクタ（立方体）と重なるので掴めない（エフェクタを直接動かす）。
- ドラッグ編集は、オートキーの設定に関わらずキーを打つ（軌跡の点は「そのフレームのキー」を動かす操作のため）。
- レイヤー（`Layers`）や IK ゴール、Foot IK の接地補正は反映しない（ドキュメントの Muscle / Root の評価のみ）。
- ブロッキング（ステップ評価）の作業モードでは、軌跡もステップ評価に従う。
- ドラッグはカメラに平行な平面上の移動のみ（軸の拘束なし）。ドラッグ中、他のフレームの点は IK の結果が確定するまで更新しない（確定後にドキュメントの変更で作り直す）。

## 5. Unity で確認してほしい点

1. ツールバーの「軌跡」を ON、手の立方体を選ぶと、手首の線が出るか。前後 20 フレームの点と、キーのフレームに黄色の点と番号が出るか。
2. 「速度で色分け」で、遅いところが青、速いところが赤になるか。「範囲」を All にすると全体が出るか。「対象」を AllLimbs にすると 6 本出るか。
3. キーの点をドラッグ: そのフレームへ移動し、手が追従し、線が更新されるか。離すとキーが更新され、Undo 1 回で戻るか。Esc で取り消せるか。クリックだけでそのフレームへ移動するか。
4. 重くならないか（長いクリップで All）。キーを動かした直後に線が一瞬消えないか。
5. Generic のアバターでボーンを選んだときに軌跡が出るか。再生中の挙動。
6. PoseTool のボーンの点・エフェクタと、キーの点のクリックが取り合いにならないか。
7. `TrailTests`（純粋な計算）と `FeatureTooltipTests`（オニオンスキンのパネルの折りたたみのツールチップ）が通るか。

## 6. 共有ファイルへの変更

- `Scripts/Editor/Features/OnionSkin/UI/OnionSkinUi.cs`: `OnionSkinPanel.Create` の末尾に 1 行（`TrailPanelSection.Create`）。
- `Scripts/Editor/Features/FeaturesL10n.cs`: `RegisterAll` に 1 行（`Trail.TrailL10n.Register()`）。
- `[SerializeReference]`、Bake ステージ、DocumentExtension は増やしていない（`ArchitectureTests` への影響なし）。

## 7. ファイル一覧

- 新規: `Scripts/Editor/Features/Trail/TrailPlanning.cs`、`TrailController.cs`、`TrailL10n.cs`、`UI/TrailTool.cs`、`UI/TrailUi.cs`、`Tests/Editor/Features/TrailTests.cs`
- 変更: 上記の 2 ファイル
