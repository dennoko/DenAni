# IM3 ハンドオフ: イーズ（緩急）

キーの右側の区間ごとに、時間の進み方（緩急）を付けられるようにした。MMD 式の 4 点ベジェ（2 つの制御点）と、名前付きのプリセット（ベジェの値の表）、Hold（階段）を使える。
編集モデルは `Key.Ease` をそのまま保ち、保存する `.anim` へはコンパイルのときにサンプリングして追加キーに焼く（焼いたキーは書き出し専用で、編集モデルには戻さない）。

## 1. 公開 API

### 1.1 Model

| 型・メンバー | 内容 |
|---|---|
| `KeyEase`（`Model/Document/KeyEase.cs`） | `EaseKind` は `None` / `CubicBezier` / `Hold`（新規）。`KeyEase.Hold`、`Reversed()`（区間を反転した ease。ベジェは (1−x2, 1−y2, 1−x1, 1−y1)、Hold は (0,1,0,1) のベジェ）、`Sanitized()`（x を 0..1、y を ±`MaxAbsY`(3) に収める） |
| `EasePresets`（`Model/Document/EasePresets.cs`） | プリセットの表。`All`（Linear、Sine / Quad / Cubic / Back / Bounce（近似）の In・Out・InOut、Hold）、`TryGet(id, out ease)`（`"none"` も可）、`FindId(ease)`（1e-3 以内で一致する id、無ければ null = カスタム）。`EaseKind` に Preset は足していない |
| `EaseMath`（`Model/Evaluation/EaseMath.cs`） | `Remap(ease, t)` / `RemapD`（t ∈ 0..1 → ease(t)。X のベジェは `CurveEvaluator.SolveBezierParameter` を再利用）、`Slope(ease, t)` |
| `CurveEvaluator.EvaluateSegment` | 左キーに Ease があれば t を `EaseMath.Remap` で置き換えてからエルミート（重み付きなら `WeightedBezier`）。左 out か右 in が無限大の区間は従来どおり Constant（ease は無視） |
| `EaseBaker`（`Model/Compilation/EaseBaker.cs`） | 純粋な焼き込み。`HasEase(keys)`、`Bake(keys, tolerance = 0.005)`（ease が無ければ null）、`PlanSamples` / `Bake(keys, interior)`（クォータニオンの成分で時刻を揃えるための 2 段版）。`Value(k0,k1,tau)` / `Slope(...)` は区間内の正規化時刻での倍精度の値と傾き |
| `EaseBakeStage`（`StandardStages.cs`） | `IBakeStage`。Derived / **-100**（Foot IK の 0 より前、Finalize より前）、全モードで実行。`DocumentCompiler.CreateDefault` が標準で追加する。`EditSession` の拡張ステージの収集からは除外済み |
| ジャーナル | `RecoveryJournalDto.CurrentSchemaVersion` = **2**。`ek`（EaseKind）と `ex1..ey2` は既存のフィールドをそのまま使う。1 → 2 の移行 `EaseActivationMigrator`（`JournalSerializer.BuiltInMigrators`）で、評価に使われていなかった旧版の ease を `ek:0` に戻す（見た目を変えない） |

焼き込みの規則（`EaseBaker`）:
- 誤差の許容は 0.5%（`tolerance × max(カーブのキー値の幅, 区間の値の幅, 1e-4)`）。区間を二分して、1/8 刻みの 7 点で近似の誤差が許容に入るまで細かくする（最大 7 段 = 128 分割）。
- 追加キーは Free の接線（その点の解析に近い数値微分）。焼いた区間の両端のキーは接線を Free に固定し、その側の重みは外す（後段の `UpdateAllTangents` で値が変わらないように）。出力のキーの Ease は常に None。
- Hold は追加キー無しで、左キーの out を +∞（Constant）にする。
- クォータニオンの成分（RootQ など）は、キーの時刻が揃っていれば全成分のサンプルの和集合で焼く（Finalize の符号連続化が壊れない）。揃っていなければ成分ごとに焼く（符号連続化は従来どおり警告）。
- `FinalizeStage.CheckEase`（警告 `compile.easeUnsupported`）は、`EaseBakeStage` を含まない構成のためにそのまま残した。標準の構成では出ない。

### 1.2 Core

