# DenAni コードレビューまとめ（CODE_REVIEW.md）

- 対象: `Scripts/` 全体（Editor / Model / Humanoid / IK 各層）
- 観点: DRY・KISS を重視。分割すべきファイル／関数の指摘を含む
- 作成日: レビュー時点のスナップショット

---

## 1. 総評

アーキテクチャは良好。asmdef による層分離（Model / Humanoid / IK が UnityEditor に依存しない）、拡張契約、アーキテクチャテストなど設計思想が明確で、多くのファイルが小さく凝集性も高い。一方で以下の改善点がある。

---

## 2. DRY の問題

### 2.1 カメラ背景色のロジックが3箇所に重複 🔴
- `Scripts/Editor/Core/Preview/AvatarSnapshot.cs:65`
- `Scripts/Editor/Features/Camera/CameraRecorder.cs:281`
- `Scripts/Editor/Features/Camera/CameraRender.cs:70`

いずれも「Transparent ? 黒透明 : new Color(0.2f, 0.2f, 0.2f, 1f)」の処理が重複している。

**対策**: `PreviewCameraOptions.ApplyBackground(Camera)` のような共通ヘルパーに集約する。

### 2.2 カラー定数の重複定義 🔴
- `Scripts/Editor/UI/Window/TimelineView.cs:105` と `Scripts/Editor/UI/Window/CurveView.cs:33` で `s_PlayheadColor = new Color(1f, 0.25f, 0.25f)` が同一値で重複。
- `UiColors.cs` はあるが、`LayerPanel`、`PoseLibraryPanel`、`SceneTools` など多くのファイルがインラインで色を定義している。

**対策**: UI 共通の色は `UiColors` に集約し、機能固有の色も各 Feature の Theme クラスに統一する。

### 2.3 PoseSampling の重複疑い 🟠
- `Scripts/Editor/Core/Operations/PoseSampling.cs` と `Scripts/Editor/Features/Common/PoseSampling.cs` は目的が異なるが、「チャンネルを時刻で評価する」ロジックが並行して存在する。将来の仕様変更時に片方だけ更新されるリスクがある。

**対策**: 評価部分（Passthrough 除外・step 評価）を共通化し、Features 側は薄いラッパーに留めることを検討する。

---

## 3. 分割すべきファイル 🟠

### 3.1 `Scripts/Editor/UI/Window/TimelineView.cs`（1715行）— 最優先
- 1ファイル内に `TimelineScale`、`TrackRow`、`KeyStrip`、`RulerElement`、`InlinePrompt`、静的クラス `TimelineActions` が収まっている。

**対策**: `Window/Timeline/` フォルダに分割（例: `TimelineView.cs`、`TimelineScale.cs`、`TimelineRows.cs`、`TimelineInteractions.cs`）。

### 3.2 `Scripts/Editor/Core/Operations/PoseLibraryOperations.cs`（25KB）
- ファイル I/O・JSON シリアライズ・サムネイル生成・パスサニタイズなど複数の責務が混在。

**対策**: `PoseFileIO` / `PoseThumbnailService` / `PosePathUtil` に分割。

### 3.3 `Scripts/Editor/UI/Window/DenAniWindow.cs`（840行）
- ツールバー構築、パネルホスト管理、ステータスバーなど多数のフィールドと責務を抱えている。

**対策**: ツールバー構築とステータスバーを別クラスに抽出し、ウィンドウ本体はシェルに留める。

### 3.4 `Scripts/Editor/UI/Scene/SceneTimelineHud.cs`（37KB）/ `PoseTool.cs`（32KB）
- 中程度だが、HUD の描画ロジックとツール操作が混在している。分割を検討する。

---

## 4. KISS / デザイン上の懸念 🟡

### 4.1 `KeyOperations` の静的クリップボード
- `Scripts/Editor/Core/Operations/KeyOperations.cs` の `s_Clipboard` が static フィールドで隠れたグローバル状態になっている。ドメインリロードやテスト時の挙動が不安定になりがち。

**対策**: セッションまたは PanelContext に注入されるインスタンスベースのクリップボードサービスに変更する。

### 4.2 `TimelineView` の内部メソッド結合度
- ネストされたクラス群から `internal` メソッドを多数呼び出しており、変更時の影響範囲が広い。分割時にインタラクションロジックをコントローラークラスへ抽出すると改善する。

---

## 5. 良い点 ✅

- Model / Humanoid / IK 層の純粋な C# 実装と Editor 層の分離
- アーキテクチャテストによる依存関係の強制
- L10n の機能別分割（FeaturesL10n など）
- 操作ラベルを定数化している点

---

## 6. 優先度付きアクションリスト

| # | 項目 | 種別 | 優先度 |
|---|---|---|---|
| 1 | カメラ背景色の共通ヘルパー化 | DRY | 高 |
| 2 | TimelineView.cs の分割 | 分割 | 高 |
| 3 | カラー定数の UiColors / Theme への集約 | DRY | 中 |
| 4 | PoseLibraryOperations.cs の責務分割 | 分割 | 中 |
| 5 | KeyOperations の静的クリップボードのインスタンス化 | KISS | 中 |
| 6 | DenAniWindow.cs のツールバー／ステータスバー抽出 | 分割 | 低〜中 |
| 7 | PoseSampling の評価ロジック共通化検討 | DRY | 低 |