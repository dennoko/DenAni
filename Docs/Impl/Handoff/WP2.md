# WP2 ハンドオフ: Humanoid（姿勢）と IK

担当: hidrogen
対象: `Scripts/Humanoid`（MuscleMap 以外）、`Scripts/IK`、`Tests/Editor/Shared/TestAvatarFactory.cs`（と `TestRig.cs`）、`Tests/Editor/Humanoid`、`Tests/Editor/IK`
asmdef は変更していない。WP3 の担当（`Scripts/Editor/Core`、`Tests/Editor/Core`）には触れていない。

---

## 1. 主な型と公開 API

名前空間は `Dennokoworks.DenAni.Humanoid.<フォルダ>` と `Dennokoworks.DenAni.IK.<フォルダ>`。どちらも `UnityEditor` を参照しない。

### 1.1 Workspace（`Humanoid.Workspace`）
- `BoneDefinition`、`BoneTopology`: 前順（親が子より前）のボーン列。`Create(defs)` が前順・親・Humanoid ボーンの重複を検査する。`GetBoneIndex(HumanBodyBones)`、`GetHumanBone(i)`、`GetHumanAncestor(i)`、`GetPath(i)`、サブツリーの範囲など。
- `IPoseWorkspace`: ローカル TRS の読み書きと、遅延計算するワールドのキャッシュ（`GetWorldPosition/Rotation/Matrix`、`SetWorldRotation/Position`、`CopyFrom`、`Clone`、`BoneCount`）。
- `ArrayPoseWorkspace`: 配列の実装。ダーティフラグで、変更したボーンのサブツリーだけを再計算する。
- `Affine3`: Unity の lossy な非均一スケール（せん断）を再現する 3×4 行列。
- `PoseMath`: 純マネージドのクォータニオンとベクトルの演算（ZXY Euler、FromTo、FrameRotation、SwingTwist、Slerp、LookRotation など）。Unity の結果との一致は `PoseMathUnityParityTests` で比べている。

### 1.2 Conversion（`Humanoid.Conversion`）
- `HumanPoseData`（`Muscles[]`、`BodyPosition`、`BodyRotation`、チャンネルとの相互変換、`Clone/CopyFrom`）
- `IHumanoidPoseConverter`（`Topology`、`MusclesToWorkspace`、`WorkspaceToMuscles`）。拡張メソッドは `CreateWorkspace()` と `ToMuscles(ws)`。
- `PoseProxy`: Transform だけの複製（`HideAndDontSave`、ルートに無効の Animator）。`Create(Animator)` と `Create(Transform, Avatar)` がある。
- `ProxyPoseConverter`: `HumanPoseHandler(avatar, proxyRoot)` を使う。既定の変換器。
- `InternalPoseConverter`（実験的）: `HumanPoseHandler(avatar, jointPaths)` と、NativeArray 版の `Get/SetInternal*Pose` を使う。`TryCreate` は関節ごとの float の数（7 か 10）を確かめ、使えなければ false と理由を返す。

### 1.3 Mirror（`Humanoid.Mirror`）
- `HumanoidMirror`: チャンネル、`ChannelValues`、`HumanPoseData`、キー、キー集合、`MirrorPart`（左だけ・右だけ）の反転。対応と符号は `HumanChannels.TryGetMirror` / `MuscleMap` に従う。
- `MirrorNameResolver`、`MirrorNameRule`: 名前付きグループ `side` を持つ正規表現の規則で、左右の名前を解決する（`Ear_L`、`Hand.L.001`、`L_Foot`、`左袖` など）。
- `GenericMirror`: Humanoid でないボーンの鏡映。バインド姿勢から補正の回転を求め、ワークスペースとチャンネル（位置、クォータニオン、Euler）を鏡映する。
- `TransformProperty`: `m_LocalPosition.x` などのプロパティ名を解析する。

### 1.4 IK（`IK.Rig`、`IK.Solvers`、`IK.Bake`）
- `RigAnalyzer.Analyze(converter, avatar, humanScale)`、`Analyze(converter, options, referencePose)` は `RigDescriptor` を返す。`Validate(topology, out missing)`、`ComputeCacheKey(avatar)`、`Fnv1a`、`RequiredBones` もある。
- `RigDescriptor`:
  - `LimbChain` ×4（`UpperIndex/MidIndex/EndIndex/ParentIndex`、長さ、曲げ法線（上位・中間・親の空間）、`PoleParentLocal`、`BendDetected`）
  - 体幹と頭の情報（`Hips`、`TopTorso`、`Neck`、`Head`、目の前方）、`HumanScale`、`Height`、`Limits`、`Mass`、`DefaultStiffness`
