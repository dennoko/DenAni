# WP3 ハンドオフ: Editor.Core（IK に依存しない部分）

担当: hidrogen（前任のエージェントが API の上限で止まったため引き継いだ）
対象: `Scripts/Editor/Core`、`Tests/Editor/Core`
asmdef は変更していない。WP2 のファイル（`Scripts/Humanoid`、`Scripts/IK`、`Tests/Editor/Humanoid`、`Tests/Editor/IK`、`Tests/Editor/Shared`）には触れていない。

---

## 1. 主な型と公開 API

名前空間は `Dennokoworks.DenAni.Editor.Core.<フォルダ>`。

### 1.1 全体のつながり（WP4 / WP5 向け）

```
SessionService.Start(SessionStartRequest)            … 検査 → 編集対象の決定（直接 / 派生 / 新規）→ 開始時バックアップ
  └─ SessionHost（ScriptableObject, HideAndDontSave）  … EditSession をシリアライズしてドメインリロードをまたぐ
       └─ SessionRuntime（ISessionRuntime）           … 非シリアライズ。リロード後は SessionHost が作り直す
            ├─ EditSession                            … 合成の根。Document / Viewport / Avatar / History / Phase / SuspendReasons
            │    ├─ Commands（CommandBus）             … 変更はすべてここを通す: session.Execute(cmd) / Commands.Undo()
            │    └─ Compiler（DocumentCompiler）       … DocumentChanged で NotifyChanged 済み
            ├─ Lifecycle（SessionLifecycleController）… Suspend / Resume / Close。LifecycleEventHub が Unity のイベントから呼ぶ
            ├─ Preview（PreviewDriver）               … 専用 AnimationModeDriver + ClipPlayable → AnimationScriptPlayable<OverrideJob>
            ├─ AutoSave / JournalScheduler / Snapshots … Tick() で判定（EditorApplication.update に自動で接続）
            └─ Backup（BackupService）/ Journal（RecoveryJournal）
```

- 現在のセッション: `SessionService.Current`（EditSession）、`SessionService.CurrentRuntime`（SessionRuntime）。閉じると null。
- UI は `EditSession` の次のイベントを購読する: `DocumentChanged`（実行・Undo・Redo の後。コンパイラへの通知の後に呼ばれる）、`DocumentReplaced`、`Overrides.Changed`、`Viewport.Time.Changed`。
- プレビューの更新は自動。ドキュメント、上書き値、時刻が変わると `RequestSample()` が立ち、次の `Tick()` で 1 回だけサンプリングする。すぐに反映したいときは `SessionRuntime.SampleNow()`。
- 仮ポーズ（Pending / Interaction）は `session.Overrides.SetPending / SetInteraction`。ドラッグ中は Interaction、離したら Pending に移す（ChannelOverrideBuffer の規約。WP1 参照）。キーにするのは `CommitOverridesOperation.Run(session)`。
- 保存: `runtime.Save()`（手動）。自動保存は `DenAniUserPrefs.AutoSave` が true のとき、最後のコマンドから `DenAniProjectSettings.AutoSaveDelaySeconds`（既定 2 秒）後に保存する。Pending か Interaction があれば保存しない。結果は `runtime.LastSave`、`Saved` イベント、`SaveStatus`（Saved / Waiting / Unsaved / Paused）。失敗すると自動保存は Paused になり、手動保存が成功すると戻る。
- 通知: `runtime.Notified`（ValidationIssue）。保存の失敗やジャーナルの書き込み失敗。

### 1.2 Session（`Editor.Core.Session`）

