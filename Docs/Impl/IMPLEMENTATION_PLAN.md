# DenAni 実装計画（IMPLEMENTATION_PLAN.md）

`requirements.md`（要件）と `ARCHITECTURE.md`（設計 v0.2）を実装するための作業分割と共通ルール。
実装エージェント（hidrogen）はこの文書を最初に読むこと。

## 0. 共通ルール

### 0.1 方針
- 対象は Phase 1 と Phase 2 の機能。**UI は後で作り込むので、いまは機能を優先する**。UI は「機能を一通り操作・確認できる最小限」でよい（見た目の作り込み、アイコン、凝ったレイアウトは不要）。
- 動作の品質は **Unity Test Framework の EditMode テスト**で担保する。ロジックを書いたら、必ず同じ作業単位でテストも書く。
- Unity エディタでの実行確認はユーザーが最後に行う。エージェントは **構文確認（コンパイル確認）だけ**を行う。

### 0.2 ビルド確認（必須）
```
cd Assets/dennokoworks/DenAni
python BuildCheck~/buildcheck.py --tag <自分の作業単位名> --only <アセンブリ短縮名...>
python BuildCheck~/buildcheck.py --tag <自分の作業単位名>-novrc --no-vrc --only <...>
```
- Unity 2022.3.22f1 の DLL を参照して `dotnet build` する。`RESULT: OK` になるまで直す。
- 純ロジック層（Model / Humanoid / IK）は UnityEditor を参照できない構成でビルドされる（参照するとコンパイルエラーになる）。
- `UNITY_6000` を `Scripts/Editor/Core/Compat/` 以外に書くとエラーになる。
- 並行作業との衝突を避けるため、`--tag` は作業単位ごとに変える。
- Unity 6 の DLL は手元に無い。Unity 6 で変わる API は Compat 層に閉じ込め、`#if UNITY_6000_0_OR_NEWER` の分岐側は、公開されている API 名に基づいて書く（コンパイル確認はできない）。

### 0.3 アセンブリとフォルダ（作成済み。asmdef は変更しないこと。必要なら理由をハンドオフに書く）

| アセンブリ | フォルダ | 参照 |
|---|---|---|
| `Dennokoworks.DenAni.Model` | `Scripts/Model` | なし（UnityEngine のみ） |
| `Dennokoworks.DenAni.Humanoid` | `Scripts/Humanoid` | Model |
| `Dennokoworks.DenAni.IK` | `Scripts/IK` | Model, Humanoid |
| `Dennokoworks.DenAni.Editor.Core` | `Scripts/Editor/Core` | Model, Humanoid, IK |
| `Dennokoworks.DenAni.Editor.UI` | `Scripts/Editor/UI` | Model, Humanoid, IK, Core |
| `Dennokoworks.DenAni.Editor.Features` | `Scripts/Editor/Features` | Model, Humanoid, IK, Core, UI（Phase 2 の機能をまとめて 1 アセンブリ。サブフォルダで機能ごとに分ける） |
| `Dennokoworks.DenAni.Editor.VRC` | `Scripts/Editor/VRC` | Model, Humanoid, Core, VRC SDK（`DENANI_VRCSDK` のときだけ） |
| `Dennokoworks.DenAni.Tests.Editor` | `Tests/Editor` | 上記すべて（VRC を除く）+ NUnit + TestRunner |

> ARCHITECTURE.md の依存図では Core → IK が無いが、区間ピン留めベイクなどのオペレーションが Core にあるため、Core は IK を参照する（設計書は後で更新する）。

### 0.4 コード規約
- 名前空間は `Dennokoworks.DenAni.<アセンブリ>.<フォルダ>`（例: `Dennokoworks.DenAni.Model.Channels`）。
- C# 9（Unity 2022.3）。`record` は使わない（Unity のシリアライズと相性が悪い）。`Span<T>` は使ってよい。
- シリアライズする型は `[Serializable]` とフィールド（`[SerializeField]`）にする。多態は `[SerializeReference]`。
- 公開 API には短い XML ドキュメントコメントを付ける（日本語でよい）。
- ローカライズは当面 C# の静的な表（`Dictionary<string, (ja, en)>`）で行う。JSON ファイルは使わない（`.meta` の GUID 管理を避けるため）。
- `UnityEngine.Object` を生成したら必ず破棄する。テストでは `[TearDown]` で後始末する。
- `Assets/` 配下に一時アセットを作るテストは `Assets/__DenAniTestTemp/` を使い、終わったら削除する。

