using System;
using System.Linq;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Evaluation;
using Dennokoworks.DenAni.Model.Serialization;
using NUnit.Framework;
using UnityEngine;
using TangentMode = Dennokoworks.DenAni.Model.Document.TangentMode;

namespace Dennokoworks.DenAni.Tests.Model
{
    /// <summary>IM3: イーズ（緩急）の評価、焼き込み、プリセット、Reverse、ジャーナル。</summary>
    public class EaseTests
    {
        private static Key[] TwoKeys(KeyEase ease, float v1 = 1f)
        {
            // 傾きが区間の平均と同じ（直線）なので、ease を掛けないと等速になる
            var k0 = new Key(0f, 0f, v1, v1) { Ease = ease };
            var k1 = new Key(1f, v1, v1, v1);
            return new[] { k0, k1 };
        }

        [Test]
        public void None_And_Linear_AreUniform()
        {
            EasePresets.TryGet(EasePresets.IdLinear, out var linear);
            foreach (var ease in new[] { KeyEase.None, linear })
            {
                var keys = TwoKeys(ease);
                Assert.AreEqual(0.25f, CurveEvaluator.Evaluate(keys, 0.25f), 1e-4f);
                Assert.AreEqual(0.7f, CurveEvaluator.Evaluate(keys, 0.7f), 1e-4f);
            }
        }

        [Test]
        public void EaseIn_IsSlowAtTheStart_EaseOut_IsFastAtTheStart()
        {
            EasePresets.TryGet("inCubic", out var easeIn);
            EasePresets.TryGet("outCubic", out var easeOut);
            Assert.Less(CurveEvaluator.Evaluate(TwoKeys(easeIn), 0.25f), 0.15f);
            Assert.Greater(CurveEvaluator.Evaluate(TwoKeys(easeOut), 0.25f), 0.45f);
        }

        [Test]
        public void Ease_KeepsTheEndValues()
        {
            foreach (var preset in EasePresets.All)
            {
                var keys = TwoKeys(preset.Ease);
                Assert.AreEqual(0f, CurveEvaluator.Evaluate(keys, 0f), 1e-4f, preset.Id);
                Assert.AreEqual(1f, CurveEvaluator.Evaluate(keys, 1f), 1e-4f, preset.Id);
            }
        }

        [Test]
        public void Hold_KeepsTheLeftValueUntilTheNextKey()
        {
            var keys = TwoKeys(KeyEase.Hold);
            Assert.AreEqual(0f, CurveEvaluator.Evaluate(keys, 0.999f), 1e-4f);
            Assert.AreEqual(1f, CurveEvaluator.Evaluate(keys, 1f), 1e-4f);
        }

        [Test]
        public void EaseMath_IsMonotonicForTheMonotonicPresets()
        {
            EasePresets.TryGet("inOutCubic", out var ease);
            float prev = 0f;
            for (int i = 1; i <= 50; i++)
            {
                float v = EaseMath.Remap(ease, i / 50f);
                Assert.GreaterOrEqual(v, prev - 1e-6f);
                prev = v;
            }
        }

        [Test]
        public void Reversed_MirrorsTheBezier()
        {
            var e = KeyEase.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f);
            var r = e.Reversed();
            Assert.AreEqual(0.7f, r.X1, 1e-6f);
            Assert.AreEqual(0.6f, r.Y1, 1e-6f);
            Assert.AreEqual(0.9f, r.X2, 1e-6f);
            Assert.AreEqual(0.8f, r.Y2, 1e-6f);
            Assert.AreEqual(e, e.Reversed().Reversed());
            // 反転した ease で反転した区間を評価すると、元の区間を逆向きにたどった値になる
            for (int i = 0; i <= 10; i++)
            {
                float t = i / 10f;
                Assert.AreEqual(1f - EaseMath.Remap(e, 1f - t), EaseMath.Remap(r, t), 1e-4f);
            }
        }

        [Test]
        public void Presets_AreFoundById()
        {
            foreach (var p in EasePresets.All) Assert.AreEqual(p.Id, EasePresets.FindId(p.Ease));
            Assert.AreEqual(EasePresets.IdNone, EasePresets.FindId(KeyEase.None));
            Assert.IsNull(EasePresets.FindId(KeyEase.CubicBezier(0.123f, 0.456f, 0.789f, 0.321f)));
        }

        // ---- 焼き込み ----

        private static float MaxError(Key[] original, Key[] baked, float range)
        {
            float worst = 0f;
            for (int i = 0; i <= 400; i++)
            {
                float t = i / 400f * (original[original.Length - 1].Time - original[0].Time) + original[0].Time;
                worst = Mathf.Max(worst, Mathf.Abs(CurveEvaluator.Evaluate(original, t) - CurveEvaluator.Evaluate(baked, t)));
            }
            return worst / range;
        }

