# DenAni アーキテクチャ設計書（ARCHITECTURE.md）

- 関連文書: `Docs/Impl/requirements.md`（要件 ID は同書を参照）
- 元資料: `Docs/Impl/VRC向けアニメーション拡張設計調査.docx`
- 版: 0.5（2026-12-16。v0.5: 機能改善（`IMPROVEMENT_PLAN.md`、IM1〜IM12）を §6.5、§11.7〜11.11、§12.2、§13、§14、§16、§17 に反映し、ADR-17 を追加。v0.4（2026-12-14）: v0.2: 設計レビューを反映。v0.3: 実装との差分を反映。v0.4: UI/UX 改善（`UI_UX_PLAN.md`、R1〜R3）を §11 に反映。変更点は §21）

---

## 1. 設計原則

| # | 原則 | 主な根拠 |
|---|---|---|
| A-1 | **編集モデル（`ClipDocument`）が唯一の正**。アバター、プレビュー用クリップ、`.anim` アセットはすべて、編集モデルから **1 本のコンパイル経路（`DocumentCompiler`）** を通して導出する | 非破壊、WYSIWYG（P2-LAY-03） |
| A-2 | **アバターを汚さない**。アバターへの書き込みは `AnimationMode` のサンプリングだけで行う。変換計算は配列ベースの姿勢ワークスペースで行い、GameObject は変換器の内側にだけ置く | P1-SES-11、NFR-SAFE-01 |
| A-3 | **IK は操作ツール**。ソルバは結果をチャンネル値として返すだけで、状態を永続化しない | D-14、P1-IK-01 |
| A-4 | **ドキュメントの変更はすべてコマンド経由**。コマンドは計算済みの差分だけを持ち、変更できるのは `ClipDocument` に限る。Undo、Dirty の追跡、自動保存、復旧ジャーナル、プレビューの更新は、変更通知（`DocumentChanged`）から派生させる | P1-UNDO-01、P1-BAK-06 |
| A-5 | **境界を閉じ込める**。バージョン差は Compat 層に、任意依存は条件付き asmdef に、`UnityEditor` への依存は Editor サービス層に閉じ込める。純ロジック層（Model / Humanoid / IK）は `UnityEditor` を参照しない | NFR-COMP-01、NFR-COMP-05、NFR-MNT-04 |
| A-6 | **拡張は契約（インターフェース）を通す**。ドキュメントのデータ、焼き込み、ソルバ、パネル、ツールのいずれも、後続フェーズの機能は既存アセンブリを変更せずに差し込めるようにする | NFR-MNT-02 |
| A-7 | **ドメインリロードを前提にする**。状態はシリアライズできる形に保つ。ネイティブ資源は中断と再開の窓口（`SessionLifecycleController`）を通して、いつでも破棄・再構築できるようにする | P1-SES-12、P1-SES-13 |
| A-8 | **ディスクに書く形式はコードの型から切り離す**。復旧ジャーナルとバックアップのメタ情報は、スキーマのバージョンと文字列の型 ID を持つ専用 DTO にする | NFR-MNT-05 |

---

## 2. システムコンテキスト

```mermaid
flowchart LR
    User((ユーザー))
    subgraph UnityEditor[Unity Editor]
        Win[DenAni ウィンドウ<br/>UI シェル + パネル]
        SV[Scene ビュー<br/>ツール / オーバーレイ]
        Sess[EditSession<br/>Document / Viewport / History]
        Comp[DocumentCompiler]
        AM[AnimationMode<br/>専用ドライバ]
        Avatar[アバター<br/>シーン上のインスタンス]
        Conv[姿勢変換器<br/>プロキシ骨格 or 内部姿勢]
        Asset[(.anim アセット<br/>Assets/)]
        Ctrl[(AnimatorController<br/>参照のみ)]
    end
    Backup[(DenAniBackups/<br/>バックアップ・復旧)]
    PS[(ProjectSettings/<br/>DenAniSettings.asset)]
    VRCSDK[[VRChat Avatars SDK<br/>任意]]

    User --> Win & SV
    Win & SV --> Sess
    Sess --> Comp
    Comp -->|CompiledClip| AM --> Avatar
    Comp -->|CompiledClip| Asset
    Sess -->|変換計算| Conv
    Sess -->|バックアップ・ジャーナル| Backup
    Sess -->|候補の列挙| Ctrl
    Win --> PS
    VRCSDK -.->|検出時のみ| Sess
```

---

## 3. モジュールとアセンブリ構成

### 3.1 アセンブリの一覧

| アセンブリ | 層 | 内容 | `UnityEditor` |
|---|---|---|---|
| `Dennokoworks.DenAni.Model` | 純ロジック | `ChannelId`、`ClipDocument`、`Track`、`Curve`、`Key`、マーカー、ドキュメント拡張の契約、コマンド（差分）、履歴、`Curve` の評価、`DocumentCompiler` と焼き込みステージの契約 | **禁止** |
| `Dennokoworks.DenAni.Humanoid` | 純ロジック | `MuscleMap`、`IPoseWorkspace`、`ArrayPoseWorkspace`、姿勢変換器（`IHumanoidPoseConverter` とその実装）、ミラー | **禁止** |
| `Dennokoworks.DenAni.IK` | 純ロジック | `RigAnalyzer`、Two-Bone / LookAt / PelvisFollow、（P2）XPBD、コライダの抽象、ベイクのアルゴリズム | **禁止** |
| `Dennokoworks.DenAni.Editor.Core` | Editor サービス | Compat、セッションとライフサイクル、プレビュー（`AnimationMode`、`ManagedPlayableGraph`、上書きジョブ）、Clip I/O、書き出しプロファイル、永続化、設定、ローカライズ、Editor 側の拡張契約 | 可 |
| `Dennokoworks.DenAni.Editor.UI` | UI シェル | ウィンドウ、タイムライン、Phase 1 のパネルとツール、ショートカット、**UI の拡張契約**（`IPanelProvider` など） | 可 |
| `Dennokoworks.DenAni.Editor.Features` | 機能プラグイン（P2 以降） | `Layers`、`OnionSkin`、`Reduction`、`FootIk`、`PlayPreview`、`Colliders`、`Fbik`。1 つのアセンブリにまとめ、サブフォルダで機能ごとに分ける。各機能が自分のロジック、焼き込みステージ、パネル、ツールを持つ | 可 |
| `Dennokoworks.DenAni.Editor.VRC` | 任意依存（`DENANI_VRCSDK`） | アバタールートの解決、Playable Layers の列挙、（P2）PhysBone と WD の検査、エミュレータの抑止 | 可 |
| `Dennokoworks.DenAni.Tests.Editor` | テスト | 単体テスト、アーキテクチャテスト | 可 |

- すべての asmdef は `includePlatforms: ["Editor"]` とし、VRC のアバターアップロード（ビルド）には含めない。Phase 3 のカメラだけは実行時用の `Dennokoworks.DenAni.Runtime` を追加する（§17）。
- 「`UnityEditor` 禁止」は asmdef の設定だけでは強制できない。Editor 用のアセンブリはもちろん、実行時用のアセンブリでも、エディタ上では `UnityEditor` を参照できてしまうからである。そこで **アーキテクチャテスト**（§18.2）で、純ロジック層のアセンブリが `UnityEditor*` を参照していないことを毎回検査する。

### 3.2 依存関係

```mermaid
flowchart BT
    Model[Model]
    Humanoid[Humanoid] --> Model
    IK[IK] --> Humanoid
    IK --> Model
    Core[Editor.Core] --> Humanoid
    Core --> Model
    Core --> IK
    UI[Editor.UI] --> Core
    UI --> IK
    F[Editor.Features] --> UI
    F --> Core
    F --> IK
    VRC[Editor.VRC<br/>DENANI_VRCSDK] --> Core
    VRC --> SDK[[VRC.SDK3A / VRC.Dynamics]]
    Tests[Tests.Editor] --> F & UI & Core & IK & Humanoid & Model
```

- **Core は IK を参照する**。区間ピン留めベイク（`RangePinBakeOperation`）、IK ドラッグ、FK 回転などのオペレーションが Core にあり、IK のソルバーとベイクのアルゴリズムを使うためである。IK は純ロジック層なので、この依存で `UnityEditor` が純ロジック層に入ることはない。
- **Features は 1 つのアセンブリ**（`Dennokoworks.DenAni.Editor.Features`）にまとめる。機能ごとの asmdef にすると、ビルド時間とファイル管理の負担が機能の数だけ増えるためである。機能の境界は名前空間とサブフォルダで保ち、機能同士は直接参照しない（拡張契約とドキュメント拡張を通す）。
- **UI は Features と VRC を参照しない**。UI はホスト（シェル）で、パネル、ツールバー項目、Scene ツール、オーバーレイの契約を定義する。Features と VRC はその契約を実装し、`TypeCache` で自動登録される。機能を足すときに UI を変更する必要はない。
- UI の拡張契約を Core ではなく UI に置くのは、Core（Editor サービス層）に UI の概念（`VisualElement` やレイアウト）を持ち込まないためである。そのため、パネルを提供する Features は UI を参照する。
- `versionDefines`:

| asmdef | resource | define |
|---|---|---|
| Editor.VRC | `com.vrchat.avatars` | `DENANI_VRCSDK` |
| Editor.Features.Capture（P3） | `com.unity.recorder` | `DENANI_RECORDER` |
| 推論アダプタ（P3） | `com.unity.sentis` / `com.unity.ai.inference` | `DENANI_SENTIS` / `DENANI_INFERENCE` |

### 3.3 フォルダ構成

```
Assets/dennokoworks/DenAni/
├─ Docs/Impl/                         requirements.md, ARCHITECTURE.md, 調査資料
├─ Scripts/
│  ├─ Model/                          Dennokoworks.DenAni.Model.asmdef
│  │  ├─ Channels/                    ChannelId, BindingKey, ChannelValues
│  │  ├─ Document/                    ClipDocument, Track, TrackGroup, Curve, Key, KeyEase, RangeMarker
│  │  ├─ Extensions/                  IDocumentExtension, DenAniTypeIdAttribute
│  │  ├─ Commands/                    IDocumentCommand, IDocumentMutationContext, ChangeSet, History, 標準コマンド
│  │  ├─ Evaluation/                  CurveEvaluator（エルミート＋ease）
│  │  └─ Compilation/                 DocumentCompiler, IBakeStage, BakePhase, CompiledClip, 標準ステージ
│  ├─ Humanoid/                       Dennokoworks.DenAni.Humanoid.asmdef
│  │  ├─ MuscleMap, HumanChannels
│  │  ├─ Workspace/                   IPoseWorkspace, ArrayPoseWorkspace, BoneTopology
│  │  ├─ Conversion/                  IHumanoidPoseConverter, ProxyPoseConverter, InternalPoseConverter, PoseProxy
│  │  └─ Mirror/                      HumanoidMirror, MirrorNameResolver, GenericMirror
│  ├─ IK/                             Dennokoworks.DenAni.IK.asmdef
│  │  ├─ Rig/                         RigAnalyzer, RigDescriptor, BendAxisDetector
│  │  ├─ Solvers/                     IPoseSolver, TwoBoneSolver, LookAtSolver, PelvisFollow
│  │  ├─ Xpbd/                        (P2) XpbdBuffers, XpbdKernels, 拘束構造体, RotationReconstructor
│  │  ├─ Contacts/                    (P2) IContactProvider, FloorPlane, BodyCapsules
│  │  └─ Bake/                        IkBaker, RangePinBakeAlgorithm（IProgress でキャンセル・進捗）
│  └─ Editor/
│     ├─ Core/                        Dennokoworks.DenAni.Editor.Core.asmdef
│     │  ├─ Compat/  Session/  Lifecycle/  Operations/  Preview/  Playables/
│     │  ├─ ClipIO/  Export/  Persistence/  Settings/  Localization/（C# の静的な表）  Extensibility/  Vrc/（SDK 非依存の VRC 判定）
│     ├─ UI/                          Dennokoworks.DenAni.Editor.UI.asmdef
│     │  ├─ Window/（シェル・タイムライン・カーブ）  Panels/  Scene/（ツール・オーバーレイ・ショートカット）  Extensibility/
│     ├─ Features/                    Dennokoworks.DenAni.Editor.Features.asmdef（P2 以降、1 アセンブリ）
│     │  ├─ Layers/  OnionSkin/  Reduction/  FootIk/  PlayPreview/  Colliders/  Fbik/
│     └─ VRC/                         Dennokoworks.DenAni.Editor.VRC.asmdef
├─ Shaders/                           DenAniOnionSkin.shader (P2)
├─ BuildCheck~/                       Unity 外でのコンパイル確認スクリプト（Unity は ~ 付きフォルダを無視する）
└─ Tests/Editor/                      Dennokoworks.DenAni.Tests.Editor.asmdef
```

> 純ロジック層（`Scripts/Model`、`Humanoid`、`IK`）は `Editor/` フォルダの外に置く。特殊フォルダ名 `Editor` の扱いと混同しないためである。プラットフォームの制限は asmdef 側で行う。

### 3.4 名前空間

`Dennokoworks.DenAni.{Model|Humanoid|IK}.*`、`Dennokoworks.DenAni.Editor.{Core|UI|Features.<名前>|Vrc}.*`

---

## 4. 状態モデル

### 4.1 状態の分離

`EditSession` は、責務の異なる 4 つの状態を束ねるだけの**合成ルート**とする。それぞれの状態を変更できる主体を、型のレベルで限定する。

| 状態 | 型 | 変更できる主体 | 永続化 |
|---|---|---|---|
| ドキュメント | `ClipDocument` | **コマンドだけ**（`IDocumentMutationContext` 経由） | 保存（.anim）、ジャーナル、ドメインリロード |
| ビューと操作 | `ViewportState`（選択、時刻、再生、表示フィルタ、`ChannelOverrideBuffer`） | UI、ツール、オペレーション（コマンドの外） | ドメインリロードのみ（`ChannelOverrideBuffer.Pending` はジャーナルにも書く） |
| アバター | `AvatarContext`（GlobalObjectId、初期値スナップショット、スケール、RigDescriptor、変換器） | セッションの開始と再開のときだけ | ドメインリロード（ネイティブ部分は再構築） |
| 履歴 | `History` | `CommandBus` だけ | ドメインリロードのみ |

