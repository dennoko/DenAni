# WP4 ハンドオフ: 最小 UI と IK を使うオペレーション

WP4 では次の 2 つを追加した。

- Core のオペレーション: FK、IK ドラッグ、区間ピン留めベイク、ミラー、バックアップの復元
- UI アセンブリ: UI 拡張契約、ウィンドウ、標準パネル、Scene ツール、ショートカット

UI は機能を使えるようにするための最小限のもので、見た目は作り込んでいない。計算はすべて Core のオペレーションで行い、UI はそれを呼ぶだけにした。コマンドは差分だけを持つ。

## 1. 主な型と公開 API

### 1.1 Core のオペレーション（`Editor.Core.Operations`）

| 型 | 役割 |
|---|---|
| `HumanoidPoseContext` | 変換器、`RigDescriptor`、休止姿勢をまとめたもの。オペレーションが受け取るのはこれだけなので、テストでは `TestRig` から作れる。 |
| `HumanoidPoseSampling.Sample(sampler, time, rest, overrides, layers)` | ドキュメント（と仮ポーズ）から Humanoid の姿勢を評価する。 |
| `IChannelSampler`、`DocumentChannelSampler`、`CompiledChannelSampler`、`ChannelPoseSampler` | チャンネルの評価器。`ChannelPoseSampler` は `IPoseSampler` の実装で、区間ベイクに使う。 |
| `InteractionCommit.Complete(doc, overrides, frame, autoKey, execute, id)`、`Complete(session, autoKey)`、`Cancel(sink)` | 連続操作を確定する共通の処理（§7.1）。オートキー ON なら Interaction 層の値をキーにしてコマンドを 1 つ実行する。ロック中・パススルーのトラックの分は仮ポーズに残す。オートキー OFF なら値を Pending へ移す。 |
| `FkRotateOperation` | Humanoid: `ComputeHumanoidRotation` / `ComputeHumanoidRotationDelta` は、そのボーンの Muscle だけを返す。範囲は -1〜1 に丸める。Hips の場合は RootT と RootQ を返す。`ComputeHipsTranslation` は RootT を返す。Generic: `ComputeGenericRotation` は既存の表現（Euler かクォータニオン）を保つ。Euler は今の値に最も近い角度を選ぶ。ほかに `ComputeGenericPosition` / `ComputeGenericScale`。 |
| `IkDragOperation` | 呼び出しの流れは `Begin(...)` → `Update(pos, rot?)` → `Complete(autoKey, execute or bus)` / `Cancel()`。`Update` では毎回、開始時の姿勢（ドキュメント + Pending）から `IkBaker` で解き直し、Interaction 層だけに書く。`IkHandle` は次の 10 種類: 両手・両足（TwoBone）、肘・膝のポール、`LookAt`、`Hips`（PelvisFollow、足と手の固定は任意）。設定は `IkDragSettings`。`GetHandlePose` はハンドルの表示位置を返す。 |
| `RangePinBakeOperation.Build(doc, pose, request, sampler, progress, ct)` / `Run(session, ...)` | 区間ピン留めベイク（P1-IK-08）。次の 3 つを 1 つの `CompositeCommand` にまとめる。<br>・トラックの追加<br>・キー<br>・`denani.protected` のマーカー（対象は書き込んだトラック）<br>キャンセルすると `ErrorKey = op.cancelled` になり、コマンドは作らない。誤差が許容値を超えると警告 `op.ikNotConverged` を出す。 |
| `MirrorOperation` | 次の 3 つの操作がある。どれも 2 回行うと元に戻る。<br>(a) `ComputeMirroredPose` / `MirrorCurrentFrame`: Humanoid と Generic の今のポーズを左右反転する。<br>(b) `ComputeMirrorPaste` / `MirrorPaste`: 片側の部位を反対側へ反転して写す。<br>(c) `BuildRange` / `MirrorRange`: 範囲内の左右のキーを入れ替える。<br>(a) と (b) は `ApplyValues` で仮ポーズかキーとして適用する。 |
| `GenericRigBuilder` / `GenericMirrorContext` | Transform の階層と初期値スナップショットから `BoneTopology` を作る。Generic のミラーに使う。 |
| `BackupOperations.RestoreToTarget(runtime, entry, out errorKey)` | バックアップを編集対象へ復元する。そのあとドキュメントを読み直し、履歴と仮ポーズを消す。 |

`Editor.Core.Session` に追加したもの:

