# R2a ハンドオフ: UX2（Scene の統合ポーズツール）と UX3（Scene のタイムライン HUD）

R2a では UI_UX_PLAN.md の UX2 と UX3 を作った。

- Scene の標準ツールを「ポーズ」1 つにした。旧 選択 / FK / IK は内部部品にしている。
- Scene ビューの下端にタイムライン HUD を置いた。

ロジックは純粋な関数（`PoseToolMath`、`SceneHudMath`）と、UI から切り離した操作（`PoseToolActions`）に分けて、EditMode テストを付けた。Core / Model の既存ファイルは変えていない（設定の追加を除く）。

## 1. 追加したもの（公開 API）

### 1.1 ポーズツール（`Editor.UI.Scene`）

| 型 | 役割 |
|---|---|
| `PoseTool`（`ISceneTool`） | 統合ツール。ID は `denani.tool.pose`、`[DenAniExtension(Order = 0)]`。<br>・内部に `FkTool`（回転リング、トラックボール）と `IkTool`（IK のハンドル）を 1 つずつ持つ<br>・テスト用に `Fk` / `Ik` を公開している |
| `PoseToolMath`（静的、純粋） | 計算を受け持つ。<br>・`IsDrag`（閾値 4px）<br>・`TrackballDelta` / `AccumulateTrackball`（0.5 度/px）<br>・`TryProjectToPlane` / `DragOnCameraPlane`<br>・`Pick`（当たり判定）<br>・`ResolveBoneStyle`（§4.3 の状態色。塗り、キーの縁、大きさ、線の太さ） |
| `PickKind`、`PickCandidate` | 当たり判定の候補。<br>・優先順位: `IkEffector` > `IkDetail` > `Bone`。同じ種類なら近い方、次に手前のもの<br>・`InnerRadius` で輪の形の当たりにできる |
| `PoseToolActions`（静的） | 右クリックと Ctrl+C / V のロジック。<br>・`ChannelsOfBone`<br>・`ComputeHumanBoneReset` / `ComputeGenericBoneReset` / `ResetBone`<br>・`TryGetPart` / `TryGetMirrorParts` / `MirrorToOtherSide`<br>・`GetPartBoneIndices` / `SelectPart`<br>・`CollectKeysAtFrame` / `BuildDeleteKeysAtFrame`<br>・`HasBoneSelection` / `CollectCopyChannels` / `ComputeCurrentValues` / `CopyPose` / `PastePose` |
| `SceneBones`（追加分） | ・`SelectMany`（部位の選択。中心のボーンをパスの最後に置く）<br>・`IsSelected`、`GetState`（`BoneStateQuery`）<br>・`DrawPoints`（状態の色の点）<br>・`PointSize` |
| `FkTool`（変更） | `[DenAniExtension]` を外した。追加した公開メンバー: `IsDragging`、`DraggingBone`、`DrawHandles(context, bone)`、`BeginTrackball`、`UpdateTrackball(totalWorldDelta)`、`Complete`、`Cancel` |
| `IkTool`（変更） | `[DenAniExtension]` を外した。追加した公開メンバー:<br>・`AllHandles`、`IsEffector`、`IsPole`、`EffectorBone`、`ColorOf`<br>・`UpdateHandlePoses`、`TryGetHandle`<br>・`DrawMarkers(context, showDetails, hover)`、`DrawSelectedHandle`<br>・`BeginDrag(context, handle, freeDrag)` / `UpdateDrag` / `CompleteDrag` / `CancelDrag`<br>・`HipsRingRadius` |
| `SelectTool`（変更） | `[DenAniExtension]` を外した（型は互換のために残した） |
| `SceneToolHost`（追加分） | ・`AutoActivateOnSessionStart`（既定 true）<br>・`FrameAvatar(root)`、`TryGetAvatarBounds(root, out bounds)` |
| `DenAniSceneOverlay.Build(root, hasSession)` | オーバーレイの中身を組み立てる（テストではパネルの外で呼ぶ） |
| `SceneUiText`（静的） | Scene の文字列（キーは `ui.scene.*`）。<br>・`[InitializeOnLoadMethod] EnsureRegistered()`、`Get`、`Format`<br>・`Keys`（登録したキーの一覧） |