| 型 | 要点 |
|---|---|
| `SessionService` | `Inspect(root, clip, mode)`（`start.*` のコード）、`Start(request)`、`Close(reason = User)`、`ResolveAvatarRoot(go)`、`GetClipSources(root)`、`DefaultDerivedPath(clip)`、`CreateDerivedClip`、`CreateNewClip`、`FindRecoverableJournals()`、`Recover(journalPath, avatarOverride, options)` |
| `SessionStartRequest` | `Avatar`（子でもよい。Animator の祖先に解決する）、`Clip`、`Mode`（Direct / Derived / NewClip）、`TargetPath`、`NewClipFrameRate`、`Options`、`ForceCloseExisting` |
| `SessionStartResult` | `Success`、`ErrorKey`、`ErrorDetail`、`Issues`、`Session`、`Runtime`、`StartBackup` |
| `EditSession` | `SessionId`、`Document`（読み取り専用）、`Viewport`、`Overrides`、`Avatar`、`History`、`TargetClip`、`TargetMode`、`Commands`、`Compiler`、`IsDirty`、`Execute(cmd)`、`ReplaceDocument(doc, clearHistory, markSaved)`、`SwitchTarget(clip, mode)` |
| `SessionRuntime` | 上の図のとおり。`SessionRuntimeOptions`（Backup、Journal、Time、Prompt、`HookEditorUpdate`、`EnablePreview`、`AutoSaveOverride`、`OwnerTag`）でテスト用に差し替えられる。`Save(isAuto)`、`SaveAs(path, switchTarget)`、`Tick()`、`RequestSample()`、`SampleNow()` |
| `AvatarContext` | `Capture(root)`（AnimationMode の前に呼ぶ）、GlobalObjectId、ScenePath、`IsHumanoid`、`HumanScale`、`InitialValues`、`RestoreInitialValues()`（救済コマンド）、付随サービス `GetService<T>()` / `SetService` / `BuildServices` / `DisposeServices` |
| `InitialValueSnapshot` | Transform（位置、回転、Euler、スケール）、`m_IsActive`、`m_Enabled`、BlendShape の開始時の値 |
| `ISessionPrompt` | `DialogSessionPrompt`（既定）、`FixedSessionPrompt`（テスト・自動化用） |
| 組み込みの拡張 | `AnimatorAvatarRootResolver`、`AnimatorControllerClipSourceProvider`、`AvatarStartValidator`（`start.inactive`、`start.optimizedHierarchy`、`start.genericAvatar`（Info）、`start.invalidAvatar`、`start.externalAnimationMode`）、`BindingTargetValidator` |

### 1.3 Lifecycle（`Editor.Core.Lifecycle`）

| 型 | 要点 |
|---|---|
| `SessionLifecycleController` | `Start()`、`Suspend(reason)`（入れ子。同じ理由の 2 回目は false）、`Resume(reason)`（集合が空になったら再開。アバターが消えていれば `Close(AvatarLost)`）、`Close(reason)`（キャンセル・保存失敗なら false）。イベント `PhaseChanged`、`Suspended`、`Resumed(reason, resumed)`、`Closed` |
| `LifecyclePolicyTable` | 理由ごとの処理（下表）。資源は Close で常にすべて破棄する |
| `LifecycleEventHub` | `[InitializeOnLoad]`。Unity のイベント → Suspend / Resume / Close。`Enabled`（テストで止める）、`PrefabOperationScope()`、`Suspend(reason)`（IDisposable のスコープ）、`ResumeFromExternalAnimationMode()`（「再開」ボタン用） |
| `ISessionRuntime` / `ILifecycleState` | コントローラが呼ぶ資源の操作と、状態の置き場（EditSession が実装） |

| 中断の理由 | 自動保存の確定 | ジャーナル | AM 停止 | プレビュー破棄 | サービス破棄 |
|---|---|---|---|---|---|
| AssemblyReload / PlayMode / PlayPreview | ○ | ○ | ○ | ○ | ○ |
| SceneSave / PrefabOperation | | | ○ | | |
| ExternalAnimationMode | ○ | ○ | ○ | | |

| 終了の理由 | 未保存の確認 | 自動保存の確定 | ジャーナル |
|---|---|---|---|
| User / SwitchTarget | ○ | | 削除 |
| AvatarLost | | | 残す |
| EditorQuit | | ○ | 残す |

### 1.4 Preview / Playables

| 型 | 要点 |
|---|---|
| `PreviewDriver` | `Sample(compiled or null, overrides, time)`（null なら前回のクリップのまま）、`Stop()`（AnimationMode を止めて記録したプロパティを元に戻す。グラフは残す）、`DisposeGraph()`、`Dispose()`、`UnsupportedOverrides`（Generic での Muscle など）、`IsAnimationModeActive`、`SampleCount` |
| `PreviewClipBuilder` | CompiledClip の差分を一時クリップ（HideAndDontSave、イベントなし）に反映する |
| `OverrideJob` / `OverrideJobBinder` | Muscle / Root / Transform / float プロパティの上書きを Animation Job で書く |
| `PlaybackClock` | 実時間の再生（範囲 [start, end] 両端を含む、ループ、速度） |
| `ManagedPlayableGraph` | `Create(name, animator, mode, ownerTag)`、`LiveCountFor(tag)`、`DisposeAll(tag)`、`DisposeEverything()`、`DetectAndDisposeLeaks(context)`、`DescribeLive()`。**Features が独自のグラフを作るときは必ずこれを使い、ownerTag にセッションのタグ（既定 `ManagedPlayableGraph.SessionOwnerTag`）を渡すと Close で一括破棄される** |

