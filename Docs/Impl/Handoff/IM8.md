# IM8 ハンドオフ: 動きの質を上げる自動化（「磨く」）

S7 段。P2-POL-01〜05（オーバーラップ、ドラッグ、ループ合わせ、滑らかに、ノイズの除去）を `Features/Polish/` に実装した。

## 1. 公開 API（`Dennokoworks.DenAni.Editor.Features.Polish`）

どの操作も「計算してから確定」の 2 段で、`Compute` はドキュメントを変えず `PolishResult`（変わるトラックの前後のキー列、最大の変化、警告）を返す。確定は `PolishCommon.BuildCommand(document, result)`（1 つの `SetKeysCommand` = 1 回の Undo。`FeatureOperationResult`）を `FeatureOperations.Run` / `FeatureUi.Run` で実行する。

| 型 | 内容 |
|---|---|
| `OverlapOperation.Compute(doc, OverlapSettings, ReductionContext)` | オーバーラップ / ドラッグ。`OverlapSettings.Overlap()` / `.Drag()` が設定の既定値（遅れ、遅れの倍率、効き、減衰、範囲、`Simplify`）。`TrackIds` に選んだ回転トラックを渡す |
| `LoopFitOperation.Compute(doc, LoopFitSettings)` | ループ合わせ（`Target`: StartToEnd / EndToStart / Average、`BlendFrames`、`MatchVelocity`、範囲、`Channels` / `TrackIds`） |
| `SmoothOperation.Compute(doc, SmoothSettings)` | 滑らかに（`Mode = Smooth`）とノイズの除去（`Mode = Denoise`、`NoiseThreshold`） |
| `LoopFitLauncher : ILoopFitLauncher` | IM9 の検査（VRC チェックの「ループとエモートを検査」）に「ループ合わせ」ボタンを出す。押すと、検査で差のあったチャンネルだけを対象に、パネルの設定（既定は Average、6 フレーム、速度をつなぐ）でその場で実行する（1 回の Undo。結果の確認なしなので、戻したいときは Undo） |
| `PolishState` | パネルの設定（セッション中のみ）と、検査から渡されたチャンネル |
| `PolishCommon` | `BuildCommand`、`Simplify`（結果のキーを `ReduceOperation.Preview` で間引く）、`IsStepped`、ガウスの補助、`ProtectedFor` |

## 2. 各処理の中身

- **評価は必ず `Curve.Evaluate`（ease を含む）を通す。** キーの加工は `WithValue`（Ease を引き継ぐ）。新しく作るキーは Ease None（IM3 のメモのとおり）。
- **滑らかに / ノイズの除去**: 既存のキーの値を、元のカーブのガウス平均（σ = 強さのフレーム数）へ動かす。キー数・時刻・Ease は変えない。ノイズの除去は「ぼかしとの差」のうち、しきい値（カーブの値の幅の %）以下の揺れだけを削る（ソフトしきい値）。接線は自動のキーだけ再計算（`UpdateAllTangents(false)`）。保護範囲（`ProtectedRanges` の `denani.protected`）のキーは動かさない。ロック中のトラック、Passthrough、階段状のカーブ、m_IsActive は対象外。
- **ループ合わせ**: 範囲（既定は 0 〜 長さ）の両端にキーが無ければ、`Curve.Evaluate` の値で作る（作る区間の左のキーに Ease があれば None にする = その区間の形は変わる）。両端を目標値に揃え、`BlendFrames` の間は差を手前（と先頭の後）のキーへ smoothstep で配る。`MatchVelocity` なら両端の入出の接線を、元の「先頭の出る傾き」と「末尾の入る傾き」の平均に揃える（Free、Broken なし）。ルートの水平移動（RootT の X、Z）と RootQ は対象外（検査 `LoopChecks` と同じ）。
- **オーバーラップ / ドラッグ**: 選んだ回転トラック（Transform の Quaternion 4 成分 / Euler、Humanoid の Muscle）をボーン単位にまとめる。
  - 段 = 選んだボーンのうち祖先（パスの先頭一致）の数 + 1。駆動元 = 選んでいない最も近い祖先で、同じ種類（Quaternion か Euler）の回転トラックがドキュメントにあるもの。
  - Quaternion: `Slerp(I, Qd(t-l[n-1])^-1 * Qd(t-l[n]), a[n]) * own(t)`、Euler: `own + a[n] * (Ed(t-l[n]) - Ed(t-l[n-1]))`。`l` は遅れの累積（遅れ × 倍率^(段-1) の和）、`a` は効き × 減衰^(段-1)。
  - 駆動元が無いボーンと Muscle は、自分のカーブを遅らせて混ぜる（`lerp(own(t), own(t-l), a)`）。
  - 範囲内はフレームごとにキーを打つ（Ease None。範囲外のキーは変えない）。`Simplify`（既定オン）でキー削減（既定の誤差）をかけて間引く。保護範囲のフレームは元の値のまま。
  - ドラッグは「遅れの倍率 1.4、効き 1、減衰 1」の設定違い（`OverlapSettings.Drag()`）。

