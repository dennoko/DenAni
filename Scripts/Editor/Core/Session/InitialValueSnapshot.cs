using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using UnityEditor;
using UnityEngine;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>
    /// セッション開始前に記録したアバターの初期値（P1-SES-09）。Generic トラックの候補（Transform の TRS と Euler、
    /// GameObject の有効状態、BlendShape、Behaviour / Renderer の m_Enabled）の値を BindingKey → float で持つ。
    /// WD リセット用クリップの生成と、救済コマンド（アバターを元に戻す）に使う。
    /// </summary>
    [Serializable]
    public sealed class InitialValueSnapshot : ISerializationCallbackReceiver
    {
        [SerializeField] private List<BindingKey> m_Keys = new List<BindingKey>();
        [SerializeField] private List<float> m_Values = new List<float>();
        [NonSerialized] private Dictionary<BindingKey, float> m_Map;

        private Dictionary<BindingKey, float> Map
        {
            get
            {
                if (m_Map == null)
                {
                    m_Map = new Dictionary<BindingKey, float>();
                    int n = Math.Min(m_Keys.Count, m_Values.Count);
                    for (int i = 0; i < n; i++) m_Map[m_Keys[i]] = m_Values[i];
                }
                return m_Map;
            }
        }

        /// <summary>記録した値の数。</summary>
        public int Count => Map.Count;

        /// <summary>記録したすべての値。</summary>
        public IEnumerable<KeyValuePair<BindingKey, float>> Entries => Map;

        /// <summary>
        /// 値を取得する。Euler の別名（localEulerAngles / localEulerAnglesBaked）は localEulerAnglesRaw として探す。
        /// </summary>
        public bool TryGetValue(BindingKey key, out float value)
        {
            if (Map.TryGetValue(key, out value)) return true;
            var prop = key.PropertyName;
            if (key.IsTransform && prop.StartsWith("localEulerAngles", StringComparison.Ordinal) && prop.Length >= 2)
            {
                var alias = new BindingKey(key.Path, key.TypeName, "localEulerAnglesRaw" + prop.Substring(prop.Length - 2));
                return Map.TryGetValue(alias, out value);
            }
            return false;
        }

        /// <summary>値を設定する。</summary>
        public void Set(BindingKey key, float value)
        {
            if (!Map.ContainsKey(key))
            {
                m_Keys.Add(key);
                m_Values.Add(value);
            }
            else
            {
                int i = m_Keys.IndexOf(key);
                if (i >= 0) m_Values[i] = value;
            }
            Map[key] = value;
        }

        /// <summary>アバター配下の Generic トラック候補の現在値を記録する。AnimationMode を始める前に呼ぶこと。</summary>
        public static InitialValueSnapshot Capture(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var snapshot = new InitialValueSnapshot();
            var rootTransform = root.transform;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                string path = t == rootTransform ? string.Empty : AnimationUtility.CalculateTransformPath(t, rootTransform);
                var p = t.localPosition;
                var q = t.localRotation;
                var e = t.localEulerAngles;
                var s = t.localScale;
                AddVector(snapshot, path, typeof(Transform), "m_LocalPosition", p);
                AddQuaternion(snapshot, path, q);
                AddVector(snapshot, path, typeof(Transform), "localEulerAnglesRaw", e);
                AddVector(snapshot, path, typeof(Transform), "m_LocalScale", s);
                snapshot.Set(BindingKey.Create(path, typeof(GameObject), "m_IsActive"), t.gameObject.activeSelf ? 1f : 0f);

                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null || c is Transform) continue;
                    if (c is Behaviour b) snapshot.Set(BindingKey.Create(path, c.GetType(), "m_Enabled"), b.enabled ? 1f : 0f);
                    else if (c is Renderer r) snapshot.Set(BindingKey.Create(path, c.GetType(), "m_Enabled"), r.enabled ? 1f : 0f);
                    if (c is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        var mesh = smr.sharedMesh;
                        for (int i = 0; i < mesh.blendShapeCount; i++)
                            snapshot.Set(BindingKey.Create(path, typeof(SkinnedMeshRenderer), "blendShape." + mesh.GetBlendShapeName(i)), smr.GetBlendShapeWeight(i));
                    }
                }
            }
            return snapshot;
        }

        private static void AddVector(InitialValueSnapshot s, string path, Type type, string baseName, Vector3 v)
        {
            s.Set(BindingKey.Create(path, type, baseName + ".x"), v.x);
            s.Set(BindingKey.Create(path, type, baseName + ".y"), v.y);
            s.Set(BindingKey.Create(path, type, baseName + ".z"), v.z);
        }

        private static void AddQuaternion(InitialValueSnapshot s, string path, Quaternion q)
        {
            s.Set(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.x"), q.x);
            s.Set(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.y"), q.y);
            s.Set(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.z"), q.z);
            s.Set(BindingKey.Create(path, typeof(Transform), "m_LocalRotation.w"), q.w);
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            m_Map = null;
            if (m_Keys == null) m_Keys = new List<BindingKey>();
            if (m_Values == null) m_Values = new List<float>();
        }
    }
}
