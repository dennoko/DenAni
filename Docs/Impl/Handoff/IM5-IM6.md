# IM5・IM6 ハンドオフ: ポーズライブラリ、中割りの対象の拡大、別クリップの区間の取り込み

IM5（ポーズライブラリ）と IM6（補間と中割りの対象拡大、別クリップの区間の取り込み）を実装した。Unity 実機での確認は未実施（ビルド確認のみ）。

## 1. 作ったもの

### IM5 ポーズライブラリ

- 形式は `.denpose`（JSON、`JsonUtility`）。保存先は `DenAniProjectSettings.PoseLibraryFolder`（既定 `Assets/DenAniPoses`）、ファイル名は `PoseNamePattern`（既定 `{name}`。`{date}` も使える。重複は `_2`、`_3` を足す）、サムネイルの一辺は `PoseThumbnailSize`（既定 128、32〜512）。Project Settings の DenAni のページに出る。
- ファイルの中身（`DenPoseFile`）: `version`、`name`、`tags`、`favorite`、`humanoid`、`parts`（保存した部位）、`created`、`sourceAvatar`、`entries`（`c` = `ChannelId.ToStableString()`、`v` = 値）、`thumbnailPng`（PNG を Base64。無くてもよい）。IK ゴールのチャンネルは保存しない（Foot IK が再生成するため）。
- 部位は `PoseParts`（Flags: Root / Torso / Arms / Legs / Fingers / Expression / Other。`UpperBody`、`All`）。保存と適用の両方で絞れる。IM6 の部位ごとの中割りと共通。
- 適用: クリックで今のフレームに仮ポーズとして入る（オートキー ON ならキー 1 件。ラベル `cmd.poseLibrary.apply`）。強さ 0〜100% は `PoseBlend.Blend`（今のポーズとのブレンド。回転は slerp）。左右反転は Humanoid が `HumanoidMirror`、Generic の Transform が `GenericMirror`（BlendShape はそのまま）。
- 他のアバターへの適用: Humanoid は Muscle 値なのでそのまま。Generic の Transform と BlendShape はアバターにパスや名前があるかを確かめ、無いものは飛ばして警告に出す（`op.poseLib.missing`、先頭 5 件まで）。Humanoid のポーズを Humanoid でないアバターに適用すると Humanoid のチャンネルを飛ばして警告。
- `.anim` からの取り込み: パネルの「クリップからポーズを取り込む」。指定した時刻のポーズを、選んだ部位だけ `.denpose` にする（サムネイル無し）。クリップにカーブのあるチャンネルだけが入る。
- パネル「ポーズ集」（`PoseLibraryPanel`、右パネルのグループ「作る」、Order 30）: 部位、保存（名前、タグ、サムネイルの有無）、サムネイル付きのグリッド、検索、タグの絞り込み、お気に入りのみ、強さ、左右反転、選択中のポーズの名前とタグの更新と削除。カードの右クリックで「適用 / キーにして適用 / 左右反転して適用 / お気に入りの切り替え / ファイルを表示 / 削除」。お気に入りは先頭に並ぶ。

### IM6 補間と中割りの対象拡大

- `InbetweenOperation` を `IInbetweenChannelSet` の実装ごとに分けた（`Core/Operations/InbetweenChannelSets.cs`）:
  - `HumanoidInbetweenSet`: Muscle、RootT / RootQ、IK ゴール（Muscle と RootT は線形、RootQ と IK ゴールの Q は slerp）。
  - `GenericInbetweenSet`: Transform（位置とスケールは線形、回転 `m_LocalRotation` は slerp、Euler は成分ごとの線形）と、そのほかのバインディング（`m_IsActive` と BlendShape を除く）。
  - `BlendShapeInbetweenSet`: BlendShape（線形）。
  - 補間の共通処理は `ChannelBlend.Interpolate`（4 成分がそろったクォータニオンのグループは slerp、そろっていなければ成分ごと）。
