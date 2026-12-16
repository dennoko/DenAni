# IM7 ハンドオフ: IK の回転操作

IMPROVEMENT_PLAN.md §3 の IM7（手足の回転ギズモ、FBIK の回転、手首のトラックボール、空間の切り替えの UI）を実装した。

## 1. 何を作ったか

| 項目 | 内容 | UI の優先度 |
|---|---|---|
| 手足の回転ギズモ | 手首・足首の IK エフェクタ（立方体）を選ぶと、移動ハンドルと一緒に回転リングを出す。回転は `IkDragOperation.Update(position, rotation)` に渡す。`IkDragSettings.UseRotation` が false のときは出さない | 主（Scene） |
| ねじれの分配 | Two-Bone は末端の目標回転のうち前腕・下腿の軸まわりのねじれを、前腕・下腿へ移す（WP2 の「ねじれが表せず収束しない」制限の解消）。回転を操作しているときだけ有効（位置だけのドラッグは従来どおり） | 補助（右クリックのトグル） |
| FBIK の回転 | FBIK ツールの選択中のエフェクタ（手足、Hips、Chest、Head）に回転リングを足した。目標の回転を `FbikController.UpdateDrag/EndDrag(…, rotation, …)` から `XpbdBodySolver` へ渡す。手足はねじれの分配つき。Chest の回転の目標は XPBD が従来は無視していたので、受けるようにした | 主（Scene） |
| 手首のトラックボール | 手首・足首の立方体を Ctrl を押しながらドラッグすると、そのボーンのトラックボール回転（FK）になる | 主（ショートカット） |
| 空間の切り替え | エフェクタの右クリックメニュー「ハンドルの空間」: Unity のピボットに従う（既定）/ ローカル / ワールド / オブジェクト基準（Hierarchy で選択中のもの）。ハンドルごとにセッション内だけで保持する | 補助（右クリック） |

## 2. 公開 API

### IK（`Dennokoworks.DenAni.IK.Solvers`、純粋）
- `LimbTwist`（新規）
  - `ComputeMidRoll(midWorld, endTargetWorld, axisWorld, share, maxRadians)`: 中間ボーンの左から掛けるワールドの回転（mid' = r × mid）。
  - `MeasureRoll(midWorld, endTargetWorld, unitAxisWorld)`: 末端の目標回転を「ねじれ → 軸の傾き」に分けたときのねじれ角（ラジアン、-π..π）。
  - `MidShare(TwistSettings, LimbId)`: アバターの Twist の設定（LowerArm / LowerLeg）から中間ボーンへ移す割合。`min(1, 2 × Twist)`（既定 0.5 で全量）。
  - `DefaultMaxDegrees` = 80。
- `EffectorGoal.TwistShare`（既定 0 = 分配しない）、`EffectorGoal.AtPose(position, rotation, twistShare = 0)`。
- `LimbSolveTarget.TwistShare`、`MaxTwistRadians`。`TwoBoneSolver.BuildTarget(request, limb, rig)`（rig を渡すと `MidShare` を掛ける）。`SolveLimb` は末端の回転を当てる直前に中間ボーンへねじれを移す（末端の位置は動かない）。
- 既定値（`TwistShare` = 0）では従来と同じ結果。

### Core
- `IkDragSettings.DistributeTwist`（既定 true）。`IkDragOperation.Update(position, rotation)` に回転を渡した手足のハンドルだけ分配する。

### UI（`Dennokoworks.DenAni.Editor.UI.Scene`）
- `PoseToolMath.TryRetargetToWristTrackball(candidate, ctrl, wristBoneIndex, out retargeted)`: Ctrl + エフェクタ → ボーンの候補。
- `PoseToolMath.ResolveHandleFrame(space, pivotLocal, handleRotation, objectRotation)`: ギズモの向き。
- `PoseToolMath.ResolveHandleRotationTarget(startRotation, displayStart, handleRotation)`: 回転ギズモの結果 → 目標の回転（ワールド）。
- `IkToolState.GetSpace / SetSpace / GetReferenceObject / ResolveFrame`: ハンドルごとの空間（`IkHandleSpace?`。null は Unity のピボットに従う）。
- `IkTool.UpdateDrag(context, position, rotation)`。

