# DenAni 機能改善計画（IMPROVEMENT_PLAN.md）

- 版: v0.2（2026-12-16。v0.1: 計画。v0.2: IM1〜IM12 の実装結果を §9 に追加。統合で IM11 のタイムライン連携、重みのカーブ、ポーズ集のブレンド入力元を追加）
- 位置づけ: 既存のアニメーション作成ツール（標準 Animation ウィンドウ統合型、専用プロジェクト型、ポーズ撮影型、物理・AI 支援型、Blender / Maya などの DCC）と比べたときの機能面の不足を埋める計画。`requirements.md` の Phase 1・2 と `UI_UX_PLAN.md` の実装を土台にする。
- 対象外: テストの作成・実行と Unity 実機での確認は、この計画では扱わない（別途行う）。ただし各 WP は「ロジックを Core / Model に置き、UI は薄くする」（UI_UX_PLAN P-7）を守るので、あとからテストを足せる形にする。
- 関連: `requirements.md`（要件 ID）、`ARCHITECTURE.md`（拡張点）、`UI_UX_PLAN.md`（UI 方針。作業フローは「Scene でブロッキング → タイムラインで仕上げ」、操作数の最小化、優先度の可視化）。

---

## 1. 改善項目の一覧と優先度

調査（コードと文書の読み取り）で分かった不足を、効果と依存関係で並べた。

| 順 | WP | 内容 | 主な理由 | 規模 |
|---|---|---|---|---|
| 1 | **IM1** | カーブビューの本格化（複数トラック、接線ハンドル、接線モード UI） | 仕上げ工程の中心。モデルと `KeyOperations` は対応済みで UI だけ無い | 中 |
| 2 | **IM2** | ドープシート編集の補完（矩形選択、キーのコピー&ペースト、スケール、整列） | 同上。`KeyOperations.Copy/Paste/Scale` は実装済み | 小〜中 |
| 3 | **IM3** | イーズ（緩急）: プリセットと 4 点ベジェ（`KeyEase` の実装） | 区間ごとの緩急が付けられない。Phase 3 の MMD 式補間の前倒し | 中 |
| 4 | **IM4** | 軌跡（Motion Trail）の表示と編集 | 弧と軌道の確認手段が無い | 中 |
| 5 | **IM5** | ポーズライブラリ（保存、一覧、適用、部分適用） | 資産の使い回し。ポーズ主体の VRC 制作で効く | 中 |
| 6 | **IM6** | 補間と中割りの対象拡大（Generic、BlendShape、IK ゴール）と、別クリップの区間の取り込み | 表情やギミックも同じ流れで作れるように | 中 |
| 7 | **IM7** | IK の回転操作（手足の回転ギズモ、FBIK の回転、手首のトラックボール） | ポーズ作りの穴 | 小〜中 |
| 8 | **IM8** | 動きの質を上げる自動化（オーバーラップ、ドラッグ、ループ合わせ） | 動きの質。IM1・IM3 の後 | 中 |
| 9 | **IM9** | VRC 連携の拡張（コントローラ配置、ループと終端の整合、エモート用の検査） | VRC 特化の優位を伸ばす | 中 |
| 10 | **IM10** | 性能の底上げ（差分コンパイル、仮想化の確認、キャッシュ） | キーが多いクリップ向け | 小〜中 |
| 11 | **IM11** | レイヤーの UI 補完（カーブ編集、ポーズブレンド、タイムライン表示） | 実装済みのロジックに UI が無い | 小 |
| 12 | **IM12** | 撮影とカメラ（Phase 3 の P3-CAM / P3-REC の入口） | 動画用途。最後 | 大 |

依存関係:

```
IM1 ─┬─ IM3 ─── IM8
     ├─ IM4
IM2 ─┘
IM5 ── IM6
IM7（独立）  IM9（独立）  IM10（独立）  IM11（独立）  IM12（IM3 の後）
```

- IM1 と IM2 は同じファイル（`TimelineView.cs`、`CurveView.cs`）に触るので、1 人の担当が続けて行う。
- IM5、IM7、IM9、IM10、IM11 は IM1〜IM3 と並行できる。ファイルが重ならないよう §6 で分担を決める。

---

## 2. 共通の方針

