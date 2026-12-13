# WP5a ハンドオフ: Phase 2 の機能と VRC モジュール（ロジックのみ）

WP5a では次を追加した。UI はない。WP5b が WP4 の UI 拡張契約を使ってパネル、Scene ツール、オーバーレイを付ける。

- Features（`Scripts/Editor/Features`、名前空間 `Dennokoworks.DenAni.Editor.Features.<機能>`）
  - Layers、FootIk、Reduction、OnionSkin、Colliders、Fbik、PlayPreview
- VRC モジュール（`Scripts/Editor/VRC`、`DENANI_VRCSDK` のときだけコンパイル、名前空間 `Dennokoworks.DenAni.Editor.Vrc`）
- VRC SDK に依存しない VRC 用の処理（`Scripts/Editor/Core/Vrc`、名前空間 `Dennokoworks.DenAni.Editor.Core.Vrc`。テストのため。逸脱 2 を参照）
- シェーダー `Shaders/DenAniOnionSkin.shader`（`Hidden/DenAni/OnionSkin`）
- テスト `Tests/Editor/Features`（68 件）

## 1. 主な型と公開 API（WP5b が呼ぶもの）

### 1.0 共通

- `Features.Common.FeatureOperationResult`: 操作の結果。WP4 の `OperationResult` と同じ形にした。
  - `Success`、`Command`、`HasCommand`、`Executed`、`ErrorKey`/`ErrorArgs`、`Warnings`、`Notices`（どちらも L10n キー）、`AffectedChannels`
  - 生成は `Ok(cmd)`、`NoChange()`、`Error(key, args)`
- `FeatureOperations.Run(session, result, allowMerge = true)`: `session.Bus.Execute` を呼び、`Executed` を立てる。
- `Features.Common.PoseSampling`: コンパイル結果やドキュメントから、ある時刻の姿勢（`ChannelValues`／`HumanPoseData`）を取る。上書き値（`WithOverrides`）にも対応する。
- L10n は `FeaturesL10n`（`[InitializeOnLoad]`）と `VrcL10n` が登録する。UI はキーを `L10n.Get` で表示すればよい。

### 1.1 レイヤー（レイヤーパネル）P2-LAY

型（`Features.Layers`）は次のとおり。

- `LayerSetExtension`（typeId `layers`）: ドキュメント拡張。ジャーナルに保存されるので、ドメインリロードとクラッシュから復元できる。
  - `Layers`、`Find(id)`、`IndexOf(id)`、`HasSolo`、`IsEffective(layer)`
- `AnimationLayer`: `Id`、`Properties`、`Tracks`、`Evaluate`
- `LayerProperties`: 不変。`Name`、`Mode`、`Weight`、`Muted`、`Solo`、`Mask`、`AdditiveReferenceTime`。`With*` で変える。
- `LayerBlendMode`: `Override` または `Additive`
- `LayerMaskData`: Humanoid の部位のビットと、除外するパスの接頭辞。`Parts(...)`、`WithPart`、`Includes`。
- `LayerFlattenStage`（`[DenAniExtension("features.layerFlatten")]`）: 自動登録される。フェーズは LayerFlatten、順序は 0、すべてのモードで動く。
  - そのため Preview と Save／Export の結果は同じになる（テストで確認）。
  - 保存では平坦化した結果が .anim に書かれ、レイヤーの構造自体は保存されない（セッション内だけ）。

パネルの操作（`LayerOperations`、すべて `FeatureOperationResult` を返す）は次のとおり。

| UI | API |
|---|---|
| 一覧 | `GetLayers(doc)`、`HasLayers(doc)` |
| 追加 | `AddLayer(doc, name, mode)`、`AddLayer(doc, props, tracks)` |
| クリップから追加 | `AddLayerFromDocument(doc, srcDoc, name)`、`AddLayerFromClip(doc, clip, avatarRoot)`（P2-LAY-02） |
| 削除、並べ替え | `RemoveLayer(doc, id)`、`MoveLayer(doc, id, newIndex)` |
| 重みのスライダー | `SetWeight(doc, id, w, interactionId)`。同じ interactionId なら 1 件にまとまる。 |
| ミュート、ソロ、モード、名前、マスク | `SetMuted`、`SetSolo`、`SetMode`、`Rename`、`SetMask`、`SetAdditiveReferenceTime` |
| 任意の変更 | `SetProperties(doc, id, Func<LayerProperties, LayerProperties>, interactionId)` |
| レイヤーのカーブ編集 | `SetLayerCurve(doc, id, ch, curve, interactionId)`、`SetLayerKeys(doc, id, values, time, interactionId)` |
| 今の上書き値をレイヤーにキー打ち | `CommitOverridesToLayer(session, id, channels)` |
| 統合 | `MergeLayersOperation.Build(doc, upToLayerId)`、`MergeLayersOperation.Run(session, upToLayerId)`。ロックされたトラックは飛ばし、警告 `features.lockedTrackSkipped` を出す。 |

