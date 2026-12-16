# DenAni 競合調査と改善提案（COMPETITIVE_ANALYSIS.md）

- 関連文書: `requirements.md`、`ARCHITECTURE.md`、`CODE_REVIEW.md`
- 目的: VRChat アバター向けアニメーション編集ツール市場における DenAni の位置づけと、機能面の利点・改善点を明確にする
- スコープ外: 撮影／カメラワーク（DenAni の対象外）

---

## 1. 競合ツール一覧

### 1.1 アニメーション編集系（Unity Editor 拡張）

| ツール | 概要 | 価格帯 |
|---|---|---|
| **Very Animation**（AloneSoft） | Unity 上で Humanoid/Generic アニメーションを直接編集。キー編集、ミラー、オニオンスキン、Timeline 連携など多彩な機能 | $54（セール時大幅値下げあり） |
| **UMotion Pro**（Soxware Interactive） | Unity 内の強力なアニメーションエディタ。IK/FK ワークフロー、Play Mode での微調整に対応 | 有料（Pro 版は高価格帯） |

### 1.2 VRChat ポーズ作成系

| ツール | 概要 |
|---|---|
| **AvaPo!**（Helium Life） | VRChat アバターのポーズ作成・編集ツール。直感的なボーン操作、表情生成に対応 |
| **VRC Pose Studio** | ポーズ制作・プレビュー・AnimationClip 保存。Expression Menu / Animator Controller の自動生成も対応 |
| **AvatarPoseLibrary (APL)** | VRChat 向けポーズの管理・適用ツール（無料）。Animator 設定を自動化し、数百のポーズを一括導入可能 |

### 1.3 ランタイム／汎用アニメーション系

| ツール | 概要 |
|---|---|
| **Animancer Pro / Lite**（Kybernetik） | Animator Controller の制約から解放したランタイムアニメーション制御ライブラリ。編集機能は補助的 |
| **Final IK**（RootMotion） | Unity ゲーム向けの IK ソルバ群（Full Body IK 等）。VRChat アバター編集には直接の用途が薄い |

### 1.4 VRChat 非破壊改変エコシステム

| ツール／フレームワーク | 概要 |
|---|---|
| **NDMF**（bdunderscore） | VRChat アバター向けの非破壊プラグイン開発フレームワーク。DenAni との連携が将来的な可能性として考えられる |
| **Chillaxins** | ChilloutVR / Basis / Warudo 向け的非破壊ツール群 |

---

## 2. DenAni の利点（差別化ポイント）

1. **軽快な導入**: アバターと `.anim` を選ぶだけで編集を開始できる。専用プロジェクト不要。
2. **非破壊セッション編集**: 自動バックアップ、復旧ジャーナル、独自 Undo スタックにより安全に編集できる。Very Animation は破壊的編集のリスクがある一方、DenAni は編集対象指定時に自動バックアップを取得する。
3. **Scene と双方向連動の独自タイムライン**: UI Toolkit 製で整理されたトラックグループと Scene ビューの連動は、標準 Animation ウィンドウより直感的。
4. **VRC 特化の書き出し支援**: FX / Action のPlayable Layers 分割書き出し、Write Defaults（WD）運用支援、PhysBones との Play Mode プレビュー連携。
5. **依存なしの純 C# IK**: Burst / Mathematics を必須としないため導入が容易。XPBD フルボディ IK も Phase 2 で予定。
6. **マルチバージョン対応**: Unity 2022.3.22f1 と Unity 6 の両方、Built-in RP と URP の両方をサポート。
7. **日英ローカライズ**: UI・ツールチップの日英切替に対応。

---

## 3. 機能別詳細比較と改善提案

### 3.1 キーフレーム／カーブ編集

| 観点 | Very Animation / UMotion Pro | DenAni（現状） |
|---|---|---|
| ドープシート編集 | ○（成熟） | ○（P1 で実装済み：移動・拡大縮小・複製・接線モード等） |
| カーブビュー／接線編集 | ○ | ○（簡易カーブビュー＋接線ハンドルの編集） |
| イーズ設定 | ○ | ○（EasePresets、EasePanel） |