```mermaid
classDiagram
    class EditSession {
      +ClipDocument Document  (読み取り専用で公開)
      +ViewportState Viewport
      +AvatarContext Avatar
      +History History
    }
    class CommandBus {
      +Execute(IDocumentCommand)
      +Undo() / Redo()
      +event DocumentChanged(ChangeSet)
    }
    class ClipDocument {
      +string TargetGuid
      +string OriginGuid
      +float FrameRate
      +int LengthFrames
      +ClipSettingsBlob Settings
      +List~AnimationEventData~ Events
      +List~Track~ Tracks
      +List~TrackGroup~ Groups
      +List~RangeMarker~ Markers
      +List~IDocumentExtension~ Extensions  [SerializeReference]
    }
    class Track {
      +TrackId Id
      +ChannelId Channel
      +Curve Curve
      +bool Locked
      +bool Passthrough
    }
    class Curve {
      +List~Key~ Keys
      +WrapMode Pre/Post
    }
    class Key {
      +float Time
      +float Value
      +float InTangent / OutTangent
      +float InWeight / OutWeight
      +TangentMode Left / Right
      +KeyEase Ease   (Phase 1 は常に None)
    }
    class ViewportState {
      +SelectionState Selection
      +TimeState Time
      +ChannelOverrideBuffer Overrides
      +ViewFilter Filter
    }
    EditSession --> ClipDocument
    EditSession --> ViewportState
    EditSession --> AvatarContext
    EditSession --> History
    CommandBus --> ClipDocument
    CommandBus --> History
    ClipDocument --> Track
    Track --> Curve
    Curve --> Key
```

### 4.2 ChannelId（チャンネルの統一アドレス）

ドキュメント、コンパイル結果、上書きバッファ、上書きジョブ、IK の出力が、**同じアドレス体系**を使う。

```csharp
public readonly struct ChannelId : IEquatable<ChannelId>
{
    public readonly ChannelKind Kind;   // Muscle, Root, IkGoal, Binding
    public readonly int Index;          // Muscle: HumanTrait のインデックス / Root: 0-6 (T.xyz, Q.xyzw) / IkGoal: goal*7+component
    public readonly BindingKey Binding; // Kind == Binding のときだけ (path, typeName, propertyName)
}
```

- `Track` は 1 本のカーブ、つまり 1 つの `ChannelId` に対応する（`AnimationClip` の構造と 1 対 1）。RootT、Euler の xyz、クォータニオンの xyzw のように複数のチャンネルをまとめて扱うものは `TrackGroup`（`GroupKind` と、構成するトラックの ID）で表す。UI の表示、連続化の補正、削減の誤差評価は `TrackGroup` 単位で行う。
- `BindingKey` の型名は `AssemblyQualifiedName` の文字列で持ち、必要になったときに解決する。
- トラックの種類（表示や編集の規則）は `ChannelId` と `TrackGroup` から決まる。

| 種類 | ChannelId | 備考 |
|---|---|---|
| Muscle | `Muscle(i)` | 値の範囲は -1〜1。クリップ名は `MuscleMap` で対応付ける |
| Root | `Root(0..6)` | `TrackGroup`: RootT、RootQ |
| IK ゴール | `IkGoal(..)` | P2 で生成。Phase 1 では読み込んで保持する |
| Transform | `Binding(path, Transform, m_LocalPosition.x …)` | `TrackGroup`: Position / Euler（`localEulerAnglesRaw`）/ Quaternion / Scale |
| BlendShape | `Binding(path, SkinnedMeshRenderer, blendShape.<名前>)` | 値の範囲は 0〜100 |
| 有効状態 | `Binding(path, GameObject, m_IsActive)` | Constant 補間を強制する |
| その他の float | `Binding(...)` | 編集できる |
| 保持（Passthrough） | `Binding(...)`。ObjectReference カーブは `Passthrough` の別リストに置く | 読み取り専用で、そのまま書き戻す |

### 4.3 ドキュメント拡張とマーカー

- **`IDocumentExtension`**: 後続フェーズに固有のドキュメントデータ（P2 のレイヤー、P3 の MMD 仮想リグ、カメラ）は、各機能のアセンブリで定義し、`ClipDocument.Extensions` に `[SerializeReference]` で格納する。Model は具体型を知らない。

```csharp
public interface IDocumentExtension
{
    string TypeId { get; }      // [DenAniTypeId("layers")] と同じ値。CLR の型名に依存しない
    int SchemaVersion { get; }
    string ToJson();            // ジャーナル用 DTO を返す（§12.2）
    IDocumentExtension CloneDeep();
}
```

- 拡張データの変更もコマンドを通す。`IDocumentMutationContext.GetExtension<T>()` で取得し、拡張が用意する差分コマンドで変更する。
- **`RangeMarker`**（Model の汎用の概念）: `{ Id, StartTime, EndTime, Tag, TrackIds? }`。区間ピン留めベイク（IK）は `Tag = "denani.protected"` のマーカーを登録し、キーフレーム削減（Features）はそのタグを読む。IK と Features が互いを参照せずに、この情報を受け渡せる。マーカーはセッション内だけのデータで、`.anim` には書かない（ジャーナルには含める）。
- **`KeyEase`**（値型。Phase 1 で予約する）: `{ EaseKind Kind; float X1, Y1, X2, Y2; }`。Phase 1 では常に `None` とし、評価器とコンパイラは `None` 以外を Phase 3 で実装する。予約は、Phase 3 で `Key` のシリアライズ形式を壊さないためである。

### 4.4 シリアライズとドメインリロード

- `EditSession` は `DenAniWindow` が持つ `SessionHost : ScriptableObject`（`HideFlags.DontSave`）の `[SerializeField]` に置く。多態的なコマンドと拡張は `[SerializeReference]` で保持する。
- ネイティブ資源（`ManagedPlayableGraph`、プレビュー用クリップ、変換器、プロキシ骨格）は `[NonSerialized]` とし、`SessionLifecycleController.Resume` で再構築する。
- **リファクタリングの規則**: `[SerializeReference]` で保持される型（コマンド、拡張、ステージの状態）の名前、名前空間、アセンブリを変えるときは、必ず `[UnityEngine.Scripting.APIUpdating.MovedFrom]` を付ける。これはコードレビューのチェック項目にし、該当する型の一覧はアーキテクチャテストで列挙する（§18.2）。

---

## 5. セッションのライフサイクル

### 5.1 状態遷移

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Preparing: アバターとクリップを指定
    Preparing --> ChooseTarget: 既存クリップ（バックアップ完了）
    Preparing --> Building: 新規クリップ
    ChooseTarget --> Building: 直接編集 / 派生を作成
    ChooseTarget --> Idle: キャンセル
    Building --> Active: Resume(Start)
    Active --> Suspended: Suspend(reason)
    Suspended --> Active: Resume(reason)（中断の理由がすべて解消したとき）
    Active --> Closing: Close(reason)
    Suspended --> Closing: Close(reason)
    Closing --> Idle
```

### 5.2 SessionLifecycleController

中断、再開、終了の処理は **1 つのコントローラに集約**する。Unity の各イベントのハンドラは、理由を渡して呼ぶだけにする。

```csharp
public enum SuspendReason { AssemblyReload, PlayMode, PlayPreview, SceneSave, PrefabOperation, ExternalAnimationMode }
public enum CloseReason   { User, SwitchTarget, AvatarLost, EditorQuit }

public sealed class SessionLifecycleController
{
    public void Suspend(SuspendReason reason);   // 理由を集合に積む（入れ子を許す）
    public void Resume(SuspendReason reason);    // 集合から外し、空になったら再開する
    public void Close(CloseReason reason);
}
```

各理由での処理は、**ポリシー表**として宣言的に定義する。

| 理由 | 自動保存の確定 | ジャーナル | AnimationMode | Graph / プレビュー用クリップ | 変換器・プロキシ | 再開のきっかけ |
|---|---|---|---|---|---|---|
| AssemblyReload | する | 書く | 止める | 破棄 | 破棄 | `afterAssemblyReload`（`SessionState` のフラグ） |
| PlayMode | する | 書く | 止める | 破棄 | 破棄 | `EnteredEditMode` |
| PlayPreview（P2） | する | 書く | 止める | 破棄 | 破棄 | `EnteredEditMode` |
| SceneSave | しない | しない | 止める | 保持 | 保持 | `sceneSaved`（直後） |
| PrefabOperation | しない | しない | 止める | 保持 | 保持 | 操作の完了 |
| ExternalAnimationMode | する | 書く | 止める（自分のドライバだけ） | 保持 | 保持 | ユーザーの再開操作 |

| 終了の理由 | 保存の確認 | ジャーナル | 資源 |
|---|---|---|---|
| User / SwitchTarget | 未保存なら確認する | 削除 | すべて破棄 |
| AvatarLost | しない | **残す** | すべて破棄 |
| EditorQuit | できないので確定だけ行う | **残す** | すべて破棄 |

- イベントとの対応: `beforeAssemblyReload` → `Suspend(AssemblyReload)`、`playModeStateChanged(ExitingEditMode)` → `Suspend(PlayMode)`、`sceneSaving` / `sceneSaved` → `Suspend` / `Resume(SceneSave)`、`hierarchyChanged` でアバターを失ったら → `Close(AvatarLost)`、`quitting` → `Close(EditorQuit)`。`[InitializeOnEnterPlayMode]` で静的キャッシュを初期化する（ドメインリロードを省略する設定への対策）。
- 「リロードの前に必ず AnimationMode を止める」を不変条件とする（PoC-2）。異常を検出したら、`AvatarContext` の初期値スナップショットから復元する救済コマンドを用意する。

### 5.3 開始シーケンス

```mermaid
sequenceDiagram
    participant U as ユーザー
    participant W as UI シェル
    participant S as SessionService
    participant B as BackupService
    participant R as ClipReader
    participant L as SessionLifecycleController
    U->>W: アバターとクリップを指定
    W->>S: Validate(avatar, clip)（IValidator: Start）
    S-->>W: 検査結果
    W->>B: BackupOnStart(clip)
    W->>U: 編集対象の選択ダイアログ（直接 / 派生）
    U->>W: 選択
    alt 派生
        W->>S: AssetDatabase.CopyAsset → 新しい GUID
    end
    W->>S: CaptureInitialValues(avatar)  ※AnimationMode の前
    S->>R: Read(targetClip) → ClipDocument
    S->>L: Resume(Start)
    L->>L: 変換器構築 → Compile(Preview) → プレビュー用クリップ → Graph → AnimationMode 開始 → frame 0 をサンプリング
```

---

## 6. コンパイルとプレビューのパイプライン

### 6.1 DocumentCompiler（単一のコンパイル経路）

`ClipDocument` から、「保存できる形のエルミートカーブだけの集合」である `CompiledClip` を作る経路は、**`DocumentCompiler` の 1 本だけ**とする。プレビュー用クリップ、上書き保存、VRC 向け書き出しの 3 つは、必ずこの出力を使う。

```mermaid
flowchart LR
    Doc[ClipDocument<br/>+ Extensions] --> C
    subgraph C[DocumentCompiler]
      direction LR
      S0[Source<br/>基本トラック] --> S1[VirtualRig<br/>P3 MMD リグ] --> S2[LayerFlatten<br/>P2 レイヤー] --> S3[Derived<br/>P2 EaseBake・FootIk] --> S4[Finalize<br/>連続化・Constant 強制]
    end
    C --> CC[CompiledClip]
    CC -->|Preview| PCB[PreviewClipBuilder]
    CC -->|Save| CW[ClipWriter]
    CC -->|Export| EX[ExportService → IExportProfile]
    PCB & CW & EX --> Apply[CompiledClipApplier<br/>CompiledCurve → AnimationCurve の唯一の変換]
```

```csharp
public enum BakePhase { Source = 0, VirtualRig = 100, LayerFlatten = 200, Derived = 300, Finalize = 400 }
public enum CompileMode { Preview, Save, Export }

public interface IBakeStage
{
    BakePhase Phase { get; }
    int OrderInPhase { get; }                    // 同じフェーズの中でだけ使う
    bool RunsIn(CompileMode mode);               // 例: FootIk は Save/Export のみ
    void MapDirty(CompileState s, ISet<ChannelId> dirtyIn, ISet<ChannelId> dirtyOut); // 差分コンパイル用
    void Execute(CompileState s, IReadOnlyCollection<ChannelId> dirty);
}
```

- **順序**: フェーズ（列挙型）で大きな順序を固定し、`OrderInPhase` は同じフェーズの中でだけ使う。フェーズの意味は次のとおり。新しいステージはいずれかのフェーズに属さなければならない。
  - `Source`: ドキュメントのトラックを作業用の集合へ写す
  - `VirtualRig`: 仮想トラックを標準のチャンネルへ焼き込む
  - `LayerFlatten`: レイヤーを 1 本にする
  - `Derived`: 確定したチャンネルから派生チャンネル（IK ゴール）を作る。また、`EaseBakeStage`（`OrderInPhase = -100`）が区間のイーズを追加キーに焼く（§6.5）
  - `Finalize`: 出力の正規化
- **差分コンパイル**: `DocumentChanged` の `ChangeSet` を入力にし、各ステージの `MapDirty` で、影響する出力チャンネルを伝播させる。チャンネルごとに結果をキャッシュし、変わったものだけを作り直す。ドラッグ中のプレビュー更新は上書きバッファ（§6.3）で行うので、コンパイルはコマンドの確定のときだけ走る。
- **WYSIWYG の例外を 1 つだけ認める**: `Derived` の FootIk は `RunsIn(Preview) == false` とする。Edit Mode のプレビューグラフでは `applyFootIK = false` とし、プレビューは常に FK の姿勢を表示する（Foot IK は実行時の State 設定に依存する補助データのため）。それ以外のステージはすべてのモードで同じ結果を出す。これはテストで保証する（§18.2）。
- Phase 1 で実装するのは `Source` と `Finalize` だけである。それでも経路自体は Phase 1 から通しておく。v0.5 で `EaseBakeStage` を標準ステージに足した（`LayerFlatten` の後、`FootIkStage`（Derived、0）の前。全モードで実行）。

### 6.2 ManagedPlayableGraph

`PlayableGraph` の生成、破棄、評価は、**共通のラッパー**を通す。使う箇所は、プレビュー、FootIk、PlayPreview、P3 のリターゲット比較である。

```csharp
public sealed class ManagedPlayableGraph : IDisposable
{
    public static ManagedPlayableGraph Create(string name, Animator target, DirectorUpdateMode mode = DirectorUpdateMode.Manual);
    public PlayableGraph Graph { get; }
    public AnimationPlayableOutput Output { get; }
    public void SampleInAnimationMode(float time);   // BeginSampling / SamplePlayableGraph / EndSampling
    public void Evaluate(float deltaTime);           // Play Mode と、プロキシの評価用
    public void Dispose();                           // 冪等。IsValid を確かめてから破棄する
    internal static void DisposeAll(string ownerTag); // Suspend / Close のときに一括で破棄する
}
```

- 生成したグラフは静的レジストリに `ownerTag` 付きで登録し、`SessionLifecycleController` が一括で破棄する。開発ビルドではドメインリロードの前に未破棄のグラフを検出して警告する（リークの検出）。
- 置き場所は `Editor.Core/Playables`。Features はこれを使う。

### 6.3 上書きバッファと上書きジョブ

- **`ChannelOverrideBuffer`**（`ViewportState` の一部）: `ChannelId → float` の上書き値を 2 層で持つ。
  - `Pending`: 仮ポーズ。キー登録か破棄まで残る（P1-POSE-02、P1-POSE-03）
  - `Interaction`: ドラッグ中の一時的な値。ドラッグを終えたら消える
  - 評価順は `コンパイル結果 < Pending < Interaction`。
- **ツールは `IChannelOverrideSink` に書くだけ**とする。FK、マッスルスライダー、BlendShape、IK、FBIK、P3 の MMD リグやニューラル IK のいずれも、ジョブやグラフを知らない。
- **`OverrideJob`**（`IAnimationJob`、Burst 無し）は、ツールの種類を知らない汎用の適用器である。
  - 入力: `NativeArray<float> muscleValues` と `NativeArray<byte> muscleMask`、Root の上書き（有無、位置、回転）、`NativeArray<PropertyStreamHandle>` と値、`NativeArray<TransformStreamHandle>` と TRS
  - `OverrideJobBinder` が `ChannelId` からストリームハンドルへの対応表を管理し、上書き対象のチャンネル集合が変わったときだけハンドルを作り直す。値の変更では、`NativeArray` に書き込むだけにする。

### 6.4 プレビュー全体の構成

```mermaid
flowchart LR
    CC[CompiledClip Preview] -->|差分| PCB[PreviewClipBuilder] --> PClip[(プレビュー用クリップ)]
    PClip --> CP[AnimationClipPlayable<br/>applyFootIK=false]
    CP --> OJ[AnimationScriptPlayable<br/>OverrideJob]
    Buf[ChannelOverrideBuffer] -->|OverrideJobBinder| OJ
    OJ --> Out[ManagedPlayableGraph.Output]
    Out -->|SampleInAnimationMode| Avatar[アバター]
