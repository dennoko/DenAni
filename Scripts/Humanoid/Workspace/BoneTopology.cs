using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dennokoworks.DenAni.Humanoid.Workspace
{
    /// <summary>BoneTopology を作るときの 1 本のボーンの定義。</summary>
    public struct BoneDefinition
    {
        /// <summary>名前（パスの要素）。</summary>
        public string Name;
        /// <summary>親のインデックス（ルートは -1）。自分より前のインデックスであること。</summary>
        public int Parent;
        /// <summary>HumanBodyBones の値。Humanoid のボーンでなければ -1。</summary>
        public int HumanBone;
        /// <summary>バインドポーズ（初期値）のローカル位置。</summary>
        public Vector3 LocalPosition;
        /// <summary>バインドポーズのローカル回転。</summary>
        public Quaternion LocalRotation;
        /// <summary>バインドポーズのローカルスケール。</summary>
        public Vector3 LocalScale;

        public BoneDefinition(string name, int parent, int humanBone, Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
        {
            Name = name;
            Parent = parent;
            HumanBone = humanBone;
            LocalPosition = localPosition;
            LocalRotation = localRotation;
            LocalScale = localScale;
        }
    }

    /// <summary>
    /// ボーンの構造（不変）。インデックス 0 がアバタールートで、ボーンは深さ優先の前順（親が子より前、部分木が連続）に並ぶ。
    /// 親インデックス、名前とパス（ルートからの相対。ルートは空文字）、HumanBodyBones との対応、バインドポーズを持つ。
    /// </summary>
    public sealed class BoneTopology
    {
        /// <summary>HumanBodyBones の数（LastBone）。</summary>
        public const int HumanBoneCount = (int)HumanBodyBones.LastBone;

        private readonly int[] m_Parents;
        private readonly int[] m_SubtreeEnd;
        private readonly int[] m_Depth;
        private readonly string[] m_Names;
        private readonly string[] m_Paths;
        private readonly int[] m_HumanOfBone;
        private readonly int[] m_BoneOfHuman;
        private readonly Vector3[] m_BindPositions;
        private readonly Quaternion[] m_BindRotations;
        private readonly Vector3[] m_BindScales;
        private readonly bool[] m_HumanRelevant;
        private readonly int[] m_HumanRelevantList;
        private readonly Dictionary<string, int> m_ByPath;

        private BoneTopology(IReadOnlyList<BoneDefinition> bones)
        {
            int n = bones.Count;
            m_Parents = new int[n];
            m_SubtreeEnd = new int[n];
            m_Depth = new int[n];
            m_Names = new string[n];
            m_Paths = new string[n];
            m_HumanOfBone = new int[n];
            m_BoneOfHuman = new int[HumanBoneCount];
            m_BindPositions = new Vector3[n];
            m_BindRotations = new Quaternion[n];
            m_BindScales = new Vector3[n];
            m_HumanRelevant = new bool[n];
            m_ByPath = new Dictionary<string, int>(n, StringComparer.Ordinal);
            for (int h = 0; h < HumanBoneCount; h++) m_BoneOfHuman[h] = -1;

            for (int i = 0; i < n; i++)
            {
                var b = bones[i];
                if (i == 0)
                {
                    if (b.Parent != -1) throw new ArgumentException("Bone 0 must be the root (Parent = -1).");
                }
                else
                {
                    if (b.Parent < 0 || b.Parent >= i) throw new ArgumentException($"Bone {i} ('{b.Name}') must have a parent with a smaller index.");
                    // 前順の条件: i-1 は親の部分木に含まれる
                    int a = i - 1;
                    while (a >= 0 && a != b.Parent) a = m_Parents[a];
                    if (a != b.Parent) throw new ArgumentException($"Bones must be in depth-first pre-order (bone {i} '{b.Name}').");
                }
                m_Parents[i] = b.Parent;
                m_Depth[i] = i == 0 ? 0 : m_Depth[b.Parent] + 1;
                m_Names[i] = b.Name ?? string.Empty;
                m_Paths[i] = i == 0 ? string.Empty : (b.Parent == 0 ? m_Names[i] : m_Paths[b.Parent] + "/" + m_Names[i]);
                if (!m_ByPath.ContainsKey(m_Paths[i])) m_ByPath.Add(m_Paths[i], i);
                m_HumanOfBone[i] = -1;
                if (b.HumanBone >= 0 && b.HumanBone < HumanBoneCount)
                {
                    if (m_BoneOfHuman[b.HumanBone] >= 0) throw new ArgumentException($"Human bone {(HumanBodyBones)b.HumanBone} is assigned twice.");
                    m_BoneOfHuman[b.HumanBone] = i;
                    m_HumanOfBone[i] = b.HumanBone;
                }
                m_BindPositions[i] = b.LocalPosition;
                m_BindRotations[i] = PoseMath.Normalize(b.LocalRotation);
                m_BindScales[i] = b.LocalScale;
            }

            for (int i = n - 1; i >= 0; i--)
            {
                int end = i + 1;
                while (end < n && IsDescendantSlow(end, i)) end = m_SubtreeEnd[end];
                m_SubtreeEnd[i] = end;
            }

            // Humanoid に関係するボーン: Humanoid のボーンとその祖先
            for (int i = 0; i < n; i++)
            {
                if (m_HumanOfBone[i] < 0) continue;
                for (int a = i; a >= 0 && !m_HumanRelevant[a]; a = m_Parents[a]) m_HumanRelevant[a] = true;
            }
            var list = new List<int>();
            for (int i = 0; i < n; i++) if (m_HumanRelevant[i]) list.Add(i);
            m_HumanRelevantList = list.ToArray();
        }

        private bool IsDescendantSlow(int bone, int ancestor)
        {
            for (int a = m_Parents[bone]; a >= 0; a = m_Parents[a])
            {
                if (a == ancestor) return true;
                if (a < ancestor) return false;
            }
            return false;
        }

        /// <summary>定義の列から作る。前順でなければ ArgumentException。</summary>
        public static BoneTopology Create(IReadOnlyList<BoneDefinition> bones)
        {
            if (bones == null) throw new ArgumentNullException(nameof(bones));
            if (bones.Count == 0) throw new ArgumentException("At least the root bone is required.", nameof(bones));
            return new BoneTopology(bones);
        }

        /// <summary>ボーンの数。</summary>
        public int BoneCount => m_Parents.Length;

        /// <summary>親のインデックス（ルートは -1）。</summary>
        public int GetParent(int bone) => m_Parents[bone];

        /// <summary>部分木の終端（このボーンの子孫は [bone + 1, SubtreeEnd) に並ぶ）。</summary>
        public int GetSubtreeEnd(int bone) => m_SubtreeEnd[bone];

        /// <summary>ルートからの深さ（ルートは 0）。</summary>
        public int GetDepth(int bone) => m_Depth[bone];

        /// <summary>bone が ancestor の子孫（自分自身を含む）か。</summary>
        public bool IsInSubtree(int bone, int ancestor) => bone >= ancestor && bone < m_SubtreeEnd[ancestor];

        /// <summary>名前。</summary>
        public string GetName(int bone) => m_Names[bone];

        /// <summary>ルートからの相対パス（ルートは空文字）。AnimationClip のバインディングのパスと同じ形式。</summary>
        public string GetPath(int bone) => m_Paths[bone];

        /// <summary>パスからボーンを探す。無ければ -1。</summary>
        public int FindByPath(string path) => path != null && m_ByPath.TryGetValue(path, out int i) ? i : -1;

        /// <summary>Humanoid のボーンのインデックス。割り当てが無ければ -1。</summary>
        public int GetBoneIndex(HumanBodyBones bone)
        {
            int h = (int)bone;
            return h >= 0 && h < HumanBoneCount ? m_BoneOfHuman[h] : -1;
        }

        /// <summary>Humanoid のボーンが割り当てられているか。</summary>
        public bool HasHumanBone(HumanBodyBones bone) => GetBoneIndex(bone) >= 0;

        /// <summary>ボーンに割り当てられた HumanBodyBones（無ければ -1）。</summary>
        public int GetHumanBone(int bone) => m_HumanOfBone[bone];

        /// <summary>Humanoid のボーンか、その祖先か（変換器が同期する対象）。</summary>
        public bool IsHumanRelevant(int bone) => m_HumanRelevant[bone];

        /// <summary>Humanoid のボーンとその祖先（インデックスの順）。</summary>
        public IReadOnlyList<int> HumanRelevantBones => m_HumanRelevantList;

        /// <summary>バインドポーズのローカル位置。</summary>
        public Vector3 GetBindLocalPosition(int bone) => m_BindPositions[bone];

        /// <summary>バインドポーズのローカル回転。</summary>
        public Quaternion GetBindLocalRotation(int bone) => m_BindRotations[bone];

        /// <summary>バインドポーズのローカルスケール。</summary>
        public Vector3 GetBindLocalScale(int bone) => m_BindScales[bone];

        /// <summary>Humanoid のボーンのうち、最も近い祖先の Humanoid ボーン（無ければ -1。HumanBodyBones の値ではなくボーンのインデックス）。</summary>
        public int GetHumanAncestor(int bone)
        {
            for (int a = m_Parents[bone]; a >= 0; a = m_Parents[a])
                if (m_HumanOfBone[a] >= 0) return a;
            return -1;
        }

        /// <summary>定義の列に戻す（バインドポーズを差し替えた複製を作るときなどに使う）。</summary>
        public BoneDefinition[] ToDefinitions()
        {
            var defs = new BoneDefinition[BoneCount];
            for (int i = 0; i < defs.Length; i++)
                defs[i] = new BoneDefinition(m_Names[i], m_Parents[i], m_HumanOfBone[i], m_BindPositions[i], m_BindRotations[i], m_BindScales[i]);
            return defs;
        }
    }
}
