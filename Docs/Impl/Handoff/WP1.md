# WP1 ハンドオフ: Model と MuscleMap

担当: hidrogen
対象: `Scripts/Model`、`Scripts/Humanoid`（MuscleMap.cs、HumanChannels.cs）、`Tests/Editor/Model`、`Tests/Editor/Humanoid`、`Tests/Editor/Architecture`
asmdef は変更していない。WP1 の外のフォルダ（`Scripts/IK`、`Scripts/Editor/*`）には触れていない。

---

## 1. 主な型と公開 API

名前空間は `Dennokoworks.DenAni.Model.<フォルダ>` と `Dennokoworks.DenAni.Humanoid`。

### 1.1 Channels（`Model.Channels`）

| 型 | 要点 |
|---|---|
| `ChannelKind` | `None / Muscle / Root / IkGoal / Binding` |
| `PoseComponent` | `TX, TY, TZ, QX, QY, QZ, QW`（Root と IK ゴールの成分） |
| `ChannelId` | `[Serializable]` 構造体。`Muscle(i)`、`Root(PoseComponent)`、`IkGoal(AvatarIKGoal, PoseComponent)`、`IkGoalFromIndex(0..27)`、`ForBinding(path, Type or typeName, property)`。`ToStableString()` / `TryParse` / `Parse`。等値、ハッシュ、`CompareTo`（Kind → Index → Binding の順）を持つ |
| `BindingKey` | path、型名、プロパティ名。型名は `"FullName, AssemblyName"` に正規化する（Version などは捨てる）。`ResolveType()`、`IsTransform`、`IsGameObject`、`IsBlendShape`、`IsActiveToggle` |
| `HumanoidChannelNaming` | Muscle 95 個の HumanTrait 名とクリップ名の表（Model は Humanoid を参照できないためここに置いた）。`GetHumanoidPropertyName(ChannelId)`、`TryParseHumanoidProperty("RootT.x" など)` |
| `ChannelValues` / `IReadOnlyChannelValues` | ChannelId → float。Unity でシリアライズできる（並列リストに変換して保存する） |

安定文字列の例:

```
muscle:Left Arm Down-Up
muscle:LeftHand.Index.1 Stretched     // 指はクリップ名の表記（TryParse は HumanTrait 名も受け付ける）
root:T.x / root:Q.w
ikgoal:LeftFootT.x
bind:Armature/Hips|UnityEngine.Transform, UnityEngine.CoreModule|m_LocalPosition.x   // '\' と '|' は '\' でエスケープ
```

### 1.2 Document（`Model.Document`）

| 型 | 要点 |
|---|---|
| `TangentMode` | `Free=0, Auto=1, Linear=2, Constant=3, ClampedAuto=4`（`AnimationUtility.TangentMode` と同じ値） |
| `Key` | `[Serializable]` 構造体。Time、Value、In/OutTangent、In/OutWeight、WeightedMode、Left/RightTangentMode、Broken、Ease。`new Key(t, v)` は両側 ClampedAuto。`ToKeyframe()`、`FromKeyframe(kf, left, right, broken)`、`ToUnityTangentModeBits()` / `DecodeUnityTangentModeBits()`（Unity と同じビット配置） |
| `KeyEase` | Phase 3 のために用意したもの（`None` / `CubicBezier`）。評価には使わない |
| `TangentRules` | `UpdateTangents(keys, i)`、`UpdateTangentsAround(keys, i)`、`UpdateAllTangents(keys, includeFree)` |
| `Curve` / `IReadOnlyCurve` | キーのリストとラップモード（既定は ClampForever）。`AddKey`（同じ時刻にキーがあれば -1）、`SetKey`（置き換え）、`MoveKey`（移動先にキーがあれば時刻は元のまま）、`RemoveKey(s)`、`SetKeys`（安定ソート）、`FindKeyIndex(t, tol=1e-5)`、`SetTangentModes`、`Evaluate`。**キーを編集しても接線は自動で再計算しない**。必要なら呼び出し側が `UpdateTangentsAround` / `UpdateAllTangents` を呼ぶ |
| `TrackId` / `KeyRef` | TrackId は 1 以上の int。削除しても再利用しない |
| `Track` / `IReadOnlyTrack` | Id、Channel、Curve、Locked、Passthrough、CustomGroup |
| `TrackGroup`、`TrackGroupRules` | グループはトラックから**導出**する（§2 を参照）。`TryClassify`、`TryGetSiblings`（クォータニオンなら xyzw の 4 チャンネル） |
| `RangeMarker` | 不変。`RangeMarkerTags.Protected = "denani.protected"`。TrackIds が空なら全トラックが対象 |
| `ClipSettingsData`、`AnimationEventData`、`ObjectReferenceTrack`、`FrameMath` | クリップの設定、イベント、ObjectReference カーブ（保持するだけ）、フレームと時刻の変換 |
| `ClipDocument` / `IReadOnlyClipDocument` | 唯一の正本。`Revision` は変更のたびに増える。`Clone()`（深いコピー）、`ContentEquals(other, out diff)` |

