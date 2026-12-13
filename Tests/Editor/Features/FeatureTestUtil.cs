using System;
using System.Collections.Generic;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Features
{
    /// <summary>Features のテストの補助。</summary>
    internal static class FeatureTestUtil
    {
        public const float Fps = 60f;

        public static ChannelId Pos(string path, char axis) => ChannelId.ForBinding(path, typeof(Transform), "m_LocalPosition." + axis);
        public static ChannelId BlendShape(string path, string name) => ChannelId.ForBinding(path, typeof(SkinnedMeshRenderer), "blendShape." + name);
        public static ChannelId Active(string path) => ChannelId.ForBinding(path, typeof(GameObject), "m_IsActive");

        public static float T(int frame) => FrameMath.FrameToTime(frame, Fps);

        /// <summary>(時刻, 値) の組から ClampedAuto のカーブを作る。</summary>
        public static Curve AutoCurve(params float[] timeValuePairs)
        {
            if (timeValuePairs.Length % 2 != 0) throw new ArgumentException("pairs");
            var c = new Curve();
            for (int i = 0; i < timeValuePairs.Length; i += 2) c.SetKey(new Key(timeValuePairs[i], timeValuePairs[i + 1]));
            c.UpdateAllTangents();
            return c;
        }

        /// <summary>値が一定のカーブ（2 つのキー）。</summary>
        public static Curve Constant(float value, float endTime = 1f) => AutoCurve(0f, value, endTime, value);

        /// <summary>毎フレームのキー（frames + 1 個）で f(t) を表すカーブ。</summary>
        public static Curve Sampled(int frames, Func<float, float> f)
        {
            var c = new Curve();
            for (int i = 0; i <= frames; i++)
            {
                float t = T(i);
                c.SetKey(new Key(t, f(t)));
            }
            c.UpdateAllTangents();
            return c;
        }

        /// <summary>部位の最初の Muscle。</summary>
        public static ChannelId MuscleOf(HumanPart part)
        {
            foreach (var m in MuscleMap.All) if (m.Part == part) return ChannelId.Muscle(m.Index);
            throw new InvalidOperationException("No muscle for " + part);
        }

        /// <summary>骨の最初の Muscle。</summary>
        public static ChannelId MuscleOfBone(HumanBodyBones bone)
        {
            foreach (var m in MuscleMap.All) if (m.Bone == bone) return ChannelId.Muscle(m.Index);
            throw new InvalidOperationException("No muscle for " + bone);
        }

        public static CommandBus Bus(ClipDocument doc, DocumentCompiler compiler = null)
        {
            var bus = new CommandBus(doc, new History());
            if (compiler != null) bus.DocumentChanged += e => compiler.NotifyChanged(e.Changes);
            return bus;
        }

        public static float Eval(CompiledClip clip, ChannelId ch, float time)
        {
            Assert.IsTrue(clip.TryGetCurve(ch, out var c), "Compiled curve not found: " + ch);
            return c.Evaluate(time);
        }

        public static void AreClose(float expected, float actual, float tolerance, string message = null) =>
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance), message);

        /// <summary>2 つのコンパイル結果のカーブ（キー）が一致するか。</summary>
        public static void AssertSameCurves(CompiledClip a, CompiledClip b, IEnumerable<ChannelId> channels)
        {
            foreach (var ch in channels)
            {
                Assert.IsTrue(a.TryGetCurve(ch, out var ca), "missing in a: " + ch);
                Assert.IsTrue(b.TryGetCurve(ch, out var cb), "missing in b: " + ch);
                Assert.AreEqual(ca.Keys.Count, cb.Keys.Count, "key count " + ch);
                for (int i = 0; i < ca.Keys.Count; i++) Assert.AreEqual(ca.Keys[i], cb.Keys[i], $"key {i} of {ch}");
            }
        }
    }
}