| メンバー | 内容 |
|---|---|
| `KeyOperations.SetEase(document, keys, ease, interactionId = null)` | 選んだキーの右の区間の ease を設定（`None` で解除）。最後のキー（右に区間が無い）は変えない。制御点は `Sanitized`。同じ interactionId はまとまって Undo 1 件。ラベル `cmd.setEase` |
| `KeyOperations.Reverse` | 区間が反転するので、反転後の区間 (i-1 → i) に元の ease を `Reversed()` して入れる。範囲の外へ続く区間の ease（元の末尾のキーのもの）は、反転後の末尾のキーに残す。範囲の外にはみ出す区間の ease は捨てる |
| コピー&ペースト | クリップボードはキーをそのまま持つので ease も運ぶ（変更なし）。複製、ループ複製、移動も同様 |
| `DenAniUserPrefs.InbetweenEase` | HUD の中割りの緩急（0 = なし、n = `EasePresets.All` の n-1 番目）。既定 0 |

### 1.3 UI

| 場所 | 内容 | 優先度 |
|---|---|---|
| カーブビュー: `EasePanel`（`UI/Window/EasePanel.cs`。`CurveView.OverlayHost` に常駐、`CurveView.EasePanel`） | 選んだキー（右に区間があるもの）の ease を 4 点ベジェの小さなパネルで表示。2 つの丸をドラッグで編集（同じ interactionId で Undo 1 件）。上のボタンでプリセットを選ぶ。▾ で畳める。選んだ区間はカーブの上で太く光る（`CurveView.Drawing` を使用）。パネルの上の操作はカーブビューに伝えない | 補助（詳細のカーブビューの中） |
| ドープシート右クリック | 「緩急」のサブメニュー（なし + 全プリセット）。選んだキーに適用。`TimelineMenu` の項目に追加（キーは `ui.ease.menu.<id>`） | 補助 |
| Scene の HUD | 中割りスライダーの右（`SceneHudView.InbetweenOptions`）に「緩急: ○○ ▾」。スライダーの t を `EaseMath.Remap` で変換して `InbetweenOperation.Update / Apply` に渡す。キーの Ease には影響しない | 主（Scene）の補助 |
| `EasePanelMath` | パネルの純粋な計算（座標の変換、制御点の当たり判定、ドラッグ、対象キーの収集） | — |
| `UiTextEase`（`UI/UiTextEase.cs`） | ja / en の文字列とツールチップ。`ease.preset.<id>` がプリセット名、`UiText.EnsureRegistered` から 1 行 | — |
| `KeyEditCommands.SetEaseSelected(context, ease, interactionId)` | 選んだキーに ease を設定（UI 共通の入口） | — |

## 2. 後続 WP 向けのメモ

### IM8（オーバーラップ、平滑化など）

- **評価は必ず `CurveEvaluator` / `Curve.Evaluate` / `CompiledCurve.Evaluate` を通す。** 独自にエルミートを計算すると ease を無視する。
- キーを加える・動かす操作では `Key` をそのまま（`WithTime` / `WithValue` など）使うと Ease が引き継がれる。新しい `Key(time, value)` を作ると Ease は None になる。
- キーの**値や時刻をずらす**と、その区間の ease は形そのままで新しい区間に掛かる（ベジェは区間の正規化時刻なので、ずらしても形は変わらない）。**区間の途中にキーを挿入する**ときは、挿入するキーに元の区間の ease をそのまま渡すのではなく、元の区間の値を保つなら「元の左キーの Ease = None にして、挿入点を `CurveEvaluator` で評価した値で打つ」か、ease を分割する（正規化時刻で 2 つのベジェに割る処理は未実装）。単純には、ease 付きの区間を細分化したくなければ挿入を避けるか、ease 付きの区間の左キーは `Ease` を保つこと。
- キー削減（`ReduceOperation`）は編集モデルのキーに対して、ease を含む `CurveEvaluator` の値と比べるので、そのまま正しく動く。焼いたキーを削ることはない（焼きはコンパイルの段で、編集モデルには存在しない）。
- 平滑化、オーバーラップのように**接線を再計算する**処理（`UpdateAllTangents`）は Ease に触れない（接線と ease は別）。ease 付きの区間の見た目は ease の形が支配するので、接線の再計算結果は、区間の端付近の勢いに効く程度。
- ease 付きの区間を**サンプリングして新しいキー列を作る**処理（ループ合わせ、ドラッグなど）では、新しいキーは Ease None にして、サンプルの値と接線で作る（または `EaseBaker.Bake` が使える: ease を焼いた Key[] を返す。ただし焼いたキーを編集モデルに入れるとキー数が増えるので、基本は出力専用）。
- 値の幅に対する許容で焼く前提なので、非常に小さな振幅のカーブ（振幅 < 1e-4）は絶対誤差の下限（1e-4 × 0.5%）で焼かれる。

### IM12（カメラの要素ごとに ease）