`ClipDocument` を直接変更するメソッド（`AddTrack`、`SetKeys` など）は、ロード時とテストのためのものである。**編集は必ずコマンド経由で行う**（以下）。

### 1.3 Commands（`Model.Commands`）

```csharp
var doc = new ClipDocument(60f, 120);
var bus = new CommandBus(doc, new History());
bus.DocumentChanged += e => compiler.NotifyChanged(e.Changes);   // コンパイラに変更を伝える

bus.Execute(new AddTrackCommand(ChannelId.Muscle(39), curve));
bus.Execute(SetKeysCommand.Create(doc, trackId, newKeys, interactionId: "drag-42"));  // 同じ interactionId は 1 項目にマージされる
bus.Execute(new CompositeCommand("cmd.ikBake", "ik-1").Add(cmdA).Add(cmdB));
bus.Undo(); bus.Redo(); bus.MoveTo(0); bus.MarkSaved(); bool dirty = bus.IsDirty;
```

- `IDocumentCommand`: `Apply(ctx)`、`Revert(ctx)`、`TryMerge(next)`、`EstimatedBytes`、`AfterApply` / `AfterRevert`（`ViewHint`）。新しいコマンドは `DocumentCommandBase`（`[Serializable]`）を継承し、マージは `TryMergeCore` で書く（同じ空でない InteractionId のときだけ呼ばれる）。`CompositeCommand` の子としてのマージは `TryMergeAsChild`。
- `IDocumentMutationContext`: `SetKeys`、`SetWrapModes`、`AddTrack`、`InsertTrack`、`RemoveTrack`（`RemovedTrack` を返す）、`SetTrackLocked`、`SetLength`、`SetMarkers`、`SetEvents`、`SetSettings`、`GetExtension`（取得するだけで「変更あり」になり、ロールバック用に複製を取る）、`SetExtension`。変更は `ChangeSet` に記録される。
- 標準コマンド: `SetKeysCommand`、`AddTrackCommand`、`RemoveTrackCommand`、`SetTrackLockCommand`、`SetLengthCommand`、`SetMarkersCommand`（`AddMarker` / `RemoveMarker`）、`SetEventsCommand`、`SetClipSettingsCommand`、`SetExtensionCommand`、`CompositeCommand`。
- `CommandBus`: 実行中に例外が出たら、その実行の変更をすべてロールバックして例外を投げ直す。ChangeSet が空なら履歴に積まない（`Execute` は false を返す）。`DocumentChanged` の中からの再入は `InvalidOperationException`。購読者の例外は `Debug.LogException` で記録し、ほかの購読者には通知を続ける。
- `History`: `[Serializable]`（コマンドは `[SerializeReference]`）。上限は件数 200、128 MB（`EstimatedBytes` の合計）。上限を超えたら古い項目から捨てる（最低 1 件は残す）。保存位置（`SavedIndex`）が捨てられたり、Redo 側で切り捨てられたりしたら `Unreachable`（常に Dirty）になる。保存位置をまたぐマージはしない。

### 1.4 Compilation（`Model.Compilation`）

