using System;
using System.Collections.Generic;
using System.Linq;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Model.Extensions;
using Dennokoworks.DenAni.Model.Serialization;
using NUnit.Framework;
using UnityEngine;
using TangentMode = Dennokoworks.DenAni.Model.Document.TangentMode;

namespace Dennokoworks.DenAni.Tests.Model
{
    public class JournalTests
    {
        private static ClipDocument RichDocument()
        {
            var doc = ModelTestUtil.SampleDocument();
            var special = new Curve(new[]
            {
                new Key(0f, 1f, float.PositiveInfinity, float.PositiveInfinity, TangentMode.Constant, TangentMode.Constant, true),
                new Key(0.5f, float.NaN, float.NegativeInfinity, 2.5f, TangentMode.Free, TangentMode.Linear, true)
                {
                    WeightedMode = WeightedMode.Both, InWeight = 0.1f, OutWeight = 0.9f,
                    Ease = KeyEase.CubicBezier(0.1f, 0.2f, 0.3f, 0.4f),
                },
            })
            { PreWrapMode = WrapMode.Loop, PostWrapMode = WrapMode.PingPong };
            var t = doc.AddTrack(ModelTestUtil.Active("Prop|With\\Specials"), special, new TrackGroupId("custom"));
            t.Locked = true;
            t.Passthrough = true;
            doc.SetMarkers(new[]
            {
                new RangeMarker("m1", 0.1f, 0.4f, RangeMarkerTags.Protected, new[] { doc.Tracks[0].Id, t.Id }),
                new RangeMarker("m2", 0f, 2f, "note"),
            });
            doc.SetEvents(new[] { new AnimationEventData { time = 0.25f, functionName = "Footstep", floatParameter = 1.5f, intParameter = 2, stringParameter = "L", messageOptions = (int)SendMessageOptions.DontRequireReceiver } });
            var settings = ClipSettingsData.Default;
            settings.loopTime = true;
            settings.cycleOffset = 0.25f;
            settings.mirror = true;
            settings.stopTime = 2f;
            doc.SetSettings(settings);
            doc.SetExtension(new SampleExtension { number = 7, text = "hello", values = { 1f, 2f, 3f } });
            doc.SetExtension(new RestorableExtension { payload = "{\"x\":1}" });
            doc.SetExtension(new UnknownDocumentExtension("test.unknown", 4, "{\"keep\":\"me\"}"));
            return doc;
        }

        private static ChannelValues SamplePending()
        {
            var p = new ChannelValues();
            p.Set(ChannelId.Muscle(10), 0.5f);
            p.Set(ModelTestUtil.BlendShape("Body", "Smile"), 30f);
            return p;
        }

        [Test]
        public void Key_Dto_RoundTrip_PreservesNonFiniteValues()
        {
            var cases = new[]
            {
                new Key(0f, float.NaN, float.PositiveInfinity, float.NegativeInfinity),
                new Key(1f, 2f, 3f, 4f, TangentMode.Linear, TangentMode.ClampedAuto, true) { WeightedMode = WeightedMode.In, InWeight = float.NaN, OutWeight = float.PositiveInfinity },
                new Key(-1f, float.NegativeInfinity) { Ease = KeyEase.CubicBezier(0f, 1f, 1f, 0f) },
            };
            foreach (var k in cases)
            {
                var back = JournalConverter.FromDto(JournalConverter.ToDto(k));
                Assert.AreEqual(k, back);
            }
        }