**提案**:
- Very Animation と同等以上の UX を目指す。特に「キーの一括接線変更」「値の直接入力」の操作性を磨く。
- UMotion Pro のような高度なカーブ編集（スpline 編集等）は Phase 3 で予定されているが、Phase 1〜2 の基本機能の完成度を優先する。

### 3.2 IK / FK ワークフロー

| 観点 | Final IK / UMotion Pro | DenAni（現状／計画） |
|---|---|---|
| Two-Bone IK | ○ | ○（P1 で実装済み） |
| LookAt / PelvisFollow | ○ | ○（P1 で実装済み） |
| Full Body IK | Final IK が強み | XPBD フルボディ IK を Phase 2 で予定 |
| IK の保存方式 | UMotion Pro は IK 情報を保持可能 | DenAni は即時ベイク（IK ターゲット情報は保存しない）。ピン留めは区間ベイクで実現 |

**提案**:
- Final IK の Full Body IK を目指す品質に XPBD ソルバを近づける。精度・収束速度の検証テストを追加する。
- 「IK は操作ツール」という設計方針（D-14）は安全性が高いが、ユーザーには分かりにくい可能性がある。UI に明確な説明とツールチップを用意する。

### 3.3 オニオンスキン

| 観点 | Very Animation | DenAni（現状／計画） |
|---|---|---|
| 表示 | ○（成熟） | Phase 2 で予定（OnionSkinController、Shader 実装済み） |

**提案**:
- Very Animation と同等以上の UX を目指す：色分け・透明度調整の細かさ、前後フレーム数の設定自由度。
- OnionSkinPlanning のロジックをテストでカバーし、パフォーマンス劣化を防ぐ。

### 3.4 ミラー機能

| 観点 | Very Animation / UMotion Pro | DenAni（現状） |
|---|---|---|
| 左右反転編集 | ○ | ○（HumanoidMirror、GenericMirror を実装済み） |

**提案**:
- 左右反転時の IK 自動補正や、ミラー後のキー整合性チェックを追加し、Very Animation と同等以上の体験を提供する。
- MirrorNameResolver の精度向上（非標準ボーン名の対応強化）。

### 3.5 ポーズライブラリ／ポーズ適用

| 観点 | AvaPo! / VRC Pose Studio / APL | DenAni（現状） |
|---|---|---|
| ポーズ作成・保存 | ○ | ○（PoseLibraryOperations、DenPoseFile 形式） |
| 既存ポーズ資産の活用 | APL が強み（数百ポーズの一括導入） | PoseLibraryApply を実装済みだが、外部資産との互換性が弱い |

**提案**:
- **APL 形式のインポート機能**を追加し、ユーザーが既存のポーズ資産を簡単に利用できるようにする。
- Booth 販売のポーズパックとの互換性確保（`.anim` 標準格式への準拠は既に対応済み）。
- ポーズ適用時の警告表示（AddWarnings）を強化し、チャンネル欠落や Rig 不一致を早期に検出する。

### 3.6 レイヤー合成／ポーズブレンド

| 観点 | Very Animation / UMotion Pro | DenAni（現状／計画） |
|---|---|---|
| セッション内レイヤー | ○ | Phase 2 で予定（LayerBlender、PoseBlend を実装済み） |
| 保存時のフラット化 | — | ○（D-18：セッション内にのみ存在し、保存時に 1 本へ統合） |

**提案**:
- LayerPanel の UX を磨く：レイヤーの追加・削除・順序変更の直感性、重みカーブ編集の精度。
- PoseBlendPreview のプレビュー品質向上（リアルタイム反映の遅延最小化）。

### 3.7 VRC 書き出し支援