- `HumanoidPoseService`（`IAvatarService`）と、そのファクトリ `[DenAniExtension("core.humanoidPose")]`。
- Humanoid のアバターでは、セッションの開始時（プレビューを始める前）に `ProxyPoseConverter` と `RigDescriptor` を作る。
- 取得は `HumanoidPoseService.Get(session)`。Rig の解析に失敗した場合、`Rig` は null になる（IK は使えないが FK は使える）。

L10n のキーは Core の `L10nTable` に追加した: `cmd.fkRotate`、`cmd.rangePinBake`、`cmd.mirrorPose`、`cmd.mirrorPaste`、`cmd.mirrorRange`、`op.cancelled`、`op.notHumanoid`、`op.ikUnavailable`、`op.ikNoEffector`、`op.invalidRange`、`op.ikNotConverged`、`backup.restoreFailed`。

### 1.2 UI 拡張契約（`Editor.UI.Extensibility`）

| 契約 | 用途 | 文脈 |
|---|---|---|
| `IPanelProvider` | ウィンドウ右側のタブ。`Id`、`TitleKey`、`Placement`、`Order`、`IsAvailable(session)`、`Create(PanelContext)` を持つ。 | `PanelContext` |
| `IToolbarItemProvider` | ツールバーの項目（`ToolbarSection.Left` / `Right`）。 | `PanelContext` |
| `ISceneTool` | Scene ビューのツール。同時に有効なのは 1 つだけで、「DenAni」オーバーレイで切り替える。`OnActivate`、`OnSceneGUI`、`OnDeactivate` を持つ。 | `ToolContext` |
| `ISceneOverlay` | Scene ビューの補助描画。Repaint のときに `Order` の順で描き、`Enabled` で ON/OFF する。 | `SceneOverlayContext` |
| `ITrackPresenter` | トラック行の表示を上書きする（表示名、色、ツールチップ、グループ名）。 | — |

登録のしかたは Core の拡張と同じ。実装に `[DenAniExtension("id", Order = n)]` を付け、引数なしのコンストラクタを用意する。`ExtensionRegistry` が TypeCache で見つける。一覧は `UiRegistry`（`GetPanels`、`GetToolbarItems`、`GetSceneTools`、`GetSceneOverlays`、`FindTrackPresenter`）で取り、テストでは `ExtensionRegistry.Override<IPanelProvider>(...)` で差し替える。

`PanelContext` の主なメンバー:

- 状態: `Session`、`Runtime`、`Document`、`Overrides`、`CurrentFrame`、`CurrentTime`、`AutoKey`、`Humanoid`（`HumanoidPoseService`）。
- `Execute(command)`: コマンドを実行する。
- `Run(result, removePending)`: オペレーションの結果を実行し、エラーと警告を通知する。
- `Report(result)`、`Notify(message)`: 通知する。
- `RequestSample()`: プレビューの再サンプリングを要求する。
- `event Changed(PanelChange)`: 変化の種類（Document / Time / Selection / Overrides / History / Save / Prefs）を通知する。
- `RegisterCleanup(action)`: パネルを作り直すときに呼ぶ後始末を登録する。

パネルを作り直す（タブの切り替え、セッションの変更、言語の変更）たびに、ウィンドウが新しい `PanelContext` を作り、古いものを Dispose する。

`ToolContext` の主なメンバー:

- 状態: `Session`、`Runtime`、`SceneView`、`Document`、`Overrides`、`CurrentFrame`、`CurrentTime`、`AutoKey`、`AvatarRoot`、`Animator`、`Humanoid`。
- `Execute`、`Run`: コマンドとオペレーションの結果を実行する。
- `CompleteInteraction()`: `InteractionCommit` で確定する。
- 座標の変換: `WorkspaceToWorld` / `WorldToWorkspace`（位置と回転）。作業領域の空間はアバターのルートの親の空間。
- `FindBone(path)`、`GetPath(transform)`、`RequestSample()`、`Repaint()`。

### 1.3 WP5（WP5b）での使い方の例

パネル:

```csharp
using Dennokoworks.DenAni.Editor.UI.Extensibility;
using Dennokoworks.DenAni.Model.Extensions;

[DenAniExtension("denani.panel.footIk", Order = 100)]
public sealed class FootIkPanel : IPanelProvider
{
    public string Id => "denani.panel.footIk";
    public string TitleKey => "features.footIk.title";   // L10n.Register で登録しておく
    public PanelPlacement Placement => PanelPlacement.Right;
    public int Order => 100;
    public bool IsAvailable(EditSession session) => session?.Avatar != null && session.Avatar.IsHumanoid;

    public VisualElement Create(PanelContext context)
    {
        var root = new VisualElement();
        var button = new Button(() =>
        {
            var result = FootIkOperations.Build(context.Document /* ... */);   // ロジックは WP5a のオペレーション
            context.Run(result);                                                 // 実行と通知
        }) { text = L10n.Get("features.footIk.bake") };
        root.Add(button);
        context.Changed += change =>
        {
            if ((change & PanelChange.Time) != 0) { /* 表示を更新 */ }
        };
        context.RegisterCleanup(() => { /* 外部のイベントの購読を外す */ });
        return root;
    }
}
```