### 0.5 テスト規約
- 置き場所: `Tests/Editor/<層>/`（`Model/`、`Humanoid/`、`IK/`、`Core/`、`UI/`、`Features/`、`Architecture/`）。名前空間は `Dennokoworks.DenAni.Tests.<層>`。
- 共通ヘルパーは `Tests/Editor/Shared/`。特に `TestAvatarFactory`（`AvatarBuilder.BuildHumanAvatar` で手続き的に Humanoid を作る。T ポーズ、A ポーズ、非均一スケール、身長違いのバリエーション）は WP2 が作り、以後の作業単位が使う。
- テストは決定的にする（乱数はシード固定）。

### 0.6 ハンドオフ
各作業単位の最後に `Docs/Impl/Handoff/WP<n>.md` を書く。内容は次のとおり。
- 実装した主な型と公開 API（次の作業単位が使うもの）
- 設計書からの逸脱とその理由
- 未実装・制限事項、Unity 上で確認してほしい点
- ビルド確認の結果

---

## 1. 作業単位（Work Package）

依存関係: WP1 → (WP2 ∥ WP3) → (WP4 ∥ WP5a) → WP5b

状態（2026-12-14）: WP1〜WP5b すべて実装済み。UI/UX 改善（`UI_UX_PLAN.md` の UX1〜UX6。実装の段 R1、R2a、R2b、R3）も実装済み。Unity 外のビルド確認（VRC SDK あり・なし）は通過。テストは Unity 上で未実行。各 WP の詳細は `Docs/Impl/Handoff/WP<n>.md` と `Docs/Impl/Handoff/R<n>.md` を、Unity での確認項目は各ハンドオフと `UI_UX_PLAN.md` §10（UI/UX 改善の分をまとめたもの）を参照。

> WP5 は 2 つに分けた。WP5a は Phase 2 の機能と VRC モジュールのロジック（UI なし）で、WP4 と並行して進める。WP5b は WP4 の UI 拡張契約を使って、WP5a の機能にパネル、Scene ツール、オーバーレイを付ける。

### WP1: Model と MuscleMap（基盤）
対象: `Scripts/Model`、`Scripts/Humanoid/MuscleMap*`、`Tests/Editor/Model`、`Tests/Editor/Humanoid`（MuscleMap 分）、`Tests/Editor/Architecture`
- `Channels/`: `ChannelKind`、`ChannelId`（Muscle / Root / IkGoal / Binding、安定した文字列表現との相互変換: `muscle:<クリップ名>`、`root:T.x`、`ikgoal:LeftFootT.x`、`bind:<path>|<typeName>|<property>`）、`BindingKey`、`ChannelValues`（ChannelId → float の集合）
- `Document/`: `Key`（接線、重み、左右の TangentMode、`KeyEase` 予約）、`KeyEase`、`TangentMode`（Unity の `AnimationUtility.TangentMode` と同じ値の独自 enum）、`Curve`（キーの追加・削除・置換、自動接線の再計算: ClampedAuto / Auto / Linear / Constant を Unity と同じ規則で）、`Track`、`TrackId`、`TrackGroup`（Root T/Q、Position、Euler、Quaternion、Scale）、`RangeMarker`、`ClipDocument`、`ClipSettingsData`、`AnimationEventData`、`IReadOnlyClipDocument`
- `Evaluation/`: `CurveEvaluator`（Unity の AnimationCurve と同じエルミート評価。重み付き接線、Constant、ラップモードを含む）
- `Extensions/`: `IDocumentExtension`、`DenAniTypeIdAttribute`、`DenAniExtensionAttribute`
- `Commands/`: `IDocumentCommand`、`IDocumentMutationContext` とその実装、`ChangeSet`、`ViewHint`、`History`（上限件数とメモリ見積もり、`TryMerge`、Undo / Redo、保存位置の記録による Dirty 判定）、`CommandBus`（Execute / Undo / Redo と `DocumentChanged` イベント）、標準コマンド（`SetKeysCommand`、`AddTrackCommand`、`RemoveTrackCommand`、`SetLengthCommand`、`SetMarkersCommand`、`CompositeCommand`）
- `Compilation/`: `BakePhase`、`CompileMode`、`IBakeStage`、`CompileState`、`CompiledCurve`、`CompiledClip`、`DocumentCompiler`（差分コンパイルとチャンネルごとのキャッシュ、`MapDirty` の伝播、全再コンパイルとの一致を検査するデバッグ用メソッド）、標準ステージ `SourceStage` と `FinalizeStage`（Euler の角度連続化、クォータニオンの符号連続化、`m_IsActive` の Constant 強制、`KeyEase` が None 以外ならエラーにせず Phase 3 用に未対応の警告を出してエルミートのまま通す）
- `Viewport/`: `ChannelOverrideBuffer`（Pending / Interaction の 2 層、`IChannelOverrideSink`、変更イベント、評価順）、`SelectionState`、`TimeState`、`ViewportState`
- `Serialization/`: 復旧ジャーナルの DTO（`RecoveryJournalDto` ほか、ARCHITECTURE.md §12.2）と、`ClipDocument` ⇔ DTO の変換、`IJournalMigrator` の連鎖、拡張の `typeId` による解決（未知の typeId は保持）
- `Humanoid/MuscleMap`: 全 Muscle の「インデックス ⇔ クリップ名 ⇔ 所属ボーン ⇔ UI グループ ⇔ ミラーの相手と符号」。`HumanTrait` を使う。`HumanChannels`（RootT/Q、IK ゴールのプロパティ名の定数）
- テスト: CurveEvaluator（手計算の既知値。Unity の AnimationCurve.Evaluate との一致はこのテストの中で比較してよい）、自動接線、コマンドの Apply/Revert/Apply、History のマージと上限、CommandBus、コンパイラ（差分と全再コンパイルの一致、FinalizeStage の連続化）、ChannelId の文字列往復、ジャーナル DTO の往復と壊れた入力、MuscleMap の網羅性とミラーの対合性（相手の相手が自分）
- アーキテクチャテスト（`Tests/Editor/Architecture`）: 純ロジック層が `UnityEditor*` を参照しない、UI が Features / VRC を参照しない、Core が UI を参照しない、`IBakeStage` の `BakePhase` 内の順序の重複がない、`IDocumentExtension` の typeId が一意