### 1.2 タイムライン HUD（`Editor.UI.Scene`）

| 型 | 役割 |
|---|---|
| `SceneTimelineHud`（`Overlay`、`ICreateHorizontalToolbar`） | 属性は `[Overlay(typeof(SceneView), "denani-timeline", "DenAni Timeline", true, defaultDockZone = DockZone.BottomToolbar, defaultDockPosition = DockPosition.Bottom, defaultLayout = Layout.HorizontalToolbar)]`。2022.3 では既定の位置を指定できた |
| `SceneHudView`（`VisualElement`） | 中身。パネルとツールバーの両方の表示で同じものを使う。<br>・`Bind(session, runtime)`、`Refresh()`<br>・テスト用: `Session`、`Content`、`NoSessionLabel`、`KeyButton`、`PendingLabel`、`FrameLabel`、`InbetweenRow`、`ScrubBar`、`KeyFrames` |
| `SceneHudScrubBar` | ◆ と再生ヘッドを `painter2D` で描く。クリック・ドラッグでフレームを動かし、◆ を押すとそのキーへ移動する |
| `SceneHudMath`（静的、純粋） | ・`FrameToX` / `XToFrame` / `EffectiveLength`<br>・`HitDiamond`<br>・`ResolveDiamondTracks` / `CollectDiamonds`<br>・`ShouldShowInbetween`、`LinearT`<br>・`DisplayPendingCount`、`ComputeHudWidth` |

### 1.3 設定

- `DenAniUserPrefs.ShowIkDetails`（既定 OFF）: 詳細のハンドルを常に表示する。
- Preferences > DenAni にトグルを追加した。
  - 文字列の `settings.showIkDetails` と `.tooltip` は、`L10nTable` を変えずに `DenAniSettingsProvider.EnsureSceneStrings()` で登録している。

## 2. 操作の一覧

### 2.1 ポーズツール

| 操作 | 結果 |
|---|---|
| ボーンの点をクリック | 選択する（トラックも選ぶ）。回転リングが出る。Shift で追加選択。複数選択の中のボーンをクリックすると、そのボーンだけを選ぶ（ドラッグした場合は選択を保つ） |
| ボーンの点からドラッグ（4px を超えたら） | トラックボール回転（視点に対して。手前の面がマウスと同じ向きに動く）。<br>・`FkTool.BeginTrackball` → Interaction 層 → 離したら確定（オートキーならキー、OFF なら仮ポーズ）<br>・押した瞬間にそのボーンを選ぶ |
| 回転リング | 既存の FK と同じ。Hips は回転リングと移動ハンドル |
| 手首・足首の立方体を押してドラッグ | カメラに平行な平面（押したときのエフェクタの位置を通る）上で IK 移動する。つかんだ位置のずれは保つ。離したら確定（`IkDragOperation.Complete`） |
| 手首・足首の立方体をクリック | その IK ハンドルと手首・足首のボーンを選ぶ。回転リング（手首の回転）と、軸付きの移動ハンドル（IK）が出る |
| 肘・膝のポール、注視点、腰の IK | Alt を押している間か「詳細ハンドル」が ON のとき、または選んでいるときだけ表示する。<br>・腰の IK は Hips の点を囲む輪で、当たりも輪の形にしている（中心は Hips の点が取る）<br>・Alt を押したままのクリックは、詳細のハンドルにだけ反応する（それ以外は Unity のカメラ操作に譲る） |
| ボーンをダブルクリック | その部位（`MuscleMap.GetPartOfBone`）のボーンをまとめて選ぶ。クリックしたボーンが中心になる |
| ボーン（か手足の立方体）を右クリック | メニュー: このボーンをリセット / 反対側へ反転コピー（左右のある部位だけ）/ 部位を選択 / 今のフレームのこのボーンのキーを削除（キーがあるときだけ）/ ポーズをコピー / 貼り付け。選んでいないボーンなら先に選ぶ |
| ホバー | 「ボーン名  状態」（未登録の変更 / キーあり / キーなし、ロック中）を小さなラベルで出す。立方体は「左手（IK: ドラッグで移動）」。ボーン名は R2b の `UiText.GetBoneName` を使い、無ければ英語の名前にする |
| Ctrl+C / Ctrl+V | ボーンを選んでいるときだけ、`ValidateCommand` / `ExecuteCommand` の Copy / Paste を横取りする。<br>・コピー: 選んだボーンの部位の全 Muscle（Hips を選んでいれば Root も）と、選んだ Generic のボーンの Transform<br>・貼り付け: オートキー ON ならキー、OFF なら仮ポーズ<br>・ボーンを選んでいなければ Event を Use しない（Unity に任せる） |
| Esc | ドラッグ中は `SceneDragState` 経由で取り消す（ショートカットの Esc が先。届かなかった KeyDown もツールで同じ処理をする） |