- 対象の集め方: 対象トラックの指定があればその中のチャンネル、無ければ全トラック（Humanoid のアバターは全 Muscle と Root）。対象が空になったら Humanoid のアバターは全身、Generic だけのときは失敗（`op.inbetweenNoChannels`）。
- 部位ごとの中割り: `TryBegin(..., PoseParts parts, ...)` と `TryBegin(session, parts, out op)`、`Apply(session, t, asKey, parts)`。HUD の中割りスライダーの右に「対象 ▾」ボタン（体幹・頭、腕、脚、手指、表情、その他をトグル。設定は `DenAniUserPrefs.InbetweenParts` に保存。一部だけのときボタンに `*`）。Generic の Transform や BlendShape のトラックがあるクリップでも HUD に中割りが出る（`SceneHudMath.ShouldShowInbetween` の humanoid 引数に渡す条件を広げた。関数自体は変更なし）。
- 別クリップの区間の取り込み（`ClipImportOperation`）: `ClipReader` で読み、チャンネルの同一性（Humanoid の名前、バインディングのパス・型・プロパティ）で今のクリップのトラックに対応させる。貼る範囲 [貼る位置, 貼る位置 + 区間の長さ] の今のキーを置き換え、両端にキーを置く。クリップの長さを超える分は切る。今のクリップに無いトラックとロック中のトラックは飛ばして警告（トラックは増やさない）。
  - 「そのまま」/「Hips を合わせる」: 後者は区間の最初の RootT / RootQ を、貼る位置の今のクリップの RootT / RootQ に合わせる（XZ の位置と Y 軸まわりの向き。高さと、向き以外の回転は取り込み元のまま）。この場合 RootT / RootQ は 1 フレームごとにキーを打つ。Root のトラックが取り込み元か今のクリップに無いと「そのまま」に切り替えて警告。
  - 区間のブレンド（前後 N フレーム）: 貼った区間の最初と最後の N フレームの内側で、元のクリップの値と貼った値をブレンドする（最初は元から貼った側へ、最後は貼った側から元へ。weight = (i+1)/(N+1)。回転のグループは slerp。N は区間の半分まで）。内側の端のフレームには貼った値そのもののキーを置く。区間の外側（貼る範囲より前後）の今の動きは変えない。
  - UI はポーズ集パネルの折りたたみ「クリップの区間を貼る」（取り込み元、開始・終了フレーム、クリップ全体、位置の合わせ方、なじませるフレーム数、「再生ヘッドに貼る」。部位はパネル上部の「部位」で絞る）。

## 2. 公開 API

### Core（`Dennokoworks.DenAni.Editor.Core.Operations`）

| 型・メンバー | 内容 |
|---|---|
| `PoseParts`、`PosePartsUtil.Classify(ChannelId)` / `Includes(parts, ch)` | 部位のフラグと、チャンネルの部位の判定 |
| `DenPoseFile`、`DenPoseEntry`、`PoseLibraryEntry` | .denpose の中身、一覧の 1 件（`AssetPath`、`File`、`DisplayName`） |
| `PoseLibraryOperations.Create(values, name, parts, tags, humanoid, sourceAvatar)` | チャンネル値から作る（入れるものが無ければ null） |
| `PoseLibraryOperations.FromClip(clip, time, parts, name, avatarRoot)` | .anim の時刻のポーズから作る |
| `PoseLibraryOperations.ToJson` / `TryFromJson` / `Load(path, out file)` / `Save(file, assetPath)` / `SaveNew(file, out path)` | 入出力。`SaveNew` は設定の保存先と名前の形式に従う |
| `PoseLibraryOperations.Scan(folder)` | フォルダの .denpose をすべて読む（名前順） |
| `PoseLibraryOperations.UpdateMetadata(path, edit)` / `Delete(path)` / `AddTag` / `ParseTags` | メタデータの更新、削除、タグ |
| `PoseLibraryOperations.SetThumbnail(file, texture)` / `CreateThumbnailTexture(file)` | サムネイル（PNG の Base64）。後者の Texture は呼び出し側が破棄する |
| `PoseLibraryOperations.ToValues(file, parts)` | ファイルのチャンネル値（部位で絞る） |
| `PoseLibraryOperations.Prepare(file, avatar, PoseApplyOptions)` → `PoseApplyPlan` | 部位の限定、左右反転、このアバターに無いものの除外。`plan.Values`（そのままブレンドに渡せる）、`plan.Missing` |
| `PoseLibraryOperations.MirrorValues(values, generic)` / `AddWarnings(result, plan)` | 反転、警告の追加 |
| `ChannelBlend.Interpolate(channels, a, b, t, result)` | チャンネル値の補間（クォータニオンは slerp） |
| `InbetweenOperation.TryBegin(doc, overrides, frame, tracks, rest, parts, humanoidAvatar, out op)` ほか | 部位つきの中割り（既存のシグネチャは残してある） |
| `IInbetweenChannelSet`、`InbetweenChannelSets.Standard`、`InbetweenContext` | 中割りの対象の集合 |
| `ClipImportOperation.Build(target, source, options)` / `Run(session, clip, options)` / `ReadSource` | 取り込み。`ClipImportOptions`（`SourceStartFrame`、`SourceEndFrame`、`DestinationFrame`、`Alignment`、`BlendFrames`、`Parts`） |

### Core（`Dennokoworks.DenAni.Editor.Core.Preview`）

`AvatarSnapshot.Capture(GameObject root, AvatarSnapshotOptions options)`: アバターを背景透過（`Transparent`）の小さな画像として撮る。失敗しても例外を投げず null を返す。撮影の間だけアバターを一時のレイヤー（既定 31）に移して他のオブジェクトが写らないようにし、必ず元に戻す。`AvatarSnapshotOptions` は `Width`、`Height`、`Transparent`、`Background`、`YawDegrees`（0 = 正面）、`Margin`、`FieldOfView`、`TemporaryLayer`。返した `Texture2D` は呼び出し側が `DestroyImmediate` する。IM12 の静止画の保存はこれを使い、`EncodeToPNG` するだけでよい。