### WP2: Humanoid（姿勢）と IK
対象: `Scripts/Humanoid`（MuscleMap 以外）、`Scripts/IK`、`Tests/Editor/Shared/TestAvatarFactory`、`Tests/Editor/Humanoid`、`Tests/Editor/IK`
- `Workspace/`: `IPoseWorkspace`、`BoneTopology`、`ArrayPoseWorkspace`
- `Conversion/`: `HumanPoseData`、`IHumanoidPoseConverter`、`PoseProxy`（Transform だけの複製、`HideAndDontSave`、ルートに Animator）、`ProxyPoseConverter`、`InternalPoseConverter`（API が使えれば実装。無理なら理由を書いて未実装にする）
- `Mirror/`: `HumanoidMirror`（ChannelValues とキー集合の反転）、`MirrorNameResolver`（正規表現パターン）、`GenericMirror`
- IK: `RigAnalyzer`、`RigDescriptor`、`BendAxisDetector`、`IPoseSolver`、`IkRequest`、`TwoBoneSolver`、`LookAtSolver`、`PelvisFollow`、`IkBaker`（補正ループ）、`RangePinBakeAlgorithm`（`IProgress` / `CancellationToken`）
- Phase 2: `Xpbd/`（`XpbdBuffers`、blittable な拘束構造体、`XpbdKernels`（Span）、`RotationReconstructor`、`XpbdBodySolver`、剛性プリセット、ルート先行）、`Contacts/`（`IContactProvider`、`FloorPlane`、`BodyCapsules`（内側と外側の 2 重））、重心の近似
- テスト: TwoBone の到達誤差 < 0.1 mm と、届かないときにフリップしない、曲げ方向の検出（T ポーズと A ポーズ）、変換器の往復、ミラーの対合性、IkBaker の誤差 < 1 mm、区間ベイクのキャンセル、XPBD の収束（エフェクタ誤差、ボーン長の保存）、接触（床を貫通しない）、非均一スケール

### WP3: Editor.Core（IK に依存しない部分）
対象: `Scripts/Editor/Core`、`Tests/Editor/Core`
- `Compat/`（ARCHITECTURE.md §15）、`Extensibility/`（`IValidator`、`IExportProfile`、`IAvatarRootResolver`、`IClipSourceProvider`、`IPlayPreviewHook`、`ExtensionRegistry`（TypeCache））
- `Session/`: `AvatarContext`（GlobalObjectId、初期値スナップショット、スケール）、`EditSession`、`SessionHost`（ScriptableObject）、`SessionService`（検査、開始、編集対象の選択: 直接 / 派生）
- `Lifecycle/`: `SessionLifecycleController`（Suspend / Resume / Close とポリシー表、Unity イベントとの接続）
- `Playables/`: `ManagedPlayableGraph`（レジストリ、一括破棄、リーク検出）
- `Preview/`: `PreviewDriver`（専用 `AnimationModeDriver`）、`PreviewClipBuilder`（CompiledClip の差分を一時クリップへ）、`OverrideJob` と `OverrideJobBinder`、再生（実時間）
- `ClipIO/`: `BindingClassifier`、`ClipReader`、`ClipWriter`（差分保存）、`CompiledClipApplier`
- `Export/`: Action / Gesture / FX / Split の各プロファイル、検査、WD 用の変更プロパティ一覧、リセット用クリップ
- `Persistence/`: `BackupService`（開始時、定期、保持数、復元、取り出し）、`RecoveryJournal`（原子的な書き込み、`.corrupt`）、`AutoSaveScheduler`、`SnapshotTimer`
- `Settings/`: `DenAniProjectSettings`（ScriptableSingleton + FilePath）、`DenAniUserPrefs`、SettingsProvider（最小）
- `Localization/`: `L10n`（C# の表、日英切替、`Changed` イベント）
- `Operations/`（IK を使わないもの）: `CommitOverridesOperation`、`PastePoseOperation`、`SetClipLengthOperation`、キー操作（移動、拡大縮小、削除、複製、コピー＆ペースト、接線モード）
- テスト: ClipIO の往復（バインディング、イベント、設定、Passthrough）、差分保存、書き出しプロファイルと検査、リセット用クリップ、バックアップ（保持数、復元で GUID 維持）、ジャーナル（原子的書き込み、壊れたファイル）、自動保存の判定（Pending や Interaction があれば保存しない）、ライフサイクル（Suspend の入れ子、ポリシー、Close 後にグラフのレジストリが空）、非汚染（TestAvatarFactory が WP2 で未完成なら、テスト内で簡単な GameObject 階層を作る）、プレビューのサンプリングで値が反映され、停止で元に戻る