- カメラの要素（注視点、距離、回転、視野角）を別々のトラックにするなら、各トラックの `Key.Ease` をそのまま使える（キーの右の区間に掛かる）。
- 値の評価: `CurveEvaluator.Evaluate(IReadOnlyList<Key>, time, preWrap, postWrap)`（または `Curve.Evaluate`）が ease を含む。
- 設定: `KeyOperations.SetEase(doc, keys, ease)`（編集）、`EasePresets.TryGet(id, out ease)` / `EasePresets.All`（プリセット）。ease を 1 つの要素の組全体で共有したいときは、各要素のトラックの同じ時刻のキーに同じ `KeyEase` を渡す（`SetEase` は複数トラックのキーを一度に設定できる。1 Undo）。
- カメラは「ドキュメントに載るが、アバターのクリップには書き出さない」ので、`EaseBakeStage` の対象にしたくなければ、そのトラックを `Passthrough` にする（Passthrough は焼かない）か、カメラのチャンネルをクリップ書き出しから除く側（IM12）で扱う。カメラの別アセットへ書き出すときは `EaseBaker.Bake(keys, tolerance)` を直接使える（純粋な関数。ease が無ければ null）。
- Hold（階段）は、焼くと左キーの out が +∞ になる。回転のクォータニオンを使う要素は、成分のキーの時刻を揃えておくと焼いても揃ったまま。

## 3. 制限・未実装

- 区間の選択は「キーを選ぶと、その右の区間」。区間そのものを直接クリックして選ぶ操作は無い（`CurveInputHandler.PointerDownHook` は使っていない）。
- 区間の途中にキーを挿入しても、元の区間の ease は割られない（挿入したキーの ease は None、左側のキーの ease は元のまま = 見た目が変わる可能性あり）。
- Hold を反転すると「始めに跳ぶ」形のベジェ (0,1,0,1) の近似になる（完全な階段ではない）。
- Bounce は 1 本のベジェでは作れないので、行き過ぎて戻る形の近似。
- ease 付きの区間の接線ハンドルは、ease を掛ける前のエルミートの接線（ease 後の見た目の傾きとは違う）。
- 焼いたキーは 1 区間あたり最大 127 個。ease 付きのキーが多いクリップのコンパイルは、焼く分だけ重くなる（差分コンパイルで、変わったチャンネルだけ焼き直す）。
- `LayerFlattenStage`（IM11 の範囲）はレイヤーのキーの Ease をそのまま評価するので、ease は評価に反映されるが、平坦化後のキー列の Ease の扱い（None になるか）は確認していない。

## 4. Unity で確認してほしい点

1. カーブビューでキーを 1 つ選ぶとパネルが右上に出る。丸をドラッグするとカーブの形が変わり、Ctrl+Z 1 回で戻る。複数キーを選ぶと全部に同じ形が付き、違う形が混ざっていると「（複数）」と出る。
2. ドープシートの右クリックの「緩急」から、プリセットを付けられる。Hold で階段になる。
3. 緩急を付けたクリップを保存して、Unity の Animation ウィンドウで開く。カーブの形が DenAni のカーブビューと一致するか（焼いたキーが並ぶ）。Humanoid の RootQ や回転でも向きが破綻しないか。
4. 焼いたキーのあるクリップを DenAni で開き直す（`.anim` を取り込む）と、焼いたキーが普通のキーとして見える（Ease は戻らない。仕様）。ジャーナルからの復旧では Ease が保たれるか。
5. HUD の中割りスライダーの右の「緩急」。イン・アウトなどにすると、スライダーの両端付近の変化がゆっくりになるか。「なし」で従来どおりか。
6. 旧版のジャーナル（スキーマ 1）が読めるか。
7. 反転（Reverse）で、ease 付きの区間が反転後の区間に正しく入るか（カーブの形が時間を逆にたどった形になるか）。

## 5. テスト

`Tests/Editor/Model/EaseTests.cs`: 評価（None / Linear / In / Out / Hold、端の値）、`Reversed`、プリセットの検索、`EaseBaker`（全プリセットで誤差が許容内）、コンパイル（Preview / Save / Export で焼かれ、編集モデルは変わらない、差分と全体の一致）、`SetEase`、Reverse、コピー&ペースト、ジャーナル（往復、スキーマ 1 の移行）。
`Tests/Editor/Model/CompilerTests.cs`: 既存の `Ease_ProducesWarning` を `Ease_WithoutBakeStage_ProducesWarning`（EaseBakeStage を含まない構成）に改めた。
Unity のテストランナーでは実行していない（ビルド確認のみ）。