- 最初のレイヤーを追加すると、結果の `Notices` に `layers.sessionOnlyNotice`（「レイヤーはセッション内だけ」）が入る。UI はこれを表示する。
- ポーズのブレンド（`PoseBlend`）:
  - `SampleCurrent(session)`、`SampleFrame(session, frame)`、`SampleClip(clip, time, root)` で姿勢を取る。
  - `Blend(current, other, w, mask)` で混ぜ、`ApplyToPending(session, other, w, mask)` で Pending に書く（キーにはしない）。

### 1.2 FootIk（クリップ設定または保存オプションの欄）P2-FIK

- `FootIkSettingsExtension`（typeId `footik`）:
  - `Mode` は `Off`、`AutoOnSave`（既定）、`Manual` のいずれか。
  - `IncludeHands` は手のゴールも作るかどうか。
- `FootIkStage`（自動登録）: フェーズは Derived、順序は 0。Save と Export のときだけ IK ゴールのカーブを毎フレーム生成する。
  - ドキュメントのゴールのトラックは置き換える。Preview では生成しない。
  - 変換器はセッションのアバターの `FootIkAvatarService` から取る。ファクトリは自動登録される。
  - 変換器が無いときは診断 `footik.noSolver` を出し、生成しない。
- `FootIkOperations`:
  - `GetSettings(doc)`、`SetSettings(doc, ext)`
  - `Bake(session)`（Manual で「今すぐ生成」）、`BuildBake(doc, compiled, solver, includeHands)`
- `FootIkStaleTracker(session)`: Manual のとき「ゴールが古い」を表示するための追跡。`IsStale`、`StaleChanged`、`MarkFresh()`。

### 1.3 キー削減（削減ダイアログ）P2-RED

- `ReductionSettings` は公開フィールドで持つ。
  - 許容誤差: `RotationToleranceDegrees`、`PositionToleranceRatio`（身長比）、`ScaleToleranceRatio`、`BlendShapeTolerance`、`GenericTolerance`
  - 保護範囲の扱い `ProtectedMode`: `Skip`（保護範囲の中は削らず誤差 0）または `HighPrecision`（`HighPrecisionFactor` 倍の許容誤差）
  - 除外: `ExcludeEyes`、`ExcludeJaw`、`ExcludeBlendShapes`、`ExcludedChannels`。`IsExcluded` で判定する。
  - 対象の絞り込み: `TrackFilter`、`UseTimeRange`、`RangeStart`、`RangeEnd`
- `ReductionContext.FromAvatar(...)`: アバターの身長と humanScale から、Muscle と Root の許容誤差を決める。
- `ReduceOperation`:
  - `Preview(doc, settings, ctx)` は結果だけを返し、ドキュメントは変えない。
  - `ReductionResult` には `Units`、`TotalKeysBefore`/`After`、`RemovedRatio`、`ChangedTracks`、`Find(ch)` がある。
  - ダイアログの表示（トラックごとの削減前後のキー数）にはこれを使う。
  - 実行は `BuildCommand(doc, result)` または `Run(session, settings)`。1 件の Undo になる。
- 保護範囲はタグ `denani.protected`（`RangeMarkerTags.Protected`）の範囲マーカー。`AppliesTo` でトラックを限定できる。

### 1.4 オニオンスキン（タイムラインのツールバー、SceneView）P2-ONI

- `OnionSkinSettings`:
  - `Enabled`、`PastCount`、`FutureCount`、`Step`
  - `StepMode`: `Frames` または `Keys`
  - 色は `PastColor`、`FutureColor`、透明度は `BaseAlpha`、`Falloff`
  - 1 回あたりの時間の予算 `TimeBudgetMilliseconds`
- `OnionSkinController(runtime, settings)`:
  - 有効にしたら `Attach()`、無効にしたら `Detach()`、設定を変えたら `SetSettings(s)`。
  - `EditorApplication.update` などから `Tick()` を呼ぶ。予算の中でゴーストを作り、近いものから作る。
  - `SceneView.duringSceneGui` から `Draw(camera)` を呼ぶ。
  - ドキュメントのリビジョンと現在フレームで、キャッシュの破棄と再計画を自動で行う。