- `BendAxisDetector`: Muscle の Stretch を ±δ 動かして曲げ軸を求める（Unity の可動域の向きに従うので、A ポーズやボーンの軸の向きに依存しない）。
- `IPoseSolver`（`Solve`、`MarkAffectedBones`、`AffectsRoot`）と `CompositeSolver`
- `IkRequest`: `IkEffector` ごとの `EffectorGoal`、`LookAtGoal`、`SwivelMode`、手足ごとのスウィベル角。`IkAnchor` / `IkHandleSpace` も同じファイルにある。
- `TwoBoneSolver`:
  - 余弦定理で解き、上位ボーンを「向き＋ヒンジ軸」の 2 方向で合わせる。`ReachRatio`（既定 0.9999）。
  - 非均一スケールのための解き直し: `MaxRefineIterations`（既定 12）、`Tolerance`（既定 1e-5）。
  - `SolveLimb(ws, chain, target)` は静的版もある。
- `LookAtSolver`: 首と頭に分配し、可動域で制限する。目も向ける。`MeasureError` がある。
- `PelvisFollow`: 腰を動かし、ピン留めした手足を Two-Bone で戻す。`PinLimbs` がある。
- `IkBaker`:
  - 補正ループ: 解く → Muscle → 作業領域 → 誤差。`Tolerance` 1 mm、`RotationToleranceDegrees` 0.5、`MaxPasses` 3、`ClampMuscles`。
  - 結果の `IkBakeResult` は `Pose`、`Values`（`MarkAffectedBones` のボーンの Muscle と、`AffectsRoot` なら Root）、誤差、`Converged`。
- `RangePinBakeAlgorithm`:
  - `Run(settings, sampler, IProgress<float>, CancellationToken)`。キャンセルは `OperationCanceledException` になる。
  - 関連型: `IPoseSampler`、`IAnchorProvider`、`RangePinBakeSettings`（`PinnedEffectors`、`ReferenceFrame`、`Step`、`PinRotation`、`Anchor`、`ConfigureRequest`）、`RangePinBakeResult`、`EnumerateFrames`

### 1.5 XPBD と接触（`IK.Xpbd`、`IK.Contacts`）— Phase 2
- 拘束と計算:
  - blittable な拘束（`DistanceConstraint`、`PointConstraint`、`HingeConstraint`、`ConeConstraint`、`ContactConstraint`）
  - `XpbdKernels`（Span を受ける。`MaxDistanceError`、`MaxContactViolation`）
  - `XpbdBuffers`、`RotationReconstructor`
- `XpbdBodySolver`: 粒子は Humanoid ボーン（指を除く）。手順は次のとおり。
  1. ルート先行
  2. 拘束（剛なボーン長、骨盤と胸郭の剛体、回転の剛性、姿勢保持、エフェクタ、ヒンジ、コーン、接触）を解く
  3. 回転だけで再構成する
  4. Two-Bone のスナップ
- 設定:
  - `XpbdSettings`、`XpbdIterationBudget`（ドラッグ中の反復回数の自動調整）
  - `StiffnessPreset`（位置と回転の剛性、除外）
  - `BodyMassModel`（体重の割合、`ComputeCenterOfMass`、`ProjectToGround`）
- 接触: `IContactProvider`、`ContactParticleFlags`、`FloorPlane`、`BodyCapsules`（内側（剛）と外側（柔）の 2 重）