```

- `PreviewDriver` は DenAni 専用の `AnimationModeDriver` で `AnimationMode` を開始する。ほかのドライバが `AnimationMode` に入ったことを検出したら、`Suspend(ExternalAnimationMode)` を呼ぶ（NFR-REL-03）。
- サンプリングのきっかけは、再生ヘッドの移動、`DocumentChanged`、上書きバッファの変更である。Scene の再描画は 1 フレームに 1 回までにまとめる。
- 再生は `EditorApplication.update` で実時間を進める。遅れたらフレームを飛ばす（P1-PRV-03）。
- プレビューの OFF（P1-PRV-06）は、出力のウェイトを 0 にした状態でサンプリングして初期値を表示する。

### 6.5 イーズ（緩急）の評価と焼き込み（v0.5、IM3）

キーの右の区間ごとの時間の進み方（緩急）は、編集モデルでは `Key.Ease`（`KeyEase`）として保ち、保存する `.anim` にはコンパイルのときにサンプリングして追加キーに焼く。

- **データ**: `EaseKind` は `None` / `CubicBezier` / `Hold`。名前付きのプリセット（`EasePresets`: Linear、Sine / Quad / Cubic / Back / Bounce（近似）の In・Out・InOut、Hold）は 4 点ベジェの値の表で、`EaseKind` に Preset は足さない。`KeyEase.Sanitized()`（x を 0..1、y を ±3）、`Reversed()`（区間の反転）を持つ。
- **評価**: `CurveEvaluator.EvaluateSegment` が、左キーに Ease があれば区間の正規化時刻 t を `EaseMath.Remap(ease, t)` に置き換えてからエルミート（重み付きなら `WeightedBezier`）で評価する。X のベジェは `CurveEvaluator.SolveBezierParameter`（重み付き接線と共通の解法）で解く。左 out か右 in が無限大の区間は Constant で、ease は無視する。**値の評価は必ず `CurveEvaluator` / `Curve.Evaluate` / `CompiledCurve.Evaluate` を通す**（独自にエルミートを計算すると ease を無視する）。
- **`EaseBakeStage`**（`StandardStages.cs`、`IBakeStage`）: `BakePhase.Derived`、`OrderInPhase = -100`（Foot IK の 0 より前、`Finalize` より前）。全モード（Preview / Save / Export）で実行する。`DocumentCompiler.CreateDefault` が標準で追加し、`EditSession` の拡張ステージの収集からは除外する。プレビューも同じステージを通るので、プレビューと保存結果は一致する。
- **焼き込み**（`EaseBaker`、純粋）: 誤差の許容は 0.5%（`tolerance × max(カーブのキー値の幅, 区間の値の幅, 1e-4)`）。区間を二分し、1/8 刻みの 7 点で誤差が許容に入るまで細かくする（最大 128 分割 = 追加キーは 1 区間 127 個まで）。追加キーは Free の接線で、焼いた区間の両端のキーは接線を Free に固定し、その側の重みを外す（後段の `UpdateAllTangents` で値が変わらないように）。出力のキーの Ease は常に None。Hold は追加キー無しで、左キーの out を +∞ にする。クォータニオンの成分（RootQ など）は、キーの時刻が揃っていれば全成分のサンプルの和集合で焼く（`Finalize` の符号連続化が壊れない）。
- **`FinalizeStage.CheckEase`**（警告 `compile.easeUnsupported`）は、`EaseBakeStage` を含まない構成のために残した。標準の構成では出ない。
- **編集モデルへは戻さない**: 焼いたキーは出力専用。`.anim` を取り込むと焼いたキーは普通のキーとして見える。キー削減（`ReduceOperation`）は編集モデルのキーを `CurveEvaluator`（ease を含む）の値と比べるので、焼いたキーを削ることはない。接線を再計算する処理（`UpdateAllTangents`）は Ease に触れない。
- **カメラなど別アセットへ書き出すとき**は、`EaseBaker.Bake(keys, tolerance)` を直接使える（ease が無ければ null）。
- **階段表示（作業モード）**は `DocumentCompiler` の外で、`PreviewClipBuilder` が `CompiledClip` を階段化する（`CompiledCurve.ToStepped()`。キー 0〜1 個またはすでに階段のカーブは同一インスタンスを返す）。`EaseBakeStage` の出力に対してかけるので、焼いたキーも一括して階段になる。計画にあった「`DocumentCompiler` のステップを別のキャッシュ軸にする」は、`CompileMode` や `IBakeStage` を増やすとステージの契約に影響する一方、実際のコストは書き込み側にあったため採らなかった（ADR-17）。

---

## 7. 編集パイプライン

### 7.1 ツール、オペレーション、コマンド

```mermaid
sequenceDiagram
    participant In as 入力（ギズモ / スライダー / ドープシート）
    participant T as ツール
    participant Buf as ChannelOverrideBuffer
    participant Op as オペレーション（Editor.Core/Operations）
    participant Bus as CommandBus
    participant Doc as ClipDocument
    participant Sub as DocumentChanged の購読者
    In->>T: ドラッグ中
    T->>Buf: Interaction に途中の値（コマンドにしない）
    In->>T: ドラッグ終了
    alt オートキー OFF
        T->>Buf: Interaction → Pending へ移す
    else オートキー ON / キー登録
        T->>Op: CommitOverrides(buffer, scope)
        Op->>Bus: Execute(SetKeysCommand（計算済みの差分）)
        Bus->>Doc: cmd.Apply(ctx)
        Doc-->>Sub: DocumentChanged(ChangeSet)
        Sub->>Sub: Compiler（差分）→ プレビュー / 自動保存タイマー / ジャーナル / UI の無効化
    end
```

- **オペレーション**（`MirrorOperation`、`PastePoseOperation`、`RangePinBakeOperation`、`ReduceOperation` など）は、ドキュメント、ビューの状態、アバターを読んで、**差分を計算したコマンドを作る**。計算はここで行う。
- **コマンド**は計算済みの差分を適用し、元に戻すだけである。アバターや選択の状態を参照しない。そのため履歴の再現性が高く、アバター無しでもテストできる。

```csharp
public interface IDocumentCommand
{
    string LabelKey { get; }
    void Apply(IDocumentMutationContext ctx);
    void Revert(IDocumentMutationContext ctx);
    bool TryMerge(IDocumentCommand next);     // 同じ interactionId の連続操作をまとめる
    long EstimatedBytes { get; }              // 履歴の上限の判定に使う
    ViewHint AfterApply { get; }              // 任意: 「このキーを選ぶ」「このフレームへ移る」などのヒント
    ViewHint AfterRevert { get; }
}

public interface IDocumentMutationContext
{
    IReadOnlyClipDocument Document { get; }
    void SetKeys(TrackId id, IReadOnlyList<Key> keys);
    TrackId AddTrack(ChannelId ch, Curve curve, TrackGroupId? group = null);
    void RemoveTrack(TrackId id);
    void SetLength(int frames);
    void SetMarkers(IReadOnlyList<RangeMarker> markers);
    T GetExtension<T>() where T : class, IDocumentExtension;
    // 変更はすべて ChangeSet に自動で記録される
}
```

- `ViewHint` は、UI が任意に解釈するだけで、正しさには影響しない。これで「Undo したら選択も戻ってほしい」という使い勝手と、コマンドの副作用の限定を両立する。
- 標準のコマンドは `SetKeysCommand`（前後のキー集合）、`AddTrackCommand`、`RemoveTrackCommand`、`SetLengthCommand`、`SetMarkersCommand`、`CompositeCommand` の少数にとどめる。ミラーやベイクなどは、オペレーションがこれらを組み合わせて作る。

### 7.2 自動保存、ジャーナル、スナップショット

| 部品 | 規則 |
|---|---|
| `AutoSaveScheduler` | `DocumentChanged` を受けるたびにタイマーをリセットする（既定 2 秒）。期限が来たとき、`Interaction` が空で、`Pending` が空で、セッションが Active なら `Compile(Save)` → `ClipWriter` を呼ぶ |
| `RecoveryJournal` | Dirty になるか `Pending` が変わってから 5 秒デバウンスして、§12.2 の DTO を書く。一時ファイルに書いてから `File.Replace` で置き換える |
| `SnapshotTimer` | Dirty か、自動保存による上書きが起きている間、10 分ごとに `BackupService.Snapshot(Periodic)` を呼ぶ |

---

## 8. Humanoid 層

### 8.1 MuscleMap

`HumanTrait.MuscleName` とクリップのプロパティ名は、手指で表記が違う（例: `Left Thumb 1 Stretched` ⇔ `LeftHand.Thumb.1 Stretched`、`Left Index Spread` ⇔ `LeftHand.Index.Spread`）。`MuscleMap` は全 Muscle について、「インデックス ⇔ クリップ名 ⇔ 所属ボーン ⇔ UI グループ ⇔ ミラーの相手と符号」を静的な表として持つ。網羅性はテストで保証する。

### 8.2 姿勢ワークスペースと変換器

IK ソルバと、GameObject（プロキシ骨格）の間に抽象層を置く。**ソルバは `Transform` を一切知らない**。

```csharp
public interface IPoseWorkspace
{
    BoneTopology Topology { get; }                 // ボーン数、親インデックス、HumanBodyBones との対応、バインドポーズ
    Vector3 GetLocalPosition(int bone);  void SetLocalPosition(int bone, Vector3 v);
    Quaternion GetLocalRotation(int bone); void SetLocalRotation(int bone, Quaternion q);
    Vector3 GetWorldPosition(int bone);            // 遅延評価のワールドキャッシュ（Dirty フラグ）
    Quaternion GetWorldRotation(int bone);
    void SetWorldRotation(int bone, Quaternion q); // 親から逆算してローカルに書く
    void CopyFrom(IPoseWorkspace other);
}

public interface IHumanoidPoseConverter : IDisposable
{
    void MusclesToWorkspace(in HumanPoseData pose, IPoseWorkspace ws);   // SetHumanPose 相当
    void WorkspaceToMuscles(IPoseWorkspace ws, ref HumanPoseData pose);  // GetHumanPose 相当
}
```

| 実装 | 内容 |
|---|---|
| `ArrayPoseWorkspace` | 純粋な配列（ローカル TRS と、遅延評価のワールドキャッシュ）。**ソルバが操作する唯一のワークスペース** |
| `ProxyPoseConverter` | Transform だけで作ったプロキシ骨格（`HideAndDontSave`、ルートに同じ `Avatar` の `Animator`）と `HumanPoseHandler(avatar, root)` を使う。境界で配列と Transform を相互にコピーする。Phase 1 の既定 |
| `InternalPoseConverter` | `HumanPoseHandler(Avatar, string[] jointPaths)` と、`GetInternalHumanPose` / `SetInternalAvatarPose` などの `NativeArray` 版の API を使い、GameObject を作らない。PoC-5 で精度と速度が十分なら、既定をこちらに切り替える |

- 変換器はセッションごとに 1 つ作り、`SessionLifecycleController` が管理する。切り替えは `AvatarContext` が選ぶ実装を変えるだけで済み、ソルバとオペレーションは変わらない。

### 8.3 HumanoidConverter の規則

| 変換 | 方法 |
|---|---|
| ボーン回転 → Muscle（FK） | ワークスペースで該当ボーンを回す → `WorkspaceToMuscles` → **そのボーンに属する Muscle だけ**を差し替える（ほかはドリフトさせない）。可動域に収まらない成分は捨て、ギズモには補正後の姿勢を描き直す |
| Hips の移動・回転 | `bodyPosition` / `bodyRotation` の差分を `RootT` / `RootQ` に反映する |
| ルート | 変換器のルートはアバタールート。`bodyPosition` は `humanScale` で正規化された値として `RootT` に入れる（PoC-3 で往復を検証する） |
| Twist 分配 | 変換器が内部で処理する。IK は §10.4 の補正ループで誤差を吸収する |

### 8.4 ミラー

- Humanoid: `MuscleMap` に従って左右を入れ替える。中心軸の Left-Right 系の Muscle は符号を反転する。`RootT.x` は符号を反転し、`RootQ` は `(x, -y, -z, w)` にする。
- Generic: `MirrorNameResolver`（設定の正規表現）で左右を対応付け、アバタールートの YZ 平面で鏡映する。左右の座標系の違いはバインドポーズの補正回転で吸収する。
- ミラーは `MirrorOperation` が差分を計算し、`SetKeysCommand` として実行する。対合性（2 回反転すると元に戻る）はテストで保証する。

---

## 9. Clip I/O と書き出し

### 9.1 読み込み（ClipReader）

1. `AnimationUtility.GetCurveBindings` / `GetObjectReferenceCurveBindings` で一覧を得る。
2. `BindingClassifier` で `ChannelId` と `TrackGroup` に分類する。Humanoid ボーンのパスを持つ Transform カーブは警告の対象（P1-POSE-15）、アバターに無いパスは Missing、未知のものは Passthrough にする。
3. カーブと接線モードを `Curve` に変換する。クリップの設定、イベント、`frameRate` を写す。

### 9.2 保存（ClipWriter）

1. `DocumentCompiler.Compile(Save)` → `CompiledClip`。
2. 前回保存した `CompiledClip` との差分（変更、追加、削除）を求める。
3. `CompiledClipApplier` で、`AnimationUtility.SetEditorCurves` を使ってまとめて書き込む。削除は `null` を設定する。Passthrough には触れない。
4. 設定とイベントを書き戻し、`SetDirty` → `AssetDatabase.SaveAssetIfDirty` を呼ぶ。
5. 失敗したら自動保存を止めて通知する（P1-BAK-12）。書き込みの前に、開始時バックアップがあることを確かめる（NFR-SAFE-03）。

### 9.3 書き出しプロファイル

```csharp
public interface IExportProfile
{
    string Id { get; }                                       // "vrc.action", "vrc.fx", "vrc.gesture", "vrc.split"
    IEnumerable<ExportTarget> Plan(CompiledClip clip);        // 出力ファイルと、含めるチャンネル
    IEnumerable<ValidationIssue> Validate(CompiledClip clip); // 実際に書き出す内容を検査する
}
```

- 入力は `ClipDocument` ではなく **`CompiledClip`（Export モード）** とする。検査の対象と、書き出される内容が必ず一致する。
- 書き込みは `ClipWriter` と同じ `CompiledClipApplier` を使う。
- **WD リセット用クリップ**（P1-VRC-05）: `AvatarContext` の初期値スナップショットから `CompiledClip` を作り、同じ applier で書き出す。

---

## 10. IK サブシステム

### 10.1 構成

```mermaid
flowchart TB
    RA[RigAnalyzer] -->|RigDescriptor| Solv
    subgraph Solv[IPoseSolver 実装]
      TB[TwoBoneSolver]
      LA[LookAtSolver]
      PF[PelvisFollow]
      XP[XpbdBodySolver P2]
    end
    Tool[IkTool / FbikTool] -->|IkRequest| Baker[IkBaker]
    Baker -->|ArrayPoseWorkspace| Solv
    Baker <-->|IHumanoidPoseConverter| Conv[変換器]
    Baker -->|ChannelValues| Sink[IChannelOverrideSink<br/>または RangePinBakeOperation]