- 計画とキャッシュは `OnionSkinPlanner.Plan`、`OnionSkinCache`、`OnionSkinUpdater`。テスト可能な部分。
- 描画は `OnionSkinRenderer`（`Graphics.DrawMesh` とシェーダー `Hidden/DenAni/OnionSkin`）。シェーダーが無ければ何もしない。

### 1.5 接触と全身 IK（IK 設定パネル、SceneView の全身 IK ツール）P2-COL、P2-FBIK

- `ContactSettingsExtension`（typeId `contacts`）:
  - 床: `UseFloor`、`FloorHeight`（アバターのルートの y からの相対）
  - シーンの Collider: `UseSceneColliders`、`LayerMask`
  - 体のカプセル: `UseBodyCapsules`
  - `Margin`
- `SceneColliderContactProvider(avatarRoot)`: XPBD の `IContactProvider`。Edit Mode で動く。
  - アバター自身の Collider とトリガーは無視する。
  - ドラッグの開始時に `Prepare()` を呼ぶ（`ContactSetup.Configure` が呼ぶ）。
- `ContactSetup.Configure(solver, settings, avatarRoot)`: 設定をソルバーに反映する。
- `ContactSetup.GetCapsuleGizmos(solver, list)`: 体のカプセルのギズモ用。
- `FbikSettingsExtension`（typeId `fbik`）: `Iterations`、`RootLead`、`TwoBoneSnap`、`Stiffness`、`PinFeet`、`PinHands`、`DragBudgetMilliseconds`。
- `FbikController.CreateForSession(session)` を使う。Humanoid でなければ null。手順は次のとおり。
  1. `ApplySettings(fbik, contacts, avatarRoot)`
  2. `BeginDrag(FbikController.SampleSessionPose(session), effector)`、ハンドルの初期位置は `GetEffectorStartPosition()`
  3. ドラッグ中は毎回 `UpdateDrag(pos, rot, session.Overrides)`。Interaction 層に書き、コマンドは作らない。反復回数は時間の予算で自動調整する。
  4. 確定は `EndDrag(session, pos, rot, autoKey)`。Pending に移し、autoKey なら WP4 の `CommitOverridesOperation` でキーにする。
  5. 取り消しは `CancelDrag(session.Overrides)`。
- 重心: `ComputeCenterOfMass(pose)` と `CenterOfMass.ProjectToGround(com, floorY)`。オーバーレイで表示する。

### 1.6 Play Mode プレビュー（プレビューパネル）P2-PLAY

- `PlayPreviewService`（静的、`[InitializeOnLoad]`）:
  - `Start(settings)`、`Stop()`、`Scrub(time)`、`EndScrub()`
  - `State`、`Controller`（`CurrentTime`、`LastError`、`StateChanged`、`RangeStartSeconds`/`RangeEndSeconds`）
- `PlayPreviewSettings`: `WarmupFrames`（既定 30）、`Loop`、`RangeStart`/`RangeEnd`（フレーム。-1 は終端）、`Speed`。
- 状態は `Idle` → `EnteringPlayMode` → `WarmingUp` → `Playing` → `Stopping` → `Idle` と進む。
  - 状態は SessionState に保存するので、ドメインリロードを越える。
  - 始めるときにセッションを `SuspendReason.PlayPreview` で中断する。拡張の `IPlayPreviewHook.OnPlayPreviewStart` は Edit Mode のうちに呼ぶ。
  - 終わると Edit Mode に戻ってから `OnPlayPreviewStop` を呼び、セッションを再開する。
  - ユーザーが Play ボタンで止めた場合も同じ後処理をする。
- エラーは `LastError`（L10n キー）: `playPreview.busy`、`playPreview.alreadyPlaying`、`playPreview.noPlayer`。

### 1.7 VRC モジュール（検証パネル、Play Mode プレビュー）

すべて `[DenAniExtension]` と引数なしのコンストラクタで自動登録されるので、UI 側の作業はない。検証の結果は既存の検証パネルに出る。

- `VrcAvatarRootResolver`（優先度 100）: `VRCAvatarDescriptor` をアバターのルートとして解決する。
- `VrcClipSourceProvider`（優先度 100）: アバターの Playable Layers のコントローラーから、クリップの候補を出す。
- `PhysBoneAnimatedValidator`: Save と Export のとき、警告 `vrc.physBoneNotAnimated` を出す。
  - アニメーションしている Transform が、`isAnimated` でない PhysBone の範囲にあるときに出る。
  - 修正（Fix）は `isAnimated = true` にする。Undo に対応し、プレハブの上書きも記録する。
