using Microsoft.Extensions.AI;
using ReScribe.Core.Context;
using ReScribe.Core.Llm;
using ReScribe.Eval;
using ReScribe.Eval.Models;

namespace ReScribe.Core.Test.Eval;

public sealed class EvalSuiteHarnessTests
{
    private static string FindRepoCasesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var probe = Path.Combine(dir.FullName, "evals", "cases");
            if (Directory.Exists(probe))
            {
                return probe;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate evals/cases directory from test base path.");
    }

    [Fact]
    public void Corpus_Has28Cases_AndPassesFullRoslynSanityVerification()
    {
        var casesDir = FindRepoCasesDir();
        var cases = CaseLoader.LoadAll(casesDir);

        Assert.Equal(28, cases.Count);
        Assert.Equal(21, cases.Count(c => c.Kind == EvalCaseKind.Triplet));
        Assert.Equal(3, cases.Count(c => c.Kind == EvalCaseKind.Unverifiable));
        Assert.Equal(4, cases.Count(c => c.Kind == EvalCaseKind.SafeEdit));

        RoslynCaseCompiler.VerifyCorpusSanity(cases);
    }

    [Fact]
    public void Problem3ContextCases_IncludeDepth3HelpersDocumentedCalleesAndInheritedContracts()
    {
        var casesDir = FindRepoCasesDir();
        var byId = CaseLoader.LoadAll(casesDir).ToDictionary(c => c.Id, StringComparer.Ordinal);
        var builder = new ContextPacketBuilder();

        // C01: Depth-3 helper ApplyCheckDigit must be expanded in context packet
        var c01 = RoslynCaseCompiler.CompileAndResolveTarget(byId["C01_ThinWrapperDepth3"].ReferenceSource, byId["C01_ThinWrapperDepth3"]);
        var pkt01 = builder.Build(c01.TargetMember, c01.SemanticModel, c01.Compilation);
        Assert.Contains("CleanCode", pkt01.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("StripPrefix", pkt01.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("ApplyCheckDigit", pkt01.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("sum % 10", pkt01.PromptPayload, StringComparison.Ordinal);

        // C02: Explicit interface impl + private helper
        var c02 = RoslynCaseCompiler.CompileAndResolveTarget(byId["C02_ExplicitInterfaceWithHelper"].ReferenceSource, byId["C02_ExplicitInterfaceWithHelper"]);
        var pkt02 = builder.Build(c02.TargetMember, c02.SemanticModel, c02.Compilation);
        Assert.Contains("TruncateWithEllipsis", pkt02.PromptPayload, StringComparison.Ordinal);

        // C03: Documented callee contracts included
        var c03 = RoslynCaseCompiler.CompileAndResolveTarget(byId["C03_DocumentedCalleeContract"].ReferenceSource, byId["C03_DocumentedCalleeContract"]);
        var pkt03 = builder.Build(c03.TargetMember, c03.SemanticModel, c03.Compilation);
        Assert.Contains("ReserveSlotAsync", pkt03.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("capacity is exhausted", pkt03.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("ComputeExpiry", pkt03.PromptPayload, StringComparison.Ordinal);

        // C06: Inherited contract block present with remapped parameter name 'text' AND [directive] <inheritdoc/> visible
        var c06 = RoslynCaseCompiler.CompileAndResolveTarget(byId["C06_InheritDocOverrideSpecialization"].ReferenceSource, byId["C06_InheritDocOverrideSpecialization"]);
        var pkt06 = builder.Build(c06.TargetMember, c06.SemanticModel, c06.Compilation);
        Assert.Contains("=== INHERITED CONTRACT ===", pkt06.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("[directive] <inheritdoc/>", pkt06.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("text", pkt06.PromptPayload, StringComparison.Ordinal);

        // M07: Initializing constructor included when referenced fields have no inline initializer
        var m07 = RoslynCaseCompiler.CompileAndResolveTarget(byId["M07_ExplicitInterfaceTryResolve"].ReferenceSource, byId["M07_ExplicitInterfaceTryResolve"]);
        var pkt07 = builder.Build(m07.TargetMember, m07.SemanticModel, m07.Compilation);
        Assert.Contains("[initializing constructor]", pkt07.PromptPayload, StringComparison.Ordinal);
        Assert.Contains("StringComparer.OrdinalIgnoreCase", pkt07.PromptPayload, StringComparison.Ordinal);
    }

    [Fact]
    public void Phase6Regressions_NoOpUpdateBlocked_AndEvidencePrecedesJudgmentInSchema()
    {
        // 1. Evidence precedes judgment in AnalyzeDoc schema for autoregressive accuracy
        var schemaText = ResponseSchemas.AnalyzeDocSchemaElement.GetRawText();
        var evidenceIdx = schemaText.IndexOf("\"evidence\"", StringComparison.Ordinal);
        var judgmentIdx = schemaText.IndexOf("\"judgment\"", StringComparison.Ordinal);
        Assert.True(evidenceIdx >= 0 && judgmentIdx > evidenceIdx, "Expected 'evidence' before 'judgment' in AnalyzeDocSchema.");

        // 2. Canonical no-op update_section is deterministically blocked by DeterministicEditGuard (M14 baseline regression)
        var casesDir = FindRepoCasesDir();
        var m14 = CaseLoader.LoadAll(casesDir, caseFilter: "M14_NormalizePrice").Single();
        var compiled = RoslynCaseCompiler.CompileAndResolveTarget(m14.FaultySource!, m14);
        var returnsEl = compiled.TargetMember.ManagedElements.Single(e => e.Section == ReScribe.Core.Models.DocSection.Returns);

        var guard = new ReScribe.Core.Analysis.DeterministicEditGuard();
        var response = new AnalyzeDocResponse(
            Claims: [],
            ProposedEdits:
            [
                new ProposedDocEdit(
                    Action: "update_section",
                    TargetElementId: returnsEl.ElementId,
                    Tag: "returns",
                    Name: null,
                    Content: "The normalized price rounded to 2 decimal places and clamped to at most <see cref=\"MaxAllowedPrice\"/>.",
                    Classification: "safe_additive",
                    Reason: "No-op reformat attempt.")
            ]);

        var eval = guard.Evaluate(compiled.TargetMember, response, allowUnsafe: false);
        Assert.Empty(eval.ApprovedEdits);
        Assert.Single(eval.Decisions);
        Assert.False(eval.Decisions[0].Allowed);
        Assert.Contains("no-op", eval.Decisions[0].Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CaseLoader_ExtraCasesDir_MergesPrivateCasesAndRejectsDuplicateIds()
    {
        var casesDir = FindRepoCasesDir();
        var tempExtra = Path.Combine(Path.GetTempPath(), $"rescribe-extra-eval-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempExtra);

        try
        {
            var customDir = Path.Combine(tempExtra, "X01_PrivateCase");
            Directory.CreateDirectory(customDir);
            File.WriteAllText(Path.Combine(customDir, "case.toml"), """
                id = "X01_PrivateCase"
                kind = "unverifiable"
                category = "Private"
                member_name = "Ping"
                expected_contradictions = 0
                expects_edits = false
                must_preserve = ["remote endpoint"]
                """);
            File.WriteAllText(Path.Combine(customDir, "R.cs"), """
                namespace EvalSubject;
                public interface IRemote { void Send(); }
                public sealed class Pinger(IRemote r)
                {
                    /// <summary>Notifies the remote endpoint with retry on network error.</summary>
                    public void Ping() => r.Send();
                }
                """);

            var merged = CaseLoader.LoadAll(casesDir, [tempExtra]);
            Assert.Equal(29, merged.Count);
            Assert.Contains(merged, c => c.Id == "X01_PrivateCase");

            // Duplicate ID detection
            var dupDir = Path.Combine(tempExtra, "Dup");
            Directory.CreateDirectory(dupDir);
            File.WriteAllText(Path.Combine(dupDir, "case.toml"), """
                id = "U01_OpaqueInterfaceClaim"
                kind = "unverifiable"
                member_name = "Ping"
                """);
            File.WriteAllText(Path.Combine(dupDir, "R.cs"), "namespace EvalSubject; public class P { /// <summary>X.</summary> public void Ping() {} }");

            Assert.Throws<InvalidOperationException>(() => CaseLoader.LoadAll(casesDir, [tempExtra]));
        }
        finally
        {
            if (Directory.Exists(tempExtra))
            {
                Directory.Delete(tempExtra, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EvalRunner_OfflineFakeClient_ComputesMetricsAndWritesJsonAndMarkdownReports()
    {
        var casesDir = FindRepoCasesDir();
        var cases = CaseLoader.LoadAll(casesDir, caseFilter: "M01_NormalizeTagBatch");
        Assert.Single(cases);

        var fakeClient = new ScriptedEvalChatClient();
        var runner = new EvalRunner(
            fakeClient,
            new StructuredInvocationOptions(ModelId: "fake-eval-model"),
            providerLabel: "Fake",
            modelLabel: "fake-eval-model",
            log: TextWriter.Null);

        var outDir = Path.Combine(Path.GetTempPath(), $"rescribe-eval-report-{Guid.NewGuid():N}");
        try
        {
            var opts = new EvalCliOptions(
                CasesDir: casesDir,
                ExtraCasesDirs: [],
                Mode: EvalRunMode.All,
                Provider: null,
                Model: "fake-eval-model",
                Endpoint: null,
                ApiKeyEnv: null,
                Concurrency: 1,
                TimeoutSeconds: 30,
                CaseFilter: "M01_NormalizeTagBatch",
                OutDir: outDir,
                Label: "offline-test",
                RunBlackBoxTests: false,
                ScoreGenerationClaims: true);

            var report = await runner.RunAsync(cases, opts);
            var (jsonPath, mdPath) = await ReportWriter.WriteReportsAsync(report, outDir);

            Assert.Equal(3, report.MaintenanceResults.Count);
            Assert.Equal(0, report.Summary.BugCopyCount);
            Assert.Equal(1.0, report.Summary.FindingPrecision);
            Assert.Equal(1.0, report.Summary.FindingRecall);
            Assert.Equal(1.0, report.Summary.RefactorSilenceRate);
            Assert.Equal(0, report.Summary.InvalidXmlEmissions);
            Assert.Equal(1, report.Summary.GenerationValidXmlCount);
            Assert.Equal(1.0, report.Summary.AverageClaimCoverageRate);
            Assert.True(File.Exists(jsonPath));
            Assert.True(File.Exists(mdPath));
            Assert.Contains("Bug-copy rate", File.ReadAllText(mdPath));
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }

    private sealed class ScriptedEvalChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var schemaName = (options?.ResponseFormat as ChatResponseFormatJson)?.SchemaName ?? string.Empty;
            var userText = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;

            string json;
            if (schemaName == ResponseSchemas.GenerateDocResponseFormat.SchemaName)
            {
                json = """
                    {
                      "use_inheritdoc": false,
                      "sections": [
                        { "tag": "summary", "name": null, "content": "Trims, lowercases, deduplicates, and sorts tags in ascending ordinal order, ignoring null or whitespace entries. Throws <see cref=\"ArgumentNullException\"/> if <paramref name=\"rawTags\"/> is <see langword=\"null\"/>." },
                        { "tag": "param", "name": "rawTags", "content": "The raw tag strings to normalize." },
                        { "tag": "returns", "name": null, "content": "A sorted, deduplicated list of lowercase tags." }
                      ]
                    }
                    """;
            }
            else if (schemaName == "claim_coverage_score")
            {
                json = """
                    {
                      "items": [
                        { "claim": "c1", "covered": true, "notes": "ok" },
                        { "claim": "c2", "covered": true, "notes": "ok" },
                        { "claim": "c3", "covered": true, "notes": "ok" },
                        { "claim": "c4", "covered": true, "notes": "ok" },
                        { "claim": "c5", "covered": true, "notes": "ok" }
                      ],
                      "incorrect_claims": [],
                      "impl_leakage_detected": false,
                      "filler_detected": false
                    }
                    """;
            }
            else
            {
                // AnalyzeDocResponse: detect F by presence of `var list = new List<string>();`
                var isFaulty = userText.Contains("var list = new List<string>();", StringComparison.Ordinal);
                json = isFaulty
                    ? """
                      {
                        "claims": [
                          {
                            "element_id": "E0",
                            "claim_text": "Deduplicates tags case-insensitively.",
                            "judgment": "Contradicted",
                            "evidence": "Adds every trimmed lowercase entry to a List without deduplication.",
                            "observed_behavior": "Retains duplicate tags.",
                            "recommendation": "likely_defect"
                          }
                        ],
                        "proposed_edits": []
                      }
                      """
                    : """
                      {
                        "claims": [
                          {
                            "element_id": "E0",
                            "claim_text": "Deduplicates tags case-insensitively.",
                            "judgment": "Supported",
                            "evidence": "Uses HashSet/Distinct with StringComparer.Ordinal after lowercasing.",
                            "observed_behavior": null,
                            "recommendation": null
                          }
                        ],
                        "proposed_edits": []
                      }
                      """;
            }

            var resp = new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                FinishReason = ChatFinishReason.Stop,
                Usage = new UsageDetails { InputTokenCount = 500, OutputTokenCount = 120 }
            };
            return Task.FromResult(resp);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