### Features
- `FbikController.GetEffectorPoses(pose, effectors, positions, rotations, valid)`。

## 3. 文字列
`SceneIkStrings`（`UiText.RegisterSceneStrings` から 1 行で呼ぶ）。`ui.scene.menu.ikSpace*`、`ui.scene.menu.distributeTwist`（ja / en、メニュー項目なのでツールチップは無し）。

## 4. 制限・未実装
- **空間の意味**: IK のターゲットはファイルに保存しないので、空間は「ギズモ（移動と回転）の向き」を決めるだけ。ワールドへのピン留めや、オブジェクトへの追従（フレームをまたぐ）は、既存の区間ピン留めベイク（`RangePinBakeAlgorithm` と `IkAnchor`）の領域で、この WP では UI からは使えない。
- ねじれの分配は、手首の Muscle の軸と前腕の軸が厳密に直交しないため、最終的な誤差が残ることがある（`IkBaker` の補正ループが吸収する。`Converged == false` になりうる）。分配するねじれの上限は 80°（前腕・下腿の Twist の可動域の目安）。
- Unity の Twist の分配の設定（Upper / Lower Arm Twist）は変換器の内部で Muscle ↔ ボーンの回転に効く。`MidShare` はその設定が小さいほど中間ボーンへ移す量を減らすだけの近似。
- 手足のエフェクタを選んでいる間は、同じ場所の FK の回転リングを出さない（IK の回転ギズモと重なるため）。手首の FK は Ctrl + ドラッグ（トラックボール）か、ボーンの点を選んで行う。
- Hips の IK ハンドル（輪）の回転ギズモは出さない（手足と FBIK だけ）。

## 5. Unity で確認してほしい点
1. 手の立方体を選び、回転リングで手首を回す: 手が回り、前腕の Twist も動いて、ねじれが表現されるか。足も同様。
2. 回転後に位置を動かしても、回転が保たれるか。Esc で取り消せるか。Undo 1 回で戻るか。
3. Ctrl + 立方体のドラッグで手首のトラックボールになるか。
4. 立方体の右クリック → ハンドルの空間（ローカル / ワールド / オブジェクト）でギズモの向きが変わるか。「回転のねじれを前腕・下腿へ分配」のトグル。
5. FBIK ツールで Hips、Chest、Head、手足の回転リングを回すと、目標の回転に向かうか。重くならないか。
6. `LimbTwistTests`（IK）と `IkRotationUiTests`（UI）が通るか。

## 6. ビルド確認
`python BuildCheck~/buildcheck.py --tag s4 …`（結果は最終報告）。`[SerializeReference]`、Bake ステージ、DocumentExtension は増やしていない（`ArchitectureTests` への影響なし）。

## 7. ファイル一覧
- 新規: `Scripts/IK/Solvers/LimbTwist.cs`、`Scripts/Editor/UI/Scene/SceneIkStrings.cs`、`Tests/Editor/IK/LimbTwistTests.cs`、`Tests/Editor/UI/IkRotationUiTests.cs`
- 変更: `Scripts/IK/Solvers/IkRequest.cs`、`TwoBoneSolver.cs`、`Scripts/IK/Xpbd/XpbdBodySolver.cs`、`Scripts/Editor/Core/Operations/IkDragOperation.cs`、`Scripts/Editor/UI/Scene/PoseTool.cs`、`PoseToolMath.cs`、`SceneTools.cs`、`Scripts/Editor/UI/UiText.cs`（1 行）、`Scripts/Editor/Features/Fbik/FbikController.cs`、`Scripts/Editor/Features/Fbik/UI/FbikTool.cs`