1. **ロジックは Model / Core、UI は薄く。** 新しい操作は `Core/Operations` の Operation か Model のコマンドにする。既存の `CommandBus`、`History`（1 操作 1 Undo）を通す。
2. **既存の契約を使う。** パネルは `IPanelProvider`（グループは `IPanelCategory`）、Scene のものは `ISceneTool` / `ISceneOverlay`、書き出しは `IExportProfile`、後段処理は `IBakeStage`、拡張データは `IDocumentExtension`。新しいアセンブリは作らない。
3. **UI_UX_PLAN の優先度を守る。** 新しい操作ごとに「主 / 補助 / 詳細」を決め、主は Scene かショートカット、補助は右クリックかアイコン、詳細は折りたたみやメニューに置く。
4. **文言。** すべての文字列は `L10nTable` の ja / en に置き、ボタンとトグルにはツールチップを付ける（UI_UX_PLAN §4.9）。
5. **永続化。** ドキュメントに載る新しいデータは `JournalDtos` のスキーマを上げ、古いスキーマの読み込みを残す。ユーザー設定は `DenAniUserPrefs`、プロジェクト設定は `DenAniProjectSettings`。
6. **互換。** 新しい型や設定は、Unity 2022.3 と Unity 6 の両方でコンパイルできるようにする（`UNITY_6000` の分岐は Compat 層に閉じ込める）。
7. **ビルド確認。** `BuildCheck~/buildcheck.py` を、実装した作業単位ごとに通す。

---

## 3. 各 WP の設計

### IM1 カーブビューの本格化

**現状:** `CurveView` は選んだ最初のトラック 1 本だけを描き、キーの縦ドラッグで値を変える。接線の表示も編集も無い。

**目標:** Blender の Graph Editor に近い操作で、複数カーブを重ねて見ながら、接線を直接つまんで整えられる。

| 項目 | 内容 |
|---|---|
| 複数トラック | 選んだトラックすべてを重ねて描く（色分けは `UiColors` に追加）。凡例をクリックでソロ / 非表示。Humanoid はグループ単位でまとめて出せる |
| 縦軸 | 自動フィット、選んだキーにフィット（`F`）、トラックごとの正規化表示（Muscle は -1〜1 に揃えて重ねる） |
| 接線ハンドル | 選んだキーの両側にハンドルを描いてドラッグできる。Broken のときは左右別、そうでなければ連動。Weighted の重みは詳細扱い（Shift ドラッグ） |
| 接線モード | 右クリックと `Shift+T` 系のメニュー: Clamped Auto / Auto / Linear / Constant / Free / Broken。`KeyOperations.SetTangentMode` / `SetBroken` を呼ぶだけ |
| キー操作 | クリック選択、矩形選択、移動（縦横の拘束は Shift）、削除、コピー、貼り付け（IM2 と共通のロジック） |
| 範囲表示 | 再生ヘッドと現在値の読み出し、選んだキーの時刻と値の数値入力欄（P1-TL-16） |
| 過剰な揺れの検出 | Clamped Auto でも起きる行き過ぎ（オーバーシュート）の警告帯（カーブが Muscle の可動域を越えたら赤） |

**実装:**
- `UI/Window/CurveView.cs` を「描画」「入力」「ビューの状態」に分ける（`CurveViewModel`、`CurveInputHandler`）。座標の変換と当たり判定は純粋な関数にする（`CurveViewMath`）。
- `ViewportState` に、カーブビューで表示するトラックの集合とソロの状態を足す（既存の選択と分けて保持）。
- 接線の編集は新しい `KeyOperations.SetTangents(keys, inSlope, outSlope, interactionId)`（ドラッグ中は同じ `interactionId` で 1 件にまとめる）を追加する。

**受け入れ基準:** 3 本以上のカーブを重ねて見られる。接線をドラッグしてカーブの形が変わり、Undo 1 回で戻る。モードを切り替えても保存したクリップのカーブが Unity のカーブと一致する。

### IM2 ドープシート編集の補完

**現状:** クリック選択と移動はある。矩形選択、コピー&ペースト、スケール、整列の UI が無い。ロジックの `KeyOperations`（`Copy`、`Paste`、`Scale`、`Duplicate`、`SnapToFrame`）は実装済み。

