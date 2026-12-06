using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReScribe.Core.Context;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Context;

public sealed class ContextAndGraphTests
{
    private static (Compilation Compilation, IReadOnlyList<TargetMember> Members) CompileAndCollect(
        params (string FilePath, string Code)[] files)
    {
        var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);
        var trees = files.Select(f => CSharpSyntaxTree.ParseText(f.Code, parseOpts, path: f.FilePath)).ToArray();

        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Runtime.dll", "System.Private.CoreLib.dll", "System.Collections.dll",
            "System.Linq.dll", "System.CodeDom.dll", "System.Text.RegularExpressions.dll"
        };
        var refs = trusted.Where(p => needed.Contains(Path.GetFileName(p)))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();

        var comp = CSharpCompilation.Create(
            "ContextTests",
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = comp.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && !ReScribe.Core.Workspace.ProjectHealthVerifier.IsXmlDocDiagnostic(d.Id))
            .ToList();
        Assert.Empty(errors);

        var collector = new MemberCollector();
        var projectId = ProjectId.CreateNewId();
        var members = new List<TargetMember>();

        for (var i = 0; i < trees.Length; i++)
        {
            var cfg = RoslynTestHelper.DefaultConfig(files[i].FilePath);
            members.AddRange(collector.CollectFromDocument(
                DocumentId.CreateNewId(projectId),
                files[i].FilePath,
                trees[i],
                comp.GetSemanticModel(trees[i]),
                comp,
                cfg));
        }

        return (comp, members);
    }

    [Fact]
    public void DependencyGraphBuilder_OrdersCalleesBeforeCallersAndHandlesCyclesDeterministically()
    {
        const string code = """
            namespace Demo;

            public sealed class Pipeline
            {
                public int Top(int x) => CycleA(x);
                public int CycleA(int x) => x <= 0 ? Leaf(x) : CycleB(x - 1);
                public int CycleB(int x) => x <= 0 ? Leaf(x) : CycleA(x - 1);
                public int Leaf(int x) => x + 1;
            }
            """;

        var (comp, members) = CompileAndCollect(("Pipeline.cs", code));
        var methodsOnly = members.Where(m => m.Symbol is IMethodSymbol).ToList();

        var graphBuilder = new DependencyGraphBuilder();
        var plan = graphBuilder.BuildWaves(methodsOnly, tree => comp.GetSemanticModel(tree));

        Assert.Equal(3, plan.Waves.Count);
        // Wave 0: Leaf
        Assert.Equal(["Leaf"], plan.Waves[0].Select(m => m.Symbol.Name));
        // Wave 1: CycleA and CycleB (same SCC, ordered ascending by DocId)
        Assert.Equal(["CycleA", "CycleB"], plan.Waves[1].Select(m => m.Symbol.Name));
        // Wave 2: Top
        Assert.Equal(["Top"], plan.Waves[2].Select(m => m.Symbol.Name));
    }

    [Fact]
    public void ContextPacketBuilder_EnforcesDepth3Cutoff_AndBudgetTruncationMarkers()
    {
        const string code = """
            namespace Demo;

            public sealed class Chain
            {
                public int Entry(int x) => D1(x);
                private int D1(int x) => D2(x + 1);
                private int D2(int x) => D3(x + 2);
                private int D3(int x) => D4(x + 3);
                private int D4(int x) => x * 999999;
            }
            """;

        var (comp, members) = CompileAndCollect(("Chain.cs", code));
        var entry = members.Single(m => m.Symbol.Name == "Entry");
        var model = comp.GetSemanticModel(entry.DeclarationNode.SyntaxTree);
        var builder = new ContextPacketBuilder();

        // Default depth = 3: D1, D2, D3 expanded; D4 beyond depth 3 is NOT expanded!
        var fullPacket = builder.Build(entry, model, comp);
        Assert.False(fullPacket.WasTruncatedForBudget);
        Assert.Contains("D1(", fullPacket.PromptPayload);
        Assert.Contains("D2(", fullPacket.PromptPayload);
        Assert.Contains("D3(", fullPacket.PromptPayload);
        Assert.DoesNotContain("999999", fullPacket.PromptPayload);

        // Tight token budget: target body never truncated, dropped callees marked [omitted for context budget: ...]
        var tinyPacket = builder.Build(
            entry,
            model,
            comp,
            options: new ContextPacketOptions(MaxDepth: 3, SoftTokenTarget: 80, HardTokenCap: 100));
        Assert.True(tinyPacket.WasTruncatedForBudget);
        Assert.Contains("public int Entry(int x) => D1(x);", tinyPacket.PromptPayload);
        Assert.Contains("[omitted for context budget:", tinyPacket.PromptPayload);
    }

    [Fact]
    public void ContextPacketBuilder_HandlesOverloads_Properties_Lambdas_MethodGroups_Delegates_SourceGen_AndLargeClasses()
    {
        const string mainCode = """
            using System;
            using System.CodeDom.Compiler;
            using System.Collections.Generic;
            using System.Linq;

            namespace Demo;

            public partial class Service
            {
                private readonly int _usedField = 42;
                private readonly string _unusedFieldA = "should_not_appear_A";
                private readonly string _unusedFieldB = "should_not_appear_B";

                public int AutoFactor { get; } = 3;

                private int ComputedOffset => OffsetHelper() + 10;
                private int OffsetHelper() => 777;

                /// <summary>Documented helper summary.</summary>
                private int DocumentedHelper(int n) => n + 123456;

                private int Format(int n) => n * 2;
                private int Format(string s) => s.Length + 888888;

                private int Normalize(int n) => n - 1;

                public event Action? OnDone;

                public partial int GeneratedCheck(string s);

                public int Execute(IEnumerable<int> items, Func<int, int> callback)
                {
                    var fromLambda = items.Select(i => Format(i)).Select(Normalize).Sum();
                    var fromDoc = DocumentedHelper(_usedField);
                    var fromProps = AutoFactor + ComputedOffset;
                    var fromGen = GeneratedCheck("abc");
                    var fromCb = callback(fromLambda);
                    OnDone?.Invoke();
                    return fromDoc + fromProps + fromGen + fromCb;
                }
            }
            """;

        const string generatedCode = """
            // <auto-generated />
            using System.CodeDom.Compiler;

            namespace Demo;

            public partial class Service
            {
                [GeneratedCode("TestGen", "1.0")]
                public partial int GeneratedCheck(string s) => s.Length + 555555;
            }
            """;

        var (comp, members) = CompileAndCollect(
            ("Service.cs", mainCode),
            ("Service.g.cs", generatedCode));

        var execute = members.Single(m => m.Symbol.Name == "Execute");
        var model = comp.GetSemanticModel(execute.DeclarationNode.SyntaxTree);
        var builder = new ContextPacketBuilder();
        var packet = builder.Build(execute, model, comp, expiredAffirmationReason: "Prior behavior confirmed.");

        var text = packet.PromptPayload;

        // Large class filtering: _usedField included; _unusedFieldA/B excluded!
        Assert.Contains("_usedField", text);
        Assert.DoesNotContain("_unusedFieldA", text);
        Assert.DoesNotContain("_unusedFieldB", text);

        // Exact overload only: Format(int) included; sibling Format(string) excluded!
        Assert.Contains("Format(int n)", text);
        Assert.DoesNotContain("888888", text);

        // Auto-property: declaration + initializer included.
        Assert.Contains("AutoFactor", text);

        // Computed property expanded + its helper OffsetHelper expanded at depth + 1!
        Assert.Contains("ComputedOffset", text);
        Assert.Contains("777", text);

        // Documented callee: summary included, body (123456) NOT included!
        Assert.Contains("Documented helper summary.", text);
        Assert.DoesNotContain("123456", text);

        // Method group target (Normalize) expanded!
        Assert.Contains("Normalize(int n)", text);

        // Opaque delegates (callback parameter & OnDone event) marked opaque!
        Assert.Contains("[opaque delegate]", text);

        // Source-generated callee: signature/attributes included, generated body (555555) NEVER included!
        Assert.Contains("[source-generated]", text);
        Assert.DoesNotContain("555555", text);

        // Expired affirmation reason included!
        Assert.Contains("Prior behavior confirmed.", text);
    }
}