- `ControllerWdScanner`: Start と Export のとき、警告 `vrc.wdMixed` を出す。Write Defaults が混在する FX などのコントローラーが対象。
- `EmulatorGuard`（`IPlayPreviewHook`）: Play Mode プレビューの間、Av3Emulator と GestureManager を一時的に無効にし、終わったら戻す。
- `EmulatorGuardValidator`: Start のとき、Info `vrc.emulatorActive` を出す。
- SDK に依存しない処理は `Core.Vrc` にある: `PhysBoneCoverage`、`WriteDefaultsScanner`、`EmulatorDetector`、`EmulatorSuppressor`。

## 2. 設計書からの逸脱と理由

1. **WP1 のファイルを 1 つ変更した**: `Scripts/Model/Commands/ChangeSet.cs` に `public void RecordChannelChanged(ChannelId)` を追加した。
   - レイヤー拡張を変えるコマンドが、平坦化の結果が変わるチャンネルを通知するのに必要だった。
   - 拡張の変更だけでは、差分コンパイルでチャンネルが dirty にならない。
2. **`Scripts/Editor/Core/Vrc` を新しく作った**（Core アセンブリ）。
   - テストのアセンブリは VRC を参照しないので、SDK に依存しない部分を Core に置いてテストできるようにした。
   - VRC アセンブリは Features を参照しないので、Features にも置けなかった。
3. **Fbik が WP4 の `CommitOverridesOperation.Run` を呼んでいる**。WP4 のファイルは変更していない。
4. **レイヤー拡張の JSON は float をビット（int）で保存する**。`JsonUtility` を通すと float の往復が厳密でないため。
   - キーは 15 個の int の並び。
5. **シェーダーはパイプラインに依存しない HLSL にした**。`unity_ObjectToWorld` と `unity_MatrixVP` を自分で宣言している。

## 3. Core に必要な変更（WP4 の範囲のため、こちらでは変えていない）

- `OperationResult` の setter が internal なので、Features から作れない。そのため Features 側に同じ形の `FeatureOperationResult` を作った。統一するなら、`OperationResult` に公開の生成メソッドがほしい。
- レイヤーはセッション内だけなので、閉じるときの確認が必要。
  - セッションを閉じる、または別のクリップに切り替えるとき、`LayerOperations.HasLayers(doc)` なら確認ダイアログ（`layers.closeWarning`）を出す。
  - UI の閉じる処理のフックが必要。
- `XpbdSettings.CapsuleRadiusScale` はソルバーで使われていないので、設定には出していない。
- `HumanoidPoseService` の変換器の再利用:
  - `FootIkAvatarService` と `FbikController.CreateForSession` は、それぞれ `ProxyPoseConverter` を作る。
  - Core に共有の変換器のサービスがあれば、それを使うようにしたい。

## 4. 未実装・制限事項、Unity 上で確認してほしい点

テストは Unity で実行していない（構文確認だけ）。次は、Unity 上で確認してほしい。

1. **テストを 1 度実行してほしい**。68 件。数値の許容誤差は、コードを読んで決めた。
   - 特に `FbikTests` の到達誤差（0.05 m）と、`ColliderContactTests` の `ComputePenetration` の結果。
2. **FootIk のゴールの値が Unity のインポーターと一致するか**（P2-FIK-02）。
   - 足のゴールは足首の位置と、基準姿勢からの相対回転で作っている。
   - Unity が生成する値とは、足裏のオフセットや回転の基準がずれる可能性がある。
   - 実クリップで、Unity の「Foot IK」付きの値と比べてほしい。
3. **オニオンスキン**:
   - シェーダーがビルトインと URP の両方で描けるか。
   - 描画の負荷（スキンメッシュの `BakeMesh` の時間と予算）。
4. **Play Mode プレビュー**:
   - ドメインリロードの後も HideAndDontSave のクリップが残るか。
   - GlobalObjectId で Play Mode 中にアバターが解決できるか。
   - Animator のコントローラーを外して再生できるか、終了後に戻るか。
