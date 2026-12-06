using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Editing;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Editing;

public sealed class UpdateRunnerWaveAndIdempotenceTests
{
    private static (AdhocWorkspace Workspace, List<(string FilePath, DocumentId DocId, ProjectId ProjId)> Docs)
        CreateAdhocWorkspace(params (string FilePath, string Content)[] files)
    {
        var ws = new AdhocWorkspace();
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var refs = trusted
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll")
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();

        var projInfo = ProjectInfo.Create(
            ProjectId.CreateNewId(),
            VersionStamp.Create(),
            "TestProj",
            "TestProj",
            LanguageNames.CSharp,
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            metadataReferences: refs);

        var proj = ws.AddProject(projInfo);
        var docs = new List<(string, DocumentId, ProjectId)>();

        foreach (var (filePath, content) in files)
        {
            var docInfo = DocumentInfo.Create(
                DocumentId.CreateNewId(proj.Id),
                Path.GetFileName(filePath),
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(content), VersionStamp.Create())),
                filePath: filePath);
            var doc = ws.AddDocument(docInfo);
            docs.Add((filePath, doc.Id, proj.Id));
        }

        return (ws, docs);
    }

    private sealed class WaveObservingFakeAnalyzer : IMemberSemanticAnalyzer
    {
        public Dictionary<string, string> ObservedPacketsByMember { get; } = new(StringComparer.Ordinal);

        public Task<MemberSemanticResult> AnalyzeAsync(
            TargetMember member,
            ContextPacket packet,
            MemberHashes hashes,
            bool allowUnsafe,
            CancellationToken cancellationToken = default)
        {
            lock (ObservedPacketsByMember)
            {
                ObservedPacketsByMember[member.Symbol.Name] = packet.PromptPayload;
            }

            // Only emit missing sections; if already documented, emit 0 edits (proving idempotence!).
            var edits = new List<ApprovedSpanEdit>();
            foreach (var sf in member.StructuralFindings)
            {
                if (sf.Kind != StructuralFindingKind.MissingRequiredSection || sf.Section is null)
                {
                    continue;
                }

                var text = sf.Section.Value switch
                {
                    DocSection.Summary => $"Summary for {member.Symbol.Name}.",
                    DocSection.Param => $"Parameter {sf.TargetName}.",
                    DocSection.Returns => $"Return value of {member.Symbol.Name}.",
                    _ => "Detail."
                };

                edits.Add(new ApprovedSpanEdit(
                    member.DocId,
                    DocEditOperation.AddSection,
                    sf.Section.Value,
                    TargetName: sf.TargetName,
                    XmlContent: text,
                    Category: AppliedEditCategory.Safe));
            }

            return Task.FromResult(new MemberSemanticResult(edits, [], FromCache: false));
        }
    }

    private sealed class BrokenXmlInjectingAnalyzer : IMemberSemanticAnalyzer
    {
        public Task<MemberSemanticResult> AnalyzeAsync(
            TargetMember member,
            ContextPacket packet,
            MemberHashes hashes,
            bool allowUnsafe,
            CancellationToken cancellationToken = default)
        {
            // Intentionally inject malformed XML (<broken>) to trigger the PostEditVerificationGate (RS9004)!
            var edits = new List<ApprovedSpanEdit>
            {
                new(
                    member.DocId,
                    DocEditOperation.AddSection,
                    DocSection.Summary,
                    XmlContent: "Bad <unclosed>",
                    Category: AppliedEditCategory.Safe)
            };
            return Task.FromResult(new MemberSemanticResult(edits, [], FromCache: false));
        }
    }

    private sealed class FailingSecondMemberAnalyzer(string failingMemberName) : IMemberSemanticAnalyzer
    {
        public Task<MemberSemanticResult> AnalyzeAsync(
            TargetMember member,
            ContextPacket packet,
            MemberHashes hashes,
            bool allowUnsafe,
            CancellationToken cancellationToken = default)
        {
            if (member.Symbol.Name == failingMemberName)
            {
                throw new InvalidOperationException("Simulated HTTP 503 provider failure.");
            }

            var edits = member.StructuralFindings
                .Where(f => f.Kind == StructuralFindingKind.MissingRequiredSection && f.Section is not null)
                .Select(f => new ApprovedSpanEdit(
                    member.DocId,
                    DocEditOperation.AddSection,
                    f.Section!.Value,
                    TargetName: f.TargetName,
                    XmlContent: $"Doc for {member.Symbol.Name}."))
                .ToList();

            return Task.FromResult(new MemberSemanticResult(edits, [], FromCache: false));
        }
    }

    [Fact]
    public async Task UpdateRunner_WaveRefreshMakesCalleeDocsVisibleToCallerInOnePass_AndIsIdempotent()
    {
        const string source = """
            namespace Demo;

            /// <summary>Service class.</summary>
            public sealed class Calculator
            {
                public int Caller(int x) => Callee(x) + 1;

                public int Callee(int n) => n * 2;
            }
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), $"rescribe-wave-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "Calculator.cs");
        await File.WriteAllTextAsync(filePath, source);

        try
        {
            var runner = new UpdateRunner();
            var analyzer = new WaveObservingFakeAnalyzer();

            // Pass 1: Callee runs in Wave 0, Caller runs in Wave 1.
            string afterPass1;
            using (var ws1 = CreateAdhocWorkspace((filePath, source)).Workspace)
            {
                var doc1 = ws1.CurrentSolution.Projects.Single().Documents.Single();
                var res1 = await runner.RunOnSolutionAsync(
                    ws1.CurrentSolution,
                    [(filePath, doc1.Id, doc1.Project.Id)],
                    fp => RoslynTestHelper.DefaultConfig(fp),
                    analyzer,
                    options: new UpdateRunOptions(WriteToDisk: true, Concurrency: 4));

                Assert.Equal(0, res1.Report.ComputeExitCode());
                Assert.True(res1.Report.Summary.AppliedSafe >= 6); // summary + param + returns on both methods
                Assert.Empty(res1.Report.Findings);

                // KEY PROOF: When Caller was analyzed in Wave 1 of Pass 1, it ALREADY saw
                // Callee's Wave 0 newly generated XML doc as a [documented callee]!
                Assert.True(analyzer.ObservedPacketsByMember.TryGetValue("Caller", out var callerPacket));
                Assert.Contains("[documented callee]", callerPacket);
                Assert.Contains("Summary for Callee.", callerPacket);

                afterPass1 = await File.ReadAllTextAsync(filePath);
            }

            // Pass 2: update(update(x)) == update(x) — 0 edits, 0 findings, byte-identical!
            var analyzer2 = new WaveObservingFakeAnalyzer();
            using (var ws2 = CreateAdhocWorkspace((filePath, afterPass1)).Workspace)
            {
                var doc2 = ws2.CurrentSolution.Projects.Single().Documents.Single();
                var res2 = await runner.RunOnSolutionAsync(
                    ws2.CurrentSolution,
                    [(filePath, doc2.Id, doc2.Project.Id)],
                    fp => RoslynTestHelper.DefaultConfig(fp),
                    analyzer2,
                    options: new UpdateRunOptions(WriteToDisk: true, Concurrency: 4));

                Assert.Equal(0, res2.Report.ComputeExitCode());
                Assert.Empty(res2.Report.Applied);
                Assert.Empty(res2.Report.Findings);
                Assert.Equal(afterPass1, await File.ReadAllTextAsync(filePath));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task UpdateRunner_SimulatedBrokenEditTriggersRS9004_AndLeavesDiskFileUnchanged()
    {
        const string source = """
            namespace Demo;

            /// <summary>Safe class.</summary>
            public sealed class Safe
            {
                public void Run() { }
            }
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), $"rescribe-rs9004-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "Safe.cs");
        await File.WriteAllTextAsync(filePath, source);

        try
        {
            using var ws = CreateAdhocWorkspace((filePath, source)).Workspace;
            var doc = ws.CurrentSolution.Projects.Single().Documents.Single();
            var runner = new UpdateRunner();

            var res = await runner.RunOnSolutionAsync(
                ws.CurrentSolution,
                [(filePath, doc.Id, doc.Project.Id)],
                fp => RoslynTestHelper.DefaultConfig(fp),
                new BrokenXmlInjectingAnalyzer(),
                options: new UpdateRunOptions(WriteToDisk: true));

            Assert.Equal(2, res.Report.ComputeExitCode());
            Assert.False(res.Report.Complete);
            Assert.Contains(res.Report.Errors, e => e.DiagnosticId == "RS9004");
            Assert.Empty(res.Report.Applied);
            // File on disk MUST be completely unchanged!
            Assert.Equal(source, await File.ReadAllTextAsync(filePath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task UpdateRunner_FileLevelAtomicity_AbortsFailedFileWhileCommittingHealthyFile()
    {
        const string fileACode = """
            namespace Demo;

            /// <summary>File A.</summary>
            public sealed class FileA
            {
                public void GoodMember() { }
                public void FailingMember() { }
            }
            """;

        const string fileBCode = """
            namespace Demo;

            /// <summary>File B.</summary>
            public sealed class FileB
            {
                public void HealthyMember() { }
            }
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), $"rescribe-atomic-file-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var fileAPath = Path.Combine(tempDir, "FileA.cs");
        var fileBPath = Path.Combine(tempDir, "FileB.cs");
        await File.WriteAllTextAsync(fileAPath, fileACode);
        await File.WriteAllTextAsync(fileBPath, fileBCode);

        try
        {
            var (ws, docs) = CreateAdhocWorkspace((fileAPath, fileACode), (fileBPath, fileBCode));
            using (ws)
            {
                var runner = new UpdateRunner();
                var res = await runner.RunOnSolutionAsync(
                    ws.CurrentSolution,
                    docs,
                    fp => RoslynTestHelper.DefaultConfig(fp),
                    new FailingSecondMemberAnalyzer("FailingMember"),
                    options: new UpdateRunOptions(WriteToDisk: true, Concurrency: 2));

                Assert.Equal(2, res.Report.ComputeExitCode());
                Assert.Contains(res.Report.Errors, e => e.DiagnosticId == "RS9003" && e.File == fileAPath);

                // FileA had a member error -> ZERO disk writes to FileA!
                Assert.Equal(fileACode, await File.ReadAllTextAsync(fileAPath));
                // FileB was healthy -> committed atomically!
                Assert.Contains("Doc for HealthyMember.", await File.ReadAllTextAsync(fileBPath));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task UpdateRunner_DeterministicCleanup_RemovesProhibitedAndObsoleteAndInsertsInheritDocWithZeroLlmCalls()
    {
        const string source = """
            namespace Demo;

            /// <summary>Base API.</summary>
            public interface IGreeter
            {
                /// <summary>Returns a greeting.</summary>
                /// <returns>The greeting text.</returns>
                string Greet();
            }

            /// <summary>Implementation.</summary>
            public sealed class Greeter : IGreeter
            {
                public string Greet() => "Hello";

                /// <summary>Clears state.</summary>
                /// <param name="deletedParam">Gone.</param>
                /// <returns>Void cannot return.</returns>
                /// <exception cref="System.InvalidOperationException">Prohibited.</exception>
                /// <remarks>Ignored remark stays verbatim.</remarks>
                public void Clear() { }
            }
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), $"rescribe-det-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "Greeter.cs");
        await File.WriteAllTextAsync(filePath, source);

        try
        {
            var cfg = RoslynTestHelper.DefaultConfig(filePath, overrides: new Dictionary<DocSection, SectionPolicy>
            {
                [DocSection.Exception] = SectionPolicy.Remove,
                [DocSection.Remarks] = SectionPolicy.Ignore
            });

            using var ws = CreateAdhocWorkspace((filePath, source)).Workspace;
            var doc = ws.CurrentSolution.Projects.Single().Documents.Single();
            var runner = new UpdateRunner();

            // semanticAnalyzer: null -> 0 LLM calls!
            var res = await runner.RunOnSolutionAsync(
                ws.CurrentSolution,
                [(filePath, doc.Id, doc.Project.Id)],
                _ => cfg,
                semanticAnalyzer: null,
                options: new UpdateRunOptions(WriteToDisk: true));

            Assert.Equal(0, res.Report.ComputeExitCode());
            Assert.Empty(res.Report.Findings);
            Assert.Equal(4, res.Report.Applied.Count); // inheritdoc + remove exception + remove returns + remove deletedParam

            var updated = await File.ReadAllTextAsync(filePath);
            Assert.Contains("/// <inheritdoc/>", updated);
            Assert.DoesNotContain("deletedParam", updated);
            Assert.DoesNotContain("Void cannot return.", updated);
            Assert.Contains("<returns>The greeting text.</returns>", updated);
            Assert.DoesNotContain("<exception", updated);
            Assert.Contains("/// <remarks>Ignored remark stays verbatim.</remarks>", updated);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