### 1.6 テストの道具（`Dennokoworks.DenAni.Tests.Shared`）— WP3〜WP5 でも使える
- `TestAvatarFactory`（Unity 依存）:
  - アバターを作る: `Create(options)`、`CreateTPose()`、`CreateAPose()`、`CreateNonUniformScale()`、`CreateWithHeight(h)`、`CreateMinimal()`
  - `AvatarBuilder.BuildHumanAvatar` で本物の Humanoid を作る。無効なら例外を出す。
  - 戻り値の `TestAvatar : IDisposable` が持つもの:
    - `Root`、`Animator`、`Avatar`、`Bones`（前順）
    - `GetBone(HumanBodyBones)`、`Find(name)`
    - `CreateTopology()`、`CreateProxyConverter()`、`CreateFakeConverter()`
    - `CopyToWorkspace/CopyFromWorkspace`
    - `TakeSnapshot()`（`TransformSnapshot.Diff()` で、元のアバターに触れていないことを確かめる）、`ResetToRestPose()`
  - `Dispose()` で GameObject と Avatar を `DestroyImmediate` する。
- `TestCleanup : IDisposable`: `Add(x)` で登録し、`[TearDown]` で `Dispose()` すると逆順に破棄する。
- `TestRig`（純ロジック）:
  - `TestRig.Create(options, limits)` は `FakeHumanoidConverter` と `RigAnalyzer.Analyze` で、`Rig`、`Converter`、`Topology`、`ZeroPose` を作る。
  - `CreateWorkspace(pose)`、`CreateZeroPoseWorkspace()`、`Bone(h)`、`RandomPose(rng, amplitude)`
- `TestRandom(seed)`: 決定的な乱数（`Range`、`OnUnitSphere`、`InsideUnitSphere`、`Rotation`）。
- 既存の `TestSkeletonLayout` / `TestAvatarOptions`（T・A ポーズ、軸の向き、非均一スケール、身長、最小構成、ルートの配置）は WP1 のもの。

---

## 2. 設計書からの逸脱と理由

1. **`IPoseWorkspace` のメンバーを足した**（ARCHITECTURE.md §8.2 の案に対して）。足したのは `GetLocalScale/SetLocalScale`、`GetWorldMatrix`（`Affine3`）、`SetWorldPosition`、`BoneCount`。
   - 理由: 非均一スケールのアバターでワールドの位置を正しく求めるため、ルートやスナップで位置を直接置くため、および GenericMirror のため。
2. **`TwoBoneSolver` の解き直しを強くした**（今回の作業で変更）。
   - 非均一スケール（せん断）では、回転を変えると見かけのセグメント長と向きが変わる。そのため、1 回の解析解では末端がずれる。
   - 次の 3 点で、0.1 mm 未満（実測 0.01 mm 以下）に収束させた。
     - 曲げ方向は最初の解で固定する。
     - 解き直しは毎回、同じ初期姿勢から始める（直前の解から始めると経路に依存して振動した）。
     - 最も誤差の小さい解を残す。
   - 既定の `MaxRefineIterations` は 4 から 12 にした。均一スケールでは 1 回目で許容に入るので、コストは変わらない。
   - 過伸展（逆に反った）の手足を KeepCurrent で解くとき、上位ボーンが 180° ねじれないように、曲げる側の向きを使うようにした。XPBD のスナップも同様。
3. **XPBD の Two-Bone スナップを変えた**（今回の作業で変更）。
   - 末端の向きは、再構成の結果（接触を満たした粒子から決めたもの）を保つ。保たないと、末端が中間のボーンの回転を受け継ぎ、つま先が床へ入った。
   - 目標の無い手足でも、末端の粒子が剛な接触（床など）に触れていれば、粒子の位置へスナップする。ルート先行で腰が下がると、20 回の反復では支持脚の粒子の段階に数 cm の残差が残り、回転だけの再構成では足が 10 cm 床に入っていた。
4. **`BodyMassModel` の修正**: 頭のセグメントの終点に、目と顎を使わない。以前は左目が最初の子として終点になり、頭の重心が左にずれていた（左右対称の姿勢で重心の x が −0.9 mm）。
5. テストの道具として、`TestAvatarFactory` に加えて `TestRig`、`TestCleanup`、`TestRandom` を追加した（純ロジックのテストを短く、決定的に書くため）。

---

## 3. 未実装・制限事項

- **InternalPoseConverter は実験的**。`HumanPoseHandler` の内部表現（関節ごとの float の数と並び）は文書化されていない。そのため、使えないときは `TryCreate` が false を返し、テストは `Assert.Ignore` で飛ばす。既定は `ProxyPoseConverter`。
- **XPBD の粒子の段階の残差**: 既定の 20 回の反復では、エフェクタと剛な拘束に数 cm の残差が残る（姿勢保持の拘束とのつり合い。反復を増やすと単調に減ることはテストで確認済み）。
  - 手足の末端は Two-Bone のスナップで 0.1 mm 未満に合わせる。
  - 手足でないエフェクタ（腰、胸など）はスナップしないので、cm 単位でずれうる。
  - 最終的なボーン長は、回転だけの再構成で保たれる。
