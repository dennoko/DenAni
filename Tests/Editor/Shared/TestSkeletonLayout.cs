using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid.Workspace;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Shared
{
    /// <summary>テスト用アバターの初期姿勢。</summary>
    public enum TestRestPose
    {
        /// <summary>腕を水平に伸ばした T ポーズ。</summary>
        TPose = 0,
        /// <summary>腕を下げた A ポーズ（肩の初期回転が T ポーズと異なる）。Avatar の骨格の記述は T ポーズにする（Unity の Enforce T-Pose と同じ）。</summary>
        APose = 1,
    }

    /// <summary>ボーンのローカル軸の向き。</summary>
    public enum TestBoneAxisStyle
    {
        /// <summary>初期姿勢でワールドの軸にそろえる（Unity で作ったリグや VRM に近い）。</summary>
        Identity = 0,
        /// <summary>+Y を子の方向に向ける（Blender 由来のリグに近い）。</summary>
        AlongBone = 1,
    }

    /// <summary>
    /// テスト用アバターの作り方。<see cref="TestAvatarFactory"/>（Unity の GameObject と Avatar）と
    /// <see cref="TestSkeletonLayout"/>（GameObject を作らない BoneTopology）の両方が使う。
    /// 寸法は身長 1.6 の人型を基準にし、<see cref="Height"/> に比例させる。アバターは +Z を向き、左手は −X 側。
    /// </summary>
    public sealed class TestAvatarOptions
    {
        public string Name = "DenAniTestAvatar";
        public TestRestPose Pose = TestRestPose.TPose;
        public TestBoneAxisStyle AxisStyle = TestBoneAxisStyle.Identity;
        /// <summary>身長（寸法の倍率は Height / 1.6）。</summary>
        public float Height = 1.6f;
        /// <summary>A ポーズで腕を下げる角度（度）。</summary>
        public float APoseArmAngle = 40f;
        /// <summary>アバタールートの位置。</summary>
        public Vector3 RootPosition = Vector3.zero;
        /// <summary>アバタールートの回転（Euler、度）。</summary>
        public Vector3 RootEuler = Vector3.zero;
        /// <summary>アバタールートのスケール（非均一にできる）。</summary>
        public Vector3 RootScale = Vector3.one;
        /// <summary>Armature のスケール（子の位置は補正するので、初期姿勢の形は変わらない。姿勢を変えると非均一スケールの影響が出る）。</summary>
        public Vector3 ArmatureScale = Vector3.one;
        public bool UpperChest = true;
        public bool Neck = true;
        public bool Shoulders = true;
        public bool Toes = true;
        public bool Eyes = true;
        public bool Jaw;
        public bool Fingers = true;
        /// <summary>Humanoid 以外のボーン（Ear_L / Ear_R、Hair、Tail、Breast_L / Breast_R）を足すか。</summary>
        public bool ExtraBones = true;

        public TestAvatarOptions Clone() => (TestAvatarOptions)MemberwiseClone();

        /// <summary>T ポーズ（既定）。</summary>
        public static TestAvatarOptions TPose() => new TestAvatarOptions();

        /// <summary>A ポーズ。</summary>
        public static TestAvatarOptions APose() => new TestAvatarOptions { Pose = TestRestPose.APose, Name = "DenAniTestAvatar_A" };

        /// <summary>ルートと Armature が非均一スケールのアバター。</summary>
        public static TestAvatarOptions NonUniformScale() => new TestAvatarOptions
        {
            Name = "DenAniTestAvatar_NonUniform",
            RootScale = new Vector3(1.1f, 0.9f, 1.05f),
            ArmatureScale = new Vector3(1f, 1.2f, 1f),
        };

        /// <summary>身長を変えたアバター。</summary>
        public static TestAvatarOptions WithHeight(float height) => new TestAvatarOptions { Name = "DenAniTestAvatar_H" + height, Height = height };

        /// <summary>任意ボーンを持たない最小のアバター。</summary>
        public static TestAvatarOptions Minimal() => new TestAvatarOptions
        {
            Name = "DenAniTestAvatar_Min",
            UpperChest = false,
            Neck = false,
            Shoulders = false,
            Toes = false,
            Eyes = false,
            Fingers = false,
            ExtraBones = false,
        };
    }

    /// <summary>
    /// テスト用の人型の骨格の配置（GameObject を作らない）。ボーンは深さ優先の前順に並ぶ。
    /// 各ボーンについて、初期姿勢（Rest）と T ポーズ（Avatar の骨格の記述に使う）のローカル値を持つ。
    /// </summary>
    public sealed class TestSkeletonLayout
    {
        /// <summary>1 本のボーン。</summary>
        public sealed class Node
        {
            public string Name;
            public int Parent;
            /// <summary>HumanBodyBones の値（Humanoid でなければ -1）。</summary>
            public int HumanBone;
            public Vector3 RestLocalPosition;
            public Quaternion RestLocalRotation;
            public Vector3 LocalScale;
            public Vector3 TPoseLocalPosition;
            public Quaternion TPoseLocalRotation;
            /// <summary>T ポーズでのワールド回転（ルートの回転を含む）。</summary>
            public Quaternion TPoseWorldRotation;
        }

        private readonly List<Node> m_Nodes = new List<Node>();

        /// <summary>ボーン（前順）。</summary>
        public IReadOnlyList<Node> Nodes => m_Nodes;

        /// <summary>作成に使った設定。</summary>
        public TestAvatarOptions Options { get; }

        private TestSkeletonLayout(TestAvatarOptions options)
        {
            Options = options;
        }

        private sealed class Spec
        {
            public string Name;
            public int Human = -1;
            public Vector3 Design; // T ポーズの設計上の位置（身長 1.6 のとき）
            public readonly List<Spec> Children = new List<Spec>();
            public bool ArmSide; // A ポーズで回す腕の部分木
            public int ArmSign; // 左 +1、右 -1
            public Spec Add(Spec c) { Children.Add(c); return c; }
        }

        private static Spec S(string name, HumanBodyBones? human, float x, float y, float z) =>
            new Spec { Name = name, Human = human.HasValue ? (int)human.Value : -1, Design = new Vector3(x, y, z) };

        /// <summary>設定から作る。</summary>
        public static TestSkeletonLayout Create(TestAvatarOptions options = null)
        {
            options ??= new TestAvatarOptions();
            var layout = new TestSkeletonLayout(options);

            // ---- 設計（T ポーズ、身長 1.6） ----
            var root = S(options.Name, null, 0f, 0f, 0f);
            var armature = root.Add(S("Armature", null, 0f, 0f, 0f));
            var hips = armature.Add(S("Hips", HumanBodyBones.Hips, 0f, 0.95f, 0f));
            foreach (int side in new[] { 1, -1 })
            {
                bool left = side == 1;
                string sfx = left ? "_L" : "_R";
                float sx = -side; // 左は -X
                var ul = hips.Add(S("UpperLeg" + sfx, left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, 0.09f * sx, 0.90f, 0f));
                var ll = ul.Add(S("LowerLeg" + sfx, left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, 0.09f * sx, 0.48f, 0.01f));
                var foot = ll.Add(S("Foot" + sfx, left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, 0.09f * sx, 0.08f, 0f));
                if (options.Toes) foot.Add(S("Toes" + sfx, left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes, 0.09f * sx, 0.02f, 0.12f));
            }
            var spine = hips.Add(S("Spine", HumanBodyBones.Spine, 0f, 1.05f, 0f));
            var chest = spine.Add(S("Chest", HumanBodyBones.Chest, 0f, 1.17f, 0f));
            var top = chest;
            if (options.UpperChest) top = chest.Add(S("UpperChest", HumanBodyBones.UpperChest, 0f, 1.27f, 0f));
            Spec headParent = top;
            if (options.Neck) headParent = top.Add(S("Neck", HumanBodyBones.Neck, 0f, 1.42f, 0f));
            var head = headParent.Add(S("Head", HumanBodyBones.Head, 0f, 1.50f, 0f));
            if (options.Eyes)
            {
                head.Add(S("Eye_L", HumanBodyBones.LeftEye, -0.03f, 1.56f, 0.08f));
                head.Add(S("Eye_R", HumanBodyBones.RightEye, 0.03f, 1.56f, 0.08f));
            }
            if (options.Jaw) head.Add(S("Jaw", HumanBodyBones.Jaw, 0f, 1.48f, 0.04f));
            if (options.ExtraBones)
            {
                head.Add(S("Ear_L", null, -0.06f, 1.60f, 0f)).Add(S("EarTip_L", null, -0.09f, 1.66f, 0f));
                head.Add(S("Ear_R", null, 0.06f, 1.60f, 0f)).Add(S("EarTip_R", null, 0.09f, 1.66f, 0f));
                head.Add(S("Hair", null, 0f, 1.62f, -0.05f));
            }
            foreach (int side in new[] { 1, -1 })
            {
                bool left = side == 1;
                string sfx = left ? "_L" : "_R";
                float sx = -side;
                Spec armParent = top;
                if (options.Shoulders)
                    armParent = top.Add(S("Shoulder" + sfx, left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, 0.03f * sx, 1.37f, 0f));
                var ua = armParent.Add(S("UpperArm" + sfx, left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, 0.13f * sx, 1.37f, 0f));
                ua.ArmSide = true;
                ua.ArmSign = side;
                var la = ua.Add(S("LowerArm" + sfx, left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, 0.38f * sx, 1.37f, -0.01f));
                var hand = la.Add(S("Hand" + sfx, left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, 0.61f * sx, 1.37f, 0f));
                if (options.Fingers)
                {
                    int first = left ? (int)HumanBodyBones.LeftThumbProximal : (int)HumanBodyBones.RightThumbProximal;
                    string[] names = { "Thumb", "Index", "Middle", "Ring", "Little" };
                    // 手首からの付け根の位置と、関節ごとの長さ（身長 1.6）
                    float[,] baseOffset = { { 0.03f, -0.01f, 0.03f }, { 0.09f, 0f, 0.03f }, { 0.095f, 0f, 0.01f }, { 0.09f, 0f, -0.01f }, { 0.08f, 0f, -0.03f } };
                    float[,] seg = { { 0.03f, 0.025f }, { 0.04f, 0.025f }, { 0.045f, 0.028f }, { 0.04f, 0.025f }, { 0.03f, 0.02f } };
                    for (int f = 0; f < 5; f++)
                    {
                        var p0 = new Vector3(0.61f * sx + baseOffset[f, 0] * sx, 1.37f + baseOffset[f, 1], baseOffset[f, 2]);
                        var p1 = p0 + new Vector3(seg[f, 0] * sx, 0f, f == 0 ? 0.01f : 0f);
                        var p2 = p1 + new Vector3(seg[f, 1] * sx, 0f, 0f);
                        var b0 = hand.Add(S(names[f] + "1" + sfx, (HumanBodyBones)(first + f * 3), p0.x, p0.y, p0.z));
                        var b1 = b0.Add(S(names[f] + "2" + sfx, (HumanBodyBones)(first + f * 3 + 1), p1.x, p1.y, p1.z));
                        b1.Add(S(names[f] + "3" + sfx, (HumanBodyBones)(first + f * 3 + 2), p2.x, p2.y, p2.z));
                    }
                }
            }
            if (options.ExtraBones)
            {
                chest.Add(S("Breast_L", null, -0.06f, 1.25f, 0.08f));
                chest.Add(S("Breast_R", null, 0.06f, 1.25f, 0.08f));
                hips.Add(S("Tail", null, 0f, 0.93f, -0.1f)).Add(S("Tail_End", null, 0f, 0.90f, -0.3f));
            }

            // ---- 前順に並べ、設計上の位置（T ポーズ、初期姿勢）とワールドの回転を求める ----
            float k = options.Height / 1.6f;
            var specs = new List<Spec>();
            var parents = new List<int>();
            var armSign = new List<int>();
            var armPivot = new List<Vector3>();
            void Visit(Spec s, int parent, int sign, Vector3 pivot)
            {
                if (s.ArmSide)
                {
                    sign = s.ArmSign;
                    pivot = s.Design * k;
                }
                specs.Add(s);
                parents.Add(parent);
                armSign.Add(sign);
                armPivot.Add(pivot);
                int me = specs.Count - 1;
                foreach (var c in s.Children) Visit(c, me, sign, pivot);
            }
            Visit(root, -1, 0, Vector3.zero);

            int n = specs.Count;
            var tPos = new Vector3[n];
            var restPos = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                tPos[i] = specs[i].Design * k;
                restPos[i] = tPos[i];
                if (options.Pose == TestRestPose.APose && armSign[i] != 0)
                {
                    Quaternion down = PoseMath.AngleAxis(armSign[i] * options.APoseArmAngle * PoseMath.Deg2Rad, new Vector3(0f, 0f, 1f));
                    restPos[i] = armPivot[i] + PoseMath.Rotate(down, tPos[i] - armPivot[i]);
                }
            }

            // ボーンの向き（ルートの回転を除いた設計空間）
            var restRot = new Quaternion[n];
            var tRot = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                Quaternion aDown = armSign[i] != 0 && options.Pose == TestRestPose.APose
                    ? PoseMath.AngleAxis(armSign[i] * options.APoseArmAngle * PoseMath.Deg2Rad, new Vector3(0f, 0f, 1f))
                    : PoseMath.Identity;
                if (options.AxisStyle == TestBoneAxisStyle.Identity || i < 2)
                {
                    restRot[i] = aDown;
                }
                else
                {
                    Vector3 dir = Vector3.zero;
                    var children = specs[i].Children;
                    if (children.Count > 0)
                    {
                        int ci = specs.IndexOf(children[0]);
                        // 体幹は上方向の子を使う
                        foreach (var c in children)
                        {
                            if (c.Human == (int)HumanBodyBones.Spine || c.Human == (int)HumanBodyBones.Chest || c.Human == (int)HumanBodyBones.UpperChest
                                || c.Human == (int)HumanBodyBones.Neck || c.Human == (int)HumanBodyBones.Head) ci = specs.IndexOf(c);
                        }
                        dir = restPos[ci] - restPos[i];
                    }
                    if (PoseMath.Length(dir) < 1e-6f) dir = restPos[i] - restPos[parents[i]];
                    Vector3 y = PoseMath.Normalize(dir, new Vector3(0f, 1f, 0f));
                    Vector3 zHint = Math.Abs(PoseMath.Dot(y, new Vector3(0f, 0f, 1f))) > 0.9f ? new Vector3(0f, 1f, 0f) : new Vector3(0f, 0f, 1f);
                    Vector3 x = PoseMath.Normalize(PoseMath.Cross(y, zHint), new Vector3(1f, 0f, 0f));
                    Vector3 z = PoseMath.Cross(x, y);
                    restRot[i] = PoseMath.FromBasis(x, y, z);
                }
                // T ポーズの記述: A ポーズで下げた腕を水平に戻す
                Quaternion aUp = PoseMath.Inverse(aDown);
                tRot[i] = PoseMath.Normalize(PoseMath.Mul(aUp, restRot[i]));
            }

            // ---- ワールド行列を上から作り、ローカル値を求める ----
            Quaternion rootRot = PoseMath.EulerToQuaternion(options.RootEuler);
            var restWorld = new Affine3[n];
            var tWorld = new Affine3[n];
            var restWorldRot = new Quaternion[n];
            var tWorldRot = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                var node = new Node
                {
                    Name = specs[i].Name,
                    Parent = parents[i],
                    HumanBone = specs[i].Human,
                    LocalScale = i == 0 ? options.RootScale : (specs[i].Name == "Armature" ? options.ArmatureScale : Vector3.one),
                };
                if (i == 0)
                {
                    node.RestLocalPosition = options.RootPosition;
                    node.RestLocalRotation = rootRot;
                    node.TPoseLocalPosition = options.RootPosition;
                    node.TPoseLocalRotation = rootRot;
                    restWorld[0] = Affine3.FromTrs(options.RootPosition, rootRot, options.RootScale);
                    tWorld[0] = restWorld[0];
                    restWorldRot[0] = rootRot;
                    tWorldRot[0] = rootRot;
                }
                else
                {
                    int p = parents[i];
                    // 設計空間 → ワールド: ルートの行列で写す（回転はルートの回転を掛ける）
                    Vector3 restW = restWorld[0].MultiplyPoint(restPos[i]);
                    Vector3 tW = tWorld[0].MultiplyPoint(tPos[i]);
                    Quaternion rRot = PoseMath.Mul(rootRot, restRot[i]);
                    Quaternion tR = PoseMath.Mul(rootRot, tRot[i]);
                    restWorld[p].TryInverseMultiplyPoint(restW, out var rl);
                    tWorld[p].TryInverseMultiplyPoint(tW, out var tl);
                    node.RestLocalPosition = rl;
                    node.TPoseLocalPosition = tl;
                    node.RestLocalRotation = PoseMath.Normalize(PoseMath.Mul(PoseMath.Inverse(restWorldRot[p]), rRot));
                    node.TPoseLocalRotation = PoseMath.Normalize(PoseMath.Mul(PoseMath.Inverse(tWorldRot[p]), tR));
                    restWorldRot[i] = rRot;
                    tWorldRot[i] = tR;
                    restWorld[i] = restWorld[p].Multiply(Affine3.FromTrs(rl, node.RestLocalRotation, node.LocalScale));
                    tWorld[i] = tWorld[p].Multiply(Affine3.FromTrs(tl, node.TPoseLocalRotation, node.LocalScale));
                }
                node.TPoseWorldRotation = tWorldRot[i];
                layout.m_Nodes.Add(node);
            }
            return layout;
        }

        /// <summary>初期姿勢をバインドポーズにした BoneTopology（GameObject を作らない）。</summary>
        public BoneTopology CreateTopology()
        {
            var defs = new BoneDefinition[m_Nodes.Count];
            for (int i = 0; i < defs.Length; i++)
            {
                var n = m_Nodes[i];
                defs[i] = new BoneDefinition(n.Name, n.Parent, n.HumanBone, n.RestLocalPosition, n.RestLocalRotation, n.LocalScale);
            }
            return BoneTopology.Create(defs);
        }

        /// <summary>T ポーズのローカル回転（ボーンのインデックスの順）。</summary>
        public Quaternion[] GetTPoseLocalRotations()
        {
            var r = new Quaternion[m_Nodes.Count];
            for (int i = 0; i < r.Length; i++) r[i] = m_Nodes[i].TPoseLocalRotation;
            return r;
        }

        /// <summary>T ポーズのワールド回転（ボーンのインデックスの順）。</summary>
        public Quaternion[] GetTPoseWorldRotations()
        {
            var r = new Quaternion[m_Nodes.Count];
            for (int i = 0; i < r.Length; i++) r[i] = m_Nodes[i].TPoseWorldRotation;
            return r;
        }

        /// <summary>名前からインデックス（無ければ -1）。</summary>
        public int IndexOf(string name)
        {
            for (int i = 0; i < m_Nodes.Count; i++) if (m_Nodes[i].Name == name) return i;
            return -1;
        }
    }
}