Scene ツール:

```csharp
[DenAniExtension("denani.tool.collider", Order = 100)]
public sealed class ColliderTool : ISceneTool
{
    public string Id => "denani.tool.collider";
    public string TitleKey => "features.collider.tool";
    public int Order => 100;
    public void OnActivate(ToolContext context) { }
    public void OnDeactivate() { /* ドラッグ中なら Interaction を捨てる */ }

    public void OnSceneGUI(ToolContext context)
    {
        // 連続操作: context.Overrides.SetInteraction(values) → マウスを離したら context.CompleteInteraction()
        // 一回の操作: context.Run(SomeOperation.Build(context.Document, ...))
    }
}
```

補助描画（オニオンスキンなど）は `ISceneOverlay` を実装し、`Draw(SceneOverlayContext)` で `Handles` を使って描く。ツールが有効かどうかに関係なく、Repaint のたびに呼ばれる。

UI の文字列は `UiText`（`Editor.UI`）で登録している。WP5 の文字列は Features 側で `L10n.Register` するか、UI アセンブリに置くなら `UiText.EnsureRegistered` に足す。

### 1.4 ウィンドウ（`Editor.UI.Window`）

- `DenAniWindow`（メニュー Tools/DenAni/Animation Editor）。セッションが無いときは `TargetSelectView` を出す。アバター、クリップ（コントローラーのクリップか任意のクリップ）、編集のしかた（直接 / 派生 / 新規）と保存先を選べ、開始前の検査結果と、復旧できるジャーナルの一覧も表示する。
- セッションがあるときの構成:
  - ツールバー: 保存、別名で保存、自動保存、オートキー、Undo / Redo、拡張の項目、保存の状態、閉じる。
  - `TimelineView`: トラックリストと簡易ドープシート。
  - `CurveView`: 選択したトラックのカーブ。
  - `TransportBar`。
  - 右側のパネルのタブ。
  - ステータスバー。
- `TrackListModel` がトラック行を作る（UI に依存しないのでテストできる）。グループ分け:
  - Humanoid の Muscle: 部位ごと
  - Root と IK ゴール: それぞれ 1 つ
  - Transform、BlendShape など: パスごと
  - 拡張（`ITrackPresenter.GroupName`）が指定したグループ
- 絞り込みは `ViewFilter`（検索、Humanoid / Generic、選択のみ）と「キーありのみ」。
- ドープシートの操作:
  - キーのクリックで選択、Shift を押しながらで追加。グループ行ではメンバーのキーをまとめて選ぶ。
  - キーのドラッグで移動。離したときに `KeyOperations.Move` を実行する。
  - 空いたところのクリックで、その行を選んでフレームを移動する。ルーラーのドラッグでスクラブする。
  - キーボード: Delete で削除、K で選択したトラックにキー、← → でフレームを移動。
  - 拡大縮小は Ctrl + ホイール、横スクロールは Shift + ホイール。
- カーブビュー: キーをクリックで選び、縦にドラッグして離すと値を変える（`KeyOperations.SetKeyValue`）。

### 1.5 標準パネル（`Editor.UI.Panels`）

| Id | 内容 |
|---|---|
| `denani.panel.pose` | ポーズのパネル。<br>・Muscle のスライダー（部位ごと。開いたときに作る）<br>・指の一括操作（握り / 開き）<br>・部位のボタン（0 に戻す、反対側から反転コピー、トラックの選択）<br>・ポーズの左右反転 / コピー / 貼り付け<br>・キー範囲の左右反転 |
| `denani.panel.ik` | IK ツールの ON/OFF と設定、区間ピン留めベイク（進捗とキャンセル付き）。 |
| `denani.panel.blendShape` | SkinnedMeshRenderer ごとの BlendShape のスライダー。名前で絞り込める。 |
| `denani.panel.export` | Core の `ExportService` で書き出す（VRC SDK には依存しない）。 |
| `denani.panel.validation` | 保存時の検査器を今の内容で実行した結果、最後の保存の結果、通知を一覧にする。チャンネルのある項目はクリックでトラックを選び、Fix があれば修正ボタンを出す。 |
| `denani.panel.history` | DenAni の履歴。クリックした位置まで戻す・進める（`CommandBus.MoveTo`）。 |
| `denani.panel.backup` | バックアップの一覧と、復元・取り出し・削除。 |