- **非均一スケール（せん断）での制限**:
  - 中間の関節のヒンジは厳密ではない（実測で 1° 未満のずれ）。
  - 伸ばしきった手足は、目標の方向から 1° 未満ずれる。
  - テストではこの 2 つの許容を広げている。
- **末端のボーンの軸まわりのねじれ**は、手首・足首の Muscle に無い。Two-Bone は前腕・下腿のツイストへ分配しないので、回転の目標にねじれの成分があると、IkBaker はそれを表せず収束しない（`Converged == false`）。テストは、Muscle で表せる回転の目標で確かめている。
- KeepCurrent のスウィベルは今の曲げ平面を引き継ぐので、届かない目標を大きく動かすと曲げ平面は少しずつ回る（フリップはしない）。
- `PelvisFollow` で足の回転もピン留めすると、足首は 2 自由度なので、横方向の腰の移動では足の向きを Muscle で完全には保てない。区間ベイクのテストは、矢状面の動きか、位置だけのピン留めで確かめている。

---

## 4. Unity 上で確認してほしい点

純ロジックのテストは、Unity の外（.NET 9 と NUnit、UnityEngine.CoreModule の参照）で実行して全件の成功を確認した。Unity が必要な次のテストは、実行していない（コンパイルの確認だけ）。

1. **`TestAvatarFactory` の全バリエーションで `AvatarBuilder` が有効な Avatar を作るか**（`ConverterUnityTests.Factory_CreatesValidHumanoid`。T、A、AlongBone、非均一スケール、身長 1.1 と 2.2、最小構成、ルートの配置）。
2. **`ProxyPoseConverter` の往復**（`ProxyPoseConverter_RoundTrip`）。許容は次のとおり。
   - Muscle 5e-3
   - 体の位置 1 mm
   - 体の回転 0.1°

   Unity の Twist の分配や可動域でこれを超えるなら、許容を見直すか原因を調べる。
3. **Muscle が全部 0 の姿勢が、A ポーズのアバターでも水平な T ポーズになるか**（`ZeroMuscles_GiveTPose_ForAPoseAvatar`、腕の向きの |y| < 0.15）。
4. **`InternalPoseConverter` が使えるか、ProxyPoseConverter と一致するか**（`InternalConverter_MatchesProxy_WhenAvailable`、PoC-5 に相当）。Ignore になった場合は理由のメッセージを見る。
5. **本物の Humanoid での曲げ方向の検出**（`IkUnityTests.BendDirection_IsDetected`。肘は後ろ、膝は前。T と A ポーズ）。
6. **本物の Humanoid での IkBaker の誤差 < 1 mm**（`IkBaker_HandAndFootTargets_ErrorBelowOneMillimeter`、非均一スケールを含む）。Unity の Twist の分配（Upper Arm Twist 0.5 など）のせいで 3 回の補正で収まらない場合は、`MaxPasses` を増やすか、Twist の扱いを見直す。
7. `PoseMathUnityParityTests`（`Quaternion.Euler`、`eulerAngles`、`LookRotation`、`AngleAxis` との一致）。
8. テストが残す物が無いこと（すべて `DontSave` / `HideAndDontSave` で作り、`[TearDown]` で破棄している）。

### 参考: Unity の外で行った確認
- スクラッチの NUnit プロジェクト（プロジェクトの外。Model、Humanoid、IK、Tests/Editor/Shared と純ロジックのテストをまとめてコンパイル）で、純ロジックのテスト 162 件がすべて成功した。
- WP1 の `MuscleMapTests` は `HumanTrait`（ネイティブ）を使うので、Unity の外では実行できない。そのため対象から除いた。
- 単一のアセンブリにまとめているので、internal へのアクセスの誤りは、この確認では見つからない（ビルド確認で見ている）。

---

## 5. ビルド確認の結果

