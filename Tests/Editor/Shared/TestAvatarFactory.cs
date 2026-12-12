using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Tests.Shared
{
    /// <summary>
    /// <see cref="TestAvatarFactory"/> が作った Humanoid のアバター（GameObject の階層、Animator、Avatar）。
    /// 使い終わったら必ず <see cref="Dispose"/> する（GameObject と Avatar を DestroyImmediate する）。
    /// テストでは <see cref="TestCleanup"/> に登録して [TearDown] でまとめて破棄すると漏れが無い。
    /// <para>
    /// ボーンの並び（<see cref="Bones"/>）は <see cref="Layout"/> のノードと同じ深さ優先の前順で、
    /// <see cref="CreateTopology"/> や PoseProxy が作る BoneTopology のインデックスとも一致する。
    /// </para>
    /// </summary>
    public sealed class TestAvatar : IDisposable
    {
        private GameObject m_Root;
        private Avatar m_Avatar;
        private readonly Transform[] m_Bones;
        private readonly Dictionary<string, Transform> m_ByName = new Dictionary<string, Transform>(StringComparer.Ordinal);

        internal TestAvatar(GameObject root, Animator animator, Avatar avatar, Transform[] bones, TestSkeletonLayout layout)
        {
            m_Root = root;
            Animator = animator;
            m_Avatar = avatar;
            m_Bones = bones;
            Layout = layout;
            foreach (var t in bones) m_ByName[t.name] = t;
        }

        /// <summary>作成に使った配置（T ポーズと初期姿勢のローカル値、設定）。</summary>
        public TestSkeletonLayout Layout { get; }

        /// <summary>作成に使った設定。</summary>
        public TestAvatarOptions Options => Layout.Options;

        /// <summary>アバタールートの GameObject（破棄後は null）。</summary>
        public GameObject Root => m_Root;

        /// <summary>アバタールートの Transform（破棄後は null）。</summary>
        public Transform RootTransform => m_Root != null ? m_Root.transform : null;

        /// <summary>ルートの Animator（Avatar を設定済み。enabled は false）。</summary>
        public Animator Animator { get; }

        /// <summary>AvatarBuilder.BuildHumanAvatar で作った Avatar（メモリ上だけのオブジェクト）。</summary>
        public Avatar Avatar => m_Avatar;

        /// <summary>すべてのボーンの Transform（前順。インデックス 0 がルート）。</summary>
        public IReadOnlyList<Transform> Bones => m_Bones;

        /// <summary>破棄されたか。</summary>
        public bool IsDisposed => m_Root == null;

        /// <summary>名前で Transform を探す（無ければ null）。名前は TestSkeletonLayout のもの（例: "UpperArm_L"、"Ear_R"）。</summary>
        public Transform Find(string name) => name != null && m_ByName.TryGetValue(name, out var t) ? t : null;

        /// <summary>Humanoid のボーンの Transform（割り当てが無ければ null）。Animator を使わずにレイアウトから引く。</summary>
        public Transform GetBone(HumanBodyBones bone)
        {
            for (int i = 0; i < Layout.Nodes.Count; i++)
                if (Layout.Nodes[i].HumanBone == (int)bone) return m_Bones[i];
            return null;
        }

        /// <summary>レイアウトのインデックス（= BoneTopology のインデックス）。無ければ -1。</summary>
        public int IndexOf(HumanBodyBones bone)
        {
            for (int i = 0; i < Layout.Nodes.Count; i++)
                if (Layout.Nodes[i].HumanBone == (int)bone) return i;
            return -1;
        }

        /// <summary>
        /// GameObject を作らない BoneTopology（バインドポーズはレイアウトの初期姿勢）。
        /// PoseProxy.Create(Animator) が作る構造と同じ並びになる（ルートのバインドポーズだけはワールド値で、
        /// ルートの TRS が既定値なら一致する）。
        /// </summary>
        public BoneTopology CreateTopology() => Layout.CreateTopology();

        /// <summary>Animator からプロキシ骨格を作り、ProxyPoseConverter を返す（呼び出し側で Dispose すること）。</summary>
        public ProxyPoseConverter CreateProxyConverter() => ProxyPoseConverter.Create(Animator);

        /// <summary>同じ配置から作るテスト用の変換器（Unity のネイティブ API を使わない）。</summary>
        public FakeHumanoidConverter CreateFakeConverter() => new FakeHumanoidConverter(Layout);

        /// <summary>今の Transform のローカル値を作業領域に写す（ルートはワールド値）。作業領域は同じ構造であること。</summary>
        public void CopyToWorkspace(IPoseWorkspace workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (workspace.BoneCount != m_Bones.Length) throw new ArgumentException("Bone count mismatch.", nameof(workspace));
            for (int i = 0; i < m_Bones.Length; i++)
            {
                var t = m_Bones[i];
                if (i == 0)
                {
                    workspace.SetLocalPosition(0, t.position);
                    workspace.SetLocalRotation(0, t.rotation);
                    workspace.SetLocalScale(0, t.lossyScale);
                }
                else
                {
                    workspace.SetLocalPosition(i, t.localPosition);
                    workspace.SetLocalRotation(i, t.localRotation);
                    workspace.SetLocalScale(i, t.localScale);
                }
            }
        }

        /// <summary>作業領域のローカル値を Transform に書く（ルートはワールド値として書く）。</summary>
        public void CopyFromWorkspace(IPoseWorkspace workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (workspace.BoneCount != m_Bones.Length) throw new ArgumentException("Bone count mismatch.", nameof(workspace));
            for (int i = 0; i < m_Bones.Length; i++)
            {
                var t = m_Bones[i];
                if (i == 0)
                {
                    t.SetPositionAndRotation(workspace.GetLocalPosition(0), workspace.GetLocalRotation(0));
                    t.localScale = workspace.GetLocalScale(0);
                }
                else
                {
                    t.localPosition = workspace.GetLocalPosition(i);
                    t.localRotation = workspace.GetLocalRotation(i);
                    t.localScale = workspace.GetLocalScale(i);
                }
            }
        }

        /// <summary>すべてのボーンのローカル値（位置、回転、スケール）の写し。非汚染の確認に使う。</summary>
        public TransformSnapshot TakeSnapshot() => TransformSnapshot.Take(m_Bones);

        /// <summary>初期姿勢（作成直後の姿勢）に戻す。</summary>
        public void ResetToRestPose()
        {
            for (int i = 0; i < m_Bones.Length; i++)
            {
                var n = Layout.Nodes[i];
                var t = m_Bones[i];
                t.localPosition = n.RestLocalPosition;
                t.localRotation = n.RestLocalRotation;
                t.localScale = n.LocalScale;
            }
        }

        /// <summary>GameObject の階層と Avatar を破棄する（何度呼んでもよい）。</summary>
        public void Dispose()
        {
            if (m_Root != null)
            {
                Object.DestroyImmediate(m_Root);
                m_Root = null;
            }
            if (m_Avatar != null)
            {
                Object.DestroyImmediate(m_Avatar);
                m_Avatar = null;
            }
        }
    }

    /// <summary>Transform のローカル値の写し（非汚染の確認用）。</summary>
    public sealed class TransformSnapshot
    {
        private readonly Transform[] m_Transforms;
        private readonly Vector3[] m_Positions;
        private readonly Quaternion[] m_Rotations;
        private readonly Vector3[] m_Scales;

        private TransformSnapshot(Transform[] transforms)
        {
            m_Transforms = transforms;
            m_Positions = new Vector3[transforms.Length];
            m_Rotations = new Quaternion[transforms.Length];
            m_Scales = new Vector3[transforms.Length];
            for (int i = 0; i < transforms.Length; i++)
            {
                m_Positions[i] = transforms[i].localPosition;
                m_Rotations[i] = transforms[i].localRotation;
                m_Scales[i] = transforms[i].localScale;
            }
        }

        /// <summary>写しを取る。</summary>
        public static TransformSnapshot Take(IReadOnlyList<Transform> transforms)
        {
            if (transforms == null) throw new ArgumentNullException(nameof(transforms));
            var a = new Transform[transforms.Count];
            for (int i = 0; i < a.Length; i++) a[i] = transforms[i];
            return new TransformSnapshot(a);
        }

        /// <summary>今の値と比べ、違うものを説明する文字列の一覧を返す（ビット単位で比べる。空なら一致）。</summary>
        public List<string> Diff()
        {
            var diffs = new List<string>();
            for (int i = 0; i < m_Transforms.Length; i++)
            {
                var t = m_Transforms[i];
                if (t == null)
                {
                    diffs.Add($"#{i}: destroyed");
                    continue;
                }
                if (!BitEquals(t.localPosition, m_Positions[i])) diffs.Add($"{t.name}: localPosition {m_Positions[i]} -> {t.localPosition}");
                if (!BitEquals(t.localRotation, m_Rotations[i])) diffs.Add($"{t.name}: localRotation {m_Rotations[i]} -> {t.localRotation}");
                if (!BitEquals(t.localScale, m_Scales[i])) diffs.Add($"{t.name}: localScale {m_Scales[i]} -> {t.localScale}");
            }
            return diffs;
        }

        private static bool BitEquals(Vector3 a, Vector3 b) => a.x.Equals(b.x) && a.y.Equals(b.y) && a.z.Equals(b.z);

        private static bool BitEquals(Quaternion a, Quaternion b) => a.x.Equals(b.x) && a.y.Equals(b.y) && a.z.Equals(b.z) && a.w.Equals(b.w);
    }

    /// <summary>
    /// テスト用の Humanoid アバターを手続き的に作る（IMPLEMENTATION_PLAN.md §0.5）。
    /// 骨格の形は <see cref="TestSkeletonLayout"/>（身長 1.6 の人型、+Z が前、左手は −X 側）で、
    /// GameObject は初期姿勢（<see cref="TestAvatarOptions.Pose"/>）で作り、Avatar の骨格の記述（HumanDescription.skeleton）は T ポーズにする
    /// （A ポーズのモデルを Unity の Enforce T-Pose で取り込んだのと同じ状態）。
    /// <para>使い方:</para>
    /// <code>
    /// private readonly TestCleanup m_Cleanup = new TestCleanup();
    /// [TearDown] public void TearDown() => m_Cleanup.Dispose();
    ///
    /// var avatar = m_Cleanup.Add(TestAvatarFactory.Create(TestAvatarOptions.APose()));
    /// var converter = m_Cleanup.Add(avatar.CreateProxyConverter());
    /// </code>
    /// <para>
    /// バリエーション: <see cref="CreateTPose"/>、<see cref="CreateAPose"/>、<see cref="CreateNonUniformScale"/>、<see cref="CreateWithHeight"/>、
    /// <see cref="CreateMinimal"/>。そのほかは <see cref="TestAvatarOptions"/> を直接組み立てる（ボーンの軸の向き、ルートの配置、任意ボーンの有無など）。
    /// </para>
    /// GameObject は既定で <see cref="HideFlags.DontSave"/>（シーンに保存されないが Hierarchy には見える）。メインスレッドから呼ぶこと。
    /// </summary>
    public static class TestAvatarFactory
    {
        /// <summary>設定からアバターを作る（null なら T ポーズの既定値）。Avatar が不正なら InvalidOperationException（作った物は破棄する）。</summary>
        public static TestAvatar Create(TestAvatarOptions options = null, HideFlags hideFlags = HideFlags.DontSave)
        {
            options ??= new TestAvatarOptions();
            var layout = TestSkeletonLayout.Create(options);
            var nodes = layout.Nodes;
            var bones = new Transform[nodes.Count];
            GameObject root = null;
            Avatar avatar = null;
            try
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i];
                    var go = new GameObject(n.Name) { hideFlags = hideFlags };
                    var t = go.transform;
                    if (i == 0)
                    {
                        root = go;
                    }
                    else
                    {
                        t.SetParent(bones[n.Parent], false);
                        t.localPosition = n.RestLocalPosition;
                        t.localRotation = n.RestLocalRotation;
                        t.localScale = n.LocalScale;
                    }
                    bones[i] = t;
                }

                // Avatar はルートが既定の配置のときに作る（ルートの TRS は骨格の記述に含めない）
                avatar = BuildAvatar(root, layout);
                avatar.hideFlags = hideFlags;

                var animator = root.AddComponent<Animator>();
                animator.hideFlags = hideFlags;
                animator.avatar = avatar;
                animator.applyRootMotion = false;
                animator.enabled = false;
                animator.Rebind();

                // ルートの配置は最後に適用する
                var rootNode = nodes[0];
                root.transform.SetPositionAndRotation(rootNode.RestLocalPosition, rootNode.RestLocalRotation);
                root.transform.localScale = rootNode.LocalScale;
                return new TestAvatar(root, animator, avatar, bones, layout);
            }
            catch
            {
                if (root != null) Object.DestroyImmediate(root);
                if (avatar != null) Object.DestroyImmediate(avatar);
                throw;
            }
        }

        /// <summary>腕を水平に伸ばした T ポーズのアバター。</summary>
        public static TestAvatar CreateTPose(HideFlags hideFlags = HideFlags.DontSave) => Create(TestAvatarOptions.TPose(), hideFlags);

        /// <summary>腕を下げた A ポーズのアバター（Avatar の骨格の記述は T ポーズ）。</summary>
        public static TestAvatar CreateAPose(HideFlags hideFlags = HideFlags.DontSave) => Create(TestAvatarOptions.APose(), hideFlags);

        /// <summary>ルート (1.1, 0.9, 1.05) と Armature (1, 1.2, 1) が非均一スケールのアバター。</summary>
        public static TestAvatar CreateNonUniformScale(HideFlags hideFlags = HideFlags.DontSave) => Create(TestAvatarOptions.NonUniformScale(), hideFlags);

        /// <summary>身長を変えたアバター（寸法は身長 1.6 の基準に比例）。</summary>
        public static TestAvatar CreateWithHeight(float height, HideFlags hideFlags = HideFlags.DontSave) => Create(TestAvatarOptions.WithHeight(height), hideFlags);

        /// <summary>任意ボーン（UpperChest、Neck、Shoulder、Toes、目、指）と Humanoid 以外のボーンを持たない最小のアバター。</summary>
        public static TestAvatar CreateMinimal(HideFlags hideFlags = HideFlags.DontSave) => Create(TestAvatarOptions.Minimal(), hideFlags);

        /// <summary>
        /// レイアウトの HumanDescription を作る。skeleton は全ボーン（ルートを含む。ルートは既定の配置）の T ポーズのローカル値、
        /// human は Humanoid のボーンの対応（可動域は既定値）。Twist などは Unity の既定値。
        /// </summary>
        public static HumanDescription CreateHumanDescription(TestSkeletonLayout layout)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            var nodes = layout.Nodes;
            var skeleton = new SkeletonBone[nodes.Count];
            var human = new List<HumanBone>();
            string[] humanNames = HumanTrait.BoneName;
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                skeleton[i] = new SkeletonBone
                {
                    name = n.Name,
                    position = i == 0 ? Vector3.zero : n.TPoseLocalPosition,
                    rotation = i == 0 ? Quaternion.identity : n.TPoseLocalRotation,
                    scale = i == 0 ? Vector3.one : n.LocalScale,
                };
                if (n.HumanBone >= 0 && n.HumanBone < humanNames.Length)
                {
                    var hb = new HumanBone { humanName = humanNames[n.HumanBone], boneName = n.Name };
                    hb.limit.useDefaultValues = true;
                    human.Add(hb);
                }
            }
            return new HumanDescription
            {
                human = human.ToArray(),
                skeleton = skeleton,
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false,
            };
        }

        /// <summary>
        /// AvatarBuilder.BuildHumanAvatar で Avatar を作る。root はレイアウトと同じ名前の階層を持つこと。
        /// 不正なら InvalidOperationException（作った Avatar は破棄する）。
        /// </summary>
        public static Avatar BuildAvatar(GameObject root, TestSkeletonLayout layout)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var avatar = AvatarBuilder.BuildHumanAvatar(root, CreateHumanDescription(layout));
            if (avatar == null) throw new InvalidOperationException("AvatarBuilder.BuildHumanAvatar returned null.");
            if (!avatar.isValid || !avatar.isHuman)
            {
                Object.DestroyImmediate(avatar);
                throw new InvalidOperationException($"The test avatar '{layout.Options.Name}' is not a valid humanoid (see the Console for AvatarBuilder messages).");
            }
            avatar.name = layout.Options.Name + "Avatar";
            return avatar;
        }
    }

    /// <summary>
    /// テストで作った物の後始末。IDisposable と UnityEngine.Object を登録し、<see cref="Dispose"/> で登録の逆順に破棄する。
    /// <code>
    /// private readonly TestCleanup m_Cleanup = new TestCleanup();
    /// [TearDown] public void TearDown() => m_Cleanup.Dispose();
    /// </code>
    /// </summary>
    public sealed class TestCleanup : IDisposable
    {
        private readonly List<object> m_Items = new List<object>();

        /// <summary>IDisposable を登録して返す。</summary>
        public T Add<T>(T disposable) where T : IDisposable
        {
            if (disposable != null) m_Items.Add(disposable);
            return disposable;
        }

        /// <summary>UnityEngine.Object（GameObject、Avatar、AnimationClip など）を登録して返す。</summary>
        public T AddObject<T>(T obj) where T : Object
        {
            if (obj != null) m_Items.Add(obj);
            return obj;
        }

        /// <summary>登録した数。</summary>
        public int Count => m_Items.Count;

        /// <summary>登録の逆順に破棄する。例外が出ても残りは破棄し、最初の例外を投げ直す。</summary>
        public void Dispose()
        {
            Exception first = null;
            for (int i = m_Items.Count - 1; i >= 0; i--)
            {
                try
                {
                    switch (m_Items[i])
                    {
                        case Object o:
                            if (o != null) Object.DestroyImmediate(o);
                            break;
                        case IDisposable d:
                            d.Dispose();
                            break;
                    }
                }
                catch (Exception e)
                {
                    first ??= e;
                }
            }
            m_Items.Clear();
            if (first != null) throw first;
        }
    }
}