```csharp
var compiler = DocumentCompiler.CreateDefault(doc, additionalStages);   // SourceStage と FinalizeStage は自動で入る
compiler.NotifyChanged(changeSet);              // CommandBus.DocumentChanged から呼ぶ
CompiledClip clip = compiler.Compile(CompileMode.Preview);   // 差分（キャッシュが無ければ全部）
clip.ChangedChannels;                          // 今回変わったチャンネル
compiler.VerifyIncrementalMatchesFull(CompileMode.Save);      // デバッグ用: 差分と全再コンパイルの一致
```

- `IBakeStage`: `Phase`、`OrderInPhase`、`RunsIn(mode)`、`MapDirty(state, dirtyIn, dirtyOut)`、`Execute(state, dirty)`。`dirtyOut` には最初から `dirtyIn` が入っているので、ステージは書き換える下流のチャンネルを足すだけでよい。`Execute` は `dirty` のチャンネルだけを書き換える（`state.Set` / `state.Remove`）。`state` には前のステージの出力が入っている。
- 同じ (Phase, OrderInPhase) のステージや、未定義の Phase のステージは `ArgumentException` になる。
- キャッシュはモードごと、ステージごとに持つ。`NotifyChanged` は全モードの保留中の変更に加わる。FrameRate の変更と `ChangeSet.FullReset()` では全再コンパイルになる。
- `FinalizeStage`:
  - クォータニオングループの符号を連続化する（累積の反転。Free の接線は符号を反転し、自動接線は再計算する）。
  - 成分が欠けているか、キーの時刻が揃っていなければ連続化はせず、`compile.quaternionKeysMisaligned` の警告を出す。
  - Euler は ±180° を超える差をなくすように 360° 単位でずらす。
  - `GameObject.m_IsActive` は Constant に強制する。
  - `KeyEase` が None 以外なら `compile.easeUnsupported` の警告を出す（エルミートのまま通す）。
  - Passthrough のカーブには触れない。

### 1.5 Viewport（`Model.Viewport`）

- `ChannelOverrideBuffer`（`IChannelOverrideSink`）: 層は Interaction（ドラッグ中。シリアライズしない）と Pending（未登録の仮ポーズ。シリアライズする）。評価順は Interaction → Pending → カーブ。
  - 主なメソッド: `TryGetOverride`、`Resolve`、`ApplyTo`、`CommitInteractionToPending`、`RemovePending(channels)`（キー登録後に呼ぶ）。
  - `BeginBatch()` を使うと、変更イベントを 1 回にまとめる（入れ子にできる）。
- `SelectionState`、`TimeState`（`SetFrame(frame, maxFrame)` は値が変わったら true を返す）、`ViewFilter`、`ViewportState`（これらをまとめたもの。`[Serializable]`）。

### 1.6 Serialization（`Model.Serialization`）

```csharp
var dto  = JournalConverter.CreateJournal(doc, overrides.Pending, avatarRef, sessionId);
string json = JournalSerializer.Default.ToJson(dto);
var read = JournalSerializer.Default.TryRead(json);          // 例外は外に出さない。古いスキーマは移行する
var restored = JournalConverter.Restore(read.Journal);        // 例外は外に出さない。壊れた項目は Warnings に入る
```

- `RecoveryJournalDto.CurrentSchemaVersion = 1`。∞ と NaN は `KeyDto.nonFinite` のビットで保存する。
- 移行は `IJournalMigrator { From, To, Migrate(json) }` を `new JournalSerializer(migrators)` に渡す。組み込みの移行は今は無い（`JournalSerializer.BuiltInMigrators()`）。
- 拡張は typeId で解決する（`ReflectionExtensionTypeResolver.Default`）。解決できないものや復元に失敗したものは、`UnknownDocumentExtension` として生の JSON のまま保持し、次に保存するときもそのまま書く。

### 1.7 Extensions（`Model.Extensions`）

- `IDocumentExtension`: `TypeId`、`SchemaVersion`、`ToJson()`、`CloneDeep()`。`IRestorableDocumentExtension` は独自の復元処理（`RestoreFromJson(json, version)`）を持つ。どちらも持たなければ `JsonUtility.FromJsonOverwrite` で復元する。
- `[DenAniTypeId("layers")]` を必ず付ける。値は `TypeId` と同じにする。
- `[Serializable]` にし、引数なしのコンストラクタ（private でもよい）を持たせる。
- `DenAniExtensionAttribute`（Id、Order、Enabled）は機能登録用に用意しただけで、まだ使っていない。

