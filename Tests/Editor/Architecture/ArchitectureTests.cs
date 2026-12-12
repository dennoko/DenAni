using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Dennokoworks.DenAni.Model.Compilation;
using Dennokoworks.DenAni.Model.Extensions;
using NUnit.Framework;
using UnityEngine;

namespace Dennokoworks.DenAni.Tests.Architecture
{
    /// <summary>
    /// アーキテクチャテスト（ARCHITECTURE.md §18.2）。
    /// ソースの無いアセンブリは Unity では生成されないので、見つからないアセンブリは検査を飛ばす。
    /// </summary>
    public class ArchitectureTests
    {
        private const string Prefix = "Dennokoworks.DenAni.";
        private const string ModelAsm = Prefix + "Model";
        private const string HumanoidAsm = Prefix + "Humanoid";
        private const string IkAsm = Prefix + "IK";
        private const string CoreAsm = Prefix + "Editor.Core";
        private const string UiAsm = Prefix + "Editor.UI";
        private const string FeaturesAsm = Prefix + "Editor.Features";
        private const string VrcAsm = Prefix + "Editor.VRC";

        // ソースに直接書くとビルド検査の規則に引っかかるので連結で作る
        private static readonly string Unity6000Symbol = "UNITY_" + "6000";

        private static Assembly FindAssembly(string name) =>
            AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);

        /// <summary>本体（テスト以外）の DenAni アセンブリ。</summary>
        private static List<Assembly> ProductionAssemblies() =>
            AppDomain.CurrentDomain.GetAssemblies()
                .Where(a =>
                {
                    var n = a.GetName().Name;
                    return n.StartsWith(Prefix, StringComparison.Ordinal) && !n.StartsWith(Prefix + "Tests", StringComparison.Ordinal);
                })
                .OrderBy(a => a.GetName().Name, StringComparer.Ordinal)
                .ToList();