        [Test]
        public void Journal_InMemoryRoundTrip_IsExact()
        {
            var doc = RichDocument();
            var pending = SamplePending();
            var dto = JournalConverter.CreateJournal(doc, pending, new AvatarRefDto { name = "Avatar", scenePath = "Root/Avatar" }, "session-1", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            var result = JournalConverter.Restore(dto);
            Assert.IsTrue(result.Success, result.Error);
            Assert.IsTrue(doc.ContentEquals(result.Document, out var diff), diff + "\nwarnings: " + string.Join("; ", result.Warnings));
            Assert.IsTrue(pending.ContentEquals(result.Pending));
            Assert.AreEqual("Avatar", result.Avatar.name);
            Assert.AreEqual("session-1", result.SessionId);
            StringAssert.StartsWith("2026-01-02T03:04:05", result.SavedAtUtc);
            // 知らない拡張（test.unknown）の警告だけが出る
            Assert.AreEqual(1, result.Warnings.Count, string.Join("; ", result.Warnings));
            StringAssert.Contains("test.unknown", result.Warnings[0]);
            Assert.IsInstanceOf<SampleExtension>(result.Document.GetExtension("test.sample"));
            var restorable = result.Document.GetExtension<RestorableExtension>();
            Assert.AreEqual(3, restorable.restoredFromVersion);
            var unknown = result.Document.GetExtension("test.unknown") as UnknownDocumentExtension;
            Assert.IsNotNull(unknown);
            Assert.AreEqual(4, unknown.SchemaVersion);
            Assert.AreEqual("{\"keep\":\"me\"}", unknown.RawJson);
        }

        [Test]
        public void Journal_JsonRoundTrip()
        {
            var doc = RichDocument();
            var pending = SamplePending();
            var serializer = JournalSerializer.Default;
            var json = serializer.ToJson(JournalConverter.CreateJournal(doc, pending, null, "s"));
            var read = serializer.TryRead(json);
            Assert.IsTrue(read.Success, read.Error);
            Assert.IsFalse(read.Migrated);
            Assert.AreEqual(RecoveryJournalDto.CurrentSchemaVersion, read.OriginalSchemaVersion);
            var result = JournalConverter.Restore(read.Journal);
            Assert.IsTrue(result.Success, result.Error);

            // JsonUtility の float の往復に誤差があっても困らないよう、構造は厳密に、値は許容差で比べる
            var restored = result.Document;
            Assert.AreEqual(doc.Tracks.Count, restored.Tracks.Count);
            for (int i = 0; i < doc.Tracks.Count; i++)
            {
                var a = doc.Tracks[i];
                var b = restored.Tracks[i];
                Assert.AreEqual(a.Id, b.Id);
                Assert.AreEqual(a.Channel, b.Channel);
                Assert.AreEqual(a.Locked, b.Locked);
                Assert.AreEqual(a.Passthrough, b.Passthrough);
                Assert.AreEqual(a.CustomGroup, b.CustomGroup);
                Assert.AreEqual(a.Curve.PreWrapMode, b.Curve.PreWrapMode);
                Assert.AreEqual(a.Curve.Count, b.Curve.Count);
                for (int k = 0; k < a.Curve.Count; k++)
                {
                    var ka = a.Curve[k];
                    var kb = b.Curve[k];
                    ModelTestUtil.AreClose(ka.Time, kb.Time, 1e-6f, "time");
                    ModelTestUtil.AreClose(ka.Value, kb.Value, 1e-6f, "value");
                    ModelTestUtil.AreClose(ka.InTangent, kb.InTangent, 1e-6f, "in");
                    ModelTestUtil.AreClose(ka.OutTangent, kb.OutTangent, 1e-6f, "out");
                    Assert.AreEqual(ka.LeftTangentMode, kb.LeftTangentMode);
                    Assert.AreEqual(ka.RightTangentMode, kb.RightTangentMode);
                    Assert.AreEqual(ka.Broken, kb.Broken);
                    Assert.AreEqual(ka.WeightedMode, kb.WeightedMode);
                    Assert.AreEqual(ka.Ease.Kind, kb.Ease.Kind);
                }
            }
            Assert.AreEqual(doc.Markers.Count, restored.Markers.Count);
            CollectionAssert.AreEqual(doc.Markers[0].TrackIds, restored.Markers[0].TrackIds);
            Assert.AreEqual(doc.Events.Count, restored.Events.Count);
            Assert.AreEqual("Footstep", restored.Events[0].functionName);
            Assert.IsTrue(restored.Settings.loopTime);
            Assert.AreEqual(doc.LengthFrames, restored.LengthFrames);
            Assert.AreEqual(doc.Name, restored.Name);
            Assert.AreEqual(doc.TargetGuid, restored.TargetGuid);
            Assert.AreEqual(7, restored.GetExtension<SampleExtension>().number);
            CollectionAssert.AreEqual(new[] { 1f, 2f, 3f }, restored.GetExtension<SampleExtension>().values);
            Assert.AreEqual("{\"keep\":\"me\"}", ((UnknownDocumentExtension)restored.GetExtension("test.unknown")).RawJson);
            Assert.AreEqual(2, result.Pending.Count);
            // 次に作るトラックの ID は再利用しない
            Assert.Greater(restored.AddTrack(ChannelId.Root(6), null).Id.Value, doc.Tracks.Max(t => t.Id.Value));
        }

        [Test]
        public void Journal_ReWrite_IsStable()
        {
            var serializer = JournalSerializer.Default;
            var json1 = serializer.ToJson(JournalConverter.CreateJournal(RichDocument(), SamplePending(), null, "s", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            var r1 = JournalConverter.Restore(serializer.TryRead(json1).Journal);
            var json2 = serializer.ToJson(JournalConverter.CreateJournal(r1.Document, r1.Pending, r1.Avatar, r1.SessionId, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual(json1, json2);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("not json")]
        [TestCase("[1,2,3]")]
        [TestCase("{")]
        [TestCase("{}")]
        [TestCase("{\"schemaVersion\":\"abc\"}")]
        [TestCase("\u0000\u0001garbage")]
        public void TryRead_CorruptInput_FailsWithoutThrowing(string json)
        {
            JournalReadResult r = null;
            Assert.DoesNotThrow(() => r = JournalSerializer.Default.TryRead(json));
            Assert.IsFalse(r.Success);
            Assert.IsFalse(string.IsNullOrEmpty(r.Error));
            Assert.IsNull(r.Journal);
        }

        [Test]
        public void TryRead_TruncatedJson_FailsOrRestoresWithoutThrowing()
        {
            var json = JournalSerializer.Default.ToJson(JournalConverter.CreateJournal(RichDocument(), SamplePending()));
            for (int len = 1; len < json.Length; len += Math.Max(1, json.Length / 37))
            {
                var part = json.Substring(0, len);
                JournalReadResult r = null;
                Assert.DoesNotThrow(() => r = JournalSerializer.Default.TryRead(part), "length " + len);
                if (r.Success) Assert.DoesNotThrow(() => JournalConverter.Restore(r.Journal));
            }
        }

        [Test]
        public void TryRead_NewerSchema_IsRejected()
        {
            var r = JournalSerializer.Default.TryRead("{\"schemaVersion\":" + (RecoveryJournalDto.CurrentSchemaVersion + 1) + ",\"document\":{}}");
            Assert.IsFalse(r.Success);
            Assert.AreEqual(RecoveryJournalDto.CurrentSchemaVersion + 1, r.OriginalSchemaVersion);
            StringAssert.Contains("newer", r.Error);
        }

        [Test]
        public void TryRead_OlderSchemaWithoutMigrator_Fails()
        {
            var r = new JournalSerializer().TryRead("{\"schemaVersion\":0,\"document\":{}}");
            Assert.IsFalse(r.Success);
            Assert.AreEqual(0, r.OriginalSchemaVersion);
        }

        [Test]
        public void TryRead_OlderSchema_IsMigrated()
        {
            // schema 0 では document の名前が "title" だったことにする
            const string oldJson = "{\"schemaVersion\":0,\"document\":{\"title\":\"Old\",\"frameRate\":30,\"lengthFrames\":15,\"tracks\":[{\"id\":1,\"channel\":\"muscle:Spine Front-Back\",\"keys\":[{\"t\":0,\"v\":0.5}]}]}}";
            var serializer = new JournalSerializer(new IJournalMigrator[] { new RenameTitleMigrator(), new EaseActivationMigrator() });
            var r = serializer.TryRead(oldJson);
            Assert.IsTrue(r.Success, r.Error);
            Assert.IsTrue(r.Migrated);
            Assert.AreEqual(0, r.OriginalSchemaVersion);
            Assert.AreEqual(RecoveryJournalDto.CurrentSchemaVersion, r.Journal.schemaVersion);
            var restored = JournalConverter.Restore(r.Journal);
            Assert.IsTrue(restored.Success, restored.Error);
            Assert.AreEqual("Old", restored.Document.Name);
            Assert.AreEqual(30f, restored.Document.FrameRate);
            Assert.AreEqual(1, restored.Document.Tracks.Count);
            Assert.AreEqual(0.5f, restored.Document.Tracks[0].Curve[0].Value);
        }

        [Test]
        public void TryRead_MigratorThrows_FailsWithoutThrowing()
        {
            var serializer = new JournalSerializer(new IJournalMigrator[] { new DelegateMigrator(0, RecoveryJournalDto.CurrentSchemaVersion, _ => throw new FormatException("bad")) });
            var r = serializer.TryRead("{\"schemaVersion\":0,\"document\":{}}");
            Assert.IsFalse(r.Success);
            StringAssert.Contains("bad", r.Error);
        }

        [Test]
        public void MigrationChain_RunsInOrder_AndValidates()
        {
            var log = new List<string>();
            var chain = new JournalMigrationChain(new IJournalMigrator[]
            {
                new DelegateMigrator(2, 3, j => { log.Add("2-3"); return j + "c"; }),
                new DelegateMigrator(0, 1, j => { log.Add("0-1"); return j + "a"; }),
                new DelegateMigrator(1, 2, j => { log.Add("1-2"); return j + "b"; }),
            });
            Assert.AreEqual(3, chain.Count);
            Assert.IsTrue(chain.TryMigrate("x", 0, 3, out var result, out var error), error);
            Assert.AreEqual("xabc", result);
            CollectionAssert.AreEqual(new[] { "0-1", "1-2", "2-3" }, log);
            Assert.IsTrue(chain.TryMigrate("x", 3, 3, out result, out _));
            Assert.AreEqual("x", result);
            Assert.IsFalse(chain.TryMigrate("x", 0, 5, out _, out error));
            Assert.IsNotNull(error);

            var gap = new JournalMigrationChain(new IJournalMigrator[] { new DelegateMigrator(0, 1, j => j) });
            Assert.IsFalse(gap.TryMigrate("x", 0, 2, out _, out _));
            var overshoot = new JournalMigrationChain(new IJournalMigrator[] { new DelegateMigrator(0, 3, j => j) });
            Assert.IsFalse(overshoot.TryMigrate("x", 0, 2, out _, out _));
            var empty = new JournalMigrationChain(new IJournalMigrator[] { new DelegateMigrator(0, 1, j => "") });
            Assert.IsFalse(empty.TryMigrate("x", 0, 1, out _, out _));

            Assert.Throws<ArgumentException>(() => new JournalMigrationChain(new IJournalMigrator[] { new DelegateMigrator(1, 1, j => j) }));
            Assert.Throws<ArgumentException>(() => new JournalMigrationChain(new IJournalMigrator[] { new DelegateMigrator(2, 1, j => j) }));
            Assert.Throws<ArgumentException>(() => new JournalMigrationChain(new IJournalMigrator[] { new DelegateMigrator(0, 1, j => j), new DelegateMigrator(0, 2, j => j) }));
        }

        [Test]
        public void BuiltInMigrators_FormAValidChain()
        {
            var chain = new JournalMigrationChain(JournalSerializer.BuiltInMigrators());
            for (int v = 1; v < RecoveryJournalDto.CurrentSchemaVersion; v++)
                Assert.IsTrue(chain.TryMigrate("{}", v, RecoveryJournalDto.CurrentSchemaVersion, out _, out var error), error);
        }

        [Test]
        public void Restore_SkipsBrokenTracks_AndRepairsIds()
        {
            var dto = new RecoveryJournalDto();
            dto.document.frameRate = 60f;
            dto.document.lengthFrames = 60;
            dto.document.nextTrackId = 3;
            dto.document.tracks.Add(new TrackDto { id = 1, channel = "muscle:Spine Front-Back", keys = { new KeyDto { t = 0f, v = 1f } } });
            dto.document.tracks.Add(new TrackDto { id = 2, channel = "garbage" });
            dto.document.tracks.Add(new TrackDto { id = 3, channel = "muscle:Spine Front-Back" }); // 重複チャンネル
            dto.document.tracks.Add(new TrackDto { id = 1, channel = "root:T.x" }); // 重複 ID
            dto.document.tracks.Add(new TrackDto { id = 0, channel = "root:T.y" }); // 不正 ID
            dto.document.tracks.Add(null);
            dto.document.tracks.Add(new TrackDto { id = 9, channel = "root:T.z", keys = { new KeyDto { t = 0f, v = 1f }, new KeyDto { t = 1f, v = 2f, nonFinite = 3 }, null } });
            dto.document.markers.Add(new MarkerDto { id = "a", start = 0f, end = 1f, tag = "t", tracks = { 9 } });
            dto.document.markers.Add(new MarkerDto { id = "b", start = 0f, end = 1f, tag = "t", tracks = { 2 } }); // 消えたトラックだけ
            dto.document.markers.Add(new MarkerDto { id = "c", start = float.NaN, end = 1f });
            dto.document.markers.Add(new MarkerDto { id = "d", start = 0f, end = 1f, tracks = { } }); // 全トラック
            dto.pending.Add(new OverrideDto { channel = "bad", value = 1f });
            dto.pending.Add(new OverrideDto { channel = "root:T.x", value = 2f });

            var r = JournalConverter.Restore(dto);
            Assert.IsTrue(r.Success, r.Error);
            var doc = r.Document;
            CollectionAssert.AreEqual(new[] { ChannelId.Parse("muscle:Spine Front-Back"), ChannelId.Root(0), ChannelId.Root(1), ChannelId.Root(2) }, doc.Tracks.Select(t => t.Channel));
            var ids = doc.Tracks.Select(t => t.Id.Value).ToList();
            Assert.AreEqual(ids.Count, ids.Distinct().Count(), "ids are unique");
            Assert.IsTrue(ids.All(i => i > 0));
            Assert.AreEqual(1, ids[0]);
            Assert.AreEqual(9, ids[3]);
            Assert.AreEqual(1, doc.Tracks[3].Curve.Count, "key with NaN time skipped");
            CollectionAssert.AreEqual(new[] { "a", "d" }, doc.Markers.Select(m => m.Id));
            CollectionAssert.AreEqual(new[] { new TrackId(9) }, doc.Markers[0].TrackIds);
            Assert.AreEqual(1, r.Pending.Count);
            Assert.Greater(r.Warnings.Count, 5);
            Assert.Greater(doc.AddTrack(ChannelId.Muscle(5), null).Id.Value, 11, "next id is above every restored id");
        }

        [Test]
        public void Restore_InvalidFrameRateAndLength_UseDefaults()
        {
            var dto = new RecoveryJournalDto();
            dto.document.frameRate = float.NaN;
            dto.document.lengthFrames = -5;
            var r = JournalConverter.Restore(dto);
            Assert.IsTrue(r.Success);
            Assert.AreEqual(ClipDocument.DefaultFrameRate, r.Document.FrameRate);
            Assert.AreEqual(0, r.Document.LengthFrames);
            Assert.AreEqual(2, r.Warnings.Count);
        }

        [Test]
        public void Restore_NullInputs()
        {
            Assert.IsFalse(JournalConverter.Restore(null).Success);
            Assert.IsFalse(JournalConverter.Restore(new RecoveryJournalDto { document = null }).Success);
            var dto = new RecoveryJournalDto { avatar = null, pending = null, extensions = null };
            dto.document.frameRate = 30f;
            dto.document.tracks = null;
            dto.document.markers = null;
            dto.document.events = null;
            dto.document.settings = null;
            var r = JournalConverter.Restore(dto);
            Assert.IsTrue(r.Success, r.Error);
            Assert.IsNotNull(r.Avatar);
        }

        [Test]
        public void Restore_Extensions_UnknownFailingAndDuplicate()
        {
            var dto = new RecoveryJournalDto();
            dto.document.frameRate = 60f;
            dto.extensions.Add(new ExtensionDto { typeId = "test.restorable", version = 1, json = "throw" });
            dto.extensions.Add(new ExtensionDto { typeId = "test.sample", version = 2, json = "{\"number\":5}" });
            dto.extensions.Add(new ExtensionDto { typeId = "test.sample", version = 2, json = "{\"number\":6}" });
            dto.extensions.Add(new ExtensionDto { typeId = "nobody.knows", version = 9, json = "raw" });
            dto.extensions.Add(new ExtensionDto { typeId = "", version = 1, json = "" });
            var r = JournalConverter.Restore(dto);
            Assert.IsTrue(r.Success, r.Error);
            var doc = r.Document;
            var failing = doc.GetExtension("test.restorable") as UnknownDocumentExtension;
            Assert.IsNotNull(failing, "failed restoration keeps raw data");
            Assert.AreEqual("throw", failing.RawJson);
            Assert.AreEqual(5, doc.GetExtension<SampleExtension>().number, "first duplicate wins");
            Assert.AreEqual("raw", ((UnknownDocumentExtension)doc.GetExtension("nobody.knows")).RawJson);
            Assert.AreEqual(3, doc.Extensions.Count);
            Assert.GreaterOrEqual(r.Warnings.Count, 4);
        }

        [Test]
        public void Restore_WithExplicitResolver()
        {
            var dto = new RecoveryJournalDto();
            dto.document.frameRate = 60f;
            dto.extensions.Add(new ExtensionDto { typeId = "test.sample", version = 2, json = "{\"number\":5}" });
            var none = JournalConverter.Restore(dto, new ReflectionExtensionTypeResolver(new Type[0]));
            Assert.IsInstanceOf<UnknownDocumentExtension>(none.Document.GetExtension("test.sample"));
            var some = JournalConverter.Restore(dto, new ReflectionExtensionTypeResolver(new[] { typeof(SampleExtension) }));
            Assert.IsInstanceOf<SampleExtension>(some.Document.GetExtension("test.sample"));
        }

        [Test]
        public void CreateJournal_PendingIsSortedForDeterminism()
        {
            var p1 = new ChannelValues();
            p1.Set(ChannelId.Root(3), 1f);
            p1.Set(ChannelId.Muscle(3), 2f);
            var p2 = new ChannelValues();
            p2.Set(ChannelId.Muscle(3), 2f);
            p2.Set(ChannelId.Root(3), 1f);
            var doc = new ClipDocument();
            var j1 = JournalConverter.CreateJournal(doc, p1);
            var j2 = JournalConverter.CreateJournal(doc, p2);
            CollectionAssert.AreEqual(j1.pending.Select(o => o.channel), j2.pending.Select(o => o.channel));
            StringAssert.StartsWith("muscle:", j1.pending[0].channel, "humanoid channels sort before others");
            Assert.Throws<ArgumentNullException>(() => JournalConverter.CreateJournal(null, null));
        }

        private sealed class RenameTitleMigrator : IJournalMigrator
        {
            public int From => 0;
            public int To => 1;
            public string Migrate(string json) => json.Replace("\"title\":", "\"name\":").Replace("\"schemaVersion\":0", "\"schemaVersion\":1");
        }

        private sealed class DelegateMigrator : IJournalMigrator
        {
            private readonly Func<string, string> m_Func;
            public DelegateMigrator(int from, int to, Func<string, string> func) { From = from; To = to; m_Func = func; }
            public int From { get; }
            public int To { get; }
            public string Migrate(string json) => m_Func(json);
        }
    }

    public class ExtensionTypeTests
    {
        [Test]
        public void TypeIdAttribute_IsRead()
        {
            Assert.AreEqual("test.sample", DenAniTypeIdAttribute.GetTypeId(typeof(SampleExtension)));
            Assert.IsNull(DenAniTypeIdAttribute.GetTypeId(typeof(string)));
            Assert.Throws<ArgumentException>(() => new DenAniTypeIdAttribute(""));
        }

        [Test]
        public void Resolver_DetectsConflicts()
        {
            var r = new ReflectionExtensionTypeResolver(new[] { typeof(SampleExtension), typeof(ConflictingExtension), typeof(string) });
            Assert.AreEqual(1, r.Conflicts.Count);
            Assert.IsTrue(r.TryResolve("test.sample", out var t));
            Assert.AreEqual(typeof(SampleExtension), t);
            Assert.IsFalse(r.TryResolve(null, out _));
        }

        [Test]
        public void FindAllExtensionTypes_IncludesTestTypes_ExcludesUnknown()
        {
            var types = ReflectionExtensionTypeResolver.FindAllExtensionTypes();
            CollectionAssert.Contains(types, typeof(SampleExtension));
            CollectionAssert.DoesNotContain(types, typeof(UnknownDocumentExtension));
        }

        [Test]
        public void Restorer_UsesJsonUtilityForPlainTypes()
        {
            var resolver = new ReflectionExtensionTypeResolver(new[] { typeof(SampleExtension) });
            var ext = ExtensionRestorer.Restore("test.sample", 2, "{\"number\":3,\"text\":\"t\"}", resolver, out var warning);
            Assert.IsNull(warning);
            var s = (SampleExtension)ext;
            Assert.AreEqual(3, s.number);
            Assert.AreEqual("t", s.text);
            var empty = ExtensionRestorer.Restore("test.sample", 2, "", resolver, out warning);
            Assert.IsInstanceOf<SampleExtension>(empty);
            var unknown = ExtensionRestorer.Restore("x", 1, "j", null, out warning);
            Assert.IsInstanceOf<UnknownDocumentExtension>(unknown);
            Assert.IsNotNull(warning);
        }

        [Test]
        public void UnknownExtension_SurvivesUnitySerialization()
        {
            var doc = new ClipDocument();
            doc.SetExtension(new UnknownDocumentExtension("u", 2, "{\"a\":1}"));
            doc.SetExtension(new SampleExtension { number = 4 });
            var json = JsonUtility.ToJson(doc);
            var back = JsonUtility.FromJson<ClipDocument>(json);
            Assert.IsTrue(doc.ContentEquals(back, out var diff), diff);
        }

        // IDocumentExtension を実装すると既定のリゾルバーで本物の SampleExtension と衝突するので、属性だけを持たせる
        [DenAniTypeId("test.sample")]
        private sealed class ConflictingExtension
        {
        }
    }
}