```

- IK アセンブリは `UnityEditor` を参照しない。進捗とキャンセルは `IProgress<float>` と `CancellationToken` で受け取り、プログレスバーの表示は Editor.Core のオペレーション側で行う。

### 10.2 RigAnalyzer と RigDescriptor

- 入力: `Avatar.humanDescription`、`HumanTrait` の可動域、変換器。
- 出力 `RigDescriptor`: チェーンごとのボーン列とセグメント長、任意ボーンの有無、**曲げ軸と自然な曲げ方向**、スケール（`RootScale`、`humanScale`、各ボーンのスケールの比）、（P2）剛性のプリセット、質量の近似、円錐制限。
- `BendAxisDetector`: 全 Muscle を 0 にした姿勢から、`Forearm Stretch` / `Lower Leg Stretch` を ±0.1 変化させる。その結果を `MusclesToWorkspace` で反映し、末端の変位と上位セグメントの軸から曲げ平面の法線を求める。結果は上位ボーンのローカル空間で保存する。ワークスペースの上で完結するので、変換器の実装を差し替えても影響を受けない。
- キャッシュのキーは `Avatar` と `humanDescription` のハッシュとする。

### 10.3 Phase 1 のソルバ

| ソルバ | アルゴリズム |
|---|---|
| `TwoBoneSolver` | 余弦定理による閉形式の解。曲げ平面は、根元からターゲットへの軸まわりに、自然な曲げ方向をスウィベル角 φ だけ回したもの。到達距離は `(L1 + L2) × 0.9999` で止める。最後に末端の回転を適用する |
| `LookAtSolver` | 首と頭（任意で目）に回転を配分する（既定 0.4 / 0.6）。可動域で制限する |
| `PelvisFollow` | Hips の移動に対して、固定した足を `TwoBoneSolver` で元の位置に戻す |

### 10.4 IkBaker（補正ループ）

```
ws ← 現在の評価ポーズ（コンパイル結果＋上書きバッファ）を MusclesToWorkspace
for pass in 0..2:
    solver.Solve(ws, request)
    WorkspaceToMuscles(ws) → 対象チェーンの Muscle だけを差し替えた pose'
    MusclesToWorkspace(pose') → 末端の誤差 e を測る
    if e < 1mm: break
    request のターゲットを e だけ逆に補正する
return pose' のチャンネル値
```

### 10.5 区間ピン留めベイク

- `RangePinBakeAlgorithm`（IK）: 基準フレームのエフェクタ姿勢を記録し、範囲の各フレームで評価 → `IkBaker` → チャンネル値を集める。
- `RangePinBakeOperation`（Editor.Core）: アルゴリズムを実行し、`SetKeysCommand` と `SetMarkersCommand`（`denani.protected` のマーカー）を 1 つの `CompositeCommand` にまとめる。キャンセルしたら何も実行しない。

### 10.6 Phase 2: XpbdBodySolver

**データ配置**（将来の Burst 移行に備える）:
- `XpbdBuffers`（クラス）が、事前に確保した配列を所有する。位置 `Vector3[] x`、前回の位置、逆質量 `float[] w`、拘束の種類ごとの構造体配列（`DistanceConstraint[]`、`EffectorConstraint[]`、`HingeConstraint[]`、`ConeConstraint[]`、`ContactConstraint[]`）、`float[] lambda`。
- 拘束の構造体はすべて **unmanaged（blittable）** にする。`NativeArray` と同じメモリ配置にできるようにするためである。
- **計算カーネルは `static` メソッドで、`Span<T>` / `ReadOnlySpan<T>` だけを受け取る**。

```csharp
static class XpbdKernels
{
    public static void SolveDistance(Span<Vector3> x, ReadOnlySpan<float> w,
                                     ReadOnlySpan<DistanceConstraint> c, Span<float> lambda, float alphaTildeScale);
    // SolveEffector / SolveHinge / SolveCone / SolveContact も同じ形
}
```

- 将来 Burst に移すときは、ジョブ側で `NativeArray` を用意し、`AsSpan()`（または `UnsafeUtility` による再解釈）でカーネルに渡す。アルゴリズム本体はほぼ変えずに済む。ただし Burst での `Span` の扱いは、移行のときに使う Burst のバージョンで確かめる。
- Unity 2022.3 は C# 9 / .NET Standard 2.1 なので、`Span<T>` が使える。

**拘束**（各拘束 C に対し、コンプライアンス α、ラグランジュ乗数 λ）:

| 拘束 | 式 | α |
|---|---|---|
| ボーン長 | `C = \|x_i − x_j\| − L_ij` | 0 |
| エフェクタ | `C = \|x_e − p_target\|` | エフェクタの強さから決める |
| 姿勢保持（剛性） | `C = \|x_i − x_i⁰\|` | 位置剛性から決める |
| 曲げ方向 | `n_bend · (x_mid − proj) ≥ 0` | 0 |
| 円錐制限 | 親子セグメントのなす角 ≤ θmax | 小 |
| 接触（P2-COL） | `n · (x − p) − r ≥ 0` | 内側 0 / 外側は減衰 |

**更新式**（ガウス・ザイデル型。静的な解なので Δt = 1）:

```
Δλ = (−C − α̃ λ) / (Σ w_k |∇_k C|² + α̃) ;  x_k += w_k ∇_k C Δλ ;  λ += Δλ
```

- 既定 20 反復で、毎回 λ を 0 に戻す。ドラッグ中は反復回数を減らし、確定時に既定の回数で解き直す。
- ルート先行（超過ベクトル × 係数で、先に Hips を移動）、回転の再構成（スイングで方向を合わせ、元のツイストを保つ。Hips と Chest は 2 方向から座標系を作る）、アクティブな手足の Two-Bone スナップを行い、最後に §10.4 の補正ループを通す。
- 反復中は GC アロケーションを起こさない。

### 10.7 接触（P2）

- IK 側には `IContactProvider`（粒子の位置と半径 → 接触の法線、点、深さ）の契約だけを置く。`FloorPlane` と `BodyCapsules`（2 重構造）は純ロジックとして IK に置く。
- シーンの Collider への問い合わせ（`Physics.SyncTransforms` → `ComputePenetration` / `ClosestPoint`）は、`Editor.Features.Colliders` の `SceneColliderContactProvider` に置く（PoC-10）。

---

## 11. UI アーキテクチャ

### 11.1 シェルと拡張

UI アセンブリは**シェル**（ウィンドウの骨格、タイムライン、Phase 1 の標準パネル）と、**UI の拡張契約**を提供する。

```csharp
public interface IPanelProvider        { string Id { get; } PanelPlacement Placement { get; } int Order { get; }
                                         bool IsAvailable(EditSession s); VisualElement Create(PanelContext ctx); }
public interface IToolbarItemProvider  { string Id { get; } ToolbarSection Section { get; } int Order { get; }
                                         VisualElement Create(PanelContext ctx); }
public interface ISceneTool            { string Id { get; } int Order { get; } void OnActivate(ToolContext ctx);
                                         void OnSceneGUI(ToolContext ctx); void OnDeactivate(); }
public interface ISceneOverlay         { string Id { get; } bool Enabled { get; } void Draw(SceneOverlayContext ctx); }
public interface ITrackPresenter       { bool CanPresent(ChannelId ch, TrackGroup g); TrackRowStyle GetStyle(...); }
```

- 登録は `TypeCache.GetTypesDerivedFrom<T>()` と `[DenAniExtension]` 属性で行う。Phase 1 の標準パネル（ポーズ、IK、プロパティ / BlendShape、VRC、履歴、バックアップ）も同じ契約で実装し、特別扱いしない。
- `PanelContext` / `ToolContext` は、`EditSession` の読み取り用ビュー、`CommandBus`、`IChannelOverrideSink`、`OperationRunner`、ローカライズを渡す。パネルとツールはドキュメントを直接変更できない。

**パネルのグループ（v0.4、UI_UX_PLAN.md §4.7、§8）**

右パネルは工程順のグループに分ける。既存の実装を壊さないよう、`IPanelProvider` は変えずに、任意で実装するインターフェースを足した。

```csharp
public enum PanelCategory { Create = 0, Refine = 1, Output = 2, Utility = 3 }
public interface IPanelCategory { PanelCategory Category { get; } }   // 実装しなければ Refine
public interface IEmbeddedPanel { string HostPanelId { get; } }       // ほかのパネルのタブの中に並べる
```

| `PanelCategory` | 表示名（ja / en） | 標準のパネル |
|---|---|---|
| `Create` | 作る / Create | ポーズ、IK、表情（BlendShape） |
| `Refine` | 整える / Adjust | キー削減、レイヤー、オニオンスキン、Foot IK、全身 IK（`IPanelCategory` の無いパネルもここ） |
| `Output` | 出力 / Output | 検査（検証。VRC チェックは `IEmbeddedPanel` で同じタブに入る）、書き出し、再生確認 |
| `Utility` | — | 履歴、バックアップ。タブには出さず、ツールバーの ⋮ から開く |

- グループとタブへの振り分けは `PanelTabs`（UI、純粋な規則）が行う。埋め込み先のパネルが同じグループで使えないときは、埋め込みのパネルが自分のタブを持つ。
- グループの表示名は `ui.group.<PanelCategory>`。`Refine` グループの英語名は、作業モードの Refine と区別するため Adjust にした。`Output` は v0.3 の計画では「仕上げ」だったが、作業モードの「仕上げ」と重なるため R3 で「出力」に改めた。
- タブのツールチップは `<TitleKey>.tooltip`（無ければ題名）。

### 11.2 ウィンドウの構成

v0.4（R2b、R3）の構成。セッションが無いときは開始画面（`TargetSelectView`）を出す。

```
┌ Toolbar ───────────────────────────────────────────────────────────────────────┐
│ [クリップ名] ●保存の状態 │ [ブロッキング | 仕上げ] [オートキー] │ ↶ ↷ │ （右寄せ）[拡張の項目] [保存][▼][⋮] │
├──────────────┬───────────────────────────────────────┬──────────────────────┤
│ TrackTree     │ Ruler / 再生ヘッド / 範囲 / マーカー          │ [作る | 整える | 出力]      │
│ （まとめ行、    ├───────────────────────────────────────┤  ↑ グループ（PanelCategory） │
│  グループ、     │ Dopesheet（まとめ行の ◆ でポーズの列を移動）  │ [ポーズ][IK][表情] ← タブ    │
│  トラック）     ├───────────────────────────────────────┤ ┌ ポーズタブ ──────────┐ │
│               │ CurveView（▸ / ▾ で開閉。既定は作業モード）  │ │ 全身図（幅に合わせて縮小）│ │
│               │                                       │ │ 選んだボーンのスライダー │ │
│               │                                       │ │ よく使う操作 / 指 / 詳細 │ │
├──────────────┴───────────────────────────────────────┴──────────────────────┤
│ Transport（アイコン + ツールチップ。キー登録 ▼）  │ StatusBar（状態に応じた次の操作のヒント）       │
└────────────────────────────────────────────────────────────────────────────────┘
⋮ メニュー: 履歴、バックアップ（Utility のパネル）、言語、閉じる
```

- 作業モード（§11.4）はツールバーのセグメントと `Tab` で切り替える。ブロッキングではトラックを畳み、カーブビューを閉じる。仕上げでは開く（`WorkModeViewRules`。手で開閉したら、次の切り替えまではそれを優先する）。
- 右パネルの最小幅は 220px。全身図（右手 68 + 全身 150 + 左手 68 + 余白 ≈ 298px）は、幅が足りなければ正規化座標のまま縮める（`BodyMapLayout.ComputeScale`、下限 0.6 倍。点の直径は 0.75 倍まで）。
- ステータスバーのヒントは `StatusHints`（純粋な規則）が状態から選ぶ（例: 「未登録の変更 3 件: K でキー登録、Esc で破棄」）。タイムラインが空なら空の状態のガイドを出す。
- 開始画面は 2 つの主ボタン（「新しいクリップで始める」「クリップを開く」）と、閉じた「詳細設定」（編集のしかた、保存先）。アバターは Hierarchy の選択から自動で入る。決まりごとは `StartScreenRules`（純粋な関数）。

### 11.3 タイムラインの描画

- `TrackTree`: UI Toolkit の `TreeView` を仮想化して使う。行の表示は `ITrackPresenter` で拡張できる（P3 の仮想リグやカメラのトラック）。
- `Dopesheet` / `CurveView`: `generateVisualContent` で、表示範囲内の行とキーだけを描く。線は `Painter2D`、キーは `MeshGenerationContext` で一括生成する。描画ヘルパ `TimelinePainter` が Compat 層を使う。
- サマリキーのキャッシュは `DocumentChanged` の `ChangeSet` で、影響したグループだけを無効化する。
- `RangeMarker` はルーラーの下の帯に描く（保護区間、P2 の接地状態の帯も同じ仕組み）。

### 11.4 Scene ビュー

- `ISceneTool` の切替は Overlays API で行う。**v0.4: 標準ツールは「ポーズツール」（`PoseTool`、ID `denani.tool.pose`）1 つ**で、選択・FK・IK を兼ねる。旧 `SelectTool` / `FkTool` / `IkTool` は登録を外し、`PoseTool` の内部部品にした（`IkTool.ToolId` は互換のため `PoseTool.ToolId` を指す）。P2 の全身 IK（`FbikTool`）、P3 のカメラは Features から別ツールとして追加され、オーバーレイ「DenAni」の「その他のツール」に並ぶ。
- 選択は `ViewportState.Selection`（DenAni 独自）で管理し、Unity の `Selection` とは同期しない（U-04）。選択が変わったらタイムラインを該当行までスクロールしてハイライトする（P1-TL-07）。

**ポーズツール**（R2a）

- 当たり判定は Unity の `nearestControl` を使わず、MouseDown で先に判定して `Use` する（`PoseToolMath.Pick`。優先順位は IK エフェクタ > 詳細のハンドル > ボーンの点）。点に当たらなければ、ハンドル（リング、矢印）と Unity の選択に渡す。
- ボーンの点をクリックすると選択して回転リングを出し、4px を超えてドラッグするとトラックボール回転（0.5 度/px）。手首・足首の立方体はカメラに平行な平面上の IK ドラッグ。ポール、注視点、腰の輪は `Alt`、「詳細ハンドル」、選択中のときだけ出す。
- 右クリック（リセット、反対側へ反転コピー、部位の選択、キーの削除、コピー / 貼り付け）とダブルクリック（部位の選択）のロジックは `PoseToolActions` にある。
- ボーンの状態の色は `UiColors.ForBone` と `BoneStateQuery` で、ウィンドウの全身図と共通にする（未登録の変更 = 赤 > 選択 = 橙 > キーあり = 黄 > ロック = 灰 > 通常）。
- **`SceneDragState`**（静的）: Scene のドラッグ（FK、IK、全身 IK、HUD の中割り）は `Begin(owner, cancel)` / `End(owner)` で登録する。`Esc` のショートカットは `CancelActive()` で、ドラッグだけを先に取り消す。
- **Copy / Paste の横取り**: `Ctrl+C` / `Ctrl+V` は Shortcut Manager ではなく、Scene ビューの GUI イベント（`ValidateCommand` / `ExecuteCommand` の Copy / Paste）で捕まえる。DenAni のボーンを選んでいるときだけ `Use` し、それ以外は Unity（GameObject のコピーや複製）に任せる。
- セッションが始まると `SceneToolHost` がポーズツールを有効にし、アバターを画面に収める（`AutoActivateOnSessionStart`）。

**タイムライン HUD**（R2a）

- `SceneTimelineHud`（`Overlay`、`ICreateHorizontalToolbar`）を Scene ビューの下端に既定で置く。中身は `SceneHudView`: 先頭 / 前のキー / 1 フレーム戻る / 再生 / 1 フレーム進む / 次のキー / 末尾 / 中間へ、スクラブバー（◆ と再生ヘッド）、フレーム、キー登録（未登録の件数）、作業モードのセグメント。仕上げモードでキーとキーの間にいるときだけ、2 段目に中割りのスライダーを出す。
- 位置の計算（`SceneHudMath`）は純粋な関数。◆ の対象は `KeyNavigation.ResolveTargetTracks`（ブロッキングは全体、仕上げは選んだボーンのトラック）。

**作業モードとステップ評価**（R1）

- `ViewportState.WorkMode`（`Blocking` / `Refine`）はセッション内の表示状態で、ドキュメントは変えない。`IsStepEvaluation` はブロッキングのとき true。新しいセッションの既定は Preferences（`DenAniUserPrefs.DefaultWorkMode`）。
- ステップ評価: ブロッキングでは、キーの間は前のキーの値のまま（階段）にする。プレビュー（`SessionRuntime` がクリップを組み立てるとき）と編集の基準の両方で同じ評価を使い、表示と編集がずれないようにする。
- **パネルやツールが今の値を読むときは `session.CreateSampler()`**（`PanelContext.CreateSampler()`、`ToolContext.CreateSampler()` も同じ）を使う。作業モードに合った `DocumentChannelSampler` が返る。データの操作（区間ピン留めベイクなど）は通常の評価のまま（`CreateSampler(false)`）。
- キー登録の範囲（`KeyScope`）: `K` は作業モードで決める（ブロッキングの Humanoid は全身、仕上げは変更分 → 選択 → 全身）。`Shift+K` は全身。

### 11.5 ショートカットと Undo の捕捉

v0.4 の実装（`DenAniShortcuts`、Editor.UI）:

- **登録の仕方**: `[Shortcut(id, typeof(SceneView), KeyCode…)]` と `[Shortcut(id, typeof(DenAniWindow), KeyCode…)]` の両方の文脈に登録する。ID は `DenAni/Scene/…` と `DenAni/Window/…`（`DenAniShortcuts.SceneIds` / `WindowIds`）。Unity 2022.3 では `IShortcutToolContext` と `ShortcutManager.RegisterContext` が公開されていないため、計画の `DenAniSceneContext` は作らなかった（§21 v0.3）。
- **編集の操作**は共通の入口 `EditActions`（静的）に渡す。どれも `CanRun(session, runtime)`（セッションが Active）でなければ何もしない。

| 操作 | 既定のキー | 文脈 |
|---|---|---|
| キー登録 / 全身のキー登録 | `K` / `Shift+K` | Scene、ウィンドウ |
| 取り消し / 未登録の変更の破棄 | `Esc`（ドラッグの取り消し → Interaction 層の取り消し → Undo できる破棄 の順） | Scene、ウィンドウ |
| 再生 / 停止 | `Space` | Scene、ウィンドウ |
| 前後のフレーム | `,` / `.` | Scene、ウィンドウ |
| 前後のキー | `Alt+,` / `Alt+.` | Scene、ウィンドウ |
| キーの中間フレームへ | `/` | Scene、ウィンドウ |
| ミラー | `M` | Scene、ウィンドウ |
| 作業モードの切り替え | `Tab` | Scene、ウィンドウ |
| 保存 | `Ctrl+S` | **ウィンドウだけ**（Scene のシーン保存を奪わない） |
| Undo / Redo | `Ctrl+Z` / `Ctrl+Y`（`Ctrl+Shift+Z`） | ウィンドウでは常に DenAni の履歴。Scene では DenAni のツールが有効なとき（`SceneToolHost.IsDenAniContextActive`）だけ DenAni の履歴、それ以外は Unity の Undo へ渡す |
| ポーズのコピー / 貼り付け | `Ctrl+C` / `Ctrl+V` | Shortcut Manager ではなく Scene の Copy / Paste コマンド（§11.4）。ボーンを選んでいるときだけ |

- Scene の文脈のショートカットは、セッションが無くても（何もしないまま）キーを消費する。Unity の既定との衝突は Unity 上での確認項目（UI_UX_PLAN.md §10）。

### 11.6 ローカライズ

`L10n.Get(key)` は、現在の言語 → もう一方の言語 → キーそのもの、の順にフォールバックする。表は C# の静的な表（`L10nTable`、§21 v0.3）と、各アセンブリの登録（UI は `UiText`、Features は `FeaturesL10n`、VRC は `VrcL10n`）。言語を変えたら `L10n.Changed` を発行し、再起動せずに切り替える。

v0.4（R3）:

- UI の文字列は `UiText` に集めた（Scene の文字列 `ui.scene.*` も含む。`SceneUiText` は互換のために残した入口）。設定ページの文字列は `L10nTable` に置いた。
- ツールチップのキーは `<元のキー>.tooltip`。書式は「何をするか。補足（ショートカット: X）」。
- **用語集**: `glossary.<用語>`（`L10nTable`。Core の設定ページからも使うため）。関係するツールチップの後ろに `L10n.WithTerms` / `L10n.GetWithTerms` で足す。用語の一覧は `UiText.GlossaryTerms`。
- `L10n.TryGetEntry(key, out ja, out en)`（フォールバックなし）で、ja と en がそろっていることと、書式の `{n}` が一致することをテストで確かめる。

### 11.7 カーブビューとドープシート（v0.5、IM1・IM2・IM3・IM10）

`CurveView` は要素の組み立てと描画だけを持ち、状態・入力・計算を分けた（`UI/Window/`）。

| 型 | 役割 |
|---|---|
| `CurveViewState`（`ViewportState.CurveView`、Model） | 表示の状態。固定したトラック（`Pinned`）、非表示（`Hidden`）、ソロ（`Solo`）、正規化（`Normalize`）。ドメインリロードをまたぐが、ドキュメントには保存しない。`ResolveCandidates` / `ResolveVisible`（上限 `MaxVisibleTracks` = 32） |
| `CurveViewModel` | 表示するトラック（`Tracks`: 色、値の対応 `Map`）、縦軸（`Axis`、`FitMode`）、選んだキーの接線ハンドル（`Handles`）、ドラッグ中のプレビュー（`Drag`、`Marquee`）。`Update(document, viewport, plotSize)` を描画とポインター押下のたびに呼ぶ。縦軸のフィットは入力（`Revision`、左端、ppf、幅、fps、表示トラック、正規化）が同じなら前回の範囲を再利用する（`FitToCurvesCached`）。標本の刻みは `EffectiveSampleStepPixels(n)`（8 本まで 2px、以降は本数に応じて最大 8px） |
| `CurveInputHandler` | ポインター、ホイール、キー、メニュー（`BuildMenu()`、`BuildTangentMenu()`）。編集は `KeyEditCommands` / `KeyOperations` を `PanelContext` 経由で呼ぶ |
| `CurveViewMath`（純粋） | `CurveAxis`（値 ⇄ y）、`TrackValueMap`（正規化）、`HandleOffset` / `SlopeFromHandle` / `WeightFromHandle`、`IsOvershoot`、`NearestPoint` |
| `KeyEditCommands` | ドープシートとカーブビューが共有するキー編集（コピー、貼り付け、複製、整列、反転、繰り返し、伸縮、削除、`MoveSelectedWithValue`、接線モード、`SetEaseSelected`、`SetKeyValue`）。操作後に選択を選び直す |
| `KeyEditShortcuts.Attach` | `Ctrl+C` / `Ctrl+V` / `Ctrl+D` を、フォーカスのある `TimelineView` / `CurveView` だけに付ける（KeyDown と Unity の Copy / Paste / Duplicate コマンドの両方。二重実行を防ぐ）。Scene のポーズのコピー（§11.4）とは文脈で分かれる |
| `DopeSheetMath`（純粋） | 矩形選択（`KeysInRect`、`Combine`）。キーの時刻順なので範囲を過ぎたら打ち切る |
| `EasePanel` / `EasePanelMath` | カーブビューに常駐する 4 点ベジェのパネル（§6.5）。選んだキーの右の区間のイーズを 2 つの丸のドラッグで編集し（同じ `interactionId` で Undo 1 件）、プリセットのボタンと畳むボタンを持つ |

**拡張の入口**（`CurveView`）:

- `OverlayHost`: プロットの全面に重なる要素。既定はポインターを受けない。パネルは `pickingMode = Position`、`position: absolute` で置く（`EasePanel` が使う）。
- `PointerDownHook`: 左ボタンを押したとき、既定の処理より先に呼ばれる。true で既定の処理を止める。
- `Drawing`: `Painter2D` と `CurveViewModel` を渡して描画を足す（再生ヘッドの後に呼ばれる）。座標は `Axis`、`Scale`、`Fps`、`Tracks[i].Map` から。

接線の編集は `KeyOperations.SetTangents`（同じ `interactionId` の連続実行は Undo 1 件）。`Reverse` / `Repeat` / `MoveWithValue` / `SetEase` も `KeyOperations`（Core）にあり、UI は薄い。ルーラーは入力（左端、ppf、幅、`Revision`、選択トラック）が同じなら目盛りを作り直さず（`RulerElement.UpdateLabels`）、キー帯は見えているキーだけを調べる。**ルーラーやフィットのキャッシュに新しい入力（レイヤーのカーブなど `Revision` に出ないもの）を足すときは、鍵にも足すこと。**

優先度は UI_UX_PLAN.md §5。カーブビューは「詳細」だが、作業モードが仕上げのときは既定で開く（`WorkModeViewRules`）。

### 11.8 軌跡（`Features/Trail/`、IM4）

- `TrailController`（セッションごと。`Tick()`）が、対象（`TrailTarget`: Humanoid は `TrailBone`、Generic はパス）ごとに `TrailLine`（クリップ全長の位置の配列とフレームごとの世代）を持つ。`TrailCache` は `Validate(revision)` と `DocumentChanged` / `DocumentReplaced` で世代を進めるだけで値を捨てない（古い値を描き続け、作り直した順に差し替える）。
- 作り直しは `TrailUpdater`（時間の予算つき。`OnionSkinUpdater` と同じ形。既定 3 ms）が、現在フレームに近い順に行う。Humanoid は `HumanoidPoseSampling.SampleInto` と 1 つの `ArrayPoseWorkspace` でアバターに触れずに計算し、Generic は `PreviewDriver.Sample`（再生中とプレビュー OFF のときは待つ）。現在フレームの点だけは、Pending / Interaction の仮ポーズを重ねて `ChannelOverrideBuffer.Changed` のたびに作り直す。
- 純粋な計算は `TrailPlanning`（範囲、フレームの順序、速さ、色、最近傍の選択）。UI は `TrailState`（ON/OFF は SessionState、`duringSceneGui` で入力）、`TrailOverlay`（`ISceneOverlay`、Order 70）、`TrailToolbarItem`、`TrailPanelSection`（オニオンスキンのパネルの末尾）、`TrailTool`。キーの点のドラッグは `IkDragOperation` に委ねる。

### 11.9 ポーズライブラリと磨く（IM5・IM6・IM8）

**ポーズライブラリ**（`Core/Operations/PoseLibraryOperations.cs`、`Features/PoseLibrary/`）:

- 形式は `.denpose`（JSON、`JsonUtility`。`DenPoseFile`: `version`、`name`、`tags`、`favorite`、`humanoid`、`parts`、`entries`（`c` = `ChannelId.ToStableString()`、`v` = 値）、`thumbnailPng`（Base64））。保存先・名前の形式・サムネイルの大きさは `DenAniProjectSettings`（`PoseLibraryFolder`、`PoseNamePattern`、`PoseThumbnailSize`）。部位は `PoseParts`（Flags）と `PosePartsUtil.Classify`。
- 適用は `Prepare`（部位の限定、左右反転、このアバターに無いものの除外 → `PoseApplyPlan`）と `PoseBlend.Blend`（強さ）。`PoseLibraryApply.Prepare` / `Apply` / `ApplyPlan` がセッションに書く。一覧の絞り込みは `PoseLibraryQuery`。
- `AvatarSnapshot.Capture(root, AvatarSnapshotOptions)`（`Core/Preview`）: アバターを背景透過の小さな画像として撮る（一時のレイヤー 31 に移して他のオブジェクトを写さず、必ず戻す。失敗は null）。カメラの姿勢の指定（`UseCameraPose`）もできる。ポーズのサムネイルとカメラの静止画で共通。

**中割りと取り込み**（`Core/Operations`）: `InbetweenOperation` は `IInbetweenChannelSet`（`HumanoidInbetweenSet`、`GenericInbetweenSet`、`BlendShapeInbetweenSet`。`InbetweenChannelSets.Standard`）ごとに対象を集め、補間は `ChannelBlend.Interpolate`（4 成分がそろったクォータニオンは slerp）。部位は `PoseParts`。`ClipImportOperation.Build` / `Run` は `ClipReader` で別クリップを読み、チャンネルの同一性で対応させて貼る（Hips の位置合わせ、前後のブレンド、1 Undo）。

**磨く**（`Features/Polish/`、パネル `PolishPanel`、「整える」グループ、Order 125）: `OverlapOperation`（オーバーラップとドラッグ）、`LoopFitOperation`、`SmoothOperation`（滑らかに / ノイズの除去）はいずれも `Compute(doc, settings, …)` が `PolishResult`（変わるトラックの前後のキー列、最大の変化、警告）を返し、`PolishCommon.BuildCommand` が 1 つの `SetKeysCommand`（1 Undo）にする 2 段構成。評価は `Curve.Evaluate`（ease を含む）、キーの加工は `WithValue`（Ease を引き継ぐ）、新しく作るキーは Ease None。保護区間（`denani.protected`）は動かさない。`LoopFitLauncher : ILoopFitLauncher` が VRC のループ検査（§11.10）の警告からの導線になる。

### 11.10 VRC 連携の拡張とレイヤー編集（IM9・IM11）

SDK 非依存の部分は Editor.Core（`Core/Vrc/`）と Features に、SDK の型を読む候補の列挙だけを Editor.VRC に置く（§13）。

- **コントローラーへの配置**（`Core/Vrc/ControllerAssignment.cs`）: `ControllerCandidates.Collect(avatarRoot)`、`ListLayers` / `ListStates`、`AddState`（Write Defaults は既存ステートの多数派に合わせる）、`ReplaceClip`（BlendTree のステートは不可）。変更の前に `BackupService.BackupFile`（`BackupReason.Manual`）でバックアップし、失敗したら配置しない。`Undo.RecordObject` で Unity の Undo に載せ、アセットの保存はしない。UI は `VrcLinkPanel`（`denani.panel.vrcLink`、「書き出し」タブに埋め込み）。
- **パラメータ名の表示**（`ParameterUsageFinder.Find(controller, clip, declared)`、`FormatMemo`）: 検査結果ではなく補助情報。
- **検査**（`Core/Vrc/ClipChecks.cs` が `CompiledClip` だけを読んで計算、`Features/VrcChecks/ClipCheckValidators.cs` が `IValidator`）: `LoopEndValidator`（`clipcheck.loop`。Save、Export、Manual）、`EmoteValidator`（`clipcheck.emote`。Manual のみ）。`LoopChecks.Analyze(compiled).Mismatches` が差のあるチャンネルを返す。**`ValidationStage.Manual`**（`Core/Extensibility/Validation.cs`、`All` には含めない）は、保存・書き出し・開始では自動で実行せず、VRC チェックのパネルの実行だけで動く段。`VrcCheckRunner` は検査器の ID の接頭辞に `clipcheck.` を足し、`HasChecks`（実行できる検査器があるか。SDK が無くてもパネルが出る）を持つ。
- **表情と手の形**（`Features/VrcLink/`）: `ExpressionStart`（BlendShape の一覧、キーを打つ）、`GesturePresets`（VRChat の 8 つの手の形の指の Muscle）。パネルは `VrcExpressionPanel`（BlendShape タブに埋め込み）。
- **編集対象のレイヤー**（`Core/Session/EditLayerTarget.cs`）: タイムラインとカーブビュー（Editor.UI）は Features を参照できないので、契約を Core に置く。`IEditLayerTarget`（`ActiveLayerId` / `IsBase`、`Layers`（`EditLayerInfo`）、`Changed`、`SetActiveLayer`、`GetChannels` / `TryGetCurve`、`SetCurve(channel, curve, interactionId)`、`SetKeys`）を `EditLayerTargets.Get(session)` で取得する（セッションごとに 1 つ。実装が無ければ null）。実装は `Features/Layers/LayerEditTarget.cs`（`[DenAniExtension]` のファクトリ `LayerEditTargetFactory`）。タイムライン・カーブビューへの接続は `UI/Window/LayerEditView.cs`（レイヤーのカーブを通常のトラックとして並べた表示用ドキュメントを作り、キー操作の結果の差分を `SetCurve` に変換。`PanelContext.EditDocument` / `IsEditingLayer` / `RunEdit`）で行う（`Handoff/IM11-timeline.md`）。重みのカーブは仮想チャンネル `EditLayerTargets.WeightChannel`。編集対象がベース以外のとき、レイヤーのトラックの値は「レイヤー自身の値」で Additive やウェイト 1 未満では合成後の見た目と一致しないことを表示する。
- **レイヤーの UI**（`Features/Layers/`）: `LayerStatus`（`KindOf`: Active / Muted / SoloElsewhere / ZeroWeight）、`PoseBlendPreview`（`Begin` / `Update`（ウェイトを往復しても積み重ならない）/ `Cancel` / `Commit` / `Keep`）、`PoseBlendSection`、`IPoseBlendSource`（`Id`、`LabelKey`、`Order`、`IsAvailable`、`CreateInput` → `IPoseBlendInput`。標準は別のフレーム、別のクリップのフレーム、コピーしたポーズ。実装は共有なので状態は `IPoseBlendInput` に持つ）、`LayerFlattenPreview.Compute`（`FlattenPreviewSection`）。

### 11.11 カメラと撮影（`Features/Camera/`、IM12）

名前空間は `Features.CameraWork`（`UnityEngine.Camera` との衝突を避けるため）。

- **`CameraRigExtension`**（`IDocumentExtension`、typeId `camera.rig`、schema 1）: 注視点 XYZ、距離、回転（オイラー角 XYZ）、視野角の 8 本のスカラーの `Curve`。キーは常に全カーブの同じ時刻にあり、要素（`CameraElement`: Focus / Distance / Rotation / FieldOfView）ごとにキーの `Ease`（§6.5）を別々に持つ。評価は `Curve.Evaluate`（ease を含む）。ジャーナルに載る。**アバターのクリップには書き出さない**（コンパイラは拡張を見ない）。回転は成分ごとの補間（slerp ではない）で、打つたびにキー間が 180 度を超えないよう連続化する。`CameraPose`: `Position = Focus - Rotation * forward * Distance`。編集は `FeatureUi.SetExtension`（`SetExtensionCommand`）なので 1 操作 1 Undo。
- **プレビュー**: `CameraRigOverlay`（`ISceneOverlay`、Order 60。錐台、注視点、経路、キーの位置）、`CameraPreview`（Game ビューの確認は HideAndDontSave のカメラを Edit Mode 中だけ作る。`TryFromSceneView`、`AlignSceneView`）。
- **撮影**: `CameraStill` / `CameraRender`（1 枚。アバターだけなら `AvatarSnapshot.Capture`）、`CameraRecorder`（`[InitializeOnLoad]`。`PlayPreviewService.Start`（§14.4、ウォームアップは P2-PB-05）で Play Mode に入り、`Time.captureFramerate` を固定して「撮る → 次の時刻へ `Scrub`」を繰り返す。状態 `CameraRecordJob` は SessionState の JSON でドメインリロードを越え、カメラのキーは開始時に JSON で渡す）。`RecorderBridge` は Unity Recorder（任意の依存）をリフレクションで使い（asmdef は増やさない）、失敗したら自前の連番 PNG に切り替える。
- UI は `CameraPanel`（`IPanelProvider` + `IPanelCategory`、「出力」グループ、Order 170）。Timeline のカスタムトラック、`ITrackPresenter`、別アセットへの書き出し（`EaseBaker.Bake` の経路は未接続）は未実装（§17）。

---

## 12. 永続化

### 12.1 保存先

| 種類 | 場所 | 形式 |
|---|---|---|
| 開始時バックアップ / スナップショット | `<Project>/DenAniBackups/<元GUID>/<yyyyMMdd-HHmmss>_<name>.anim` と `.meta.json` | `.anim` はそのままコピー。メタは DTO（`schemaVersion` 付き） |
| 復旧ジャーナル | `<Project>/DenAniBackups/Recovery/<sessionId>.json` | §12.2 の DTO |
| プロジェクト設定 | `ProjectSettings/DenAniSettings.asset` | `ScriptableSingleton<T>` + `[FilePath(..., Location.ProjectFolder)]` |
| ユーザー設定 | EditorPrefs（`Dennokoworks.DenAni.*`） | キーと値 |

### 12.2 復旧ジャーナルの DTO

ドメインリロードをまたぐ一時的な保持（`SessionHost`）と、ディスクに書くジャーナルは、**別の表現**にする。ジャーナルは CLR の型名に依存しない。

```csharp
[Serializable] class RecoveryJournalDto
{
    public int schemaVersion;          // ジャーナル全体のスキーマのバージョン
    public string appVersion;          // DenAni のバージョン
    public string unityVersion;
    public string savedAtUtc;
    public AvatarRefDto avatar;        // GlobalObjectId の文字列、シーンのパス、名前
    public DocumentDto document;       // TargetGuid, OriginGuid, fps, length, tracks（ChannelId の文字列表現 + keys）, markers
    public List<OverrideDto> pending;  // ChannelId の文字列表現 → 値
    public List<ExtensionDto> extensions;
}
[Serializable] class ExtensionDto { public string typeId; public int version; public string json; }
```

- **スキーマ 2（v0.5）**: `RecoveryJournalDto.CurrentSchemaVersion` = 2。キーの `ek`（`EaseKind`: 0 = None、1 = CubicBezier、2 = Hold）と `ex1..ey2`（4 点ベジェの制御点）は既存のフィールドをそのまま使う。1 → 2 の移行 `EaseActivationMigrator`（`JournalSerializer.BuiltInMigrators`）で、評価に使われていなかった旧版の ease を `ek:0` に戻し、見た目を変えない。拡張の追加（`camera.rig` など）は `ExtensionDto` の `typeId` と `version` で行い、スキーマは上げない。
- `ChannelId` は安定した文字列で表す（例: `muscle:Left Arm Down-Up`、`root:T.x`、`bind:<path>|<typeName>|<property>`）。Muscle は、インデックスではなくクリップ名で保存する。
- 拡張は `typeId`（`[DenAniTypeId]`）と `version` で識別する。知らない `typeId` は読み飛ばして警告し、生の JSON を保持する。
- 移行は `IJournalMigrator { int From { get; } int To { get; } string Migrate(string json); }` を連鎖させて行う（外部の JSON ライブラリには依存しない）。
- **読み込みは例外を外に出さない**。失敗したら、ファイルを `.corrupt` に改名して残し、「復旧できなかった。バックアップブラウザを開くか」を通知する（NFR-REL-04）。
- バックアップの「現在の編集対象へ復元」は、ファイルの内容を置き換えて `AssetDatabase.ImportAsset` を呼ぶ（GUID は維持される）。セッション中に復元したら、読み直して履歴を消す（確認付き）。

---

## 13. VRC モジュール（`DENANI_VRCSDK`）

| 部品 | 実装する契約 | 役割 | Phase |
|---|---|---|---|
| `VrcAvatarRootResolver` | `IAvatarRootResolver` | `VRCAvatarDescriptor` を持つオブジェクトをアバターの候補として優先する | 1 |
| `VrcClipSourceProvider` | `IClipSourceProvider` | Playable Layers のコントローラからクリップを列挙し、レイヤー名を付ける | 1 |
| `PhysBoneAnimatedValidator` | `IValidator` | アニメーションされる Transform と、`VRCPhysBone` の影響範囲を突き合わせる。修正は `Undo.RecordObject` を使う | 2 |
| `ControllerWdScanner` | `IValidator` | 全レイヤーで WD の混在を検査する | 2 |
| `EmulatorGuard` | `IPlayPreviewHook` | Play Mode プレビューの間だけ、エミュレータ系コンポーネントを無効にする | 2 |
| `VrcControllerCandidateProvider`（`VrcLinkExtensions.cs`） | `IControllerCandidateProvider` | Playable Layers（`customizeAnimationLayers` が有効なもの）のコントローラーを、配置の候補に加える | 2 |
| `VrcExpressionParametersProvider` | `IExpressionParametersProvider` | Expression Parameters の宣言を渡し、使うパラメータの注記に使う | 2 |

- 書き出しプロファイルと WD 支援は SDK を必要としないので、Editor.Core に置く。
- **v0.5**: コントローラーへの配置、パラメータ名の表示、ループとエモートの検査、表情の開始と手の形は SDK を必要としないので、`Core/Vrc/`（`ControllerAssignment`、`ParameterUsageFinder`、`ClipChecks`）と Features（`VrcChecks`、`VrcLink`）に置く（§11.10）。
- VRC モジュールは UI を参照しない。検査結果は、標準の「検査」パネル（`IValidator` の結果を一覧表示する）に出る。

---

## 14. Phase 2 の機能プラグイン（Editor.Features.*）

各機能は、**ドキュメント拡張、焼き込みステージ、オペレーション、パネル、ツール、オーバーレイ**のうち必要なものを、自分のアセンブリ内で実装する。既存のアセンブリは変更しない。

| 機能 | IDocumentExtension | IBakeStage | パネル / ツール / オーバーレイ | その他 |
|---|---|---|---|---|
| Layers | `LayerSetExtension`（レイヤーの一覧、モード、ウェイト、マスク、ミュート、ソロ、レイヤーごとのトラック） | `LayerFlattenStage`（`LayerFlatten`、全モード） | レイヤーパネル、ポーズブレンドパネル | `MergeLayersOperation` |
| FootIk | `FootIkSettingsExtension`（自動再生成の ON / OFF） | `FootIkStage`（`Derived`、Save/Export のみ） | — | `ManagedPlayableGraph` でプロキシを評価する |
| Reduction | — | — | 削減ダイアログ | `ReduceOperation`（`denani.protected` マーカーを読む） |
| OnionSkin | — | — | `OnionSkinOverlay`（`ISceneOverlay`） | 時間予算付きでキャッシュを作り直す |
| Colliders | `ContactSettingsExtension`（床の高さ、レイヤーマスク、カプセルの調整値） | — | コライダの可視化オーバーレイと調整ツール | `SceneColliderContactProvider` |
| PlayPreview | — | — | 再生パネル | `Suspend(PlayPreview)` を使う。`IPlayPreviewHook` を呼ぶ |
| FBIK | `FbikSettingsExtension`（剛性、除外ボーン） | — | `FbikTool`（`ISceneTool`）、重心オーバーレイ | `XpbdBodySolver` は IK アセンブリにある |
| Trail | — | — | `TrailOverlay`（`ISceneOverlay`、Order 70）、`TrailToolbarItem`、オニオンスキンのパネルの「軌跡」 | `TrailController`（世代つきのフレーム単位キャッシュ、時間予算付きの作り直し。§11.8） |
| PoseLibrary | — | — | パネル「ポーズ集」（作るグループ） | `.denpose`、`PoseLibraryApply`（§11.9） |
| Polish | — | — | パネル「磨く」（整えるグループ） | `OverlapOperation`、`LoopFitOperation`、`SmoothOperation`、`ILoopFitLauncher` の実装（§11.9） |
| VrcLink | — | — | `VrcLinkPanel`、`VrcExpressionPanel`（埋め込み） | `ExpressionStart`、`GesturePresets`（§11.10） |
| Camera（`CameraWork`） | `CameraRigExtension`（typeId `camera.rig`） | — | `CameraPanel`（出力グループ）、`CameraRigOverlay`（`ISceneOverlay`） | `CameraRecorder`、`RecorderBridge`、`CameraStill`（§11.11） |

### 14.1 Layers の評価

- `LayerFlattenStage` はチャンネルごとに影響するレイヤーを求める。1 つだけなら素通しし、複数なら fps ごとに評価して合成する（Override: `lerp`、Additive: `base + w (layer − ref)`、クォータニオン: `slerp` / `base * (ref⁻¹ * layer)^w`）。
- 合成はコンパイラの中だけで行うので、プレビューと保存の結果は構造的に一致する。

### 14.2 OnionSkin

- 対象の時刻ごとに、`AnimationMode` でサンプリング → `BakeMesh` → 現在時刻を再サンプリング、の順で処理する。結果は時刻とドキュメントの世代番号でキャッシュする。作り直しは 1 フレームあたり時間予算（例 4 ms）の範囲で行う。
- **v0.5（IM10）**: ドキュメントの世代が変わったとき、全スナップショットを捨てず「古い」印を付け（`OnionSkinCache.Validate(revision, keepStale: true)`）、計画内のフレームの姿勢の署名（全チャンネルのその時刻の値の FNV ハッシュ。`IOnionSkinSignatureSource`、`PreviewOnionSkinSampler` が実装）を比べて、同じなら印を外して使い回す。違うフレームだけ `BakeMesh` し直す。Passthrough カーブとオブジェクト参照のトラックがあるときは署名を作らず、常に作り直す。
- 描画: `Graphics.DrawMesh(..., sceneCamera)`。シェーダはパイプライン固有の include を使わない Unlit の透明シェーダとし、Built-in と URP の両方で描かれるようにする。

### 14.3 Reduction

- `TrackGroup` 単位で、優先度付きの貪欲法で削減する。隣接キーの接線を再計算し、全フレームで最大誤差が許容値以下なら採用する。誤差の尺度は、Muscle は可動域で換算した角度、回転グループは角度差、位置は身長比、BlendShape は値の差とする。
- 保護区間（`denani.protected`）、除外リスト（目、顎、BlendShape）、対象アバターに無いリグのトラックは削減しない。

### 14.4 PlayPreview

```mermaid
sequenceDiagram
    participant W as パネル
    participant L as SessionLifecycleController
    participant PP as PlayPreviewController
    participant E as EditorApplication
    W->>L: Suspend(PlayPreview)（ジャーナルを書く、資源を破棄）
    W->>E: EnterPlaymode()
    E-->>PP: EnteredPlayMode（ドメインリロードの後でも SessionHost から復元）
    PP->>PP: Compile(Preview) → 一時クリップ → ManagedPlayableGraph（Animator.runtimeAnimatorController = null）
    PP->>PP: IPlayPreviewHook.OnStart → ウォームアップ → 再生
    W->>PP: Stop()
    PP->>E: ExitPlaymode()
    E-->>L: EnteredEditMode → Resume(PlayPreview)
```

---

## 15. Compat 層（Unity 2022.3 / 6）

| 領域 | ラッパー | 2022.3 | Unity 6 |
|---|---|---|---|
| イベント伝播 | `EventCompat.StopPropagation` / `RegisterBubbleUp<T>` | `StopPropagation` / `ExecuteDefaultAction` 相当 | `StopPropagation` / `HandleEventBubbleUp` 系 |
| UXML | 使わない（C# で構築） | — | — |
| 2D 描画 | `TimelinePainter` | Painter2D（2022.1 以降） | Painter2D（6.5 の修正などの差を吸収） |
| オブジェクトの同定 | `ObjectIdCompat`（`GlobalObjectId` を優先） | `int` | `EntityId`（6.3 以降） |
| オブジェクトの検索 | `FindCompat.FindAll<T>()` | `FindObjectsByType` | 同じ |
| Play Mode の設定 | `PlayModeCompat.IsDomainReloadDisabled` | `enterPlayModeOptions` | 同じ（6.6 以降は既定が変わる） |
| パイプライン | `PipelineCompat.Current` | `currentRenderPipeline` | 同じ |

- `#if UNITY_6000_*` は `Editor/Core/Compat/` の中だけに書く。これはアーキテクチャテストで検査する（§18.2）。
- 純ロジック層は、バージョンで差のある API を使わない。

---

## 16. 拡張ポイントの一覧

| 契約 | 定義するアセンブリ | 用途 | 実装の例 |
|---|---|---|---|
| `IDocumentExtension` | Model | フェーズ固有のドキュメントデータ | Layers、MMD リグ、カメラ |
| `IBakeStage`（`BakePhase` + `OrderInPhase`） | Model | `CompiledClip` への焼き込み | LayerFlatten、FootIk、VirtualRig |
| `IDocumentCommand` | Model | 拡張データの差分コマンド | `LayerEditCommand` |
| `IPoseSolver` | IK | ポーズのソルバ | TwoBone、XPBD、P3 のニューラル IK |
| `IPosePriorSolver` | IK | 疎なエフェクタから全身を補完する推論 | P3 のアダプタ |
| `IContactProvider` | IK | 接触の問い合わせ | 床、カプセル、シーンの Collider |
| `IHumanoidPoseConverter` | Humanoid | Muscle とワークスペースの相互変換 | Proxy / Internal |
| `IValidator` | Editor.Core | 開始時、保存時、書き出し時の検査 | PhysBone、WD、Missing パス |
| `IExportProfile` | Editor.Core | 書き出しの規則 | VRC の Action / FX / Gesture |
| `IAvatarRootResolver` / `IClipSourceProvider` | Editor.Core | アバターとクリップの候補 | VRC |
| `IPlayPreviewHook` | Editor.Core | Play Mode プレビューの前後処理 | EmulatorGuard |
| `IPanelProvider` / `IToolbarItemProvider` | Editor.UI | パネル、ツールバー | 全パネル |
| `ISceneTool` / `ISceneOverlay` | Editor.UI | Scene ビューのツールと補助描画 | FK、IK、FBIK、オニオンスキン、重心 |
| `ITrackPresenter` | Editor.UI | トラック行の表示の拡張 | 仮想リグ、カメラ |
| `IInbetweenChannelSet`（`InbetweenContext`） | Editor.Core | 中割りの対象チャンネルの集合と補間 | Humanoid、Generic、BlendShape（`InbetweenChannelSets.Standard`） |
| `IPoseBlendSource` / `IPoseBlendInput` | Editor.Features（Layers） | ポーズブレンドの入力元の選択肢（実装のインスタンスは共有、状態は `IPoseBlendInput`） | 別のフレーム、別のクリップのフレーム、コピーしたポーズ（ポーズライブラリは未接続） |
| `ILoopFitLauncher`（`LabelKey`、`Launch(session, channels)`） | Editor.Core（`Core/Vrc/ClipChecks.cs`） | VRC のループ検査の結果から「ループ合わせ」を起動する | Polish の `LoopFitLauncher` |
| `IEditLayerTarget`（`EditLayerTargets.Get(session)`、`IEditLayerTargetFactory`） | Editor.Core（`Core/Session`） | タイムライン・カーブビューが編集対象のレイヤーを扱う（UI が Features を参照せずに済む） | Layers の `LayerEditTarget`（UI の接続は後続の統合） |
| `IControllerCandidateProvider` | Editor.Core（`Core/Vrc`） | コントローラーへの配置の候補（Playable Layers など） | Editor.VRC の `VrcControllerCandidateProvider` |
| `IExpressionParametersProvider` | Editor.Core（`Core/Vrc`） | Expression Parameters の宣言の取得 | Editor.VRC の `VrcExpressionParametersProvider` |
| `IOnionSkinSignatureSource`（`TryGetSignature(frame, out sig)`） | Editor.Features（OnionSkin） | フレームの姿勢の署名。同じなら `BakeMesh` の結果を使い回す | `PreviewOnionSkinSampler` |
| `ITrailFrameSampler` | Editor.Features（Trail） | 軌跡のフレームのサンプリング（テストで差し替える） | Humanoid / Generic のサンプラー |
| `ValidationStage.Manual`（`IValidator` の実行の段） | Editor.Core | 保存・書き出し・開始では自動で実行せず、VRC チェックのパネルの実行だけで動く検査 | `EmoteValidator` |
| `CameraRigExtension`（`IDocumentExtension`、typeId `camera.rig`） | Editor.Features（CameraWork） | 注視点カメラ（拡張の例。アバターのクリップには出さない） | — |

- 登録は `TypeCache` と `[DenAniExtension]` 属性で行う。登録の結果（どの拡張が有効か）は、デバッグ用の「拡張一覧」ビューで確認できる。

---

## 17. Phase 3 のアーキテクチャ概要

| 機能 | 置き場所 | 設計の要点 |
|---|---|---|
| MMD 仮想リグ | `Editor.Features.MmdRig` | `MmdRigExtension`（仮想トラック）＋ `VirtualRigStage`（`BakePhase.VirtualRig`）＋ `ITrackPresenter` ＋ `ISceneTool`。足 IK の焼き込みには IK アセンブリのソルバを使う。仮想トラックはセッション内だけに持つ |
| 4 点ベジェ補間 | Model（`KeyEase`）＋ `EaseBakeStage`（Derived） | **v0.5 で区間のイーズとして実装済み（§6.5）**。`CurveEvaluator` が ease を評価し、`EaseBakeStage` が許容誤差付きで追加キーに焼く（計画の `Finalize` ではなく Derived）。残るのは、チャンネル別の指定（MMD 式の X/Y/Z 移動、回転ごと）と、カメラの別アセットへの書き出し |
| カメラ | `Dennokoworks.DenAni.Runtime`（新設）＋ `Editor.Features.Camera` | アバターとは別の GameObject の `DenAniCameraRig` を、Timeline のカスタムトラックで駆動する。Cinemachine は使わない。**v0.5: 入口を実装済み（§11.11）**: `Features.CameraWork` の `CameraRigExtension`（typeId `camera.rig`）、Scene / Game ビューのプレビュー、パネルでの編集。Runtime アセンブリと Timeline のカスタムトラックは未実装 |
| 動画撮影 | `Editor.Features.Capture`（`DENANI_RECORDER`） | PlayPreview（§14.4）を土台にする。**v0.5: 入口を実装済み**: `CameraRecorder`（連番 PNG）、Recorder はリフレクションで任意に使う（`DENANI_RECORDER` の条件付きアセンブリは作らず、`Features.CameraWork` に置いた。§11.11） |
| ニューラル IK | `Editor.Features.Inference.*`（バックエンドごとの条件付き asmdef）または外部プロセス | `IPosePriorSolver` を実装する。出力は `IChannelOverrideSink` に書くだけ |
| リターゲットの比較 | `Editor.Features.Retarget` | 2 体目用の `ManagedPlayableGraph` と変換器 |

---

## 18. テスト戦略

### 18.1 機能テスト

| 層 | 方法 |
|---|---|
| Model（Curve の評価、コマンド、コンパイラ） | EditMode の単体テスト。アバター無しで、`IDocumentMutationContext` に対して Apply → Revert → Apply が同じ結果になることを確かめる |
| Humanoid / IK | `TestAvatarFactory`（`AvatarBuilder.BuildHumanAvatar` で手続き的に生成。A ポーズ、非均一スケール、身長の違いのバリエーション）。ソルバは `ArrayPoseWorkspace` の上で単体テストする |
| 変換器の同等性 | `ProxyPoseConverter` と `InternalPoseConverter` に同じ入力を与えて、結果の差が許容値以内であることを確かめる（PoC-5 の判定にも使う） |
| Clip I/O | 一時フォルダで、読み込み → 保存の往復でバインディング、イベント、設定、Passthrough が一致することを確かめる |
| コンパイラの一致性 | `Compile(Preview)` と `Compile(Save)` の出力が、`RunsIn(Preview) == false` のステージが出力するチャンネルを除いて一致することを確かめる |
| ジャーナル | DTO の往復。古いスキーマの固定サンプル（テストデータとして残す）が移行で読めること。壊れたファイルで例外が外に出ないこと |
| 非汚染 | セッションの前後でアバター配下の全コンポーネントを `EditorJsonUtility.ToJson` で比較する |
| 資源のリーク | Suspend / Close の後に `ManagedPlayableGraph` のレジストリが空であること |

### 18.2 アーキテクチャテスト

| テスト | 内容 |
|---|---|
| 依存の禁止 | `Model`、`Humanoid`、`IK` の各アセンブリの `GetReferencedAssemblies()` に `UnityEditor*` が含まれない |
| 依存の方向 | `Editor.UI` が `Editor.Features.*` と `Editor.VRC` を参照しない。`Editor.Core` が `Editor.UI` を参照しない |
| Compat の閉じ込め | `Scripts/` 配下のソースを走査し、`Editor/Core/Compat/` 以外に `UNITY_6000` が無い |
| ステージの規則 | すべての `IBakeStage` が定義済みの `BakePhase` に属し、同じフェーズで `OrderInPhase` が重複しない |
| 型 ID の規則 | すべての `IDocumentExtension` が一意の `[DenAniTypeId]` を持つ |
| シリアライズ対象の列挙 | `[SerializeReference]` で保持されうる型の一覧を出力し、前回の一覧（テストデータ）との差分があれば、`[MovedFrom]` の確認を促すメッセージで失敗させる |

### 18.3 バージョンマトリクス

NFR-TEST-03 の組み合わせを、リリースの前に手動で回す。

---

## 19. 主なリスクと対策

| リスク | 対策 |
|---|---|
| `AnimationMode` がドメインリロードの後に正しく止まらない | `SessionLifecycleController` の不変条件、PoC-2、初期値スナップショットからの救済コマンド |
| FK → Muscle の変換で回転が失われる | 補正後の姿勢をギズモに描き直す。補正ループ。PoC-5 |
| Ctrl+Z をグローバルの Undo に取られる | ウィンドウ文脈のショートカットとツールコンテキスト。PoC-4 |
| 純 C# の XPBD の性能 | アロケーションをなくす。ドラッグ中は反復回数を減らす。Span カーネルと blittable な拘束で、Burst へ移す道を残す |
| 差分コンパイルの依存の取りこぼし | `MapDirty` を保守的にする（迷ったら広めに印を付ける）。デバッグ用に「全再コンパイルとの一致」を検査するモードを用意する |
| ジャーナルの互換性が壊れる | DTO と型 ID、移行の連鎖、`.corrupt` での保全、固定サンプルによるテスト |
| 自動保存（既定 ON）と直接編集で、意図しない上書きをする | 開始時バックアップ、編集対象の選択ダイアログ、スナップショット、バックアップブラウザ |

---

## 20. 設計判断の記録（ADR 要約）

| # | 判断 | 採らなかった案と理由 |
|---|---|---|
| ADR-01 | IK は即時ベイクで、サイドカーを持たない | サイドカー: ファイルの管理と GUID の追跡が複雑になる。`.anim` への埋め込み: VRC 側に無駄なカーブが残る |
| ADR-02 | レイヤーはセッション内だけに持ち、保存時にフラット化する | 別クリップ参照やサイドカー: 管理が複雑になる |
| ADR-03 | 変換計算はワークスペースと変換器で行い、アバターを書き換えない | アバターを直接書き換える案: 汚染の危険がある |
| ADR-04 | プレビューはプレビュー用クリップと汎用の上書きジョブで行う | クリップ全体を毎回作り直す案: 遅い |
| ADR-05 | Undo は独自のスタックで行う | Unity の Undo に統合する案: 上限と粒度を制御できない |
| ADR-06 | IK は純 C# で、Span カーネルと blittable な拘束を使う | Burst / Mathematics: `.unitypackage` 配布では依存を自動で入れられない。`Vector3[]` を直接受ける API: 将来の移行で呼び出し側まで書き換えが広がる |
| ADR-07 | UI は C# で構築する | UXML のカスタムコントロール: 2022.3 と 6 で非互換 |
| ADR-08 | VRC 連携は条件付きアセンブリと拡張ポイントで行う | SDK を必須にする案: VRC 以外の環境やテストで使えない |
| ADR-09 | **`DocumentCompiler` を唯一のコンパイル経路にする** | プレビューと保存で別々に変換する案: 両者のずれが WYSIWYG を壊す |
| ADR-10 | **`EditSession` を状態ごとに分離し、コマンドは計算済みの差分を `ClipDocument` に適用するだけにする** | セッション全体を受け取るコマンド: 副作用の範囲が型で制御できず、再現性とテスト容易性が落ちる |
| ADR-11 | **ソルバは `IPoseWorkspace`（配列）だけを操作し、GameObject は変換器の内側に閉じ込める** | ソルバがプロキシの Transform を直接操作する案: 変換器を GameObject 無しの実装に替えると、全ソルバの書き換えが必要になる |
| ADR-12 | **UI はシェルと拡張契約を持ち、Features と VRC が契約を実装する（Features → UI）** | UI が Features を参照する案: 機能を足すたびに UI が肥大化する。UI の契約を Core に置く案: Editor サービス層に UI の概念が入り込む |
| ADR-13 | **焼き込みの順序は `BakePhase`（列挙型）で決め、数値は同じフェーズ内だけで使う** | 全体を数値の順序だけで決める案: 暗黙の順序のバグを生む |
| ADR-14 | **後続フェーズのデータは `IDocumentExtension` に置き、Model には汎用の概念（`RangeMarker`、予約済みの `KeyEase`）だけを持たせる** | `ClipDocument` に P2・P3 のフィールドを直接足す案: Model が後続フェーズの概念で肥大化する |
| ADR-15 | **純ロジック層（Model / Humanoid / IK）を別アセンブリにし、`UnityEditor` 非参照をテストで強制する** | ルールだけで守る案: いずれ破られる。asmdef の設定で禁止する案: 技術的にできない |
| ADR-16 | **復旧ジャーナルは型 ID とスキーマのバージョンを持つ DTO にする** | `[SerializeReference]` の JSON をそのまま書く案: クラス名を変えたときに、クラッシュ復旧ができなくなる |
| ADR-17 | **イーズは編集モデルの `Key.Ease` に保ち、`EaseBakeStage`（Derived）で出力専用の追加キーに焼く。階段表示は `DocumentCompiler` の軸にしない** | イーズ非対応にして接線で近似する案: 再現性が下がる。`Finalize` で焼く案: 符号連続化との順序が崩れる。階段を `CompileMode` の軸にする案: ステージの契約が増え、実際のコスト（書き込み）は減らない |

---

## 21. 変更履歴

### v0.2（設計レビューの反映）

| レビューの指摘 | 対応 | 反映先 |
|---|---|---|
| 1.1 変換パイプラインの二重化 | 採用。`DocumentCompiler` と `CompiledClip` を唯一の経路にした。書き出しの検査も `CompiledClip` を対象にした。`CompiledClipApplier` で AnimationCurve への変換も 1 か所にした | §6.1、§9、ADR-09 |
| 1.2 ライフサイクル処理の分散 | 採用。`Suspend(reason)` / `Resume(reason)` / `Close(reason)` に集約し、理由ごとの処理をポリシー表で宣言した。理由の入れ子を許した | §5.2 |
| 1.3 PlayableGraph の重複 | 採用。`ManagedPlayableGraph` とレジストリによる一括破棄、リーク検出 | §6.2 |
| 2.1 ClipDocument への P2・P3 フィールドの混入 | 採用。`IDocumentExtension` を導入し、`KeyEase` を予約した。**ただし ProtectedRange は汎用の `RangeMarker`（タグ付き）として Model に置いた**（IK のベイクが登録し、Features の削減が読むため。拡張にすると IK から書けない） | §4.3、ADR-14 |
| 2.2 IBakeStage の順序 | 採用。`BakePhase` と `OrderInPhase`。重複をテストで検出する | §6.1、§18.2、ADR-13 |
| 2.3 UI → Features の依存 | 採用。**ただし UI の契約は Core ではなく UI に置き、依存の向きを Features → UI にした**（Core に UI の概念を入れないため） | §3.2、§11.1、ADR-12 |
| 3.1 EditSession の God Object 化 | 採用。Document / Viewport / Avatar / History に分け、コマンドは `IDocumentMutationContext` だけを操作する。さらに、計算はオペレーションで行い、コマンドは差分だけを持つことにした。Undo 時の選択の復元は `ViewHint` で補う | §4.1、§7.1、ADR-10 |
| 3.2 ジャーナルの互換性 | 採用。DTO、型 ID、移行の連鎖、`.corrupt` での保全、`[MovedFrom]` の規則とテストによる検出 | §4.4、§12.2、§18.2、ADR-16 |
| 3.3 Core の責務とテスト速度 | 採用し、さらに進めた。Model / Humanoid / IK を最初から別アセンブリに分けた。`UnityEditor` 非参照は asmdef では強制できないので、アーキテクチャテストで強制する | §3.1、§18.2、ADR-15 |
| 4.1 PoseProxy とソルバの結合 | 採用。`IPoseWorkspace`（`ArrayPoseWorkspace`）と `IHumanoidPoseConverter`（Proxy / Internal）に分けた | §8.2、ADR-11 |
| 4.2 XPBD の Burst 移行 | 採用。Span カーネルと blittable な拘束にした。Burst での Span の扱いは移行時に確かめる | §10.6、ADR-06 |
| 4.3 OverrideJob の汎用化 | 採用。`ChannelId` を統一アドレスとし、`ChannelOverrideBuffer`（Pending / Interaction の 2 層）、`IChannelOverrideSink`、`OverrideJobBinder` を導入した | §4.2、§6.3 |

### v0.3（実装との差分の反映）

| 差分 | 理由 | 反映先 |
|---|---|---|
| Editor.Core が IK を参照する | IK を使うオペレーション（区間ピン留めベイク、IK ドラッグ、FK 回転）が Core にあるため | §3.2 |
| Features を 1 つのアセンブリにまとめた | ビルド時間とファイル管理の負担を抑えるため。境界は名前空間とサブフォルダで保つ | §3.1、§3.2、§3.3 |
| ローカライズを C# の静的な表にした（JSON を使わない） | `.meta` の GUID 管理と読み込み処理を避けるため | §3.3 |
| Muscle 名の表を Model（`HumanoidChannelNaming`）に置いた | `ChannelId` の文字列表現を Model だけで検証するため。`MuscleMap` はこの表と `HumanTrait` を対応付ける | Handoff/WP1.md |
| TrackGroup をトラックから導出する（自動の規則と `Track.CustomGroup`） | グループの状態を別に持つと、トラックの追加・削除と整合が崩れるため | Handoff/WP1.md |
| Unity 外のコンパイル確認（`BuildCheck~/buildcheck.py`） | Unity を起動せずに構文を確認し、純ロジック層の `UnityEditor` 非参照と `UNITY_6000` の Compat 外使用をビルド時にも検出するため | §3.3 |
| SceneView のショートカットは `IShortcutToolContext` を使わず SceneView コンテキストに登録し、DenAni ツールが有効なときだけ DenAni の履歴に回す | Unity 2022.3 では `IShortcutToolContext` と `ShortcutManager.RegisterContext` が公開されていないため | Handoff/WP4.md |
| VRC 関連のうち SDK を必要としない部分（PhysBone の網羅判定、WD の混在走査、エミュレータの型名）は `Editor.Core/Vrc` に置き、SDK 依存部分だけ `Editor.VRC` に置く | テストアセンブリは VRC を参照できず、VRC は Features を参照できないため | Handoff/WP5a.md |
| `ChangeSet.RecordChannelChanged(ChannelId)` を追加した | レイヤーの変更で影響チャネルを差分コンパイルに伝えるため | Handoff/WP5a.md |
| セッションを閉じる前の確認を `ISessionCloseGuard`（Core）として拡張点にし、レイヤーの警告は Features 側の実装で出す | Core から Features を参照せずに、セッションだけにあるレイヤーが失われることを警告するため | Handoff/WP5b.md |
| VRC チェックのパネルは `Editor.VRC` ではなく Features に置き、検証器が登録されているとき（SDK があるとき）だけ表示する | VRC の asmdef は UI を参照しないため | Handoff/WP5b.md |
| `OperationResult` に公開のファクトリを追加し、`FeatureOperationResult` はその薄いアダプタにした | 結果の型を 1 つにそろえるため | Handoff/WP5b.md |

### v0.4（UI/UX 改善 R1〜R3 の反映）

| 差分 | 理由 | 反映先 |
|---|---|---|
| 標準の Scene ツールを `PoseTool` 1 つにし、選択・FK・IK を内部部品にした | 作業フロー（UI_UX_PLAN.md §4.1）。ツールの切り替えをなくすため | §11.4、Handoff/R2a.md |
| 右パネルのグループ（`IPanelCategory`、`IEmbeddedPanel`、`PanelCategory`）を足した | `IPanelProvider` を変えずに、工程順のグループに分けるため | §11.1、Handoff/R2b.md |
| 作業モードとステップ評価（`ViewportState.WorkMode`、`session.CreateSampler()`） | ブロッキングで表示と編集の基準をそろえるため | §11.4、Handoff/R1.md |
| ショートカットを `DenAniShortcuts` で Scene とウィンドウの両方に登録し、`Ctrl+S` はウィンドウだけにした | Scene でシーンの保存を奪わないため | §11.5、Handoff/R1.md |
| `Ctrl+C` / `Ctrl+V` を Scene の Copy / Paste コマンドで横取りする | Unity では Copy / Paste が Shortcut Manager を通らないため | §11.4、Handoff/R2a.md |
| グループ「仕上げ」（Output）を「出力」に改名し、`Refine` グループの英語名を Adjust にした | 作業モードの「仕上げ」（Refine）と名前が重なるため | §11.1、Handoff/R3.md |
| 用語集を `glossary.*` として Core の `L10nTable` に置いた（計画は UI のツールチップ） | Core の設定ページ（Preferences）のツールチップからも使うため | §11.6、Handoff/R3.md |
| `SceneUiText` と設定ページの文字列を `UiText` / `L10nTable` に統合した（キー名は変えていない） | 文字列の置き場所を 1 つにし、ja / en の検査を 1 か所でするため | §11.6、Handoff/R3.md |

各作業単位の詳しい逸脱は `Docs/Impl/Handoff/WP<n>.md` と `Docs/Impl/Handoff/R<n>.md` を参照。

### v0.5（機能改善 IM1〜IM12 の反映）

| 差分 | 理由 | 反映先 |
|---|---|---|
| `EaseBakeStage`（Derived、-100）を標準ステージに足し、`KeyEase` の評価と焼き込みを実装した（`Finalize` ではなく Derived で焼く。ジャーナルのスキーマを 2 に） | 区間ごとの緩急を、プレビューと保存で一致させたまま `.anim`（エルミートだけ）に載せるため。`Finalize` に置くと符号連続化との順序が崩れる | §6.5、§12.2、ADR-17、Handoff/IM3.md |
| `EaseKind` に `Hold` を足し、プリセットは 4 点ベジェの値の表（`EasePresets`）にした | 階段を追加キー無しで表すため。`Preset` の種別を足すとデータの形が増えるため | §6.5、Handoff/IM3.md |
| カーブビューを `CurveViewModel` / `CurveInputHandler` / `CurveViewMath` / `KeyEditCommands` に分け、`ViewportState.CurveView` を足した | 複数カーブ、接線ハンドル、ドープシートとの編集の共有のため | §11.7、Handoff/IM1-IM2.md |
| 階段表示は `DocumentCompiler` の軸にせず、`CompiledCurve.ToStepped()` が同一インスタンスを返す形で最適化した | コストは書き込み側にあり、`CompileMode` や `IBakeStage` を増やすとステージの契約に影響するため | §6.5、ADR-17、Handoff/IM10.md |
| VRC 連携の SDK 非依存部分を `Core/Vrc/` と Features に置き、Editor.VRC は候補の列挙（`IControllerCandidateProvider`、`IExpressionParametersProvider`）だけにした | テストアセンブリと Features は VRC を参照できないため（v0.3 の方針の延長） | §11.10、§13、Handoff/IM9-IM11.md |
| `ValidationStage.Manual` を足した | エモートの検査は Action レイヤーのエモートかどうかが分からないので、自動実行にできないため | §11.10、Handoff/IM9-IM11.md |
| `IEditLayerTarget` を Core に置き、UI は表示用ドキュメント（`LayerEditView`）を介して既存のキー操作をそのまま使う | Editor.UI は Features を参照できないため。既存のキー操作は `TrackId` 前提のため | §11.10、Handoff/IM9-IM11.md |
| 軌跡のキャッシュは `OnionSkinCache` の再利用ではなく、世代つきのフレーム単位の独自キャッシュにした | 古い値を描き続けて線が消えないようにするため | §11.8、Handoff/IM4.md |
| オニオンスキンに姿勢の署名（`IOnionSkinSignatureSource`）を足し、世代が変わっても同じ姿勢のフレームの `BakeMesh` を使い回す | 1 つのキーの編集で全フレームを作り直さないため | §14.2、Handoff/IM10.md |
| `AvatarSnapshot`（Core/Preview）をポーズのサムネイルとカメラの静止画で共有した | 撮影のコードを 1 つにするため | §11.9、§11.11、Handoff/IM5-IM6.md |
| カメラは `Features.CameraWork`（`Features.Camera` ではない）、`Dennokoworks.DenAni.Runtime` と Timeline のカスタムトラックは作らず、`IDocumentExtension`（`camera.rig`）と Scene / Game ビューのプレビューで入口を作った | 名前の衝突と、IM12 の範囲（Q5: 注視点カメラと連番出力まで）のため | §11.11、§17、Handoff/IM12.md |
| IK のねじれの分配（`LimbTwist`）を IK アセンブリに足し、`EffectorGoal.TwistShare` で渡す | WP2 の「ねじれが表せず収束しない」制限を解消するため | Handoff/IM7.md |

各作業単位の詳しい逸脱は `Docs/Impl/Handoff/IM*.md` も参照。