ボーンの色（§4.3）:

| 状態 | 表示 |
|---|---|
| 未登録の変更 | 赤（`UiColors.Pending`）で、点は 1.5 倍、線は 4px |
| 選択 | 橙で、点は 1.25 倍、線は 3px |
| ロック | 灰 |
| 通常 | 水色の半透明 |
| 今のフレームにキー | 塗りとは別に黄色の縁 |

- 線は親のボーン（その線を回すボーン）の状態で描く。
- 点はツールが描き（常に）、線は「ボーンを表示」が ON のときに `BoneDisplayOverlay` が描く。

### 2.2 オーバーレイ「DenAni」

| 優先度 | 内容 |
|---|---|
| 主 | 「ポーズツール」のトグル（太字） |
| 補助 | 「ボーンを表示」、「詳細ハンドル」 |
| 詳細 | 「その他のツール」に、ポーズツール以外の登録ツール（全身 IK）を小さなボタンで並べる。押すとそのツール、もう一度押すとポーズツールに戻る |

- セッションが無いときは、操作を無効にして「DenAni のセッションがありません」と出す。
- すべての要素にツールチップを付けた。

### 2.3 タイムライン HUD

```
[|◀][◀◆][◁][▶][▷][◆▶][▶|][中間へ] ├──◆──●──◆──┤ 24 / 120F [● キー登録 (K)] 未登録 3 [ブロッキング|仕上げ]
中割り [────●────] 50%   10F ← → 30F       ← 仕上げで、キーとキーの間にいるときだけ
```

- ボタンは `EditActions`（`JumpToKey`、`StepFrame`、`TogglePlay`、`JumpToMiddle`、`Key`）を呼ぶ。先頭と末尾は `TimeState.SetFrame` を直接呼ぶ。
- ◆ の対象は `KeyNavigation.ResolveTargetTracks` に従う。
  - ブロッキングは全体のキー。
  - 仕上げは選んだボーンのトラックのキー。選んでいなければ全体。
- スクラブを始めたら、再生中なら止める。
- キー登録:
  - 未登録の変更があるときは、背景を `UiColors.Accent`、文字を白にする。
  - 「未登録 N」は `BoneStateQuery.PendingBoneCount` を出す。ボーンでない変更だけのときはチャンネルの数を出す。
  - Shift+クリックで `KeyScope.FullBody` になる。
- 作業モードは `ViewportState.SetWorkMode` で切り替える（ボタン 2 つのセグメント）。
- 中割り:
  - 押したときに `InbetweenOperation.TryBegin` を呼び、ドラッグ中は `Update`、離したときに `Complete(session, AutoKey)` を呼ぶ。
  - `SceneDragState` に登録している（Esc で取り消せる）。
  - キーボードで値を変えたときは `InbetweenOperation.Apply` ですぐ確定する。
- セッションが無いときは「DenAni のセッションがありません」と出し、中身を隠す。
- 表示の更新:
  - セッションのイベント（DocumentChanged / Replaced、Time、Selection、Overrides、WorkModeChanged）で行う。
  - パネルに付いているときは、`schedule.Execute` で 1 回の更新にまとめる。
  - セッションの差し替え（ドメインリロードなど）は、`SessionHost.CurrentChanged` と 500ms ごとの確認で拾う。
  - 毎フレームのポーリングはしていない。
- 幅: Scene ビューの `panel.visualTree` の幅から `ComputeHudWidth`（幅 − 32、240〜1800）を求め、スクラブバーが残りを埋める（`flexGrow`）。

## 3. 判断（設計からの逸脱を含む）