### 1.8 Humanoid（`Dennokoworks.DenAni.Humanoid`）

- `MuscleMap`: `All`、`Get(i)` は `MuscleInfo`（Index、TraitName、ClipName、Bone、Part、Side、MirrorIndex、MirrorSign、Channel）を返す。
  - 関連メソッド: `GetMusclesOfBone`、`GetMusclesOfPart`、`GetPartOfBone`、`GetMirrorBone`、`GetMirrorPart`、`GetDefaultMin/Max`（HumanTrait）、`GetDof`（HumanTrait.MuscleFromBone の逆引き）。
  - ミラー: 左右の Muscle は名前の Left/Right を入れ替え、符号は +1。中央の Muscle は自分自身で、名前が "Left-Right" で終わるもの（Spine Left-Right、Twist、Tilt、Turn、Jaw Left-Right など）は符号 −1。
- `HumanChannels`: Root と IK ゴールのチャンネルの一覧と定数、`GetClipPropertyName` / `TryParseClipProperty`。
  - `TryGetMirror(ch, out mirrored, out sign)`: RootT.x、RootQ.y、RootQ.z は −1。IK ゴールは左右を入れ替え、符号は Root と同じ。Binding は false。

---

## 2. 設計書からの逸脱と理由

1. **Muscle 名の表を Model に置いた**（`HumanoidChannelNaming`）。`ChannelId` の文字列表現（`muscle:<クリップ名>`）には Muscle 名が必要だが、Model は Humanoid を参照できない。MuscleMap はこの表を土台にして、ボーン、部位、ミラーを足す。HumanTrait の名前と並び順に一致することは、Humanoid のテストで HumanTrait と比べて確かめる。
2. **`ChannelId` は `readonly struct` ではなく、private な `[SerializeField]` フィールドを持つ構造体にした**。Unity は readonly フィールドをシリアライズできないためである。外からは変更できない。
3. **TrackGroup はリストとして持たず、トラックから導出する**。自動のグループは `TrackGroupRules` が決め、ユーザー定義のグループは `Track.CustomGroup` で表す。グループのコマンドと ID の採番が要らなくなり、Undo とずれることも無い。グループの一覧は ID の順に並べる。メンバーは、自動のグループなら成分の順、ユーザー定義のグループならトラックの順に並べる。
4. **`IDocumentMutationContext` に操作を足した**。足したのは `SetWrapModes`、`InsertTrack`（Redo と RemoveTrack の Revert で同じ ID と位置に戻すため）、`SetTrackLocked`、`SetEvents`、`SetSettings`、`SetExtension`。`RemoveTrack` は `RemovedTrack`（トラックと位置）を返す。
5. **標準コマンドを足した**: `SetTrackLockCommand`、`SetEventsCommand`、`SetClipSettingsCommand`、`SetExtensionCommand`、基底クラスの `DocumentCommandBase`。
6. **History の所有者は CommandBus**（設計どおり）。`Push`、`StepBack`、`StepForward` は internal で、外からは `CommandBus` を通して操作する。
7. **ClipDocument の拡張は typeId の順に並べて保持する**。削除して元に戻しても順序が変わらず、`ContentEquals` とジャーナルの出力が決定的になる。
8. **`[SerializeReference]` で保持される型の一覧**（§18.2）を、WP1 の範囲を超えて実装した。`Tests/Editor/Architecture/SerializeReferenceTypes.txt` を基準の一覧とする。コマンドや拡張を足したら、この一覧を更新すること（テストが差分を表示する）。テキストファイルなので Unity が `.meta` を生成する。

---

## 3. 未実装・制限事項

