using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Shared
{
    /// <summary>
    /// Test Runner ウィンドウでの実行結果をファイルに書き出す（開発用）。
    /// GUI 実行では結果がファイルに残らないため、実行が終わるたびに次の 2 つを上書きする。
    ///   &lt;Project&gt;/Library/DenAniTests/TestResults.xml … NUnit 形式の全結果
    ///   &lt;Project&gt;/Library/DenAniTests/TestSummary.txt … 件数と失敗の一覧
    /// Library 配下なので Git にもパッケージにも入らない。
    /// </summary>
    [InitializeOnLoad]
    internal static class TestResultFileReporter
    {
        private static readonly TestRunnerApi Api;

        static TestResultFileReporter()
        {
            Api = ScriptableObject.CreateInstance<TestRunnerApi>();
            Api.hideFlags = HideFlags.HideAndDontSave;
            Api.RegisterCallbacks(new Callbacks());
        }

        internal static string OutputDirectory =>
            Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Library", "DenAniTests");

        private sealed class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                try
                {
                    Directory.CreateDirectory(OutputDirectory);
                    File.WriteAllText(Path.Combine(OutputDirectory, "TestResults.xml"),
                        result.ToXml().OuterXml, new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(OutputDirectory, "TestSummary.txt"),
                        BuildSummary(result), new UTF8Encoding(false));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[DenAni Tests] Failed to write test results: " + e.Message);
                }
            }
        }

        internal static string BuildSummary(ITestResultAdaptor root)
        {
            var leaves = new List<ITestResultAdaptor>();
            CollectLeaves(root, leaves);

            int passed = 0, failed = 0, skipped = 0, inconclusive = 0;
            var failures = new List<ITestResultAdaptor>();
            foreach (var leaf in leaves)
            {
                switch (leaf.TestStatus)
                {
                    case TestStatus.Passed: passed++; break;
                    case TestStatus.Failed: failed++; failures.Add(leaf); break;
                    case TestStatus.Skipped: skipped++; break;
                    default: inconclusive++; break;
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("Finished: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Run: " + root.FullName);
            sb.AppendLine($"Total: {leaves.Count}  Passed: {passed}  Failed: {failed}  Skipped: {skipped}  Inconclusive: {inconclusive}");
            sb.AppendLine($"Duration: {root.Duration:F2}s");
            foreach (var f in failures)
            {
                sb.AppendLine();
                sb.AppendLine("FAILED " + f.FullName);
                if (!string.IsNullOrEmpty(f.Message)) sb.AppendLine(f.Message.TrimEnd());
                if (!string.IsNullOrEmpty(f.StackTrace)) sb.AppendLine(f.StackTrace.TrimEnd());
            }
            return sb.ToString();
        }

        private static void CollectLeaves(ITestResultAdaptor node, List<ITestResultAdaptor> into)
        {
            if (!node.HasChildren)
            {
                if (!node.Test.IsSuite) into.Add(node);
                return;
            }
            foreach (var child in node.Children) CollectLeaves(child, into);
        }
    }
}