スライダーは `PanelUtil.BindSlider` を使う。値の変更は Interaction 層に書き、ポインタを離したら `InteractionCommit` で確定する。キーボードで入力した場合はすぐ確定する。

### 1.6 Scene（`Editor.UI.Scene`）

- `SceneToolHost`: `duringSceneGui` から補助描画と有効なツールを呼ぶ。セッションが Active のときだけ動き、有効なツールの ID は SessionState に置く。
- `DenAniSceneOverlay`: Scene ビューの Overlay。ツールの切り替えと、ボーン表示の ON/OFF。
- `BoneDisplayOverlay`: ボーンを表示する（`DenAniUserPrefs.ShowBones`）。
- `SceneBones`: ボーンの一覧、選択、クリック用のボタン。ボーンを選ぶと、そのボーンのトラックも選択する。
- `SelectTool`、`FkTool`、`IkTool`:
  - FK は Humanoid と Generic の両方に対応する。Hips は移動ハンドルも出す。Esc で取り消す。
  - IK は両手・両足・ポール・注視点・腰のハンドル。クリックで選び、移動ハンドルで動かす。Esc で取り消す。
  - IK の設定は `IkToolState.Settings` に置く。
- `DenAniShortcuts`:
  - DenAni ウィンドウの文脈: Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z は DenAni の履歴を操作する。
  - Scene ビューの文脈: 同じキーを登録し、DenAni のツールが有効なときは DenAni の履歴へ、それ以外は `Undo.PerformUndo` / `PerformRedo` へ渡す。

## 2. 設計書からの逸脱と理由

- **Scene のショートカットで `IShortcutToolContext` を使っていない**:
  - Unity 2022.3 では `IShortcutToolContext` と `ShortcutManager.RegisterContext` が internal なので使えない。
  - 代わりに `[Shortcut(id, typeof(SceneView), ...)]` で登録し、DenAni のツールが有効なときだけ DenAni の履歴を操作する。それ以外のときは Unity の Undo に渡す。
  - Unity 6 で公開 API に切り替える場合は、`Core/Compat` に寄せること。
- **Hips の FK 回転は RootT と RootQ の両方を書く**: Unity の BodyPosition は重心なので、腰を回すと RootT も変わる。RootQ だけでは見た目が合わない。
- **ターゲットの選択は、モーダルのダイアログではなくウィンドウ内に表示する**: UI Toolkit の C# だけで組むため。
- **Generic のミラーの名前の規則**: `MirrorNameResolver` の既定の規則を使い、設定の `MirrorNamePattern` は反映していない。設定の書式と resolver の書式が違うため（§3 を参照）。
- **区間ベイクのマーカーの対象トラック**: 新しく追加するトラックの ID は、`ClipDocument.NextTrackIdValue` から予測する（作ったコマンドをすぐ実行する前提）。`ClipDocument` でなければ「すべてのトラック」を対象にする。
- **asmdef は変更していない**。

## 3. 未実装・制限事項

- UI は最小限:
  - ドープシートの範囲選択（矩形選択）、キーのスケール、コピーと貼り付けの UI、接線の UI は無い（Core の `KeyOperations` にはある）。
  - カーブビューは 1 トラックだけを表示し、接線は編集できない。
- ショートカットは Undo / Redo のほか、ウィンドウ内の Delete / K / ← → だけ。
- IK ハンドルは移動だけ。手足の回転は開始時の回転を保つ（`UseRotation` が ON のとき）。ハンドルの回転ギズモは無い。
- BlendShape のスライダーは、既定値として初期値スナップショットの値を使う。メッシュの数が多いと最初に開くときに時間がかかる。
- `MirrorNamePattern` の設定は Generic のミラーに反映していない。
- 書き出しパネルの上書き確認は `ExportService` の既定の動作に任せている。
- ウィンドウを開いたまま言語を切り替えると、UI 全体を作り直す（入力中の値は失われる）。

## 4. Unity 上で確認してほしい点