5. **EmulatorGuard** が GestureManager と Av3Emulator を実際に止めて戻すか。型名は `EmulatorDetector.KnownTypeNames`。
6. **PhysBone の修正**の Undo と、プレハブの上書きが記録されるか。
7. **WD スキャナー**が実アバターの FX などで誤検出しないか。空のステートは無視している。
8. **接触**: Edit Mode で `Physics.ComputePenetration` が、トリガーのプローブ（Ignore Raycast レイヤー）で正しく動くか。
9. レイヤーの平坦化は、1 枚の重み 1 の Override レイヤーだけならキーをそのまま通す。それ以外は毎フレームサンプリングするので、保存されるキーが増える。必要ならその後にキー削減を使う。

## 5. テスト（`Tests/Editor/Features`、68 件）

| ファイル | 件数 | 内容 |
|---|---|---|
| `LayerTests` | 22 | 合成（Override、Additive、重み、マスク、ミュート、ソロ、クォータニオン）、Preview と Save の一致、差分と全体のコンパイルの一致（編集、Undo、Redo）、コマンドの apply/revert、統合（ロック）、ジャーナルの往復と壊れたデータ、ポーズのブレンド |
| `ReductionTests` | 10 | 誤差の上限、保護範囲（Skip、HighPrecision、トラックの限定）、除外、範囲とフィルター、ステップ、クォータニオンのグループ、コマンドと Undo |
| `FootIkTests` | 8 | 変換器からのゴールの値、humanScale、Save/Export だけで生成、値の妥当性（有限、単位クォータニオン、半球の連続）、差分コンパイルの一致、変換器なしの診断、Manual の生成 |
| `ColliderContactTests` | 7 | Edit Mode の Collider での接触（床、めり込み、球）、遠い粒子やフラグの除外、自分の Collider・トリガー・レイヤーの除外、出力の容量、設定の JSON |
| `PlayPreviewTests` | 10 | 状態遷移（偽の環境で。Play Mode に入らない）、ドメインリロードを越える状態、ウォームアップ、ループ、スクラブ、停止、手動の終了、プレイヤーの失敗 |
| `OnionSkinTests` | 5 | 計画（色、減衰、範囲、Keys モード）、時間の予算と近い順、キャッシュの破棄 |
| `FbikTests` | 3 | ドラッグで Interaction 層、確定で Pending、取り消し、設定の反映、重心 |
| `VrcSupportTests` | 3 | PhysBone の範囲と ignore、WD の混在（サブステートマシン）、エミュレーターの型名 |

アーキテクチャテスト用に `Tests/Editor/Architecture/SerializeReferenceTypes.txt` に 7 型を追加した。ステージの (Phase, Order) は LayerFlatten/0 と Derived/0 で、既存のものと重ならない。

## 6. ビルド確認の結果

- `python BuildCheck~/buildcheck.py --tag wp5a`: RESULT: OK
- `python BuildCheck~/buildcheck.py --tag wp5a-novrc --no-vrc`: RESULT: OK

## 7. ファイル一覧

- `Scripts/Model/Commands/ChangeSet.cs`（変更）
- `Scripts/Editor/Core/Vrc/VrcSupport.cs`
- `Scripts/Editor/Features/`
  - `AssemblyInfo.cs`、`FeaturesL10n.cs`
  - `Common/FeatureOperationResult.cs`、`Common/PoseSampling.cs`
  - `Layers/LayerTypes.cs`、`LayerSetExtension.cs`、`LayerBlender.cs`、`LayerFlattenStage.cs`、`LayerCommands.cs`、`LayerOperations.cs`、`PoseBlend.cs`
  - `FootIk/FootIkGoals.cs`、`FootIkStage.cs`、`FootIkOperations.cs`
  - `Reduction/ReductionSettings.cs`、`ReduceOperation.cs`
  - `OnionSkin/OnionSkinPlanning.cs`、`OnionSkinCache.cs`、`OnionSkinController.cs`
  - `Colliders/SceneColliderContactProvider.cs`
  - `Fbik/FbikController.cs`
  - `PlayPreview/PlayPreviewTypes.cs`、`PlayPreviewController.cs`、`PlayPreviewService.cs`
- `Scripts/Editor/VRC/VrcExtensions.cs`
- `Shaders/DenAniOnionSkin.shader`
- `Tests/Editor/Features/`: `FeatureTestUtil.cs`、`LayerTests.cs`、`ReductionTests.cs`、`FootIkTests.cs`、`ColliderContactTests.cs`、`PlayPreviewTests.cs`、`OnionSkinTests.cs`、`FbikTests.cs`、`VrcSupportTests.cs`
- `Tests/Editor/Architecture/SerializeReferenceTypes.txt`（変更）