| 項目 | 内容 | ショートカット |
|---|---|---|
| 矩形選択 | 空白をドラッグ。Shift で追加、Ctrl で反転。トラック行とフレームの両方向 | — |
| コピー&ペースト | 再生ヘッドの位置へ貼る。まとめ行の選択ならポーズ全体 | `Ctrl+C` / `Ctrl+V`（タイムラインにフォーカスがあるときだけ） |
| 複製 | 選んだキーを任意のフレーム数だけずらして複製 | `Ctrl+D` |
| スケール | 選んだキーを再生ヘッドか左端を基準に伸縮。ドラッグ用のつまみ（範囲選択の端） | — |
| 整列 | 選んだキーを最も近いフレームへ（既存の `SnapToFrame`） | 右クリック |
| 反転 | 選んだ範囲を時間方向に反転（ループ用の逆再生） | 右クリック。新しい `KeyOperations.Reverse` |
| ループ複製 | 範囲を N 回繰り返して貼る | 右クリック。新しい `KeyOperations.Repeat` |
| キー値の数値入力 | 選んだキーの値と時刻を入力 | — |

**実装:** `TimelineView` のポインタ処理に矩形選択のモードを追加し、`ViewportState.Selection` を更新する。クリップボードは既存の `KeyOperations.Clipboard`。Ctrl+C / V は Scene のポーズのコピーと衝突しないよう、フォーカスの場所で振り分ける（UI_UX_PLAN §7.1 の方針）。

### IM3 イーズ（緩急）

**現状:** `KeyEase` と `EaseKind.CubicBezier` の型があるが、評価にもコンパイルにも使われていない。

**目標:** キーとキーの間の区間ごとに、時間の進み方（緩急）を付けられる。MMD 式の 4 点ベジェと、Blender のような名前付きプリセットの両方を使える。

| 項目 | 内容 |
|---|---|
| データ | `Key.Ease`（右側の区間に掛ける）。`EaseKind` に `Preset`（名前付き）を追加せず、プリセットは 4 点ベジェの値の表として持つ |
| プリセット | Ease In / Out / In-Out（Sine、Quad、Cubic、Back、Bounce 近似）、Hold（階段）、Linear |
| 評価 | `CurveEvaluator`: 区間の正規化時刻 t を `ease(t)` に置き換えてから、通常のエルミート評価をする。X のベジェはニュートン法と二分法で解く（重み付き接線と同じ解法を再利用） |
| コンパイル | 保存する `.anim` は Unity の接線表現にしか載せられない。**区間をサンプリングして追加キーに焼く**（`EaseBakeStage`、`IBakeStage`）。焼く間隔は誤差の許容（既定 0.5%）で決める。焼かれたキーは書き出し専用で、編集モデルには戻さない |
| UI | カーブビューでイーズを選んだ区間に、MMD 風の小さな正方形パネル（4 点ベジェ）を出す。ドープシートの右クリックにプリセットのメニュー。HUD の中割りスライダーの横に「緩急」のドロップダウン |
| 区間のコピー | 前後の区間のイーズを別のキーへコピー（IM2 のコピーに含める） |

**実装上の注意:**
- ベイクした結果が、編集中のプレビュー（モデル上の評価）と一致すること。プレビューも同じ `DocumentCompiler` を通るので、`EaseBakeStage` を標準ステージに足せば一致する。
- キー削減（`ReduceOperation`）は、焼かれた追加キーを削ってしまう。削減は編集モデルのキー（`Ease` 付き）に対して行い、焼きは削減の後に行う。
- ジャーナルのスキーマに `Ease` を追加する（`JournalDtos`）。

### IM4 軌跡（Motion Trail）

**目標:** 選んだボーン（または IK エフェクタ）の通り道を Scene に線で描き、弧と速さを見ながら直せる。

| 項目 | 内容 |
|---|---|
| 表示 | 選んだボーンのワールド位置を、表示範囲（前後 N フレームか全体）でサンプリングして折れ線で描く。キーのフレームに点、フレーム番号のラベル |
| 速度の見える化 | 点の間隔で速さが分かる（等間隔のフレーム点）。色で速度を表す（遅い = 青、速い = 赤）設定も用意する |
| 編集 | キーの点をドラッグすると、そのフレームで IK 移動（既存の `IkDragOperation`）して、キーを更新する。ドラッグ中は線が更新される |
| 対象 | 手首、足首、頭、Hips。Generic ボーンはワールド位置を直接 |
| 計算 | 範囲の全フレームの姿勢を評価する。評価は `PoseSampling` を使い、キャッシュ（`OnionSkinCache` と同じ方式）を再利用する |