- **エフェクタは手首・足首のボーンの点より優先する。**
  - 立方体と手首の点は同じ位置にあるので、手首のトラックボールは使えない。
  - その代わり、立方体をクリックすると手首のボーンも選ぶので、回転リングで手首を回せる。
- **腰の IK ハンドルは輪にした。** Hips の点と重ならないように、当たりは輪の線の ±5px にした。
- **当たり判定は Unity の `nearestControl` を使わず、MouseDown で先に判定して `Use` する。**
  - 回転リングの内側（自由回転の領域）にある子のボーンの点を、確実にクリックできるようにするため。
  - 点に当たらなかったときだけ、ハンドル（リング、矢印）と Unity の選択に渡す。
- **選択は押したときに行う（ドラッグ前）。** トラックボールを始める前に、タイムラインとポーズタブが追従する。
- **リセットの値:**
  - Muscle は休止姿勢の値にする（`HumanoidPoseContext.RestPose`。無ければ 0）。
  - Hips は RootT と RootQ を休止姿勢にする（休止姿勢が無ければ RootQ だけを単位回転にする）。
  - Generic は開始時のスナップショットの値にする（`AvatarContext.InitialValues`）。
  - どれも仮ポーズ（Pending）にする。K でキーになる。
- **キーの削除は、ロック中のトラックと Passthrough を除く。**
- **コピーは「選んだボーンの部位」の全チャンネルを、今の値（仮ポーズ → 作業モードの評価 → 既定値）でコピーする。**
  - カーブの無い Muscle も含めた。貼り付けた先で部位のポーズが完全に再現されるようにするため。
  - 貼り付けは、クリップボードの全チャンネルを貼る（`PastePoseOperation.Paste`）。
- **互換の ID: `IkTool.ToolId` は `PoseTool.ToolId` を指す。**
  - IK パネル（R2b の担当なので未変更）の「IK ツール」トグルが、ポーズツールを有効にするようにするため。
  - 旧 `denani.tool.select` / `denani.tool.fk` / `denani.tool.ik` は、どれも UiRegistry に出ない。
- **HUD のボタンは文字の記号にした。**
  - 組み込みのアイコン名が 2022.3 にあるか確かめられず、無い名前を `IconContent` に渡すと警告が出るため。
  - 1 フレームの移動は ◁ / ▷ にした（再生の ▶ と区別するため）。
- **HUD の段:** 横長のツールバーの表示でも 2 段（`flexDirection: column`）にしている。ツールバーの領域の高さが中身に合わせて伸びるかは、Unity での確認項目にした。
- **セッションの開始時の処理:**
  - `SceneToolHost` が `SessionHost.CurrentChanged` でポーズツールを有効にし、`delayCall` で `SceneView.lastActiveSceneView.Frame(アバターの Renderer の範囲)` を呼ぶ。
  - 終了時は従来どおりツールを無効にする。加えて `SceneDragState.Reset()` を呼ぶ。

## 4. 未実装・制限事項

- 手首のトラックボールは使えない（§3）。回転リングを使う。
- ポールと注視点は、押したままのドラッグもカメラの平面への移動になる（エフェクタと同じ）。軸付きの移動ハンドルは、選んだ後に出る。
- ホバーのラベルの位置は、最後にマウスを動かしたときの画面の位置になる（カメラが動くとずれる。次にマウスを動かすと直る）。
- Generic のボーンの右クリックでは、反転コピーと部位の選択は無効になる（部位が無いため）。
- 中割りのスライダーは、ドラッグを離した後もそのフレームにいる間は値を保つ。フレームを動かすと、線形の位置（`LinearT`）に戻る。
- HUD のツールバーの表示で幅を変えるには、Scene ビューのパネルの幅（`panel.visualTree`）を使う。ほかのオーバーレイと同じ下のツールバーに並べると、はみ出すことがある。

## 5. Unity で確認してほしいこと

1. **操作感**
   - トラックボールの速さ（0.5 度/px）と向き（手前がマウスについてくる）。
   - クリックとドラッグの閾値（4px）。
   - IK エフェクタのドラッグがカメラの平面上で自然に動くか。
2. **ハンドルの大きさ**
   - 点（`PointSize` 0.05）、立方体（0.11）、ポール（0.07）、腰の輪（0.2）。
   - 当たりの半径: 点 9px、立方体 12px、詳細 10px、輪 ±5px。
