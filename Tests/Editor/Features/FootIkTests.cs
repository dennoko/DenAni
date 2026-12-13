using System;
using Dennokoworks.DenAni.Editor.Features.FootIk;
using Dennokoworks.DenAni.Editor.Features.Layers;
using Dennokoworks.DenAni.Humanoid;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.Model.Channels;
using Dennokoworks.DenAni.Model.Commands;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Document;
using Dennokoworks.DenAni.Tests.Shared;
using NUnit.Framework;
using UnityEngine;
using static Dennokoworks.DenAni.Tests.Features.FeatureTestUtil;

namespace Dennokoworks.DenAni.Tests.Features
{
    public class FootIkTests
    {
        private static readonly ChannelId LeftFootTY = ChannelId.IkGoal(AvatarIKGoal.LeftFoot, PoseComponent.TY);
        private static readonly ChannelId LeftFootTX = ChannelId.IkGoal(AvatarIKGoal.LeftFoot, PoseComponent.TX);
        private static readonly ChannelId RightFootTX = ChannelId.IkGoal(AvatarIKGoal.RightFoot, PoseComponent.TX);
        private static readonly ChannelId LeftHandTX = ChannelId.IkGoal(AvatarIKGoal.LeftHand, PoseComponent.TX);
        private static readonly ChannelId Arm = ArmMuscle();

        private static ChannelId ArmMuscle()
        {
            Assert.IsTrue(MuscleMap.TryGetIndexByClipName("Left Arm Down-Up", out var i));
            return ChannelId.Muscle(i);
        }

        private FakeHumanoidConverter m_Converter;
        private ConverterFootIkGoalSolver m_Solver;
        private IDisposable m_Binding;

        [SetUp]
        public void SetUp()
        {
            m_Converter = new FakeHumanoidConverter(TestSkeletonLayout.Create());
            m_Solver = new ConverterFootIkGoalSolver(m_Converter, 1f);
        }

        [TearDown]
        public void TearDown()
        {
            m_Binding?.Dispose();
            m_Binding = null;
            m_Solver?.Dispose();
            m_Converter?.Dispose();
        }

        private ClipDocument Doc(FootIkGenerationMode mode, bool hands = false)
        {
            var doc = new ClipDocument(Fps, 30) { Name = "Walk" };
            doc.AddTrack(ChannelId.Root(PoseComponent.TY), AutoCurve(0f, 0.95f, 0.5f, 1.05f));
            doc.AddTrack(ChannelId.Root(PoseComponent.QW), Constant(1f, 0.5f));
            doc.AddTrack(Arm, AutoCurve(0f, 0f, 0.5f, 0.5f));
            doc.SetExtension(new FootIkSettingsExtension(mode, hands));
            m_Binding = FootIkStage.Bind(doc, m_Solver);
            return doc;
        }

        private static DocumentCompiler Compiler(ClipDocument doc) =>
            DocumentCompiler.CreateDefault(doc, new IBakeStage[] { new LayerFlattenStage(), new FootIkStage() });

        [Test]
        public void ConverterSolver_GoalsFollowTheSkeleton()
        {
            var pose = HumanPoseData.Create();
            pose.BodyPosition = new Vector3(0f, 0.95f, 0f);
            var goals = new GoalPose[4];
            Assert.IsTrue(m_Solver.TryCompute(pose, goals));
            // TestSkeletonLayout: 足首は (±0.09, 0.08, 0)、左は -X
            AreClose(-0.09f, goals[(int)AvatarIKGoal.LeftFoot].Position.x, 1e-4f);
            AreClose(0.08f, goals[(int)AvatarIKGoal.LeftFoot].Position.y, 1e-4f);
            AreClose(0.09f, goals[(int)AvatarIKGoal.RightFoot].Position.x, 1e-4f);
            for (int i = 0; i < 4; i++) AreClose(0f, Quaternion.Angle(Quaternion.identity, goals[i].Rotation), 0.01f, "rest rotation " + i);

            pose.BodyPosition = new Vector3(0.1f, 1.05f, 0.2f);
            Assert.IsTrue(m_Solver.TryCompute(pose, goals));
            AreClose(0.18f, goals[(int)AvatarIKGoal.LeftFoot].Position.y, 1e-4f);
            AreClose(0.2f, goals[(int)AvatarIKGoal.LeftFoot].Position.z, 1e-4f);
        }