**実装:** `Features/Trail/`（`TrailController`、`TrailPlanning`、`UI/TrailTool`）を新設する。`ISceneOverlay` で描画し、設定は `OnionSkin` と同じパネルにまとめる。サンプリングは作り直しをフレームごとに分割して、ドラッグを妨げない。

### IM5 ポーズライブラリ

**目標:** 作ったポーズを保存して一覧から呼び出せる。別のアバターにも使える。

| 項目 | 内容 |
|---|---|
| 保存 | 今のフレームのポーズ（部位を限定できる）を、`ScriptableObject` ではなく **`.denpose`（JSON）** として `Assets/…/DenAniPoses/` に保存する。Humanoid の Muscle 値と Root、Generic は名前（相対パス）と値、BlendShape は名前と値 |
| サムネイル | 保存時にアバターを Scene カメラ相当で撮影して縮小画像を付ける（`Camera.Render`、背景透過）。失敗しても保存はできる |
| 一覧 | パネル「ポーズ」に、サムネイル付きのグリッド、検索、タグ、お気に入り |
| 適用 | クリックで今のフレームに適用（仮ポーズ）。部位の選択（全身 / 上半身 / 手指 / 表情）を保つ。強さのスライダー（0〜100% でブレンド）。`PoseBlend` を再利用 |
| 左右反転適用 | 適用時に反転するオプション |
| 他のアバター | Humanoid は Muscle 値なのでそのまま使える。Generic は名前で対応させ、無いものは飛ばして一覧を警告に出す |
| 取り込み | 既存の `.anim` から、指定した時刻のポーズを `.denpose` に取り込む |

**実装:** `Core/Operations/PoseLibraryOperations.cs`（保存と適用）、`Features/PoseLibrary/`（パネル）。保存先と命名は `DenAniProjectSettings` で設定できる。

### IM6 補間と中割りの対象拡大、別クリップの取り込み

| 項目 | 内容 |
|---|---|
| Generic の中割り | `InbetweenOperation` を、Generic の Transform（位置は線形、回転は slerp、スケールは線形）と BlendShape（線形）に広げる。IK ゴールのチャンネルは Humanoid と同じ Muscle 空間で |
| 部位ごとの中割り | 腕だけ、脚だけ、表情だけを中割りするオプション（HUD のスライダーの対象部位のトグル） |
| 別クリップの区間の取り込み | 別の `.anim` を開いて、区間を選び、今のクリップの再生ヘッドの位置へ貼る。読み込みは `ClipReader` を再利用。トラックの対応は名前とバインディング。位置は「そのまま」か「Hips を合わせる」（Hips の位置と向きを今のポーズに揃える） |
| 区間のブレンド | 貼った区間の前後 N フレームで、元のクリップとブレンドして継ぎ目をなじませる（`PoseBlend` を時間方向に適用） |

**実装:** `InbetweenOperation` を `IInbetweenChannelSet` の実装ごとに分ける（Humanoid、Generic、BlendShape）。取り込みは `Core/Operations/ClipImportOperation.cs`。

### IM7 IK の回転操作

| 項目 | 内容 |
|---|---|
| 手足の回転ギズモ | IK エフェクタ（手首、足首）を選んだとき、移動ハンドルと一緒に回転リングを出す。回転のドラッグを `IkDragOperation` の `UseRotation` に渡す。Two-Bone は末端のねじれを前腕と下腿へ分配（`Twist` 設定を使う）。WP2 の「ねじれが表せず収束しない」制限は、分配を実装して解消する |
| FBIK の回転 | FBIK のエフェクタ（Hips、Chest、Head、手足）に回転ハンドルを足す。`XpbdBodySolver` は回転の目標を既に持つので、目標の回転を `FbikController` から渡す |
| 手首のトラックボール | 手首は IK エフェクタと位置が重なるため、`Ctrl` を押してのドラッグで手首のトラックボールにする（`PoseToolMath` に分岐を足す） |
| 空間の切り替えの UI | `P1-IK-07`（ローカル / ワールド / 任意オブジェクト基準）のハンドルごとの切り替えを、Scene のエフェクタの右クリックメニューに置く |

### IM8 動きの質を上げる自動化