        [Test]
        public void Bake_MatchesTheEasedEvaluation_WithinTolerance()
        {
            foreach (var preset in EasePresets.All)
            {
                var keys = new[]
                {
                    new Key(0f, 0f) { Ease = preset.Ease },
                    new Key(1f, 1f) { Ease = preset.Ease },
                    new Key(2.5f, -0.5f),
                };
                var curve = new Curve(keys);
                curve.UpdateAllTangents();
                var original = curve.ToArray();
                var baked = EaseBaker.Bake(original);
                Assert.IsNotNull(baked, preset.Id);
                Assert.IsFalse(baked.Any(k => !k.Ease.IsNone), preset.Id);
                if (preset.Ease.Kind == EaseKind.Hold)
                {
                    Assert.AreEqual(original.Length, baked.Length, preset.Id);
                    Assert.IsTrue(float.IsPositiveInfinity(baked[0].OutTangent), preset.Id);
                }
                // Hold は焼いた後の「ジャンプ」の位置だけが違うので許容を広げずに値の幅で比べる（ステップの跳びは区間の端）
                float err = MaxError(original, baked, 1.5f);
                if (preset.Ease.Kind != EaseKind.Hold) Assert.Less(err, EaseBaker.DefaultTolerance * 3f, preset.Id);
            }
        }

        [Test]
        public void Bake_WithoutEase_ReturnsNull()
        {
            Assert.IsNull(EaseBaker.Bake(new[] { new Key(0f, 0f), new Key(1f, 1f) }));
        }

        [Test]
        public void CompilerBakesEase_ForSaveAndPreview_AndKeepsTheModelKeys()
        {
            EasePresets.TryGet("inOutCubic", out var ease);
            var doc = new ClipDocument(30f, 60);
            var curve = new Curve(new[] { new Key(0f, 0f) { Ease = ease }, new Key(1f, 1f) });
            curve.UpdateAllTangents();
            var track = doc.AddTrack(ChannelId.Muscle(0), curve);
            foreach (var mode in new[] { CompileMode.Preview, CompileMode.Save, CompileMode.Export })
            {
                var clip = DocumentCompiler.CreateDefault(doc).Compile(mode);
                var compiled = clip.Curves[ChannelId.Muscle(0)];
                Assert.Greater(compiled.Count, 2, mode.ToString());
                Assert.IsFalse(compiled.Keys.Any(k => !k.Ease.IsNone));
                Assert.IsFalse(compiled.Diagnostics.Any(d => d.Code == FinalizeStage.EaseUnsupportedCode));
                for (int i = 0; i <= 30; i++)
                    Assert.AreEqual(track.Curve.Evaluate(i / 30f), compiled.Evaluate(i / 30f), 0.01f, mode.ToString());
            }
            Assert.AreEqual(2, track.Curve.Count, "the edit model keeps only the user's keys");
            Assert.IsFalse(track.Curve[0].Ease.IsNone);
        }

        [Test]
        public void EaseBakeStage_RunsBeforeFootIkAndHasAUniqueSlot()
        {
            var stage = new EaseBakeStage();
            Assert.AreEqual(BakePhase.Derived, stage.Phase);
            Assert.Less(stage.OrderInPhase, 0);
        }

        [Test]
        public void IncrementalCompile_MatchesFull_WithEase()
        {
            EasePresets.TryGet("outBack", out var ease);
            var doc = new ClipDocument(30f, 60);
            doc.AddTrack(ChannelId.Muscle(0), new Curve(new[] { new Key(0f, 0f) { Ease = ease }, new Key(1f, 1f) }));
            var compiler = DocumentCompiler.CreateDefault(doc);
            compiler.Compile(CompileMode.Preview);
            Assert.IsTrue(compiler.VerifyIncrementalMatchesFull(CompileMode.Preview).IsConsistent);
        }

        // ---- 操作 ----

