using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>Model のテスト用の補助。</summary>
    internal static class ModelTestUtil
    {
        public static ChannelId Pos(string path, char axis) => ChannelId.ForBinding(path, typeof(Transform), "m_LocalPosition." + axis);
        public static ChannelId Rot(string path, char axis) => ChannelId.ForBinding(path, typeof(Transform), "m_LocalRotation." + axis);
        public static ChannelId Euler(string path, char axis) => ChannelId.ForBinding(path, typeof(Transform), "localEulerAnglesRaw." + axis);
        public static ChannelId BlendShape(string path, string name) => ChannelId.ForBinding(path, typeof(SkinnedMeshRenderer), "blendShape." + name);
        public static ChannelId Active(string path) => ChannelId.ForBinding(path, typeof(GameObject), "m_IsActive");

        /// <summary>(時刻, 値) の組から ClampedAuto のカーブを作り、接線を計算する。</summary>
        public static Curve AutoCurve(params float[] timeValuePairs)
        {
            if (timeValuePairs.Length % 2 != 0) throw new ArgumentException("pairs");
            var c = new Curve();
            for (int i = 0; i < timeValuePairs.Length; i += 2) c.SetKey(new Key(timeValuePairs[i], timeValuePairs[i + 1]));
            c.UpdateAllTangents();
            return c;
        }

        /// <summary>Muscle 2 本、Position の xyz、BlendShape を持つドキュメント。</summary>
        public static ClipDocument SampleDocument()
        {
            var doc = new ClipDocument(60f, 120) { Name = "Sample", TargetGuid = "target-guid", OriginGuid = "origin-guid" };
            doc.AddTrack(ChannelId.Muscle(39), AutoCurve(0f, 0f, 1f, 0.5f, 2f, -0.25f));
            doc.AddTrack(ChannelId.Muscle(48), AutoCurve(0f, 0.1f, 2f, 0.2f));
            doc.AddTrack(Pos("Armature/Hips/Prop", 'x'), AutoCurve(0f, 0f, 1f, 1f));
            doc.AddTrack(Pos("Armature/Hips/Prop", 'y'), AutoCurve(0f, 1f, 1f, 2f));
            doc.AddTrack(Pos("Armature/Hips/Prop", 'z'), AutoCurve(0f, 2f, 1f, 3f));
            doc.AddTrack(BlendShape("Body", "Smile"), AutoCurve(0f, 0f, 0.5f, 100f, 1f, 0f));
            return doc;
        }

        /// <summary>Apply → Revert → Apply が同じ結果になり、Revert で元に戻ることを確かめる。</summary>
        public static void AssertApplyRevertApply(ClipDocument doc, IDocumentCommand command)
        {
            var before = doc.Clone();
            var ctx = new DocumentMutationContext(doc);
            command.Apply(ctx);
            var afterFirst = doc.Clone();

            command.Revert(new DocumentMutationContext(doc));
            Assert.IsTrue(doc.ContentEquals(before, out var diff1), "Revert did not restore the document: " + diff1);

            command.Apply(new DocumentMutationContext(doc));
            Assert.IsTrue(doc.ContentEquals(afterFirst, out var diff2), "Second Apply differs from the first: " + diff2);

            command.Revert(new DocumentMutationContext(doc));
            Assert.IsTrue(doc.ContentEquals(before, out var diff3), "Second Revert did not restore the document: " + diff3);
            command.Apply(new DocumentMutationContext(doc));
        }

        public static Key[] Keys(IReadOnlyTrack track) => track.Curve.ToArray();

        public static IReadOnlyTrack Track(IReadOnlyClipDocument doc, ChannelId ch)
        {
            Assert.IsTrue(doc.TryGetTrackByChannel(ch, out var t), "Track not found: " + ch);
            return t;
        }

        /// <summary>float をほぼ等しいとみなす（∞ と NaN は一致を要求する）。</summary>
        public static void AreClose(float expected, float actual, float tolerance, string message = null)
        {
            if (float.IsNaN(expected) || float.IsInfinity(expected) || float.IsNaN(actual) || float.IsInfinity(actual))
            {
                Assert.AreEqual(expected, actual, message);
                return;
            }
            float scale = Math.Max(1f, Math.Max(Math.Abs(expected), Math.Abs(actual)));
            Assert.That(Math.Abs(expected - actual), Is.LessThanOrEqualTo(tolerance * scale), $"{message} expected {expected:R} but was {actual:R}");
        }
    }

    /// <summary>テスト用の拡張データ（JsonUtility で復元される）。</summary>
    [Serializable]
    [DenAniTypeId("test.sample")]
    internal sealed class SampleExtension : IDocumentExtension
    {
        public int number;
        public string text = "";
        public List<float> values = new List<float>();

        public string TypeId => "test.sample";
        public int SchemaVersion => 2;
        public string ToJson() => JsonUtility.ToJson(this);

        public IDocumentExtension CloneDeep() => new SampleExtension { number = number, text = text, values = new List<float>(values) };
    }

    /// <summary>テスト用の拡張データ（独自の復元処理を持つ）。</summary>
    [Serializable]
    [DenAniTypeId("test.restorable")]
    internal sealed class RestorableExtension : IRestorableDocumentExtension
    {
        public string payload = "";
        public int restoredFromVersion = -1;

        public string TypeId => "test.restorable";
        public int SchemaVersion => 3;
        public string ToJson() => payload;
        public IDocumentExtension CloneDeep() => new RestorableExtension { payload = payload, restoredFromVersion = restoredFromVersion };

        public void RestoreFromJson(string json, int schemaVersion)
        {
            if (json == "throw") throw new InvalidOperationException("broken payload");
            payload = json;
            restoredFromVersion = schemaVersion;
        }
    }
}