| 項目 | 内容 |
|---|---|
| オーバーラップ（追従） | 選んだボーン群（髪、尻尾、耳、腕の先）に、親の動きから遅れて追従する動きを付ける。ボーンの階層に沿って、遅れ（フレーム数）と減衰を設定。実装は、親の回転カーブを時間方向にずらして重ねる後処理 |
| ドラッグ（引きずり） | 末端ほど遅れる。上と同じ処理の設定違い |
| ループ合わせ | 先頭と末尾のポーズ、速度を合わせる。末尾のキーを先頭へコピーし、接線を連続にする。「ループの継ぎ目の検査」を検査パネルに足す |
| 滑らかに | 選んだ範囲のカーブを平滑化（ガウシアン、強さ指定）。接地保護の範囲は除外（`ProtectedRanges` を再利用） |
| ノイズの除去 | 小さな揺れを削る（キー削減とは別。値の高周波を除く） |

**実装:** `Features/Polish/` に `OverlapOperation`、`LoopFitOperation`、`SmoothOperation` を置く。結果はプレビューしてから確定（キー削減と同じ「実行前に影響を表示」）。

### IM9 VRC 連携の拡張

| 項目 | 内容 |
|---|---|
| コントローラへの配置 | 書き出したクリップを、選んだ AnimatorController のステートに割り当てる（新規ステートの追加、既存ステートのクリップ差し替え）。変更は Undo と、コントローラのバックアップ付き。VRC SDK があれば Playable Layers の候補を使う（P1-VRC-06 の続き） |
| ループと終端 | クリップの `loopTime`、`loopPose`、`Loop Time` のチェック。ループ時は先頭と末尾の差を検査（IM8 のループ合わせへ誘導） |
| エモート用の検査 | Action レイヤーに置く前提で、足の滑り（接地区間の足の速度）、Hips の移動量、1 フレーム目と末尾のポーズ、`Locomotion` との境の検査 |
| 表情のアニメーション | FX 用の表情クリップを作る専用の開始（BlendShape の一覧から開始）。Gesture の手の形（`HandLeft/RightGesture`）のプリセットで指の Muscle を作る |
| Expression Parameters | 作ったクリップが使うパラメータの名前を、メモ欄に出す（検査ではなく補助情報） |

**実装:** `Editor/VRC/` に `ControllerAssignment`、`EmoteChecks` を置く。VRC SDK が無いときも、AnimatorController への配置は VRC 無しで動く（SDK 依存の部分だけ分ける）。

### IM10 性能の底上げ

| 項目 | 内容 |
|---|---|
| 作業モード切り替え | 全カーブの書き直しをやめ、階段表示のトラックだけを差分で更新する（`DocumentCompiler` の「ステップ」を別のキャッシュ軸にする） |
| ルーラーとキー帯 | 時刻が変わるたびに間隔の数字を作り直さない。表示範囲が変わったときだけ作り直す。キーの描画は表示範囲の分だけ（仮想化） |
| カーブ描画 | 多数のカーブを描くとき、サンプル数を画面の幅に合わせる（間引き） |
| オニオンスキンと軌跡 | `BakeMesh` の結果をキャッシュし、編集があったフレームの範囲だけ作り直す |
| FBIK | ドラッグ中は反復を減らし、離したときに仕上げる（`P2-FBIK-08` の実装を確認し、追いつかない場合の間引きを入れる） |

### IM11 レイヤーの UI 補完

実装済みのロジックに UI を付ける。

| 項目 | 内容 |
|---|---|
| レイヤーのカーブ編集 | レイヤーを選ぶと、タイムラインとカーブビューがそのレイヤーのトラックを表示して編集できる（`SetLayerCurve`） |
| ポーズブレンドの UI | 別のポーズ（別のフレーム、別のクリップのフレーム、IM5 のポーズ）を、スライダーと部位の選択でブレンド。`PoseBlend` を呼ぶ |
| 合成の表示 | タイムラインのレイヤー切り替え、重みのカーブ、ミュートとソロ |
| 平坦化の事前確認 | 保存で増えるキー数と、キー削減の提案を表示 |

### IM12 撮影とカメラ（入口）

要件 P3-CAM-01、P3-REC-01 の前倒しの入口だけを作る。

| 項目 | 内容 |
|---|---|
| 注視点カメラ | 注視点、距離、回転、視野角の 4 要素でカメラを定義する `IDocumentExtension`。要素ごとに IM3 のイーズ。ドキュメントに載るが、アバターのクリップには書き出さない（別アセット） |
| カメラのプレビュー | Scene ビューにカメラのギズモ。Game ビューへの切り替えボタン |
| 撮影 | Play Mode に入り、Unity Recorder（任意の依存）で連番画像か動画を出力。PhysBone のウォームアップ（既存の `P2-PB-05`）を再利用 |
| 静止画 | 現在のフレームの画像を、背景透過で保存（ポーズ集の撮影用。IM5 のサムネイルと共通のコード） |