        [Test]
        public void ConverterSolver_DividesByHumanScale()
        {
            using (var scaled = new ConverterFootIkGoalSolver(m_Converter, 2f))
            {
                var pose = HumanPoseData.Create();
                pose.BodyPosition = new Vector3(0f, 0.95f, 0f);
                var goals = new GoalPose[4];
                Assert.IsTrue(scaled.TryCompute(pose, goals));
                AreClose(0.04f, goals[(int)AvatarIKGoal.LeftFoot].Position.y, 1e-4f);
            }
        }

        [Test]
        public void Stage_GeneratesGoalsOnlyForSaveAndExport()
        {
            var doc = Doc(FootIkGenerationMode.AutoOnSave);
            var compiler = Compiler(doc);
            var preview = compiler.Compile(CompileMode.Preview);
            Assert.IsFalse(preview.Contains(LeftFootTY), "Preview must not contain generated goals");

            foreach (var mode in new[] { CompileMode.Save, CompileMode.Export })
            {
                var c = compiler.Compile(mode);
                foreach (var g in new[] { AvatarIKGoal.LeftFoot, AvatarIKGoal.RightFoot })
                    foreach (var ch in FootIkGenerator.GoalChannels(g))
                    {
                        Assert.IsTrue(c.TryGetCurve(ch, out var curve), mode + " missing " + ch);
                        Assert.AreEqual(31, curve.Count, "one key per frame");
                    }
                Assert.IsFalse(c.Contains(LeftHandTX), "hands are off by default");
                // 0 フレーム: RootT.y 0.95 → 足首の高さ 0.08。30 フレーム目は 1.05 → 0.18
                AreClose(0.08f, Eval(c, LeftFootTY, T(0)), 1e-4f);
                AreClose(0.18f, Eval(c, LeftFootTY, T(30)), 1e-4f);
                Assert.Less(Eval(c, LeftFootTX, T(10)), 0f);
                Assert.Greater(Eval(c, RightFootTX, T(10)), 0f);
            }
        }

        [Test]
        public void Stage_ValuesAreValid()
        {
            var doc = Doc(FootIkGenerationMode.AutoOnSave, hands: true);
            var c = Compiler(doc).Compile(CompileMode.Save);
            foreach (AvatarIKGoal g in Enum.GetValues(typeof(AvatarIKGoal)))
            {
                Quaternion? prev = null;
                for (int f = 0; f <= 30; f++)
                {
                    float t = T(f);
                    var q = new Quaternion(Eval(c, ChannelId.IkGoal(g, PoseComponent.QX), t), Eval(c, ChannelId.IkGoal(g, PoseComponent.QY), t),
                        Eval(c, ChannelId.IkGoal(g, PoseComponent.QZ), t), Eval(c, ChannelId.IkGoal(g, PoseComponent.QW), t));
                    float len = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                    AreClose(1f, len, 1e-4f, $"{g} unit quaternion at {f}");
                    for (int i = 0; i < 3; i++)
                    {
                        float v = Eval(c, ChannelId.IkGoal(g, (PoseComponent)i), t);
                        Assert.IsFalse(float.IsNaN(v) || float.IsInfinity(v), $"{g} T{i} at {f}");
                        Assert.Less(Mathf.Abs(v), 3f, "goal positions stay in the body's range");
                    }
                    if (prev.HasValue) Assert.GreaterOrEqual(Quaternion.Dot(prev.Value, q), 0f, "hemisphere continuity");
                    prev = q;
                }
            }
            // 腕の Muscle が動くと手のゴールも動く
            Assert.AreNotEqual(Eval(c, LeftHandTX, T(0)), Eval(c, LeftHandTX, T(30)));
        }