## 3. UI の置き場と優先度

「整える」グループの新しいパネル「磨く」（`PolishPanel`、`denani.panel.polish`、Order 125 = キー削減とオニオンスキンの間）。UI_UX_PLAN の優先度では「詳細」（パネルの中の操作）なので、4 つのセクションは折りたたみ（Foldout）。各セクションに「結果を確認」（トラックごとのキー数と最大の変化。ドキュメントは変えない）と「確定」（1 Undo。確認後に編集があれば計算し直す）。オーバーラップは、タイムラインで選んだ回転トラックが対象。ループ合わせ・滑らかには「選んだトラックだけ」「範囲を指定」。検査からの導線は VRC チェックのボタン（`LoopFitLauncher`）。「ループの継ぎ目の検査」は既存の `clipcheck.loop` を使う（新しい検査は足していない）。

文字列は `Features/Polish/PolishL10n.cs`（ja / en、`FeaturesL10n.RegisterAll` から 1 行）。ボタン・トグル・入力欄とタブにツールチップあり。

共有ファイルの変更は `FeaturesL10n.cs` に 1 行（`Polish.PolishL10n.Register();`）のみ。ArchitectureTests に影響する型は足していない（`[DenAniExtension]` は `PolishPanel` と `LoopFitLauncher`）。

## 4. 制限・未実装

- Humanoid の Muscle には親の回転が無いので、頭の動きなどの Muscle を駆動元にしたオーバーラップ（髪の Generic ボーンが Humanoid の頭に追従する、という典型）は未対応。そのボーンは自分のカーブを遅らせるだけになる（警告 `features.polish.overlap.noDriver`）。Transform の回転トラックで頭などをキーしているクリップでは動く。
- Quaternion のボーンの駆動元が Euler（またはその逆）のときは駆動元として使わない。Euler のオーバーラップは軸が親と同じ向きであることを仮定した近似。
- 滑らか・ノイズの除去は既存のキーの値だけを動かす（キーを足さない）。キーが疎なクリップでは変化が小さい。
- 結果のプレビューは数値の表示（キー削減と同じ流れ）。Scene 上の仮ポーズ表示はない。
- ループ合わせの検査ボタンは確認なしで実行する（Undo で戻せる）。パネルを開く手段が Core に無いため。
- ease の区間の途中にキーを作るとき（ループ合わせの両端）は、元の ease は分割せず左のキーの Ease を None にする。

## 5. Unity で確認してほしい点

- Generic の髪・尻尾（Transform の回転をキーしたもの）で、頭などの親も回転トラックを持つクリップに対して「オーバーラップ」を確認 → 遅れて付いてくる動きと、段ごとに遅れが増えること。「ドラッグ」で末端ほど遅れること。確定後の Undo 1 回で戻ること。
- ループ合わせ: 先頭と末尾が違うクリップで確認 → 継ぎ目が揃うこと、速度が折れないこと。VRC チェックの「ループとエモートを検査」の警告から「ループ合わせ」ボタンで実行できること。
- 滑らかに / ノイズの除去: モーションキャプチャのような密なキーで確認。接地保護範囲（キー削減のパネルで追加）のキーが動かないこと。