---

## 4. 追加する要件 ID（requirements.md へ反映する案）

| ID | 内容 | WP |
|---|---|---|
| P2-CRV-01〜05 | 複数カーブ表示、接線ハンドル、接線モード UI、数値入力、オーバーシュート警告 | IM1 |
| P2-DOP-01〜06 | 矩形選択、コピー&ペースト、複製、スケール、反転、ループ複製 | IM2 |
| P2-EAS-01〜05 | `KeyEase` の評価、焼き込み、プリセット、ベジェパネル、区間コピー | IM3 |
| P2-TRL-01〜04 | 軌跡の表示、速度表示、ドラッグ編集、キャッシュ | IM4 |
| P2-LIB-01〜06 | ポーズの保存、サムネイル、一覧、適用、反転、取り込み | IM5 |
| P2-INB-01〜04 | Generic と BlendShape の中割り、部位ごとの中割り、別クリップの取り込み、区間のブレンド | IM6 |
| P2-IKR-01〜04 | 手足の回転、FBIK の回転、手首のトラックボール、空間の切り替え UI | IM7 |
| P2-POL-01〜05 | オーバーラップ、ドラッグ、ループ合わせ、平滑化、ノイズ除去 | IM8 |
| P2-VRC-03〜07 | コントローラへの配置、ループの整合、エモート検査、表情開始、パラメータ名の表示 | IM9 |
| P2-PRF-01〜05 | 性能の項目 | IM10 |
| P2-LAY-08〜11 | レイヤーのカーブ編集、ブレンド UI、合成の表示、平坦化の事前確認 | IM11 |
| P3-CAM-01、P3-REC-01 | 既存の ID を IM12 で着手 | IM12 |

---

## 5. 拡張点と文書への影響

| 対象 | 変更 |
|---|---|
| `Model/Document/Key.cs`、`KeyEase.cs` | `Ease` を評価に使う（IM3）。ジャーナルのスキーマを 1 つ上げる |
| `Model/Evaluation/CurveEvaluator.cs` | イーズ付きの区間の評価（IM3） |
| `Model/Compilation/StandardStages.cs` | `EaseBakeStage` を、キー削減の後・Foot IK の前に追加（IM3） |
| `Core/Operations/KeyOperations.cs` | `SetTangents`、`Reverse`、`Repeat`（IM1、IM2） |
| `Core/Operations/InbetweenOperation.cs` | 対象の拡大（IM6） |
| `Core/Operations/` | `PoseLibraryOperations`、`ClipImportOperation`（IM5、IM6） |
| `UI/Window/CurveView.cs`、`TimelineView.cs` | 分割と機能追加（IM1、IM2） |
| `UI/Extensibility/UiContracts.cs` | 変更なし。新しいパネルは `IPanelProvider`、Scene は `ISceneOverlay` |
| `ViewportState` | カーブビューの表示集合、軌跡の設定（セッション内の状態） |
| `ARCHITECTURE.md` | §6（コンパイル）に `EaseBakeStage`、§11（UI）にカーブビュー、軌跡、ポーズライブラリを追記 |
| `requirements.md` | §4 の追加 ID を反映（版を 0.4 にする） |
| `UI_UX_PLAN.md` | §5 の操作の優先度の表に新しい操作を追加。カーブビューは「詳細」だが、仕上げモードでは既定で開く |

---

## 6. 実装の割り振り

ファイルの衝突を避けるため、次の段で進める。

| 段 | WP | 主に触る場所 | 並行 |
|---|---|---|---|
| S1 | IM1、IM2 | `UI/Window/`、`Core/Operations/KeyOperations.cs` | 他の段と並行できる（ただし IM3 の前に完了） |
| S2 | IM3 | `Model/`（Key、評価、コンパイル、ジャーナル）、`UI/Window/CurveView.cs` | S1 の後 |
| S3 | IM5、IM6 | `Core/Operations/`、`Features/PoseLibrary/` | S1・S2 と並行 |
| S4 | IM7 | `UI/Scene/`、`IK/`、`Features/Fbik/` | 並行 |
| S5 | IM9、IM11 | `Editor/VRC/`、`Features/Layers/` | 並行 |
| S6 | IM4、IM10 | `Features/Trail/`、`Core/Preview/`、`Model/Compilation/` | S2 の後 |
| S7 | IM8 | `Features/Polish/` | S2 の後 |
| S8 | IM12 | `Features/Camera/` | S2 の後。最後 |