### 1.5 ClipIO / Export

| 型 | 要点 |
|---|---|
| `BindingClassifier` | `Classify(EditorCurveBinding, context)` / `Categorize(ChannelId)`（Transform、BlendShape、Active、Material（Passthrough）など）、`TryGetEditorBinding(ChannelId, out binding)` |
| `ClipReader` | `Read(clip, avatarRoot = null)` → `ClipReadResult`（Document、Bindings、Issues: `clip.missingPath`、`clip.humanoidBoneTransform`、`clip.offFrameKeys`、`clip.duplicateChannel`）。`ToCurve`、`ReadSettings`、`ReadEvents` |
| `ClipWriter` | `Write(target, compiled)`（初回は全書き、以降は差分）、`Reset()`、`IsWritable(clip, out reason)` |
| `CompiledClipApplier` | `WriteFull`、`WriteDiff`、`ToAnimationCurve` |
| `ExportService` | `Profiles`、`FindProfile(id)`、`CreateOptions(avatar, excludeForeign)`、`Validate(request)`、`Export(request)`、`ExportSession(session, profile, folder, baseName, excludeForeign)`。上書き時は `ExportOverwrite` としてバックアップし GUID を保つ。`ProtectedAssetPath`（編集中のクリップ）は上書きしない |
| プロファイル | `vrc.action`、`vrc.fx`、`vrc.gesture`、`vrc.split`（`ExportProfileBase` を継承すれば追加できる） |
| `ChangedPropertyList` / `ResetClipBuilder` | WD 用の変更プロパティ一覧と、初期値スナップショットからのリセット用クリップ |

### 1.6 Persistence

| 型 | 要点 |
|---|---|
| `BackupService` | `Backup(clip, reason, sessionId)`、`List(guid)`（新しい順）、`HasStartBackup(guid, sessionId)`、`Restore(entry, target, sessionId)`（GUID を保ち、直前の状態を `BeforeRestore` として残す）、`ExtractAsNew(entry, destAssetPath)`（新しい GUID のアセットのパス）、`Delete(entry)`、`Prune(guid)`。保持数は ProjectSettings（テストでは `*Override`） |
| `RecoveryJournal` | `Write`（一時ファイル → 置き換えの原子的な書き込み）、`Load`（壊れていれば `.corrupt` に改名）、`ListPending()`、`Delete`、`GetPath`、`MarkCorrupt` |
| `AutoSaveScheduler` / `JournalScheduler` / `SnapshotTimer` | 時刻は `ITimeSource`（`EditorTimeSource` / `ManualTimeSource`）。判定だけを持ち、実行は SessionRuntime |
| `AtomicFile` | 原子的な書き込みの共通処理 |

### 1.7 Operations（`Editor.Core.Operations`）

すべて「コマンドを作るだけ」で、実行は `OperationRunner.Run(session, result)` か `session.Execute(result.Command)`。結果は `OperationResult`（`Command`、`ErrorKey`、`Warnings`（`op.lockedTrack`、`op.passthroughTrack`）、`NeedsConfirmation` / `ConfirmationKey` / `ConfirmationArgs`、`CommittedChannels`、`Executed`）。

| 型 | 要点 |
|---|---|
| `CommitOverridesOperation` | `Build(doc, values, frame, channels)`、`Run(session, channels)`（実行後、登録したチャンネルを Pending から外す）。既存キーの接線モードは保つ。Undo 1 回で戻る |
| `PastePoseOperation` / `PoseClipboard` | `SamplePose`、`Copy(session)`、`Paste(session, asKeys)`（仮ポーズとして / キーとして。ラベル `cmd.pastePose`） |
| `SetClipLengthOperation` | 短くしてキーがはみ出すときは `NeedsConfirmation`（`op.keysBeyondLength`）。`confirmed: true, trimKeys: true` で削除も行う |
| `KeyOperations` | `Move`、`Scale`、`Duplicate`、`Delete`、`Copy` / `Paste`（無いトラックは追加）、`SetTangentMode(side)`、`SetBroken`、`SetKeyValue`、`SnapToFrame`、`AllOffFrameKeys`。ロック中のトラックには新しい時刻のキーを作らない |

### 1.8 拡張の登録（`Editor.Core.Extensibility`）