        private static IEnumerable<Type> SafeGetTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
        }

        [Test]
        public void ModelAssembly_IsLoaded()
        {
            // 少なくとも Model と Humanoid は実体があるはず（以降の検査が空振りしていないことの確認）
            Assert.IsNotNull(FindAssembly(ModelAsm));
            Assert.IsNotNull(FindAssembly(HumanoidAsm));
            Assert.AreEqual(ModelAsm, typeof(DocumentCompiler).Assembly.GetName().Name);
        }

        [TestCase(ModelAsm)]
        [TestCase(HumanoidAsm)]
        [TestCase(IkAsm)]
        public void PureLogicAssemblies_DoNotReferenceUnityEditor(string assemblyName)
        {
            var asm = FindAssembly(assemblyName);
            if (asm == null) Assert.Ignore($"{assemblyName} is not loaded (no sources yet).");
            var bad = asm.GetReferencedAssemblies().Select(r => r.Name).Where(n => n.StartsWith("UnityEditor", StringComparison.Ordinal)).ToList();
            Assert.IsEmpty(bad, $"{assemblyName} must not reference UnityEditor: {string.Join(", ", bad)}");
        }

        [TestCase(UiAsm, FeaturesAsm)]
        [TestCase(UiAsm, VrcAsm)]
        [TestCase(CoreAsm, UiAsm)]
        [TestCase(CoreAsm, FeaturesAsm)]
        [TestCase(ModelAsm, HumanoidAsm)]
        [TestCase(ModelAsm, IkAsm)]
        [TestCase(HumanoidAsm, IkAsm)]
        public void DependencyDirection(string from, string forbidden)
        {
            var asm = FindAssembly(from);
            if (asm == null) Assert.Ignore($"{from} is not loaded (no sources yet).");
            var refs = asm.GetReferencedAssemblies().Select(r => r.Name).ToList();
            // Features.* のような下位アセンブリも禁止する
            var bad = refs.Where(n => n == forbidden || n.StartsWith(forbidden + ".", StringComparison.Ordinal)).ToList();
            Assert.IsEmpty(bad, $"{from} must not reference {forbidden}");
        }

        [Test]
        public void BakeStages_HaveDefinedPhasesAndUniqueOrder()
        {
            var seen = new Dictionary<(BakePhase, int), Type>();
            var problems = new List<string>();
            int checkedCount = 0;
            foreach (var asm in ProductionAssemblies())
            {
                foreach (var t in SafeGetTypes(asm))
                {
                    if (t.IsAbstract || t.IsInterface || t.ContainsGenericParameters || !typeof(IBakeStage).IsAssignableFrom(t)) continue;
                    if (t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) == null)
                    {
                        problems.Add($"{t.FullName}: IBakeStage needs a parameterless constructor so that its phase can be checked.");
                        continue;
                    }
                    var stage = (IBakeStage)Activator.CreateInstance(t, true);
                    checkedCount++;
                    if (!Enum.IsDefined(typeof(BakePhase), stage.Phase))
                        problems.Add($"{t.FullName}: undefined phase {(int)stage.Phase}");
                    var key = (stage.Phase, stage.OrderInPhase);
                    if (seen.TryGetValue(key, out var other)) problems.Add($"{t.FullName} and {other.FullName} share {stage.Phase}/{stage.OrderInPhase}");
                    else seen[key] = t;
                }
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
            Assert.GreaterOrEqual(checkedCount, 2, "SourceStage and FinalizeStage should have been found");
        }

        [Test]
        public void DocumentExtensions_HaveUniqueMatchingTypeIds()
        {
            var ids = new Dictionary<string, Type>(StringComparer.Ordinal);
            var problems = new List<string>();
            foreach (var asm in ProductionAssemblies())
            {
                foreach (var t in SafeGetTypes(asm))
                {
                    if (t.IsAbstract || t.IsInterface || !typeof(IDocumentExtension).IsAssignableFrom(t)) continue;
                    if (t == typeof(UnknownDocumentExtension)) continue;
                    var id = DenAniTypeIdAttribute.GetTypeId(t);
                    if (string.IsNullOrEmpty(id)) { problems.Add($"{t.FullName}: missing [DenAniTypeId]"); continue; }
                    if (ids.TryGetValue(id, out var other)) problems.Add($"{t.FullName} and {other.FullName} share typeId '{id}'");
                    else ids[id] = t;
                    if (!t.IsDefined(typeof(SerializableAttribute), false)) problems.Add($"{t.FullName}: missing [Serializable]");
                    if (t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) == null)
                    {
                        problems.Add($"{t.FullName}: needs a parameterless constructor for journal restoration");
                        continue;
                    }
                    try
                    {
                        var instance = (IDocumentExtension)Activator.CreateInstance(t, true);
                        if (instance.TypeId != id) problems.Add($"{t.FullName}: TypeId '{instance.TypeId}' differs from [DenAniTypeId(\"{id}\")]");
                    }
                    catch (Exception e)
                    {
                        problems.Add($"{t.FullName}: could not be instantiated: {e.Message}");
                    }
                }
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void DefaultExtensionResolver_HasNoConflicts()
        {
            var resolver = new ReflectionExtensionTypeResolver(ReflectionExtensionTypeResolver.FindAllExtensionTypes());
            Assert.IsEmpty(resolver.Conflicts, string.Join("\n", resolver.Conflicts));
        }

        [Test]
        public void Unity6000Symbol_OnlyInCompat()
        {
            var root = FindDenAniRoot();
            if (root == null) Assert.Ignore("Could not locate the DenAni source folder.");
            var compat = Path.Combine(root, "Scripts", "Editor", "Core", "Compat") + Path.DirectorySeparatorChar;
            var bad = new List<string>();
            foreach (var dir in new[] { "Scripts", "Tests" })
            {
                var full = Path.Combine(root, dir);
                if (!Directory.Exists(full)) continue;
                foreach (var file in Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories))
                {
                    if (Path.GetFullPath(file).StartsWith(compat, StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.ReadAllText(file).Contains(Unity6000Symbol)) bad.Add(file);
                }
            }
            Assert.IsEmpty(bad, $"{Unity6000Symbol} must only appear under Scripts/Editor/Core/Compat:\n" + string.Join("\n", bad));
        }

        /// <summary>
        /// [SerializeReference] で保持されうる型の一覧が、前回の一覧（SerializeReferenceTypes.txt）と一致するか。
        /// 一致しないときは、型の名前・名前空間・アセンブリを変えたなら [MovedFrom] を付けたかを確認し、一覧を更新する。
        /// </summary>
        [Test]
        public void SerializeReferenceTypes_MatchBaseline()
        {
            var current = CollectSerializeReferenceTypes();
            var baselinePath = BaselinePath();
            if (baselinePath == null || !File.Exists(baselinePath))
                Assert.Fail("Baseline SerializeReferenceTypes.txt not found. Current list:\n" + string.Join("\n", current));

            var baseline = File.ReadAllLines(baselinePath)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal))
                .ToList();
            var removed = baseline.Except(current).ToList();
            var added = current.Except(baseline).ToList();
            if (removed.Count == 0 && added.Count == 0) return;

            var sb = new StringBuilder();
            sb.AppendLine("Types held by [SerializeReference] changed. If a type was renamed or moved, add [UnityEngine.Scripting.APIUpdating.MovedFrom] to it, then update SerializeReferenceTypes.txt.");
            foreach (var r in removed) sb.AppendLine("  - " + r);
            foreach (var a in added) sb.AppendLine("  + " + a);
            sb.AppendLine("Current list:");
            foreach (var c in current) sb.AppendLine(c);
            Assert.Fail(sb.ToString());
        }

        /// <summary>本体のアセンブリの [SerializeReference] フィールドの型に代入できる、本体の具象型（"Assembly|FullName"、整列済み）。</summary>
        internal static List<string> CollectSerializeReferenceTypes()
        {
            var assemblies = ProductionAssemblies();
            var allTypes = assemblies.SelectMany(SafeGetTypes).ToList();
            var fieldTypes = new HashSet<Type>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var t in allTypes)
            {
                foreach (var f in t.GetFields(flags))
                {
                    if (!f.IsDefined(typeof(SerializeReference), false)) continue;
                    var ft = f.FieldType;
                    if (ft.IsArray) ft = ft.GetElementType();
                    else if (ft.IsGenericType && ft.GetGenericTypeDefinition() == typeof(List<>)) ft = ft.GetGenericArguments()[0];
                    if (ft != null) fieldTypes.Add(ft);
                }
            }
            var result = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var t in allTypes)
            {
                if (t.IsAbstract || t.IsInterface || t.ContainsGenericParameters || typeof(UnityEngine.Object).IsAssignableFrom(t)) continue;
                if (fieldTypes.Any(ft => ft.IsAssignableFrom(t)))
                    result.Add(t.Assembly.GetName().Name + "|" + t.FullName);
            }
            return result.ToList();
        }

        private static string BaselinePath([CallerFilePath] string thisFile = "")
        {
            if (string.IsNullOrEmpty(thisFile)) return null;
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(thisFile));
                return dir == null ? null : Path.Combine(dir, "SerializeReferenceTypes.txt");
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>DenAni のフォルダ（Scripts と Tests を含む）を、このファイルの位置から探す。</summary>
        private static string FindDenAniRoot([CallerFilePath] string thisFile = "")
        {
            try
            {
                var dir = string.IsNullOrEmpty(thisFile) ? null : Path.GetDirectoryName(Path.GetFullPath(thisFile));
                while (dir != null)
                {
                    if (Directory.Exists(Path.Combine(dir, "Scripts")) && Directory.Exists(Path.Combine(dir, "Tests"))) return dir;
                    dir = Path.GetDirectoryName(dir);
                }
            }
            catch (Exception)
            {
                // パスが解決できない環境では検査を飛ばす
            }
            return null;
        }
    }
}