**推奨する着手順:** S1 → S2 を最優先で進め、その間に S3 と S4 を並行する。S1 と S2 が終わった時点で、仕上げ工程（カーブ、キー、緩急）の穴が埋まる。

---

## 7. 決めておきたいこと

| # | 論点 | 推奨 | 別案 |
|---|---|---|---|
| Q1 | イーズを `.anim` に書くとき | **サンプリングして追加キーに焼く**。編集モデルは `Ease` を保つ | イーズ非対応にして、Unity の接線だけで近似する（キーが増えず、再現性が下がる） |
| Q2 | ポーズライブラリの形式 | **`.denpose`（JSON）**。差分が見やすく、バージョン管理しやすい | `ScriptableObject`（インスペクタで見えるが、スキーマ変更に弱い） |
| Q3 | 軌跡の編集（ドラッグ） | **入れる**（IK 移動に委ねる） | 表示だけにする（実装は小さい） |
| Q4 | オーバーラップ等の自動化の置き場 | **「整える」グループの新しいパネル「磨く」** | 既存の「削減」パネルに入れる |
| Q5 | IM12 の範囲 | 注視点カメラと連番出力まで。MMD 仮想リグは含めない | IM12 を計画から外し、Phase 3 で改めて計画する |

---

## 8. 範囲外（この計画では扱わない）

- テストの作成と実行、Unity 実機での確認。
- MMD 準標準の仮想リグ（P3-MMD-01）、ニューラル自動ポージング（P3-AI-01）、身長差リターゲットの比較（P3-RTG-01）。
- 新しい書き出し形式（FBX、BVH の書き出し）。

---

## 9. 実装の結果（v0.2）

IM1〜IM12 を実装した。Unity 実機での確認とテストの実行は未実施（ビルド確認のみ。確認項目は各ハンドオフにある）。実装された名前・制限は各ハンドオフが正で、本節は計画との差分の要約。