3. **リングとの重なり**
   - 回転リングの内側にある子のボーンの点をクリックできるか。
   - 手首を選んだときに、回転リングと IK の矢印が重なっても両方掴めるか。どちらが優先されるかは Unity の nearestControl による（矢印を後に描いている）。
4. **Alt**
   - Alt を押している間だけポールが出るか。
   - Alt+クリックでポールを掴めるか（Unity のカメラの回転と競合しないか）。
   - Alt+ドラッグでボーン以外の場所をドラッグしたとき、カメラが回るか。
5. **右クリック**
   - Scene ビューの右ドラッグ（フライ）と競合せず、ボーンの上の右クリックでメニューが出るか。
6. **ダブルクリック**: 部位がまとめて選ばれ、タイムラインとポーズタブが追従するか。
7. **Ctrl+C / Ctrl+V の横取り**
   - ボーンを選んでいないとき（Hierarchy で GameObject を選んでいるとき）に、Unity のコピー・貼り付け・複製（Ctrl+D）が壊れていないか。
   - ボーンを選んでいるときに、ポーズのコピー・貼り付けになるか。
   - Scene ビューが Copy / Paste を duringSceneGui より先に処理していないか（先に処理していると横取りできない）。
8. **HUD**
   - 既定で Scene ビューの下端（下のツールバーの領域）に出るか。
   - 2 段目（中割り）が切れずに出るか。
   - Scene ビューが狭いとき、スクラブバーが縮んで崩れないか。
   - 浮かせた（Floating）表示でも動くか。
   - ◆ と再生ヘッドの見た目、◆ のクリックでキーへ移動するか。
   - スクラブ中のプレビューの追従。
   - 再生中の表示の更新が重くないか。
   - 記号（◀ ◆ ◁ ▷ ■）が表示できるか（フォントに無い場合は豆腐になる）。
9. **中割り**: 仕上げモードで、キーの間にいるときだけ出るか。ドラッグ中にプレビューが動き、離すと確定するか（オートキー ON / OFF）。Esc で取り消せるか。
10. **セッションの開始**: ポーズツールが自動で有効になり、アバターが画面に収まるか。
11. **IK パネルの「IK ツール」トグル**: ポーズツールの ON/OFF として動くこと（文言は R3 で直す）。
12. **ドメインリロード**: HUD とオーバーレイがリロードの後もセッションに追従するか（500ms の確認）。

## 6. テスト

| ファイル | クラス | 内容 |
|---|---|---|
| `Tests/Editor/UI/SceneToolTests.cs` | `PoseToolMathTests` | クリックとドラッグ、トラックボール（無移動、手前の点の向き、カメラの向き、積み重ね）、平面への投影（平行、後ろ）、カメラ平面のドラッグ（つかんだ位置のずれ、透視）、当たり判定（エフェクタ > ボーン、詳細 > ボーン、輪の中心、近い方、手前、カメラの後ろ）、状態の見た目 |
| 同上 | `PoseToolRegistrationTests` | ポーズツールが先頭に登録され、旧 3 ツールが出ないこと。FBIK が残ること。`IkTool.ToolId` の互換。文字列の ja / en。オーバーレイの組み立て（セッションあり / なし、ツールチップ）。ツールの作成と無効化。`ShowIkDetails` の既定値 |
| 同上 | `PoseToolActionsTests` | ボーンのチャンネル、リセット（Humanoid、休止姿勢、Hips、Generic の開始時の値と仮ポーズ）、反転コピーの可否と結果、部位の選択（中心のボーン、トラック）、キーの削除（そのフレームだけ、Undo、ロック）、コピーと貼り付け（部位、仮ポーズを含む、Hips で Root） |
| `Tests/Editor/UI/SceneHudTests.cs` | `SceneHudMathTests` | 座標 ⇔ フレーム（余白、範囲外、長さ 0、往復）、◆ の当たり（近い方、範囲外、同距離）、◆ の対象（モードと選択）、中割りの表示条件、件数、幅 |
| 同上 | `SceneHudViewTests` | セッションなしの案内、セッションありでイベントに追従（フレーム、中割りの段、未登録の件数、モード、解除後は追従しない）、すべてのボタンとスライダーのツールチップ |

