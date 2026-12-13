using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Editor.Features.Colliders;
using Dennokoworks.DenAni.IK.Contacts;
using Dennokoworks.DenAni.IK.Xpbd;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>Edit Mode でシーンの Collider から接触を作る（Play Mode に入らない）。</summary>
    public class ColliderContactTests
    {
        // ほかのシーンの物体と重ならないよう遠くに置く
        private static readonly Vector3 Origin = new Vector3(5000f, 5000f, 5000f);
        private readonly List<Object> m_Created = new List<Object>();
        private SceneColliderContactProvider m_Provider;

        [TearDown]
        public void TearDown()
        {
            m_Provider?.Dispose();
            m_Provider = null;
            foreach (var o in m_Created) if (o != null) Object.DestroyImmediate(o);
            m_Created.Clear();
        }

        private GameObject Make(string name, Transform parent = null)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave };
            if (parent != null) go.transform.SetParent(parent, false);
            m_Created.Add(go);
            return go;
        }

        /// <summary>上面が Origin.y にある床の箱（10 × 1 × 10）。</summary>
        private BoxCollider Floor(Transform parent = null)
        {
            var go = Make("Floor", parent);
            go.transform.position = Origin + new Vector3(0f, -0.5f, 0f);
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(10f, 1f, 10f);
            return box;
        }

        private int Collect(Vector3 p, float r, ContactParticleFlags flags, ContactConstraint[] output)
        {
            m_Provider.Prepare();
            return m_Provider.Collect(new[] { p }, new[] { r }, new[] { flags }, output);
        }

        private static float Violation(in ContactConstraint c, Vector3 x) => Vector3.Dot(c.Normal, x - c.Point) - c.Radius;

        [Test]
        public void NearFloor_ProducesUpwardConstraint()
        {
            Floor();
            m_Provider = new SceneColliderContactProvider();
            var output = new ContactConstraint[4];
            var p = Origin + new Vector3(0f, 0.02f, 0f);
            int n = Collect(p, 0.05f, ContactParticleFlags.Environment, output);
            Assert.AreEqual(1, n);
            Assert.AreEqual(0, output[0].Particle);
            Assert.That(Vector3.Angle(Vector3.up, output[0].Normal), Is.LessThan(0.5f));
            Assert.That(Violation(output[0], p), Is.EqualTo(0.02f - 0.05f).Within(1e-4f));
            Assert.AreEqual(0.05f, output[0].Radius);
        }

        [Test]
        public void InsideCollider_PushesOutThroughNearestFace()
        {
            Floor();
            m_Provider = new SceneColliderContactProvider();
            var output = new ContactConstraint[4];
            var p = Origin + new Vector3(0.3f, -0.1f, 0.2f);
            int n = Collect(p, 0.05f, ContactParticleFlags.Environment, output);
            Assert.AreEqual(1, n);
            Assert.That(Vector3.Angle(Vector3.up, output[0].Normal), Is.LessThan(1f));
            // 押し出すには 0.1 + 0.05 上げる必要がある
            Assert.That(Violation(output[0], p), Is.EqualTo(-0.15f).Within(2e-3f));
            var projected = p - output[0].Normal * Violation(output[0], p);
            Assert.That(projected.y - Origin.y, Is.EqualTo(0.05f).Within(2e-3f));
        }

        [Test]
        public void FarOrNonEnvironmentParticles_AreIgnored()
        {
            Floor();
            m_Provider = new SceneColliderContactProvider { Margin = 0.05f };
            var output = new ContactConstraint[4];
            Assert.AreEqual(0, Collect(Origin + new Vector3(0f, 1f, 0f), 0.05f, ContactParticleFlags.Environment, output));
            Assert.AreEqual(0, Collect(Origin + new Vector3(0f, 0.02f, 0f), 0.05f, ContactParticleFlags.BodyQuery, output));
            m_Provider.Enabled = false;
            Assert.AreEqual(0, Collect(Origin + new Vector3(0f, 0.02f, 0f), 0.05f, ContactParticleFlags.Environment, output));
        }

        [Test]
        public void AvatarOwnCollidersTriggersAndLayers_AreExcluded()
        {
            var avatar = Make("Avatar");
            Floor(avatar.transform);
            m_Provider = new SceneColliderContactProvider(avatar);
            var output = new ContactConstraint[4];
            var p = Origin + new Vector3(0f, 0.02f, 0f);
            Assert.AreEqual(0, Collect(p, 0.05f, ContactParticleFlags.Environment, output), "the avatar's own collider");

            var trigger = Floor();
            trigger.isTrigger = true;
            Assert.AreEqual(0, Collect(p, 0.05f, ContactParticleFlags.Environment, output), "trigger");

            var other = Floor();
            other.gameObject.layer = 4; // Water
            m_Provider.LayerMask = ~(1 << 4);
            Assert.AreEqual(0, Collect(p, 0.05f, ContactParticleFlags.Environment, output), "layer mask");
            m_Provider.LayerMask = ~0;
            Assert.AreEqual(1, Collect(p, 0.05f, ContactParticleFlags.Environment, output));
        }

        [Test]
        public void SphereAndCapsuleColliders_GiveRadialNormals()
        {
            var go = Make("Ball");
            go.transform.position = Origin;
            go.AddComponent<SphereCollider>().radius = 0.5f;
            m_Provider = new SceneColliderContactProvider();
            var output = new ContactConstraint[4];
            var p = Origin + new Vector3(0.53f, 0f, 0f);
            Assert.AreEqual(1, Collect(p, 0.05f, ContactParticleFlags.Environment, output));
            Assert.That(Vector3.Angle(Vector3.right, output[0].Normal), Is.LessThan(0.5f));
            Assert.That(Violation(output[0], p), Is.EqualTo(0.03f - 0.05f).Within(1e-3f));
        }

        [Test]
        public void Collect_RespectsOutputCapacity()
        {
            Floor();
            m_Provider = new SceneColliderContactProvider();
            m_Provider.Prepare();
            var positions = new[] { Origin + new Vector3(0f, 0.01f, 0f), Origin + new Vector3(1f, 0.01f, 0f), Origin + new Vector3(2f, 0.01f, 0f) };
            var radii = new[] { 0.05f, 0.05f, 0.05f };
            var flags = new[] { ContactParticleFlags.Environment, ContactParticleFlags.Environment, ContactParticleFlags.Environment };
            var output = new ContactConstraint[2];
            Assert.AreEqual(2, m_Provider.Collect(positions, radii, flags, output));
        }

        [Test]
        public void ContactSettings_ExtensionCloneAndJson()
        {
            var s = new ContactSettingsExtension { UseSceneColliders = true, FloorHeight = 0.25f, LayerMask = 5 };
            var c = (ContactSettingsExtension)s.CloneDeep();
            Assert.AreEqual(s.ToJson(), c.ToJson());
            var restored = new ContactSettingsExtension();
            JsonUtility.FromJsonOverwrite(s.ToJson(), restored);
            Assert.IsTrue(restored.UseSceneColliders);
            Assert.AreEqual(5, restored.LayerMask);
            Assert.AreEqual(ContactSettingsExtension.TypeIdValue, restored.TypeId);
        }
    }
}