| WP | 状態 | ハンドオフ | 計画からの主な差分・未実装 |
|---|---|---|---|
| IM1 | 実装済み | `Handoff/IM1-IM2.md` | `CurveViewModel` / `CurveInputHandler` / `CurveViewMath` / `KeyEditCommands` に分割。`ViewportState.CurveView`（固定、非表示、ソロ、正規化）を追加。キーのドラッグは離したときに 1 コマンド（ドラッグ中は位置のみプレビュー）。接線ハンドルは選んだキーが 64 個を超えると出さず、Constant のハンドルも出さない。重み付き接線の Unity との一致は未確認 |
| IM2 | 実装済み | `Handoff/IM1-IM2.md` | `Reverse` / `Repeat` / `MoveWithValue` / `SetTangents` を `KeyOperations` に追加。Ctrl+C / V / D はタイムラインとカーブビューにフォーカスがあるときだけ。まとめ行のコピーは通常のコピーと同じ経路（専用経路なし）。Ctrl+D のずらし量は正の数のみ |
| IM3 | 実装済み | `Handoff/IM3.md` | `EaseKind` に `Hold` を追加（プリセットは `EasePresets` の表）。`EaseBakeStage` は Derived / OrderInPhase -100（キー削減の後ではなく、Foot IK の前の Derived の先頭）。ジャーナルのスキーマを 2 にし、`EaseActivationMigrator` を追加。区間を直接クリックして選ぶ操作と、区間の途中へキーを挿入したときの ease の分割は未実装。Bounce は近似 |
| IM4 | 実装済み | `Handoff/IM4.md` | `Features/Trail/` を新設（`TrailCache` は `OnionSkinCache` の再利用ではなく、世代つきのフレーム単位の独自キャッシュ）。頭と Generic ボーンは表示とフレーム移動のみ（ドラッグ編集は手首・足首・Hips）。レイヤー、IK ゴール、Foot IK の接地補正は反映しない |
| IM5 | 実装済み | `Handoff/IM5-IM6.md` | `.denpose`（JSON）、`PoseLibraryOperations`、パネル「ポーズ集」（作るグループ）、`AvatarSnapshot`（IM12 と共有）。強さのスライダーはライブプレビューなし（次の適用から効く）。IK ゴールのチャンネルは保存しない。**`IPoseBlendSource` への接続は未実装**（IM11 のポーズブレンドの選択肢に出ない） |
| IM6 | 実装済み | `Handoff/IM5-IM6.md` | `IInbetweenChannelSet`（Humanoid / Generic / BlendShape）、`PoseParts` による部位ごとの中割り（HUD の「対象 ▾」）、`ClipImportOperation`。「Hips を合わせる」は Humanoid の RootT / RootQ のみ。クリップの長さの延長はしない |
| IM7 | 実装済み | `Handoff/IM7.md` | `LimbTwist`（ねじれの分配、上限 80 度）、手足と FBIK の回転リング、Ctrl+ドラッグの手首トラックボール、ハンドルの空間の切り替え。**空間はギズモの向きだけを決める**（ワールドへのピン留めやオブジェクト追従は未実装）。Hips の輪の回転ギズモは出さない |
| IM8 | 実装済み | `Handoff/IM8.md` | `Features/Polish/` とパネル「磨く」（整えるグループ、Order 125）。Humanoid の Muscle を駆動元にしたオーバーラップは未対応（自分のカーブを遅らせるだけ）。結果のプレビューは数値表示のみ。`LoopFitLauncher`（`ILoopFitLauncher`）は確認なしで実行（Undo で戻す） |
| IM9 | 実装済み | `Handoff/IM9-IM11.md` | `Core/Vrc/` に `ControllerAssignment`、`ParameterUsageFinder`、`ClipChecks`。`ValidationStage.Manual` を追加。計画の `Editor/VRC/` ではなく SDK 非依存の部分を Core / Features に置いた。開始画面からの「表情クリップを始める」導線は無い（BlendShape タブの「VRC 表情・手の形」から）。遷移やレイヤーの新規作成はしない |
| IM10 | 実装済み | `Handoff/IM10.md` | **`DocumentCompiler` に「ステップ」軸を足す案は採らなかった**（コストは書き込み側にあったため `CompiledCurve.ToStepped()` が同一インスタンスを返す形で解決）。ルーラーのキャッシュ、キー帯の仮想化、カーブの縦軸フィットのキャッシュと標本の間引き、オニオンスキンの署名による再利用（`IOnionSkinSignatureSource`）、FBIK の更新の間引き。軌跡のキャッシュは変更なし。実測はしていない（作業量の見積もり） |
| IM11 | 実装済み | `Handoff/IM9-IM11.md`（ロジックと契約）、`Handoff/IM11-timeline.md`（タイムライン連携と重みのカーブ） | 合成の表示、ポーズブレンド UI（`IPoseBlendSource`。ポーズ集も入力元）、平坦化の事前確認、タイムライン上部の「レイヤー」バー（切り替え、M / S、ウェイト）、レイヤー編集中のタイムライン・カーブビューのキー操作（`LayerEditView` が表示用ドキュメントを作り、差分を `IEditLayerTarget.SetCurve` で実行）、重みのカーブ（`LayerProperties.WeightCurve`）。レイヤー編集中は「フレームの挿入 / 削除」は無効、Scene の HUD・キー間ジャンプ・軌跡はベースを見る |
| IM12 | 実装済み（入口） | `Handoff/IM12.md` | `Features/Camera/`（名前空間 `CameraWork`）。`CameraRigExtension`（typeId `camera.rig`）、Game ビューのプレビュー、連番 PNG と Unity Recorder（リフレクション）。回転はオイラー角の補間。カメラのキーのタイムライン表示（`ITrackPresenter`）、ギズモのドラッグ編集、別アセットへの書き出し、範囲指定の撮影は未実装 |

ハンドオフ間の食い違いと、その解消:

- IM1-IM2 は「`Reverse` が `Key.Ease` を入れ替えない」としていたが、IM3 で `Reverse` が ease を反転して入れ替えるようにした（IM3 が正）。
- IM9-IM11 は「IM5 のポーズライブラリが `IPoseBlendSource` を実装すれば選択肢に出る」としたが、IM5 は並行して実装されたため当初は未接続だった。統合で `PoseLibraryBlendSource` を追加して接続した。

後続の課題:

- カメラのタイムライン表示。
- Unity 実機での確認項目（各ハンドオフの「Unity で確認してほしい点」）とテストの実行。