### WP4: UI（最小）と IK を使うオペレーション
対象: `Scripts/Editor/UI`、`Scripts/Editor/Core/Operations`（IK / 変換器を使うもの）、`Tests/Editor/UI`、`Tests/Editor/Core`
- Core に追加するオペレーション: `FkRotateOperation`（ボーン回転 → そのボーンの Muscle だけ）、`IkDragOperation`（TwoBone / LookAt / PelvisFollow → 上書きバッファ）、`RangePinBakeOperation`（キーと `denani.protected` マーカーを 1 コマンドで）、`MirrorOperation`（現在フレーム、反転ペースト、範囲）
- UI 拡張契約（`IPanelProvider`、`IToolbarItemProvider`、`ISceneTool`、`ISceneOverlay`、`ITrackPresenter`、`PanelContext`、`ToolContext`）
- `DenAniWindow`（メニュー `Tools/DenAni/Animation Editor`）: アバターとクリップの指定、編集対象の選択ダイアログ、保存 / 別名保存 / 自動保存 / オートキーの切替、Undo / Redo、トラック一覧（TreeView か ListView。グループ化とフィルタ）、簡易ドープシート（キーの表示、選択、移動、削除、キー登録）、簡易カーブ表示（選択トラック 1 本でよい）、トランスポート（再生、停止、ループ、フレーム指定）
- 標準パネル（IPanelProvider で実装）: ポーズ（マッスルスライダー、手指の一括操作、部位ボタンによる全身図の代用でよい）、IK、BlendShape、VRC（書き出し、変更プロパティ一覧、リセット用クリップ）、検査結果、履歴、バックアップブラウザ
- Scene ツール: ボーンの表示と選択、FK 回転ギズモ（Humanoid と Generic）、IK ハンドル（両手、両足、ポール、注視点）
- ショートカット（ウィンドウ文脈 + Scene ビューのツールコンテキスト）
- テスト: オペレーション（FK で該当ボーン以外の Muscle が変わらない、ミラー、区間ベイクのマーカー）、拡張の登録、ウィンドウを開いて閉じても例外が出ない（スモークテスト）

### WP5: Phase 2 の機能と VRC モジュール
対象: `Scripts/Editor/Features`、`Scripts/Editor/VRC`、`Tests/Editor/Features`
- `Layers/`（拡張データ、`LayerFlattenStage`、`MergeLayersOperation`、ポーズブレンド、パネル）
- `FootIk/`（`FootIkStage`、Save / Export のみ）
- `Reduction/`（`ReduceOperation`、保護マーカー、除外、プレビュー、ダイアログ）
- `OnionSkin/`（オーバーレイ、キャッシュ、時間予算、パイプライン非依存のシェーダ `Shaders/DenAniOnionSkin.shader`）
- `Colliders/`（`SceneColliderContactProvider`、設定の拡張データ、可視化）
- `Fbik/`（`FbikTool`、設定の拡張データ、重心オーバーレイ）
- `PlayPreview/`（`PlayPreviewController`、ウォームアップ、スクラブ、`IPlayPreviewHook`）
- VRC: `VrcAvatarRootResolver`、`VrcClipSourceProvider`、`PhysBoneAnimatedValidator`（修正は Unity Undo）、`ControllerWdScanner`、`EmulatorGuard`
- テスト: レイヤーの合成（Override / Additive / マスク / ウェイト、プレビューと保存の一致）、削減（誤差上限、保護区間、除外）、FootIk の生成（値の妥当性。インポーター比較は Unity 上の手動確認とする）、接触プロバイダ（Edit Mode の Collider）、PlayPreview の状態遷移（Play Mode に入らない範囲）