既存のテストのうち、旧ツールを参照していた 2 つを直した。

- `UiTests.SceneToolsAndOverlays_AreRegistered`: ポーズツールがあり、旧 3 つが無いことを確かめるようにした。
- `FeatureUiTests.FbikTool_IsRegistered`: FBIK をポーズツールの後ろと比べるようにした。

テストは Unity 上で未実行（コンパイルだけ確認した）。

## 7. ビルド確認の結果

- `python BuildCheck~/buildcheck.py --tag r2a`: RESULT: OK
- `python BuildCheck~/buildcheck.py --tag r2an --no-vrc`: RESULT: OK

（作業の途中で、R2b の担当ファイル（PosePanel、TransportBar、DenAniWindow）だけでビルドエラーが出ていた。待ってからビルドし直して通った。）

## 8. ファイル一覧

### 新規

- `Scripts/Editor/UI/Scene/PoseTool.cs`
- `Scripts/Editor/UI/Scene/PoseToolMath.cs`
- `Scripts/Editor/UI/Scene/PoseToolActions.cs`
- `Scripts/Editor/UI/Scene/SceneTimelineHud.cs`（`SceneTimelineHud`、`SceneHudView`、`SceneHudScrubBar`）
- `Scripts/Editor/UI/Scene/SceneHudMath.cs`
- `Scripts/Editor/UI/Scene/SceneUiText.cs`
- `Tests/Editor/UI/SceneToolTests.cs`
- `Tests/Editor/UI/SceneHudTests.cs`

### 変更

- `Scripts/Editor/UI/Scene/SceneTools.cs`: 旧ツールを内部部品にした
- `Scripts/Editor/UI/Scene/SceneBones.cs`: 状態の色、`SelectMany`
- `Scripts/Editor/UI/Scene/SceneToolHost.cs`: 開始時に有効にし、画面に収める
- `Scripts/Editor/UI/Scene/DenAniSceneOverlay.cs`: 簡素化した
- `Scripts/Editor/Core/Settings/DenAniUserPrefs.cs`: `ShowIkDetails`
- `Scripts/Editor/Core/Settings/DenAniSettingsProvider.cs`: トグルと文字列
- `Tests/Editor/UI/UiTests.cs`、`Tests/Editor/Features/FeatureUiTests.cs`: 旧ツールの ID の参照

### 変更していないもの

- `FbikTool.cs` は変更不要だった。
- asmdef は変更していない。
- `.meta` は作っていない。
- `UiText.cs`、Window、Panels、Extensibility、`EditActions.cs`、`UiColors.cs` は触っていない。

## 9. R3（文言とツールチップの総仕上げ、文書の更新）への申し送り

- **文字列の置き場所**
  - Scene の文字列は `SceneUiText`（`ui.scene.*`）にある。
  - 設定の `settings.showIkDetails` は `DenAniSettingsProvider.EnsureSceneStrings` にある。
  - `L10nTable` / `UiText` へ寄せるかは R3 で決めてほしい。
- **残っている文言**
  - IK パネルの「IK ツール」トグル（`ui.ik.tool`）は、ポーズツールの ON/OFF になった。「ポーズツール」などに変えてほしい。
  - `ui.tool.select` / `ui.tool.fk` / `ui.tool.ik` は使われなくなった（UiText に残っている）。
- **用語のツールチップ**: HUD の「中割り」「ブロッキング」「仕上げ」には説明を付けた。§4.9 の用語集とそろえてほしい。
- **ARCHITECTURE.md**
  - §11.4 の Scene（統合ツール、HUD、`SceneDragState`、Ctrl+C / V の横取り）を更新してほしい。
  - `ISceneTool` の標準は `denani.tool.pose` 1 つ。
- **requirements.md**: P1-UI-06（ボーンの選択）と P1-POSE-05、06（FK）、P1-IK-04〜06 の操作が §2 のとおり変わった。
- **確認待ち**: HUD のボタンを組み込みのアイコンにするなら、Unity で名前を確かめてから差し替えてほしい（`Animation.FirstKey` / `PrevKey` / `NextKey` / `LastKey` / `Play` などが候補）。