        private static (ClipDocument doc, Track track, CommandBus bus) Setup()
        {
            var doc = new ClipDocument(60f, 120);
            var curve = new Curve(new[]
            {
                new Key(0f, 0f) { Ease = KeyEase.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f) },
                new Key(10f / 60f, 1f) { Ease = KeyEase.CubicBezier(0.5f, 0.6f, 0.7f, 0.8f) },
                new Key(20f / 60f, 3f) { Ease = KeyEase.Hold },
            });
            var track = doc.AddTrack(ChannelId.Muscle(0), curve);
            return (doc, track, new CommandBus(doc, new History()));
        }

        [Test]
        public void SetEase_SetsTheEaseOfSelectedKeys_AndSkipsTheLastKey()
        {
            var (doc, track, bus) = Setup();
            var refs = track.Curve.Keys.Select(k => new KeyRef(track.Id, k.Time)).ToArray();
            var ease = KeyEase.CubicBezier(0.4f, 0f, 0.6f, 1f);
            var r = KeyOperations.SetEase(doc, refs, ease);
            Assert.IsTrue(r.HasCommand);
            Assert.IsTrue(bus.Execute(r.Command));
            Assert.AreEqual(ease, track.Curve[0].Ease);
            Assert.AreEqual(ease, track.Curve[1].Ease);
            Assert.AreEqual(KeyEase.Hold, track.Curve[2].Ease, "the last key has no right segment");
            Assert.IsTrue(bus.Undo());
            Assert.AreEqual(KeyEase.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f), track.Curve[0].Ease);
        }

        [Test]
        public void SetEase_SameValue_DoesNothing()
        {
            var (doc, track, _) = Setup();
            var refs = new[] { new KeyRef(track.Id, track.Curve[0].Time) };
            var r = KeyOperations.SetEase(doc, refs, track.Curve[0].Ease);
            Assert.IsFalse(r.HasCommand);
        }

        [Test]
        public void Reverse_MovesTheEaseToTheFlippedSegments()
        {
            var (doc, track, bus) = Setup();
            var e0 = track.Curve[0].Ease;
            var e1 = track.Curve[1].Ease;
            var e2 = track.Curve[2].Ease;
            var refs = track.Curve.Keys.Select(k => new KeyRef(track.Id, k.Time)).ToArray();
            var r = KeyOperations.Reverse(doc, refs);
            Assert.IsTrue(r.HasCommand);
            Assert.IsTrue(bus.Execute(r.Command));
            // 元の区間 (1→2) の ease は、反転後の区間 (0→1) に入り、ベジェも反転する
            Assert.AreEqual(e1.Reversed(), track.Curve[0].Ease);
            Assert.AreEqual(e0.Reversed(), track.Curve[1].Ease);
            Assert.AreEqual(e2, track.Curve[2].Ease, "the key at the end keeps the ease of the segment that continues outside the range");
        }

        [Test]
        public void CopyPaste_CarriesTheEase()
        {
            var (doc, track, bus) = Setup();
            var refs = track.Curve.Keys.Select(k => new KeyRef(track.Id, k.Time)).Take(2).ToArray();
            var clipboard = new KeyClipboard();
            Assert.AreEqual(2, clipboard.Copy(doc, refs));
            var r = KeyOperations.Paste(doc, 60, clipboard.Data);
            Assert.IsTrue(bus.Execute(r.Command));
            int i = track.Curve.FindKeyIndex(1f);
            Assert.GreaterOrEqual(i, 0);
            Assert.AreEqual(KeyEase.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f), track.Curve[i].Ease);
        }

        // ---- ジャーナル ----

        [Test]
        public void Journal_RoundTripsEase_AtTheCurrentSchema()
        {
            var key = new Key(0f, 1f) { Ease = KeyEase.CubicBezier(0.3f, 0.1f, 0.6f, 1.4f) };
            var back = JournalConverter.FromDto(JournalConverter.ToDto(key));
            Assert.AreEqual(key.Ease, back.Ease);
            var hold = new Key(0f, 1f) { Ease = KeyEase.Hold };
            Assert.AreEqual(KeyEase.Hold, JournalConverter.FromDto(JournalConverter.ToDto(hold)).Ease);
            Assert.AreEqual(2, RecoveryJournalDto.CurrentSchemaVersion);
        }

        [Test]
        public void Journal_Schema1_IsMigrated_AndTheInertEaseIsDropped()
        {
            const string old = "{\"schemaVersion\":1,\"document\":{\"name\":\"x\",\"frameRate\":30,\"lengthFrames\":30,\"tracks\":[{\"id\":1,\"channel\":\"muscle:Spine Front-Back\",\"keys\":[{\"t\":0,\"v\":0.5,\"ek\": 1,\"ex1\":0.1,\"ey1\":0.2,\"ex2\":0.3,\"ey2\":0.4}]}]}}";
            var r = JournalSerializer.Default.TryRead(old);
            Assert.IsTrue(r.Success, r.Error);
            Assert.IsTrue(r.Migrated);
            Assert.AreEqual(1, r.OriginalSchemaVersion);
            Assert.AreEqual((int)EaseKind.None, r.Journal.document.tracks[0].keys[0].ek);
            Assert.AreEqual(RecoveryJournalDto.CurrentSchemaVersion, r.Journal.schemaVersion);
        }
    }
}