- メニュー Tools/DenAni/Animation Editor でウィンドウが開くこと。対象を選んで開始すると、ツールバー、タイムライン、カーブ、トランスポート、パネルが表示されること。
- スライダー（ポーズ / BlendShape）の挙動:
  - ドラッグ中はプレビューだけが変わり、履歴が増えないこと。
  - 離したときに履歴が 1 つ増えること（オートキー ON の場合）。オートキー OFF なら仮ポーズになること。
  - `PointerUp` を `TrickleDown` で拾っている。Slider の内部要素がポインタをキャプチャするため、親に届くかを確認してほしい。
- Scene ビューのオーバーレイ「DenAni」でツールを切り替えられること。FK と IK のハンドルのドラッグが、離したときに確定し、Esc で取り消せること。
- ショートカット:
  - DenAni ウィンドウにフォーカスがあるとき、Ctrl+Z が DenAni の履歴に効くこと。
  - Scene ビューでツールが「なし」のとき、Ctrl+Z が Unity の Undo になること。
  - Shortcut Manager で衝突の警告が出ないこと。
- Humanoid の FK で、回したボーン以外の Muscle が変わらないこと（テストは FakeHumanoidConverter で確認済み。実機の `ProxyPoseConverter` では未確認）。
- 区間ベイクの進捗バーとキャンセル。
- ドープシートで、ドラッグ中のキーの移動プレビューと、離したあとの選択の維持。

## 5. ビルド確認の結果

- `python BuildCheck~/buildcheck.py --tag wp4` → RESULT: OK
- `python BuildCheck~/buildcheck.py --tag wp4-novrc --no-vrc` → RESULT: OK
- Unity エディタでは実行していない（テストはコンパイルだけを確認した）。
- アーキテクチャテストへの影響: 新しい `IDocumentCommand` は無いので、`SerializeReferenceTypes.txt` は更新していない。UI は Features / VRC を参照しておらず、Core は UI を参照していない。`UNITY_6000` は使っていない。

## 6. ファイル一覧

Core（新規、一部は WP4 の途中で既にコミット済み）:

- `Scripts/Editor/Core/Operations/`: `PoseSampling.cs`、`InteractionCommit.cs`、`FkRotateOperation.cs`、`IkDragOperation.cs`、`RangePinBakeOperation.cs`、`MirrorOperation.cs`、`GenericRigBuilder.cs`、`BackupOperations.cs`
- `Scripts/Editor/Core/Session/HumanoidPoseService.cs`
- `Scripts/Editor/Core/Localization/L10nTable.cs`（キーを追加）

UI（新規）:

- `Scripts/Editor/UI/UiText.cs`
- `Scripts/Editor/UI/Extensibility/`: `UiContracts.cs`、`UiContexts.cs`、`UiRegistry.cs`
- `Scripts/Editor/UI/Window/`: `DenAniWindow.cs`、`TargetSelectView.cs`、`TimelineView.cs`（`TimelineScale`、`TimelineCommands` を含む）、`CurveView.cs`、`TransportBar.cs`、`TrackListModel.cs`
- `Scripts/Editor/UI/Panels/`: `PanelUtil.cs`、`PosePanel.cs`、`IkPanel.cs`、`BlendShapePanel.cs`、`ExportPanel.cs`、`ValidationPanel.cs`、`HistoryPanel.cs`、`BackupPanel.cs`
- `Scripts/Editor/UI/Scene/`: `SceneToolHost.cs`、`DenAniSceneOverlay.cs`、`SceneBones.cs`、`SceneTools.cs`、`DenAniShortcuts.cs`

テスト（新規）:

- `Tests/Editor/Core/PoseOperationsWp4Tests.cs`:
  - FK: ほかのボーンの Muscle が変わらない、目標の回転から Muscle を復元できる、Hips、Generic の Euler の連続性とクォータニオン
  - IK ドラッグ: Interaction 層だけに書く、確定で 1 コマンドになる、オートキー OFF なら Pending に移る、取り消し、注視とポール、ハンドルの位置
  - 区間ベイク: キーとマーカーが 1 回の Undo で戻る、マーカーの対象トラック、キャンセル、不正な指定
  - ミラー: 現在フレーム、仮ポーズを含む、反転ペースト、範囲の入れ替えと対合、相手のトラックの追加
- `Tests/Editor/UI/UiTests.cs`:
  - 標準パネル・ツール・補助描画の登録と順序、Override による差し替え、文字列の登録
  - `TrackListModel` のグループ分け・開閉・絞り込み
  - `PanelContext` のイベントと後始末
  - 選択トラックへのキー
  - 標準パネル・タイムライン・カーブ・トランスポートの構築
  - ボーンの選択
  - ウィンドウを開いて閉じる