### Features（`Dennokoworks.DenAni.Editor.Features.PoseLibrary`）

| 型・メンバー | 内容 |
|---|---|
| `PoseLibraryApply.Prepare(session, file, options)` | セッションのアバターに合わせた `PoseApplyPlan`（IM11 のポーズブレンド UI は `plan.Values` を `PoseBlend.Blend` / `ApplyToPending` に渡せる） |
| `PoseLibraryApply.Apply(session, file, options, strength, asKeys)` / `ApplyPlan(session, plan, strength, asKeys)` | 強さ（0〜1）でブレンドして今のフレームに書く（仮ポーズ、または キー） |
| `PoseLibraryApply.CaptureCurrent` / `SaveCurrent` / `AttachThumbnail` | 今のフレームから作る、保存する、サムネイルを付ける |
| `PoseLibraryQuery.Filter` / `CollectTags` / `FavoritesFirst` | 一覧の絞り込み |

## 3. 共有ファイルへの変更

- `Core/Localization/L10n.cs`: 初期化で `L10nPoseLibrary.Entries`（新規ファイル）を表に足す 1 行。
- `Core/Settings/DenAniProjectSettings.cs`: `PoseLibraryFolder`、`PoseNamePattern`、`PoseThumbnailSize` と `NormalizePoseFolder`。
- `Core/Settings/DenAniUserPrefs.cs`: `InbetweenParts`。
- `Features/FeaturesL10n.cs`、`UI/UiText.cs`: 登録の呼び出し 1 行ずつ（`PoseLibraryL10n.Register()`、`InbetweenHudL10n.Register()`）。
- `UI/Scene/SceneTimelineHud.cs`: 中割りの段に設定の入れ物 `InbetweenOptions`（名前 `denani-hud-inbetween-options`）と「対象 ▾」ボタンを足し、部位つきの中割りを呼ぶようにした。

IM3 の「緩急」のドロップダウンは、`SceneHudView.InbetweenOptions` に Add すれば中割りスライダーの右に並ぶ。

## 4. 制限・未実装

- 強さのスライダーは、次の適用から効く（ドラッグ中のライブプレビューはしない。適用は今のポーズ（仮ポーズを含む）とのブレンドなので、同じポーズを続けて適用すると重なる）。
- ポーズ集の一覧は、パネルを作る・保存・再読み込みで読み直す（ファイルの変更の監視はしない）。サムネイルは全ポーズを読み込むため、数百件を超える場合は重くなりうる。
- Generic のポーズでクリップにトラックの無いチャンネルは、アバターの初期値（`InitialValueSnapshot`）から混ぜる。初期値が無いものは強さ 100% のときだけ適用する。
- サムネイルの撮影はライトとレンダーパイプラインに依存し、撮れなければ画像無しで保存する（ビルトイン以外のパイプラインでの見え方は実機で確認が必要）。
- クリップの区間の取り込みは、取り込み元のフレームレートと今のクリップのフレームレートが違うとき、時間をそのまま対応させる（区間の長さは秒で保つ）。キーは取り込み元のキーの時刻をずらして写すので、フレームの境界に乗らないことがある。クリップの長さの延長はしない。
- IK ゴールのチャンネルは、ポーズ集には保存しない（中割りでは Humanoid の集合に含める）。
- 「Hips を合わせる」は Humanoid の RootT / RootQ だけ。Generic のルートは対象外（「そのまま」になる）。

## 5. Unity で確認してほしい点

1. 「ポーズ集」タブ（作る）で、保存 → サムネイル付きのカードが出るか。クリックで仮ポーズとして入るか。強さ 50% でブレンドされるか。右クリックの各項目。
2. 保存先を Project Settings で変えたときの保存先、名前の形式（`{date}_{name}`）。
3. Humanoid のポーズを別の Humanoid のアバターに、Generic のポーズを別のリグに適用したときの警告（無いパスの一覧）。
4. 左右反転適用（Humanoid、Generic）。
5. `.anim` からの取り込み（Humanoid、Generic、BlendShape）。
6. HUD の中割りの「対象 ▾」で腕だけ、脚だけ、表情だけが動くか。Generic のクリップ（Transform と BlendShape のトラック）で中割りスライダーが出るか。
7. 「クリップの区間を貼る」: そのまま / Hips を合わせる、なじませるフレーム数、Undo 1 回で戻るか。
8. サムネイルの撮影で、Scene の他のオブジェクトが写らないこと、撮影後にアバターのレイヤーが元に戻ること。

## 6. テスト

`Tests/Editor/Core/PoseLibraryAndImportTests.cs`（`PoseLibraryOperationsTests`、`InbetweenSetsAndImportTests`）: .denpose の作成と JSON、部位、反転、保存先の名前、一覧の絞り込み、Generic と BlendShape の中割り、部位の限定、区間の取り込み（置き換え、境界、ブレンド、Undo、不正な範囲）。実行は未確認（ビルドのみ）。
