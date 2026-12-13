using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using TangentMode = Dennokoworks.DenAni.Model.Document.TangentMode;
using UnityTangentMode = UnityEditor.AnimationUtility.TangentMode;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>
    /// 調査用（一時的）: Unity の AnimationUtility が計算した自動接線を、いろいろな形について
    /// Library/DenAniTests/TangentDump.txt に書き出す。ClampedAuto の式を Unity に合わせるための資料。常に成功する。
    /// </summary>
    public class UnityTangentDumpTests
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [Test]
        public void DumpUnityAutoTangents()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# kind | keys (t:v ...) | modes (L/R per key) | unity in/out per key | denani in/out per key");

            // 3 キーの中央（単調増加）
            float[] dts = { 0.1f, 0.3f, 1f, 2f, 3f };
            float[] dv1s = { 0.5f, 1f, 3f };
            float[] dv2s = { 0.25f, 1f, 4f, 9f };
            foreach (var mode in new[] { TangentMode.ClampedAuto, TangentMode.Auto })
            foreach (float dt1 in dts)
            foreach (float dt2 in dts)
            foreach (float dv1 in dv1s)
            foreach (float dv2 in dv2s)
            {
                var values = new List<(float, float)> { (0f, 0f), (dt1, dv1), (dt1 + dt2, dv1 + dv2) };
                Dump(sb, "mono3", values, i => (mode, mode));
            }

            // 単調減少、4 キー（外側のキーが影響するか）
            foreach (var mode in new[] { TangentMode.ClampedAuto, TangentMode.Auto })
            {
                Dump(sb, "dec3", new List<(float, float)> { (0f, 5f), (1f, 4f), (1.5f, 0f) }, i => (mode, mode));
                Dump(sb, "dec3", new List<(float, float)> { (0f, 5f), (0.2f, 4.5f), (3f, 0f) }, i => (mode, mode));
                Dump(sb, "four", new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 3f), (3f, 10f) }, i => (mode, mode));
                Dump(sb, "four", new List<(float, float)> { (0f, -3f), (1f, 1f), (2f, 3f), (3f, 10f) }, i => (mode, mode));
                Dump(sb, "one", new List<(float, float)> { (0f, 5f) }, i => (mode, mode));
                Dump(sb, "two", new List<(float, float)> { (0f, 0f), (1f, 3f) }, i => (mode, mode));
                Dump(sb, "flat", new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 1f), (3f, 2f) }, i => (mode, mode));
                Dump(sb, "eq", new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 2f), (3f, 3f) }, i => (mode, mode));
            }

            // 片側だけのモード
            var mixed = new[]
            {
                (TangentMode.ClampedAuto, TangentMode.Linear), (TangentMode.Linear, TangentMode.ClampedAuto),
                (TangentMode.Auto, TangentMode.Linear), (TangentMode.Linear, TangentMode.Auto),
                (TangentMode.ClampedAuto, TangentMode.Constant), (TangentMode.Constant, TangentMode.Auto),
                (TangentMode.Free, TangentMode.ClampedAuto), (TangentMode.Auto, TangentMode.Free),
                (TangentMode.ClampedAuto, TangentMode.Auto),
            };
            foreach (var (l, r) in mixed)
                Dump(sb, "mixed", new List<(float, float)> { (0f, 0f), (1f, 1f), (2f, 3f) }, i => (l, r));

            var dir = TestResultFileReporter.OutputDirectory;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "TangentDump.txt"), sb.ToString(), new UTF8Encoding(false));
            Assert.Pass("written to " + dir);
        }

        private static void Dump(StringBuilder sb, string kind, List<(float t, float v)> values, System.Func<int, (TangentMode, TangentMode)> modes)
        {
            var unity = new AnimationCurve();
            foreach (var (t, v) in values) unity.AddKey(new Keyframe(t, v, 0.5f, -0.5f));
            for (int i = 0; i < unity.length; i++)
            {
                var (l, r) = modes(i);
                AnimationUtility.SetKeyLeftTangentMode(unity, i, (UnityTangentMode)(int)l);
                AnimationUtility.SetKeyRightTangentMode(unity, i, (UnityTangentMode)(int)r);
            }
            var keys = new List<Key>();
            for (int i = 0; i < unity.length; i++)
            {
                var kf = unity[i];
                keys.Add(Key.FromKeyframe(new Keyframe(kf.time, kf.value, 0.5f, -0.5f),
                    (TangentMode)(int)AnimationUtility.GetKeyLeftTangentMode(unity, i),
                    (TangentMode)(int)AnimationUtility.GetKeyRightTangentMode(unity, i),
                    AnimationUtility.GetKeyBroken(unity, i)));
            }
            TangentRules.UpdateAllTangents(keys);

            sb.Append(kind).Append(" |");
            foreach (var (t, v) in values) sb.Append(' ').Append(F(t)).Append(':').Append(F(v));
            sb.Append(" |");
            for (int i = 0; i < unity.length; i++)
                sb.Append(' ').Append(AnimationUtility.GetKeyLeftTangentMode(unity, i)).Append('/').Append(AnimationUtility.GetKeyRightTangentMode(unity, i))
                  .Append(AnimationUtility.GetKeyBroken(unity, i) ? "(b)" : "");
            sb.Append(" | unity");
            for (int i = 0; i < unity.length; i++) sb.Append(' ').Append(F(unity[i].inTangent)).Append('/').Append(F(unity[i].outTangent));
            sb.Append(" | denani");
            for (int i = 0; i < keys.Count; i++) sb.Append(' ').Append(F(keys[i].InTangent)).Append('/').Append(F(keys[i].OutTangent));
            sb.AppendLine();
        }

        private static string F(float f) => f.ToString("R", Inv);
    }
}