| 観点 | Very Animation / UMotion Pro | DenAni（現状） |
|---|---|---|
| FX / Action 分割書き出し | △（手動設定が多い） | ○（ExportService で自動分割＋バリデーション） |
| Write Defaults 運用支援 | △ | ○（WriteDefaultsSupport：変更プロパティ一覧可視化、リセットクリップ生成） |
| PhysBones 連携 | △ | ○（PlayPreviewController で揺れ確認） |

**提案**:
- ExportProfiles の設定項目を増やし、ユーザーが書き出しプロファイルをカスタマイズできるようにする。
- VrcChecksPanel のチェック項目を拡充し、VRChat アップロード時のエラーを事前に検出する。

### 3.8 Undo／履歴・バックアップ

| 観点 | Very Animation / UMotion Pro | DenAni（現状） |
|---|---|---|
| Undo スタック | ○ | ○（独自 CommandBus＋History、Ctrl+Z/Y 連携） |
| バックアップ／復旧 | △ | ○（BackupService、RecoveryJournal：編集開始時と編集中に自動取得） |

**提案**:
- BackupOperations の UI を改善し、バックアップ一覧から簡単に復元できるようにする。
- RecoveryJournal の復元フローをテストでカバーし、クラッシュ時のデータ損失リスクを最小化する。

### 3.9 ローカライズ／ドキュメント

| 観点 | Very Animation / UMotion Pro | DenAni（現状） |
|---|---|---|
| UI 言語 | Very Animation は日英対応 | ○（L10n：OS 言語に基づく自動切替、手動切替も可能） |
| マニュアル／チュートリアル | UMotion Pro が強み（動画マニュアル充実） | △（Docs/Impl に設計文書はあるが、ユーザー向けマニュアルは未整備） |

**提案**:
- **ユーザー向けマニュアルとチュートリアル動画を整備する**。UMotion Pro のように「導入から基本操作まで」をカバーし、学習コストを下げる。
- ツールチップの文言を見直し、初心者でも理解しやすい表現に改善する。

---

## 4. まとめ：DenAni の強みと今後の重点課題

### 強み
- Unity 内完結で導入が軽い（専用プロジェクト不要）
- 非破壊・安全なセッション編集（自動バックアップ＋復旧ジャーナル）
- VRC 特化の書き出し支援（FX/Action 分割、WD 支援、PhysBones 連携）
- マルチバージョン／マルチパイプライン対応

### 重点課題（優先度高）
1. **ポーズ資産との連携**: APL など既存のポーズ配布エコシステムとの互換性確保。APL 形式インポート機能の追加。
2. **オニオンスキン・ミラー UX の向上**: Very Animation と同等以上の体験を提供。色分け・透明度調整、左右反転時の IK 自動補正。
3. **XPBD IK の精度向上**: Final IK を目指す品質に近づける。収束速度・精度の検証テスト追加。

### 重点課題（優先度中）
4. **ユーザー向けマニュアル／チュートリアル整備**: UMotion Pro のような動画マニュアルを整備し、学習コストを下げる。
5. **NDMF 連携**: 非破壊改変エコシステムへの参加を検討。
6. **ExportProfiles のカスタマイズ性向上**: VRChat アップロード時のエラーを事前に検出するチェック項目拡充。

---

## 5. 参考リンク

- Very Animation: https://assetstore.unity.com/packages/tools/animation/very-animation-96826
- UMotion Pro: https://assetstore.unity.com/packages/tools/animation/umotion-pro-animation-editor-95991
- AvaPo!: https://booth.pm/ja/items/7249970
- VRC Pose Studio: https://booth.pm/ja/items/8796909
- AvatarPoseLibrary: https://hhotatea.github.io/AvatarPoseLibrary/
- Animancer Pro: https://assetstore.unity.com/packages/tools/animation/animancer-pro-v8-293522
- Final IK: https://assetstore.unity.com/packages/tools/animation/final-ik-14290
- NDMF: https://github.com/bdunderscore/ndmf