- **自動接線の規則は再構成したもので、Unity のソースで確かめたものではない**。Unity の実装はネイティブで、公開されたソースが見つからなかった。
  - ClampedAuto: 端のキーは 0。中間のキーは、前後の差の符号が違うか一方が 0 なら 0、そうでなければ中心差分 `(v_next − v_prev) / (t_next − t_prev)` を `3 × min(|左の傾き|, |右の傾き|)` で制限した値。
  - Auto: 中間のキーは左右の傾きの平均。**端のキーは 0 にしたが、Unity の旧来の Auto（SmoothTangents）は端で隣のキーへの傾きを使う可能性がある**。
  - Linear は隣のキーへの傾き、Constant は +∞。Free は Broken でなければ out = in。
  - **左右でモードが違うキー**は、自分の側だけを更新する。Unity（旧 C# 実装の記憶では）は、Auto の計算で両側を上書きしたり、古いキーの値を書き戻したりしている可能性がある。
  - いずれも `UnityCurveParityTests` で Unity と比べる。合わなければ `TangentRules` を Unity に合わせて直す（失敗メッセージにキーの一覧を出す）。
- **評価器**: Unity と同じ評価規則（エルミート、重み付きベジェ、片側が ∞ の区間は定数、Loop / PingPong）を実装した。重み付き区間は、ニュートン法と二分法で時間からパラメータを求めている。Unity との誤差の許容値は 1e-4。
- **Euler の連続化はチャンネルごと**に行う（x、y、z を組み合わせた最短経路の選択はしない）。
- **クォータニオンの連続化は、4 成分のキーの時刻が揃っているときだけ**行う（許容差 1e-6）。揃っていなければ警告を出すだけにした。
- **`KeyEase` は評価にもコンパイルにも使わない**（警告を出すだけ）。
- **ジャーナルに保存しないもの**: ObjectReference カーブ、イベントのオブジェクト参照の引数、加算の参照ポーズのクリップ。いずれも元のアセットに残っている前提である。
- 古いスキーマの固定サンプル（§18.1）は、まだ古いスキーマが無いので用意していない。移行のテストは、架空のスキーマ 0 の JSON をテストの中に書いて行う。スキーマ 2 を作るときは、スキーマ 1 の JSON をテストデータとして残すこと。
- `DocumentCompiler` は `NotifyChanged` で伝えられた変更しか反映しない。コマンドを通さずにドキュメントを変えたら、`InvalidateAll()` を呼ぶこと。
- `ReflectionExtensionTypeResolver.Default` は、最初に使ったときに全アセンブリを走査してキャッシュする（`ResetDefault()` で捨てられる）。
- アーキテクチャテストは、ソースの無いアセンブリ（IK、Core、UI、Features、VRC）の検査を Ignore にする。各 WP が実装を入れると、自動的に検査されるようになる。

---

## 4. Unity 上で確認してほしい点

1. **`UnityCurveParityTests`**（最重要）: `AnimationCurve.Evaluate` との一致（重み付き、Constant、ラップモード）と、`AnimationUtility.SetKeyLeft/RightTangentMode` が出す接線との一致（モード別、特殊な形、混在モード）。失敗したら、上の「自動接線の規則」を直す。疑わしい順に、Auto の端のキー、混在モード、ClampedAuto の制限の式。
2. **HumanTrait との照合**（`MuscleMapTests`）: Muscle の名前と並び順、所属ボーン（`BoneFromMuscle`）、DoF、既定の可動域。Muscle の数が 95 であること。
3. **JsonUtility の往復**: `Journal_JsonRoundTrip`（float は許容差で比べる）と `Journal_ReWrite_IsStable`（書き直した JSON が同じになること）。後者が float の表記の揺れで落ちるようなら、テストの側を許容差で比べるように変える。
4. **`[SerializeReference]` の履歴とドメインリロード**: `History`、`CompositeCommand`、`ClipDocument.m_Extensions` が、スクリプトの再コンパイルを挟んでも復元されること。これは WP2 以降で `SessionHost` に載せてから確認する。
5. `CommandBusTests.HandlerException_IsLogged_OtherHandlersStillRun` は `LogAssert.Expect(LogType.Exception, …)` を使う。Test Runner の設定によっては、ログの扱いを確認すること。
6. アーキテクチャテストの `Unity6000Symbol_OnlyInCompat` と `SerializeReferenceTypes_MatchBaseline` は、`[CallerFilePath]` でソースの位置を探す。パスが解決できない環境では、前者は Ignore、後者は失敗になる。