        [Test]
        public void Stage_ReplacesExistingGoalTracks_AndOffKeepsThem()
        {
            var doc = Doc(FootIkGenerationMode.AutoOnSave);
            doc.AddTrack(LeftFootTY, Constant(5f, 0.5f));
            var compiler = Compiler(doc);
            AreClose(0.08f, Eval(compiler.Compile(CompileMode.Save), LeftFootTY, T(0)), 1e-4f);
            AreClose(5f, Eval(compiler.Compile(CompileMode.Preview), LeftFootTY, T(0)), 1e-6f, "preview shows the document track");

            var bus = Bus(doc, compiler);
            bus.Execute(SetExtensionCommand.Create(doc, FootIkSettingsExtension.TypeIdValue, new FootIkSettingsExtension(FootIkGenerationMode.Off, false)));
            AreClose(5f, Eval(compiler.Compile(CompileMode.Save), LeftFootTY, T(0)), 1e-6f);
            Assert.IsFalse(compiler.Compile(CompileMode.Save).Contains(RightFootTX));
            var report = compiler.VerifyIncrementalMatchesFull(CompileMode.Save);
            Assert.IsTrue(report.IsConsistent, report.ToString());
        }

        [Test]
        public void Stage_IncrementalMatchesFull_AfterMuscleEdit()
        {
            var doc = Doc(FootIkGenerationMode.AutoOnSave, hands: true);
            var compiler = Compiler(doc);
            var bus = Bus(doc, compiler);
            compiler.Compile(CompileMode.Save);
            doc.TryGetTrackByChannel(Arm, out var arm);
            bus.Execute(SetKeysCommand.Create(doc, arm.Id, AutoCurve(0f, -0.5f, 0.5f, 1f).Keys));
            var report = compiler.VerifyIncrementalMatchesFull(CompileMode.Save);
            Assert.IsTrue(report.IsConsistent, report.ToString());
            doc.TryGetTrackByChannel(ChannelId.Root(PoseComponent.TY), out var ty);
            bus.Execute(SetKeysCommand.Create(doc, ty.Id, Constant(0.5f, 0.5f).Keys));
            var c = compiler.Compile(CompileMode.Save);
            AreClose(0.5f - 0.95f + 0.08f, Eval(c, LeftFootTY, T(10)), 1e-4f);
            report = compiler.VerifyIncrementalMatchesFull(CompileMode.Save);
            Assert.IsTrue(report.IsConsistent, report.ToString());
        }

        [Test]
        public void Stage_WithoutSolver_ReportsDiagnostic()
        {
            var doc = new ClipDocument(Fps, 10);
            doc.AddTrack(Arm, Constant(0f));
            doc.SetExtension(new FootIkSettingsExtension(FootIkGenerationMode.AutoOnSave, false));
            var previous = FootIkStage.SolverResolver;
            FootIkStage.SolverResolver = _ => null;
            try
            {
                var c = Compiler(doc).Compile(CompileMode.Save);
                Assert.IsFalse(c.Contains(LeftFootTY));
                Assert.IsTrue(Array.Exists(ToArray(c), d => d.Code == FootIkStage.NoSolverCode));
            }
            finally
            {
                FootIkStage.SolverResolver = previous;
            }
        }

        [Test]
        public void ManualBake_WritesGoalTracks()
        {
            var doc = Doc(FootIkGenerationMode.Manual);
            var compiler = Compiler(doc);
            Assert.IsFalse(compiler.Compile(CompileMode.Save).Contains(LeftFootTY), "Manual does not generate on save");
            var r = FootIkOperations.BuildBake(doc, compiler.Compile(CompileMode.Preview));
            Assert.IsTrue(r.Success && r.HasCommand, r.ToString());
            var bus = Bus(doc, compiler);
            bus.Execute(r.Command);
            Assert.IsTrue(doc.TryGetTrackByChannel(LeftFootTY, out var t));
            Assert.AreEqual(31, t.Curve.Count);
            AreClose(0.08f, t.Curve.Evaluate(0f), 1e-4f);
            Assert.AreEqual(14, r.AffectedChannels.Count);
            Assert.IsTrue(FootIkStaleTracker.AffectsGoals(MuscleChange()));
        }

        private static ChangeSet MuscleChange()
        {
            var cs = new ChangeSet();
            cs.RecordChannelChanged(Arm);
            return cs;
        }

        private static CompileDiagnostic[] ToArray(CompiledClip c)
        {
            var list = new System.Collections.Generic.List<CompileDiagnostic>(c.Diagnostics);
            return list.ToArray();
        }
    }
}
