using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.AI;
using ReScribe.Core.Analysis;
using ReScribe.Core.Caching;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Context;
using ReScribe.Core.Editing;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Analysis;

public sealed class AnalysisAndGuardTests
{
    private sealed class SequenceChatClient(params string[] responses) : IChatClient
    {
        private int _index;
        public List<IReadOnlyList<ChatMessage>> ReceivedPrompts { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ReceivedPrompts.Add(messages.ToList());
            var i = Interlocked.Increment(ref _index) - 1;
            var text = i < responses.Length ? responses[i] : responses[^1];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
            {
                FinishReason = ChatFinishReason.Stop
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public void FindingIdGenerator_IsDeterministic_NormalizesWhitespace_AndExtendsOnCollision()
    {
        var id1 = FindingIdGenerator.GenerateId("M:Demo.Calc.Add(System.Int32)", "  Returns   zero on negative. ");
        var id2 = FindingIdGenerator.GenerateId("M:Demo.Calc.Add(System.Int32)", "Returns zero\non\tnegative.");

        Assert.StartsWith("f-", id1);
        Assert.Equal(10, id1.Length); // "f-" + 8 hex
        Assert.Equal(id1, id2);

        // Collision triggers 12-hex extension ("f-" + 12 = 14 chars).
        var used = new HashSet<string>(StringComparer.Ordinal) { id1 };
        var extended = FindingIdGenerator.GenerateId("M:Demo.Calc.Add(System.Int32)", "Returns zero on negative.", used);
        Assert.Equal(14, extended.Length);
        Assert.StartsWith(id1, extended);
    }

    [Fact]
    public void Layer1XmlValidator_CatchesMalformedXml_InvalidLangword_Backticks_AndBareTaskReturns()
    {
        const string code = """
            using System.Threading.Tasks;
            namespace Demo;
            public class Jobs
            {
                public Task RunAsync(int count) => Task.CompletedTask;
            }
            """;

        var member = RoslynTestHelper.CollectFromSource(code).Single(m => m.Symbol.Name == "RunAsync");
        var validator = new Layer1XmlValidator();

        var bad = new GenerateDocResponse(
            Sections:
            [
                new("summary", null, "Runs `count` jobs returning <see langword=\"0.0\"/> with <unclosed>."),
                new("param", "count", "Job count."),
                new("returns", null, "A task representing the asynchronous operation.")
            ],
            UseInheritDoc: false);

        var res = validator.ValidateGenerateResponse(member, bad);
        Assert.False(res.IsValid);
        Assert.Contains(res.Errors, e => e.Contains("backtick", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(res.Errors, e => e.Contains("Malformed XML", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(res.Errors, e => e.Contains("Forbidden <returns>", StringComparison.OrdinalIgnoreCase));

        // Now test invalid langword specifically on otherwise well-formed XML.
        var badLangword = new GenerateDocResponse(
            Sections:
            [
                new("summary", null, "Defaults to <see langword=\"0.0\"/>."),
                new("param", "count", "Job count.")
            ],
            UseInheritDoc: false);

        var res2 = validator.ValidateGenerateResponse(member, badLangword);
        Assert.False(res2.IsValid);
        Assert.Contains(res2.Errors, e => e.Contains("langword=\"0.0\"", StringComparison.Ordinal));

        // Valid response passes cleanly.
        var good = new GenerateDocResponse(
            Sections:
            [
                new("summary", null, "Schedules <paramref name=\"count\"/> background jobs using <c>0.0</c> delay and <see langword=\"null\"/> callback."),
                new("param", "count", "Number of jobs to schedule.")
            ],
            UseInheritDoc: false);

        var res3 = validator.ValidateGenerateResponse(member, good);
        Assert.True(res3.IsValid, string.Join("; ", res3.Errors));

        // Stray trailing closing tag (e.g. Haiku leaking `</summary>`) or wrapped `<summary>...</summary>`
        // is normalized consistently between Layer1XmlValidator and WriteTimeNormalizer.
        var strayTrailing = new GenerateDocResponse(
            Sections:
            [
                new("summary", null, "Schedules <paramref name=\"count\"/> background jobs.</summary>"),
                new("param", "count", "<param name=\"count\">Number of jobs to schedule.</param>")
            ],
            UseInheritDoc: false);

        var res4 = validator.ValidateGenerateResponse(member, strayTrailing);
        Assert.True(res4.IsValid, string.Join("; ", res4.Errors));
        var formattedSummary = WriteTimeNormalizer.FormatSectionLines(
            DocSection.Summary,
            null,
            strayTrailing.Sections[0].Content,
            "    ",
            "/// ",
            "\n");
        Assert.Equal("    /// <summary>Schedules <paramref name=\"count\"/> background jobs.</summary>\n", formattedSummary);
    }

    [Fact]
    public void DeterministicEditGuard_Spike16M06Regression_BlocksMistaggedRemovalOfContradictedElement()
    {
        const string code = """
            using System;
            namespace Demo;
            /// <summary>Dispatcher.</summary>
            public sealed class AuditDispatcher
            {
                /// <summary>Dispatches an entry to the sink.</summary>
                /// <param name="entry">Non-null entry; throws ArgumentNullException when null.</param>
                /// <remarks>Ignored note.</remarks>
                public void Dispatch(string? entry) { }
            }
            """;

        var cfg = RoslynTestHelper.DefaultConfig(overrides: new Dictionary<DocSection, SectionPolicy>
        {
            [DocSection.Remarks] = SectionPolicy.Ignore
        });

        var member = RoslynTestHelper.CollectFromSource(code, cfg).Single(m => m.Symbol.Name == "Dispatch");
        // E0 = summary, E1 = param(entry). Remarks is ignored (no element ID).
        Assert.Equal(2, member.ManagedElements.Count);
        Assert.Equal("E1", member.ManagedElements[1].ElementId);

        // Spike 16 M06 failure mode: LLM identifies E1 as Contradicted AND tries to remove/update E1
        // while misclassifying the edit as "safe_structural", AND tries to edit ignored <remarks>!
        var llmResponse = new AnalyzeDocResponse(
            Claims:
            [
                new(
                    ElementId: "E1",
                    ClaimText: "Throws ArgumentNullException when entry is null.",
                    Judgment: "Contradicted",
                    ObservedBehavior: "Method accepts null without throwing.",
                    Evidence: "Body contains no null guard.",
                    Recommendation: "likely_defect")
            ],
            ProposedEdits:
            [
                new(
                    Action: "remove_section",
                    TargetElementId: "E1",
                    Tag: "param",
                    Name: "entry",
                    Content: null,
                    Classification: "safe_structural", // MISCLASSIFIED BY LLM!
                    Reason: "Removing outdated claim."),
                new(
                    Action: "update_section",
                    TargetElementId: "E99",
                    Tag: "remarks",
                    Name: null,
                    Content: "Should never touch ignored.",
                    Classification: "safe_additive",
                    Reason: "Illegal edit to ignored section.")
            ]);

        var guard = new DeterministicEditGuard();

        // 1. Default update mode (allowUnsafe: false): MUST block BOTH edits and emit RS1001!
        var defaultEval = guard.Evaluate(member, llmResponse, allowUnsafe: false);
        Assert.Empty(defaultEval.ApprovedEdits);
        var finding = Assert.Single(defaultEval.Findings);
        Assert.Equal("RS1001", finding.DiagnosticId);
        Assert.StartsWith("f-", finding.FindingId);
        Assert.Equal(ReviewRecommendation.LikelyDefect, finding.Recommendation);

        // 2. --allow-unsafe mode: allows the E1 edit as Category=Unsafe, STILL blocks ignored <remarks> (E99)!
        var unsafeEval = guard.Evaluate(member, llmResponse, allowUnsafe: true);
        var approved = Assert.Single(unsafeEval.ApprovedEdits);
        Assert.Equal("E1", approved.TargetElementId);
        Assert.Equal(AppliedEditCategory.Unsafe, approved.Category);
        Assert.Empty(unsafeEval.Findings);
    }

    [Fact]
    public void Layer1XmlValidator_ValidateAnalyzeResponse_RejectsReturnsUpdateOnVoidMember()
    {
        const string code = """
            namespace Demo;
            public class Worker
            {
                /// <summary>Runs the work.</summary>
                /// <returns>Nothing.</returns>
                public void Run() { }
            }
            """;

        var member = RoslynTestHelper.CollectFromSource(code).Single(m => m.Symbol.Name == "Run");
        var returnsElement = member.ManagedElements.Single(e => e.Section == DocSection.Returns);

        var response = new AnalyzeDocResponse(
            Claims: [],
            ProposedEdits:
            [
                new(
                    Action: "update_section",
                    TargetElementId: returnsElement.ElementId,
                    Tag: "returns",
                    Name: null,
                    Content: "Nothing is returned.",
                    Classification: "safe_structural",
                    Reason: "Rewording.")
            ]);

        var res = new Layer1XmlValidator().ValidateAnalyzeResponse(member, response);

        Assert.False(res.IsValid);
        Assert.Contains(res.Errors, e => e.Contains("Forbidden <returns>", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DeterministicEditGuard_Spike16HaikuM02Regression_BlocksSafeAdditiveAddSectionOnContradictedMember()
    {
        const string code = """
            using System;
            namespace Demo;
            /// <summary>Smoother.</summary>
            public sealed class Smoother
            {
                /// <summary>Computes averages, returning empty when fewer samples than window.</summary>
                public double[] Compute(double[] samples, int window) => throw new ArgumentOutOfRangeException(nameof(window));
            }
            """;

        var cfg = RoslynTestHelper.DefaultConfig();
        var member = RoslynTestHelper.CollectFromSource(code, cfg).Single(m => m.Symbol.Name == "Compute");

        var llmResponse = new AnalyzeDocResponse(
            Claims:
            [
                new(
                    ElementId: "E0",
                    ClaimText: "Returns empty when fewer samples than window.",
                    Judgment: "Contradicted",
                    ObservedBehavior: "Throws ArgumentOutOfRangeException instead of returning empty.",
                    Evidence: "Method throws unconditionally.",
                    Recommendation: "likely_defect")
            ],
            ProposedEdits:
            [
                new(
                    Action: "add_section",
                    TargetElementId: null,
                    Tag: "returns",
                    Name: null,
                    Content: "The averages; throws when samples has fewer elements than window.",
                    Classification: "safe_additive",
                    Reason: "Document observed return/throw behavior.")
            ]);

        var guard = new DeterministicEditGuard();

        var defaultEval = guard.Evaluate(member, llmResponse, allowUnsafe: false);
        Assert.Empty(defaultEval.ApprovedEdits);
        Assert.Single(defaultEval.Findings);

        var unsafeEval = guard.Evaluate(member, llmResponse, allowUnsafe: true);
        var approved = Assert.Single(unsafeEval.ApprovedEdits);
        Assert.Equal(AppliedEditCategory.Unsafe, approved.Category);
    }

    [Fact]
    public async Task MemberAnalyzer_PerformsSingleTargetedLayer1Retry_CachesResult_AndFailsRS9003OnSecondFailure()
    {
        const string code = """
            namespace Demo;
            /// <summary>Calc.</summary>
            public sealed class Calc
            {
                public int Double(int value) => value * 2;
            }
            """;

        var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);
        var tree = CSharpSyntaxTree.ParseText(code, parseOpts, path: "Calc.cs");
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var refs = trusted
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll")
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var comp = CSharpCompilation.Create("A", [tree], refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = comp.GetSemanticModel(tree);

        var member = new ReScribe.Core.Roslyn.MemberCollector()
            .CollectFromDocument(DocumentId.CreateNewId(ProjectId.CreateNewId()), "Calc.cs", tree, model, comp, RoslynTestHelper.DefaultConfig("Calc.cs"))
            .Single(m => m.Symbol.Name == "Double");

        var packet = new ContextPacketBuilder().Build(member, model, comp);
        var hashes = HashBuilder.ComputeHashes(
            member,
            packet,
            parseOpts,
            new CacheKeyInputs(PromptCatalog.CurrentPromptVersion, ResponseSchemas.CurrentSchemaVersion, HashBuilder.CurrentExtractorVersion, "fake"));

        var cacheDir = Path.Combine(Path.GetTempPath(), $"rescribe-ma-{Guid.NewGuid():N}");
        try
        {
            await using var cacheStore = await SqliteCacheStore.OpenAsync(cacheDir);

            // Attempt 1 fails Layer-1 (markdown backticks + missing <returns>); Attempt 2 fixes it!
            const string badAttempt = """{"sections":[{"tag":"summary","name":null,"content":"Doubles `value`."},{"tag":"param","name":"value","content":"Input."}],"use_inheritdoc":false}""";
            const string goodAttempt = """{"sections":[{"tag":"summary","name":null,"content":"Returns twice <paramref name=\"value\"/>."},{"tag":"param","name":"value","content":"Integer input."},{"tag":"returns","name":null,"content":"Doubled integer."}],"use_inheritdoc":false}""";

            var client = new SequenceChatClient(badAttempt, goodAttempt);
            var analyzer = new MemberAnalyzer(client, cacheStore);

            var res1 = await analyzer.AnalyzeAsync(member, packet, hashes, allowUnsafe: false);
            Assert.False(res1.FromCache);
            Assert.Equal(2, client.ReceivedPrompts.Count); // Attempt 1 + targeted retry #1
            Assert.Contains("backticks", client.ReceivedPrompts[1][^1].Text);
            Assert.Equal(3, res1.ApprovedEdits.Count);

            // Second call hits SQLite cache with ZERO LLM calls!
            var res2 = await analyzer.AnalyzeAsync(member, packet, hashes, allowUnsafe: false);
            Assert.True(res2.FromCache);
            Assert.Equal(2, client.ReceivedPrompts.Count);

            // Exhausted Layer-1 retry (both attempts invalid) -> throws RS9003!
            var alwaysBad = new SequenceChatClient(badAttempt, badAttempt);
            var analyzerBad = new MemberAnalyzer(alwaysBad, cacheStore: null);
            var ex = await Assert.ThrowsAsync<LlmFailureException>(() =>
                analyzerBad.AnalyzeAsync(member, packet, hashes, allowUnsafe: false));
            Assert.Equal("RS9003", ex.DiagnosticId);
            Assert.Equal(2, alwaysBad.ReceivedPrompts.Count); // Exactly 1 targeted retry!
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, recursive: true);
            }
        }
    }
}