- 実装クラスに `[DenAniExtension("my.id", Order = n)]` を付け、引数なしのコンストラクタを用意する。`TypeCache` で見つかり、`ExtensionRegistry.GetAll<T>()` に Order 順で入る。
- 対象の契約: `IValidator`（`Stages` で Start / Save / Export）、`IExportProfile`、`IAvatarRootResolver`、`IClipSourceProvider`、`IPlayPreviewHook`、`IAvatarServiceFactory`（WP4 の姿勢変換器や RigDescriptor はこれで AvatarContext に付ける。Suspend で破棄、Resume で作り直される）。
- 実行時の追加は `ExtensionRegistry.Register<T>(instance, order, id)` / `Unregister<T>`。テストでは `using (ExtensionRegistry.Override<T>(...))`。
- 検査器の例外は `ValidationRunner` が捕まえて `validator.failed`（Warning）にする。

### 1.9 Settings / Localization

- `L10n.Get(key)`、`L10n.Format(key, args)`（InvariantCulture）、`L10n.Current`、`L10n.Changed`（言語が変わったときだけ）、`L10n.Register(key, ja, en)`。訳が片方しかなければもう片方、どちらも無ければキーを返す。
- UnityEditor にも `L10n` があるので、`using UnityEditor;` と `using ...Localization;` を両方書くファイルでは `using L10n = Dennokoworks.DenAni.Editor.Core.Localization.L10n;` を書く。
- `DenAniUserPrefs`（EditorPrefs。`Store` を `MemoryPrefsStore` に差し替えられる）、`DenAniProjectSettings`（ScriptableSingleton）、`DenAniSettingsProvider`。

---

## 2. 設計書からの逸脱と理由

- `Scripts/Editor/Core/AssemblyInfo.cs` を追加した（`InternalsVisibleTo("Dennokoworks.DenAni.Tests.Editor")`）。テストから `L10n.ResetLanguageForTests` などの internal を使うため。asmdef は変えていない。
- `BackupService.List()` の並び: 同じ秒に作ったバックアップは作成時刻が同じになる（ファイル名の秒単位の時刻から復元するため）ので、ファイル名の長いほう（`-1` などの連番付き＝後から作ったもの）を先にするようにした。元のままだと同じ秒の 2 つの順番が不定で、保持数の整理で新しいほうを消すことがあった。
- `BackupService.ExtractAsNew` と `SessionService.CreateDerivedClip` / `CreateNewClip`: `AssetDatabase.GenerateUniqueAssetPath` は存在しないフォルダのパスに空文字列を返すことがあるので、先に `AssetDatabase.CreateFolder` でフォルダを作ってから一意のパスを作るように順番を直した。空が返ったら例外（ExtractAsNew は null）にする。
- それ以外の WP3 の項目（Compat、Extensibility、Session、Lifecycle、Playables、Preview、ClipIO、Export、Persistence、Settings、Localization、Operations）は前任の実装が揃っており、TODO や未実装のメソッドは無かったので、上の修正以外は変えていない。

---

## 3. 未実装・制限事項

- `StopAnimationMode(ownDriverOnly)` は常に自分のドライバだけを止める（引数は意味を持たない。ポリシー表もすべて ownDriverOnly = true）。
- Resume(SceneSave / PrefabOperation) でも `BuildAvatarServices` が呼ばれる。既にあるサービスは作り直さない（`BuildServices` が型で重複を飛ばす）ので害は無いが、サービスを作り直したいときは Suspend 側で破棄するポリシーにする必要がある。
- `OverrideJobBinder` の内部のタプルは `(slot, bit, kind)` という名前だが、2 番目は軸（axis）を持っている。動作は正しいが名前が紛らわしい。
- `KeyOperations` の Retime（移動・拡大縮小・スナップ）で、ロック中で飛ばしたトラックのキーも Undo 時の選択ヒント（oldRefs）に入る。表示のヒントだけで、ドキュメントには影響しない。
- IK に依存する部分（IK ゴールの上書きのプレビュー、ベイク）は WP4。`UpdateOverrides` は IkGoal チャンネルを飛ばしている。

---

## 4. Unity 上で確認してほしい点

コンパイル確認しかしていないので、次は Unity の Test Runner（EditMode）で確認してほしい。