### 参考: Unity の外で行った確認

Unity が無くても動くロジックのテストを、作業用の .NET 9 + NUnit 3.14 のプロジェクトで実行した（プロジェクトには含めていない）。このプロジェクトでは、Model、Humanoid、テストのソースを 1 つのアセンブリにまとめてコンパイルした。

結果は合格 259、失敗 25、スキップ 10。失敗とスキップはすべて、Unity が無い環境が原因である。

- 失敗の内訳: ネイティブ API（JsonUtility、HumanTrait、AnimationCurve、Debug.LogException、Application.unityVersion）を呼ぶテストと、アセンブリを分けていないことによるアーキテクチャテストの失敗。
- 合格したもの: 曲線の評価と接線の手計算値、コマンドの Apply / Revert / Apply、History、CommandBus（ロールバック、再入）、コンパイラ（シード固定のランダムな編集で、差分と全再コンパイルが一致すること）、FinalizeStage、ChannelOverrideBuffer、ChannelId。

---

## 5. ビルド確認の結果

| コマンド | 結果 |
|---|---|
| `python BuildCheck~/buildcheck.py --tag wp1 --only Model Humanoid Tests.Editor` | RESULT: OK（エラー 0、警告 0） |
| `python BuildCheck~/buildcheck.py --tag wp1-novrc --no-vrc --only Model Humanoid Tests.Editor` | RESULT: OK（エラー 0、警告 0） |
| `python BuildCheck~/buildcheck.py --tag wp1-all`（全アセンブリ。参考） | RESULT: OK（Editor.VRC はソースが無いのでスキップ） |

---

## 6. ファイル一覧

- `Scripts/Model/AssemblyInfo.cs`（`InternalsVisibleTo` を Tests.Editor に。`DenAniInfo.Version`）
- `Scripts/Model/Channels/`: `ChannelKind.cs`、`BindingKey.cs`、`HumanoidChannelNaming.cs`、`ChannelId.cs`、`ChannelValues.cs`
- `Scripts/Model/Document/`: `TangentMode.cs`、`KeyEase.cs`、`Key.cs`、`TangentRules.cs`、`Curve.cs`、`TrackId.cs`、`Track.cs`、`TrackGroup.cs`、`RangeMarker.cs`、`ClipData.cs`、`IReadOnlyClipDocument.cs`、`ClipDocument.cs`
- `Scripts/Model/Evaluation/CurveEvaluator.cs`
- `Scripts/Model/Extensions/`: `IDocumentExtension.cs`、`ExtensionTypes.cs`
- `Scripts/Model/Commands/`: `ChangeSet.cs`、`IDocumentCommand.cs`、`DocumentMutationContext.cs`、`History.cs`、`CommandBus.cs`、`DocumentCommandBase.cs`、`SetKeysCommand.cs`、`TrackCommands.cs`、`ClipCommands.cs`、`CompositeCommand.cs`
- `Scripts/Model/Compilation/`: `IBakeStage.cs`、`CompiledCurve.cs`、`CompileState.cs`、`CompiledClip.cs`、`DocumentCompiler.cs`、`StandardStages.cs`
- `Scripts/Model/Viewport/`: `ChannelOverrideBuffer.cs`、`ViewportState.cs`
- `Scripts/Model/Serialization/`: `JournalDtos.cs`、`JournalConverter.cs`、`JournalSerializer.cs`
- `Scripts/Humanoid/`: `MuscleMap.cs`、`HumanChannels.cs`
- `Tests/Editor/Model/`: `ModelTestUtil.cs`、`ChannelTests.cs`、`CurveTests.cs`、`UnityCurveParityTests.cs`、`ClipDocumentTests.cs`、`CommandTests.cs`、`HistoryTests.cs`、`CompilerTests.cs`、`ViewportTests.cs`、`JournalTests.cs`
- `Tests/Editor/Humanoid/MuscleMapTests.cs`（`HumanChannels` のテストを含む）
- `Tests/Editor/Architecture/`: `ArchitectureTests.cs`、`SerializeReferenceTypes.txt`