| コマンド | 結果 |
|---|---|
| `python BuildCheck~/buildcheck.py --tag wp2 --only Humanoid IK Tests.Editor` | RESULT: OK（エラー 0、警告 0） |
| `python BuildCheck~/buildcheck.py --tag wp2-novrc --no-vrc --only Humanoid IK Tests.Editor` | RESULT: OK（エラー 0、警告 0） |

アーキテクチャテストの `SerializeReferenceTypes.txt` は変更していない。WP2 の型には `[SerializeReference]` のフィールドが無く、`IDocumentCommand` / `IDocumentExtension` も実装していないので、一覧は変わらない。`UNITY_6000` も使っていない。

---

## 6. ファイル一覧

### 今回の作業で変更したソース
- `Scripts/IK/Solvers/TwoBoneSolver.cs`: 解き直しの強化、過伸展のときの曲げ方向、既定の解き直しの回数を 12 に
- `Scripts/IK/Xpbd/XpbdBodySolver.cs`: スナップの末端の向きの保持、接触した手足のスナップ、過伸展のときの曲げ方向
- `Scripts/IK/Xpbd/BodyMassModel.cs`: 頭のセグメントの終点から目と顎を除く

### 追加したテストと道具
- `Tests/Editor/Shared/TestAvatarFactory.cs`（`TestAvatar`、`TransformSnapshot`、`TestCleanup`）、`Tests/Editor/Shared/TestRig.cs`（`TestRig`、`TestRandom`）
- `Tests/Editor/Humanoid/`
  - 純ロジック: `PoseWorkspaceTests.cs`、`PoseMathTests.cs`、`MirrorTests.cs`、`FakeConverterTests.cs`
  - Unity が必要: `PoseMathUnityParityTests.cs`、`ConverterUnityTests.cs`
- `Tests/Editor/IK/`
  - 純ロジック: `TwoBoneSolverTests.cs`、`RigAnalyzerTests.cs`（曲げ方向の検出、LookAt、PelvisFollow、CompositeSolver）、`IkBakerTests.cs`（IkBaker と区間ベイク、キャンセル）、`XpbdTests.cs`（収束、床、カプセル、カーネル、剛性、質量）
  - Unity が必要: `IkUnityTests.cs`

### テストが確かめていること（WP2 のテストの項目との対応）
| 項目 | テスト |
|---|---|
| TwoBone の到達誤差 < 0.1 mm | `TwoBoneSolverTests.ReachableTargets_ErrorBelowTenthOfMillimeter`（6 バリエーション×4 本×40 目標）、`IkUnityTests.TwoBone_OnRealRig_*` |
| 届かないときにフリップしない | `TwoBoneSolverTests.UnreachableTargets_DoNotFlip`（届く・届かないの境界を交互に通る一周）、`StraightLimb_UnreachableTarget_*` |
| 曲げ方向の検出（T と A ポーズ） | `RigAnalyzerTests.BendDirection_ElbowsBack_KneesForward`、`IkUnityTests.BendDirection_IsDetected` |
| 変換器の往復 | `FakeConverterTests`、`ConverterUnityTests.ProxyConverter_RoundTrip`、`InternalConverter_MatchesProxy_WhenAvailable` |
| ミラーの対合性 | `MirrorTests`（チャンネル、姿勢、キー、GenericMirror のワークスペースとチャンネル、幾何的な鏡映） |
| IkBaker の誤差 < 1 mm | `IkBakerTests.Bake_HandTargets_*`（5 バリエーション×20 回）、`IkUnityTests.IkBaker_*`、`XpbdTests.IkBaker_WithXpbd_*` |
| 区間ベイクのキャンセル | `IkBakerTests.RangeBake_Cancellation_*`、`RangeBake_PreCancelled_DoesNotSample` |
| XPBD の収束 | `XpbdTests.Converges_ToEffectors_AndPreservesBoneLengths`、`MoreIterations_ReduceParticleErrors`、`WithoutSnap_ReconstructionFollowsParticles` |
| 接触（床を貫通しない） | `XpbdTests.Floor_FeetDoNotPenetrate`（目標の足と支持脚の両方）、`BodyCapsules_KeepHandOutOfTorso` |
| 非均一スケール | 各テストの `NonUniformScale` バリエーション、`PoseWorkspaceTests`、`ConverterUnityTests.Workspace_MatchesTransforms_WithNonUniformScale` |