1. `PreviewDriverTests` / `SessionRuntimeTests`: Avatar を持たない Generic の Animator を、PlayableGraph + `AnimationMode.SamplePlayableGraph` で動かせるか（位置、BlendShape、`m_IsActive`、`m_LocalRotation.*` の曲線）。`Stop` で元の値に戻るか。上書きを外したとき、曲線のある Transform の他の軸が初期値に戻るか（`Sample_AppliesOverrides_OnTopOfCurves`）。
2. `EditingSession_DoesNotPolluteTheScene`: 編集・上書き・キー登録・再生・終了の後で、シーンの値が開始前と一致するか（非汚染）。
3. `BackupAssetTests.Restore_*`: `Restore` の ImportAsset の後、メモリ上の AnimationClip が新しい内容になっているか。
4. `ClipIOTests.RoundTrip_*`: `AnimationUtility` の接線モードと Broken が往復で保たれるか（Unity のバージョンで扱いが違うことがある）。
5. `SessionServiceTests`: 開いているセッションがあれば Ignore する（ユーザーのセッションを閉じないため）。セッションを閉じてから実行してほしい。`LifecycleEventHub.Enabled` はテスト中だけ false にして戻す。
6. AnimationMode をほかのツールが使っているときは、プレビュー系のテストは Ignore になる。

テストの決まり: 一時アセットは `Assets/__DenAniTestTemp/` に作り、`CoreTestBase` の TearDown でフォルダごと消す。バックアップとジャーナルは OS の一時フォルダに作る。時刻は `ManualTimeSource`。グラフは一意の ownerTag で作り、TearDown で `DisposeAll(tag)` する。

---

## 5. ビルド確認の結果

| コマンド | 結果 |
|---|---|
| `python BuildCheck~/buildcheck.py --tag wp3 --only Editor.Core Tests.Editor` | RESULT: OK（エラー 0、警告 0） |
| `python BuildCheck~/buildcheck.py --tag wp3-novrc --no-vrc --only Editor.Core Tests.Editor` | RESULT: OK（エラー 0、警告 0） |

Tests.Editor は WP2 のテストと同じアセンブリで、確認の時点では WP2 のファイルも含めてエラーは無かった。

アーキテクチャテスト: Core と Tests/Editor/Core に `[SerializeReference]` の型や `IDocumentCommand` / `IDocumentExtension` / `IBakeStage` の実装を追加していないので、`SerializeReferenceTypes.txt` は更新していない。`UNITY_6000` は Compat の外に書いていない。

---

## 6. ファイル一覧

変更:
- `Scripts/Editor/Core/Persistence/BackupService.cs`（同じ秒のバックアップの並び、ExtractAsNew のフォルダ作成）
- `Scripts/Editor/Core/Session/SessionService.cs`（派生・新規クリップのフォルダ作成の順番）

追加:
- `Scripts/Editor/Core/AssemblyInfo.cs`
- `Tests/Editor/Core/CoreTestUtil.cs`（`CoreTestBase`: 一時アセット・一時フォルダ・オブジェクトの後始末、Generic のテスト用アバター `GenericAvatar`、チャンネルと曲線のヘルパー、ドキュメントの許容誤差つき比較）
- `Tests/Editor/Core/ClipIOTests.cs`（16）: BindingClassifier、読み込み、往復（曲線、接線モード、Broken、ラップ、イベント、設定、PPtr）、Passthrough、差分保存と GUID、書き込み可否
- `Tests/Editor/Core/ExportTests.cs`（15）: 各プロファイルの計画と検査、Split、WD 用一覧、書き出し（上書きとバックアップ、保護、一意のパス）、リセット用クリップ
- `Tests/Editor/Core/PersistenceTests.cs`（37）: バックアップ（命名、保持数、開始時の保護、定期、復元で GUID 保持、取り出し）、AtomicFile、ジャーナル（往復、壊れたファイル → `.corrupt`）、自動保存の判定（Pending / Interaction で保存しない、2 秒の待ち、再開）、SnapshotTimer、JournalScheduler
- `Tests/Editor/Core/LifecycleTests.cs`（21）: 偽の ISessionRuntime で Start、Suspend の入れ子、理由ごとのポリシー、Resume でアバター喪失、Close の確認（キャンセル・破棄・保存・保存失敗）、EditorQuit、例外の続行
- `Tests/Editor/Core/SessionRuntimeTests.cs`（26）: PreviewDriver（サンプリングの反映と Stop での復元、上書き、Generic での Muscle 非対応、グラフの再構築）、PreviewClipBuilder、SessionRuntime（Tick でのサンプリング、Close でグラフのレジストリが空、リロード・シーン保存の中断と再開、非汚染、自動保存、ジャーナル、定期スナップショット、付随サービス、初期値の復元）、SessionService（検査、直接・派生の開始）
- `Tests/Editor/Core/OperationsTests.cs`（33）: CommitOverrides、PastePose、SetClipLength、KeyOperations
- `Tests/Editor/Core/InfrastructureTests.cs`（17）: L10n、DenAniUserPrefs、ExtensionRegistry、ValidationRunner、ManagedPlayableGraph、PlaybackClock

（括弧内はテストケースの数。合計 165）
