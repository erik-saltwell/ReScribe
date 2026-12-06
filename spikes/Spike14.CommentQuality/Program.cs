using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Spike14.CommentQuality;

public static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        var genModel = GetArg(args, "--gen-model") ?? "gpt-5.4-mini-2026-03-17";
        var judgeModel = GetArg(args, "--judge-model") ?? "gpt-5.4-nano-2026-03-17";
        var oracleModel = GetArg(args, "--oracle-model") ?? "gpt-5.4-2026-03-05";
        var testGenModel = GetArg(args, "--test-gen-model") ?? "gpt-5.4-mini-2026-03-17";
        var apiKeyFile = GetArg(args, "--api-key-file");
        var anthropicKeyFile = GetArg(args, "--anthropic-api-key-file");
        var outDir = GetArg(args, "--out-dir") ?? Path.Combine(AppContext.BaseDirectory, "results");
        var maxConcurrency = int.TryParse(GetArg(args, "--concurrency"), out var c) ? c : 5;
        var sanityOnly = args.Contains("--sanity-only");

        Console.WriteLine($"[Spike 14] Verifying 15-member C# corpus R vs F sanity via Roslyn...");
        BlackBoxTestRunner.VerifyCorpusSanity(Corpus.All);
        Console.WriteLine($"[Spike 14] All {Corpus.All.Count} corpus cases compiled cleanly and every F mutant was killed by sanity tests.");

        if (sanityOnly)
            return 0;

        string? apiKey = !string.IsNullOrWhiteSpace(apiKeyFile)
            ? (await File.ReadAllTextAsync(apiKeyFile)).Trim()
            : Environment.GetEnvironmentVariable("OPENAI_API_KEY")?.Trim();

        string? anthropicKey = !string.IsNullOrWhiteSpace(anthropicKeyFile)
            ? (await File.ReadAllTextAsync(anthropicKeyFile)).Trim()
            : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")?.Trim();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Console.Error.WriteLine("Missing API key. Pass --api-key-file <path> or set OPENAI_API_KEY.");
            return 2;
        }

        Directory.CreateDirectory(outDir);

        Console.WriteLine($"[Spike 14] Models:");
        Console.WriteLine($"  Generator:     {genModel}");
        Console.WriteLine($"  Cheap Judge:   {judgeModel}");
        Console.WriteLine($"  Oracle Eval:   {oracleModel}");
        Console.WriteLine($"  BlackBox Test: {testGenModel}");
        Console.WriteLine($"  Concurrency:   {maxConcurrency}");
        Console.WriteLine($"  Output dir:    {outDir}");

        using var client = new OpenAiClient(apiKey, anthropicApiKey: anthropicKey);
        using var sem = new SemaphoreSlim(maxConcurrency);

        var pipelineA = new ConcurrentDictionary<string, PipelineResult>();
        var pipelineB = new ConcurrentDictionary<string, PipelineResult>();
        var pipelineC = new ConcurrentDictionary<string, PipelineResult>();
        var pipelineD = new ConcurrentDictionary<string, PipelineResult>();
        var parallelComparisons = new ConcurrentDictionary<string, ParallelJudgeComparison>();
        var oracleEvals = new ConcurrentDictionary<string, OracleEvaluation>();
        var blackBoxTests = new ConcurrentDictionary<string, BlackBoxTestResult>();

        var totalSw = Stopwatch.StartNew();

        // Phase 1: Run Pipelines A, B, C, and D + Parallel Judge comparison across all 15 cases
        Console.WriteLine("\n[Phase 1] Running Pipelines A, B, C (judge + max 2 regens), D (Contract-First 1-pass) & Parallel Judge audit...");
        await Task.WhenAll(Corpus.All.Select(async evalCase =>
        {
            await sem.WaitAsync();
            try
            {
                // --- Pipeline A: Single-pass rubric + contrasting examples ---
                var resA = await RunPipelineAAsync(client, genModel, evalCase);
                pipelineA[evalCase.Id] = resA;

                // --- Pipeline B: Two-step effect extraction (IR -> Prose) ---
                var resB = await RunPipelineBAsync(client, genModel, evalCase);
                pipelineB[evalCase.Id] = resB;

                // --- Pipeline D: Single-pass Contract-First JSON (IR prefix + XML in 1 call) ---
                var resD = await RunPipelineDAsync(client, genModel, evalCase);
                pipelineD[evalCase.Id] = resD;

                // --- Pipeline C: Start from A's pass-1 draft + Batched Judge + Max 2 Regens ---
                var (resC, pass1BatchedVerdicts, pass1BatchedCall) = await RunPipelineCFromDraftAsync(client, genModel, judgeModel, evalCase, resA);
                pipelineC[evalCase.Id] = resC;

                // --- Parallel Single-Dimension Judge Audit on the exact same Pass-1 draft ---
                var parSw = Stopwatch.StartNew();
                var parTasks = Prompts.RubricDimensions.Select(async dim =>
                {
                    var (r, m) = await client.CallStructuredAsync<SingleDimensionJudgeResponse>(
                        stage: $"judge_parallel:{dim}",
                        model: judgeModel,
                        systemPrompt: Prompts.JudgeSingleDimensionSystem(dim),
                        userPrompt: Prompts.BuildJudgeUser(evalCase, resA.FinalXml),
                        schemaName: "single_dim_judge",
                        jsonSchema: Prompts.SingleDimensionJudgeSchema,
                        maxCompletionTokens: 300);
                    return (Verdict: new DimensionVerdict(dim, r.Pass, r.Critique), Metrics: m);
                }).ToArray();
                var parResults = await Task.WhenAll(parTasks);
                parSw.Stop();

                parallelComparisons[evalCase.Id] = new ParallelJudgeComparison(
                    CaseId: evalCase.Id,
                    BatchedVerdicts: pass1BatchedVerdicts,
                    ParallelVerdicts: parResults.Select(x => x.Verdict).ToArray(),
                    OracleVerdicts: [], // populated in Phase 2
                    BatchedCall: pass1BatchedCall,
                    ParallelCalls: parResults.Select(x => x.Metrics).ToArray(),
                    ParallelWallMs: parSw.ElapsedMilliseconds);

                var cRegens = resC.RegenHistory.Count(r => r.RegenCall is not null);
                Console.WriteLine($"  ✓ {evalCase.Id,-32} A:{resA.ApproxDocTokens,3}t  B:{resB.ApproxDocTokens,3}t  C:{resC.ApproxDocTokens,3}t(r={cRegens})  D:{resD.ApproxDocTokens,3}t");
            }
            finally
            {
                sem.Release();
            }
        }));

        // Phase 2: Independent Frontier Oracle Evaluation (Claim Coverage + Oracle Rubric Verdicts)
        Console.WriteLine("\n[Phase 2] Running Independent Frontier Oracle Evaluation (claims + rubric agreement)...");
        await Task.WhenAll(Corpus.All.Select(async evalCase =>
        {
            await sem.WaitAsync();
            try
            {
                var runs = new[] { pipelineA[evalCase.Id], pipelineB[evalCase.Id], pipelineC[evalCase.Id], pipelineD[evalCase.Id] };
                foreach (var run in runs)
                {
                    // If C had 0 regens (identical XML to A), reuse A's oracle evaluation to avoid stochastic noise & save tokens
                    if (run.PipelineName == "C" && run.FinalXml == pipelineA[evalCase.Id].FinalXml &&
                        oracleEvals.TryGetValue($"{evalCase.Id}:A", out var existingA))
                    {
                        oracleEvals[$"{evalCase.Id}:C"] = existingA with { PipelineName = "C" };
                        continue;
                    }

                    var (claimResp, _) = await client.CallStructuredAsync<ClaimEvalResponse>(
                        stage: $"oracle_claims:{run.PipelineName}",
                        model: oracleModel,
                        systemPrompt: Prompts.ClaimEvalSystem,
                        userPrompt: Prompts.BuildClaimEvalUser(evalCase, run.FinalXml),
                        schemaName: "claim_eval",
                        jsonSchema: Prompts.ClaimEvalSchema,
                        maxCompletionTokens: 1600);

                    var (rubricResp, _) = await client.CallStructuredAsync<BatchedJudgeResponse>(
                        stage: $"oracle_rubric:{run.PipelineName}",
                        model: oracleModel,
                        systemPrompt: Prompts.JudgeBatchedSystem,
                        userPrompt: Prompts.BuildJudgeUser(evalCase, run.FinalXml),
                        schemaName: "oracle_rubric",
                        jsonSchema: Prompts.BatchedJudgeSchema,
                        maxCompletionTokens: 800);

                    var covered = claimResp.ClaimScores.Count(s => s.Covered);
                    var total = Math.Max(1, evalCase.AtomicClaims.Length);
                    var rate = (double)covered / total;
                    var per100 = run.ApproxDocTokens > 0 ? (covered * 100.0 / run.ApproxDocTokens) : 0;

                    oracleEvals[$"{evalCase.Id}:{run.PipelineName}"] = new OracleEvaluation(
                        CaseId: evalCase.Id,
                        PipelineName: run.PipelineName,
                        ClaimEval: claimResp,
                        OracleRubricVerdicts: rubricResp.Verdicts,
                        CoveredCount: covered,
                        TotalClaims: evalCase.AtomicClaims.Length,
                        CoverageRate: rate,
                        CoveragePer100Tokens: per100,
                        IncorrectCount: claimResp.IncorrectOrInventedClaims.Length,
                        ImplLeakCount: claimResp.UnnecessaryOrImplDetailClaims.Length);

                    if (run.PipelineName == "A")
                    {
                        parallelComparisons[evalCase.Id] = parallelComparisons[evalCase.Id] with
                        {
                            OracleVerdicts = rubricResp.Verdicts
                        };
                    }
                }
                Console.WriteLine($"  ✓ Oracle scored {evalCase.Id}");
            }
            finally
            {
                sem.Release();
            }
        }));

        // Phase 3: Executable Downstream Black-Box Testability (Roslyn compile & run against R and F)
        Console.WriteLine("\n[Phase 3] Running Executable Downstream Black-Box Testability (Signature + Doc ONLY -> R vs F)...");
        await Task.WhenAll(Corpus.All.Select(async evalCase =>
        {
            await sem.WaitAsync();
            try
            {
                var runs = new[] { pipelineA[evalCase.Id], pipelineB[evalCase.Id], pipelineC[evalCase.Id], pipelineD[evalCase.Id] };
                foreach (var run in runs)
                {
                    if (run.PipelineName == "C" && run.FinalXml == pipelineA[evalCase.Id].FinalXml &&
                        blackBoxTests.TryGetValue($"{evalCase.Id}:A", out var existingA))
                    {
                        blackBoxTests[$"{evalCase.Id}:C"] = existingA with { PipelineName = "C" };
                        continue;
                    }

                    var (testPayload, _) = await client.CallStructuredAsync<GeneratedTestPayload>(
                        stage: $"blackbox_testgen:{run.PipelineName}",
                        model: testGenModel,
                        systemPrompt: Prompts.BlackBoxTestGenSystem,
                        userPrompt: Prompts.BuildBlackBoxTestGenUser(evalCase, run.FinalXml),
                        schemaName: "blackbox_test",
                        jsonSchema: Prompts.BlackBoxTestCodeSchema,
                        maxCompletionTokens: 1800);

                    var outcome = BlackBoxTestRunner.EvaluateGeneratedTest(evalCase, run.PipelineName, testPayload);
                    blackBoxTests[$"{evalCase.Id}:{run.PipelineName}"] = outcome;
                }
                Console.WriteLine($"  ✓ Black-box tested {evalCase.Id}: A={blackBoxTests[$"{evalCase.Id}:A"].Outcome}, B={blackBoxTests[$"{evalCase.Id}:B"].Outcome}, C={blackBoxTests[$"{evalCase.Id}:C"].Outcome}, D={blackBoxTests[$"{evalCase.Id}:D"].Outcome}");
            }
            finally
            {
                sem.Release();
            }
        }));

        totalSw.Stop();

        // Save full JSON artifact + Markdown report
        var orderedIds = Corpus.All.Select(x => x.Id).ToArray();
        var bundle = new
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            TotalWallSeconds = Math.Round(totalSw.Elapsed.TotalSeconds, 1),
            Models = new { genModel, judgeModel, oracleModel, testGenModel },
            PipelineA = orderedIds.Select(id => pipelineA[id]).ToArray(),
            PipelineB = orderedIds.Select(id => pipelineB[id]).ToArray(),
            PipelineC = orderedIds.Select(id => pipelineC[id]).ToArray(),
            PipelineD = orderedIds.Select(id => pipelineD[id]).ToArray(),
            ParallelComparisons = orderedIds.Select(id => parallelComparisons[id]).ToArray(),
            OracleEvals = orderedIds.SelectMany(id => new[] { oracleEvals[$"{id}:A"], oracleEvals[$"{id}:B"], oracleEvals[$"{id}:C"], oracleEvals[$"{id}:D"] }).ToArray(),
            BlackBoxTests = orderedIds.SelectMany(id => new[] { blackBoxTests[$"{id}:A"], blackBoxTests[$"{id}:B"], blackBoxTests[$"{id}:C"], blackBoxTests[$"{id}:D"] }).ToArray()
        };

        var jsonPath = Path.Combine(outDir, "spike14-results.json");
        await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(bundle, PrettyJson));

        var reportMd = BuildMarkdownReport(
            genModel, judgeModel, oracleModel, testGenModel, totalSw.Elapsed.TotalSeconds,
            orderedIds, pipelineA, pipelineB, pipelineC, pipelineD, parallelComparisons, oracleEvals, blackBoxTests);
        var reportPath = Path.Combine(outDir, "spike14-raw-report.md");
        await File.WriteAllTextAsync(reportPath, reportMd);

        Console.WriteLine($"\n[Spike 14] Complete in {totalSw.Elapsed.TotalSeconds:F1}s!");
        Console.WriteLine($"  JSON:   {jsonPath}");
        Console.WriteLine($"  Report: {reportPath}");
        return 0;
    }

    private static async Task<PipelineResult> RunPipelineAAsync(OpenAiClient client, string genModel, EvalCase evalCase)
    {
        var (draft, metrics) = await client.CallStructuredAsync<XmlDocDraft>(
            stage: "pipelineA_gen",
            model: genModel,
            systemPrompt: Prompts.PipelineASystem,
            userPrompt: Prompts.BuildMemberPrompt(evalCase),
            schemaName: "xml_doc_draft",
            jsonSchema: Prompts.XmlDocDraftSchema,
            maxCompletionTokens: 1200);

        var xml = XmlDocValidator.RenderXmlDoc(draft);
        var val = XmlDocValidator.Validate(evalCase, draft, xml);
        var (words, tokens) = XmlDocValidator.MeasureLength(xml);

        return new PipelineResult(
            CaseId: evalCase.Id,
            PipelineName: "A",
            FinalDraft: draft,
            FinalXml: xml,
            DocWordCount: words,
            ApproxDocTokens: tokens,
            Validation: val,
            Calls: [metrics],
            RegenHistory: []);
    }

    private static async Task<PipelineResult> RunPipelineDAsync(OpenAiClient client, string genModel, EvalCase evalCase)
    {
        var (cfDraft, metrics) = await client.CallStructuredAsync<ContractFirstXmlDocDraft>(
            stage: "pipelineD_contract_first",
            model: genModel,
            systemPrompt: Prompts.PipelineDSystem,
            userPrompt: Prompts.BuildMemberPrompt(evalCase),
            schemaName: "contract_first_xml_doc",
            jsonSchema: Prompts.ContractFirstXmlDocSchema,
            maxCompletionTokens: 1600);

        var draft = cfDraft.ToXmlDocDraft();
        var xml = XmlDocValidator.RenderXmlDoc(draft);
        var val = XmlDocValidator.Validate(evalCase, draft, xml);
        var (words, tokens) = XmlDocValidator.MeasureLength(xml);

        return new PipelineResult(
            CaseId: evalCase.Id,
            PipelineName: "D",
            FinalDraft: draft,
            FinalXml: xml,
            DocWordCount: words,
            ApproxDocTokens: tokens,
            Validation: val,
            Calls: [metrics],
            RegenHistory: []);
    }

    private static async Task<PipelineResult> RunPipelineBAsync(OpenAiClient client, string genModel, EvalCase evalCase)
    {
        var (ir, step1Metrics) = await client.CallStructuredAsync<ExtractedContract>(
            stage: "pipelineB_extract_ir",
            model: genModel,
            systemPrompt: Prompts.PipelineBStep1System,
            userPrompt: Prompts.BuildMemberPrompt(evalCase),
            schemaName: "extracted_contract",
            jsonSchema: Prompts.ExtractedContractSchema,
            maxCompletionTokens: 1400);

        var irJson = JsonSerializer.Serialize(ir, PrettyJson);

        var (draft, step2Metrics) = await client.CallStructuredAsync<XmlDocDraft>(
            stage: "pipelineB_realize_xml",
            model: genModel,
            systemPrompt: Prompts.PipelineBStep2System,
            userPrompt: Prompts.BuildPipelineBStep2User(evalCase, irJson),
            schemaName: "xml_doc_draft",
            jsonSchema: Prompts.XmlDocDraftSchema,
            maxCompletionTokens: 1200);

        var xml = XmlDocValidator.RenderXmlDoc(draft);
        var val = XmlDocValidator.Validate(evalCase, draft, xml);
        var (words, tokens) = XmlDocValidator.MeasureLength(xml);

        return new PipelineResult(
            CaseId: evalCase.Id,
            PipelineName: "B",
            FinalDraft: draft,
            FinalXml: xml,
            DocWordCount: words,
            ApproxDocTokens: tokens,
            Validation: val,
            Calls: [step1Metrics, step2Metrics],
            RegenHistory: [],
            ExtractedIr: ir);
    }

    private static async Task<(PipelineResult Result, DimensionVerdict[] Pass1Verdicts, LlmCallMetrics Pass1JudgeCall)>
        RunPipelineCFromDraftAsync(OpenAiClient client, string genModel, string judgeModel, EvalCase evalCase, PipelineResult pass1FromA)
    {
        var calls = new List<LlmCallMetrics>(pass1FromA.Calls);
        var history = new List<RegenStep>();

        var currentDraft = pass1FromA.FinalDraft;
        var currentXml = pass1FromA.FinalXml;
        var currentVal = pass1FromA.Validation;
        var currentWords = pass1FromA.DocWordCount;
        var currentTokens = pass1FromA.ApproxDocTokens;

        DimensionVerdict[]? pass1Verdicts = null;
        LlmCallMetrics? pass1JudgeCall = null;

        const int maxRegens = 2;
        for (int attempt = 0; attempt <= maxRegens; attempt++)
        {
            var (judgeResp, judgeCall) = await client.CallStructuredAsync<BatchedJudgeResponse>(
                stage: $"pipelineC_judge_attempt{attempt}",
                model: judgeModel,
                systemPrompt: Prompts.JudgeBatchedSystem,
                userPrompt: Prompts.BuildJudgeUser(evalCase, currentXml),
                schemaName: "batched_judge",
                jsonSchema: Prompts.BatchedJudgeSchema,
                maxCompletionTokens: 800);

            calls.Add(judgeCall);
            if (attempt == 0)
            {
                pass1Verdicts = judgeResp.Verdicts;
                pass1JudgeCall = judgeCall;
            }

            var failedVerdicts = judgeResp.Verdicts.Where(v => !v.Pass).ToArray();
            var hasIssues = !currentVal.IsValid || failedVerdicts.Length > 0;

            if (!hasIssues || attempt == maxRegens)
            {
                history.Add(new RegenStep(
                    Attempt: attempt,
                    DraftXml: currentXml,
                    DocWordCount: currentWords,
                    ApproxDocTokens: currentTokens,
                    Validation: currentVal,
                    JudgeVerdicts: judgeResp.Verdicts,
                    JudgeCall: judgeCall,
                    RegenCall: null));
                break;
            }

            var (newDraft, regenCall) = await client.CallStructuredAsync<XmlDocDraft>(
                stage: $"pipelineC_regen{attempt + 1}",
                model: genModel,
                systemPrompt: Prompts.RegenSystem,
                userPrompt: Prompts.BuildRegenUser(evalCase, currentXml, currentVal.Errors, failedVerdicts),
                schemaName: "xml_doc_draft",
                jsonSchema: Prompts.XmlDocDraftSchema,
                maxCompletionTokens: 1200);

            calls.Add(regenCall);
            history.Add(new RegenStep(
                Attempt: attempt,
                DraftXml: currentXml,
                DocWordCount: currentWords,
                ApproxDocTokens: currentTokens,
                Validation: currentVal,
                JudgeVerdicts: judgeResp.Verdicts,
                JudgeCall: judgeCall,
                RegenCall: regenCall));

            currentDraft = newDraft;
            currentXml = XmlDocValidator.RenderXmlDoc(newDraft);
            currentVal = XmlDocValidator.Validate(evalCase, newDraft, currentXml);
            (currentWords, currentTokens) = XmlDocValidator.MeasureLength(currentXml);
        }

        var result = new PipelineResult(
            CaseId: evalCase.Id,
            PipelineName: "C",
            FinalDraft: currentDraft,
            FinalXml: currentXml,
            DocWordCount: currentWords,
            ApproxDocTokens: currentTokens,
            Validation: currentVal,
            Calls: calls,
            RegenHistory: history);

        return (result, pass1Verdicts!, pass1JudgeCall!);
    }

    private static string BuildMarkdownReport(
        string genModel, string judgeModel, string oracleModel, string testGenModel, double wallSeconds,
        string[] orderedIds,
        ConcurrentDictionary<string, PipelineResult> pA,
        ConcurrentDictionary<string, PipelineResult> pB,
        ConcurrentDictionary<string, PipelineResult> pC,
        ConcurrentDictionary<string, PipelineResult> pD,
        ConcurrentDictionary<string, ParallelJudgeComparison> parCmp,
        ConcurrentDictionary<string, OracleEvaluation> oracleEvals,
        ConcurrentDictionary<string, BlackBoxTestResult> bbTests)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Spike 14 Raw Experiment Report");
        sb.AppendLine();
        sb.AppendLine($"- **Generator:** `{genModel}`");
        sb.AppendLine($"- **Judge:** `{judgeModel}`");
        sb.AppendLine($"- **Oracle Evaluator:** `{oracleModel}`");
        sb.AppendLine($"- **Black-Box Test Generator:** `{testGenModel}`");
        sb.AppendLine($"- **Corpus size:** {orderedIds.Length} C# members across 5 categories");
        sb.AppendLine($"- **Total run wall time:** {wallSeconds:F1}s");
        sb.AppendLine();

        // 1. Aggregate comparison table
        sb.AppendLine("## 1. Pipeline Summary (A vs. B vs. C vs. D)");
        sb.AppendLine();
        sb.AppendLine("| Metric | Pipeline A (Single-Pass) | Pipeline B (Two-Step IR) | Pipeline C (Judge + Regen) | Pipeline D (Contract-First 1-Pass) |");
        sb.AppendLine("|---|---:|---:|---:|---:|");

        string FmtPipelineRow(string label, Func<string, string> selector) =>
            $"| {label} | {selector("A")} | {selector("B")} | {selector("C")} | {selector("D")} |";

        PipelineResult[] Runs(string p) => orderedIds.Select(id => p switch { "A" => pA[id], "B" => pB[id], "C" => pC[id], _ => pD[id] }).ToArray();
        OracleEvaluation[] Evals(string p) => orderedIds.Select(id => oracleEvals[$"{id}:{p}"]).ToArray();
        BlackBoxTestResult[] Tests(string p) => orderedIds.Select(id => bbTests[$"{id}:{p}"]).ToArray();

        sb.AppendLine(FmtPipelineRow("Roslyn Deterministic XML Valid", p => $"{Runs(p).Count(r => r.Validation.IsValid)}/{orderedIds.Length}"));
        sb.AppendLine(FmtPipelineRow("Oracle All-5-Rubric Pass", p => $"{Evals(p).Count(e => e.OracleRubricVerdicts.All(v => v.Pass))}/{orderedIds.Length}"));
        sb.AppendLine(FmtPipelineRow("Claim Coverage (total)", p =>
        {
            var cov = Evals(p).Sum(e => e.CoveredCount);
            var tot = Evals(p).Sum(e => e.TotalClaims);
            return $"{cov}/{tot} ({100.0 * cov / tot:F1}%)";
        }));
        sb.AppendLine(FmtPipelineRow("Incorrect / Invented Claims", p => $"{Evals(p).Sum(e => e.IncorrectCount)}"));
        sb.AppendLine(FmtPipelineRow("Impl-Detail / Filler Leaks", p => $"{Evals(p).Sum(e => e.ImplLeakCount)}"));
        sb.AppendLine(FmtPipelineRow("Avg Doc Tokens (approx)", p => $"{Runs(p).Average(r => r.ApproxDocTokens):F1}"));
        sb.AppendLine(FmtPipelineRow("Claims Covered / 100 Doc Tokens", p =>
        {
            var cov = Evals(p).Sum(e => e.CoveredCount);
            var tok = Runs(p).Sum(r => r.ApproxDocTokens);
            return $"{100.0 * cov / tok:F2}";
        }));
        sb.AppendLine(FmtPipelineRow("Black-Box Caught Defect (R pass, F fail)", p => $"{Tests(p).Count(t => t.Outcome == BlackBoxOutcome.CaughtDefect)}/{orderedIds.Length}"));
        sb.AppendLine(FmtPipelineRow("Black-Box Missed Defect (R pass, F pass)", p => $"{Tests(p).Count(t => t.Outcome == BlackBoxOutcome.MissedDefect)}/{orderedIds.Length}"));
        sb.AppendLine(FmtPipelineRow("Black-Box Failed on Reference (R fail)", p => $"{Tests(p).Count(t => t.Outcome == BlackBoxOutcome.FailedOnReference)}/{orderedIds.Length}"));
        sb.AppendLine(FmtPipelineRow("Black-Box Compile Errors", p => $"{Tests(p).Count(t => t.Outcome == BlackBoxOutcome.CompileError)}/{orderedIds.Length}"));
        sb.AppendLine(FmtPipelineRow("Total Prompt Tokens (all 15)", p => $"{Runs(p).Sum(r => r.Calls.Sum(c => c.PromptTokens)):N0}"));
        sb.AppendLine(FmtPipelineRow("Total Completion Tokens (all 15)", p => $"{Runs(p).Sum(r => r.Calls.Sum(c => c.CompletionTokens)):N0}"));
        sb.AppendLine(FmtPipelineRow("Avg Total Tokens / Member", p => $"{Runs(p).Average(r => r.Calls.Sum(c => c.PromptTokens + c.CompletionTokens)):F0}"));
        sb.AppendLine(FmtPipelineRow("Avg Serial Latency / Member (ms)", p => $"{Runs(p).Average(r => r.Calls.Sum(c => c.LatencyMs)):F0}"));
        sb.AppendLine(FmtPipelineRow("LLM Calls (all 15)", p => $"{Runs(p).Sum(r => r.Calls.Count)}"));
        sb.AppendLine();

        // 2. Judge & Regen Mechanics
        sb.AppendLine("## 2. Judge & Regen Mechanics (Pipeline C)");
        sb.AppendLine();
        var pass1PassedByCheap = orderedIds.Count(id =>
            pC[id].RegenHistory.First().Validation.IsValid &&
            pC[id].RegenHistory.First().JudgeVerdicts.All(v => v.Pass));
        var pass1PassedByOracle = orderedIds.Count(id => oracleEvals[$"{id}:A"].OracleRubricVerdicts.All(v => v.Pass));
        var regen1Count = orderedIds.Count(id => pC[id].RegenHistory.Count(s => s.RegenCall is not null) >= 1);
        var regen2Count = orderedIds.Count(id => pC[id].RegenHistory.Count(s => s.RegenCall is not null) >= 2);

        sb.AppendLine($"- **Pass-1 pass rate (Cheap Judge `{judgeModel}`):** {pass1PassedByCheap}/{orderedIds.Length} ({100.0 * pass1PassedByCheap / orderedIds.Length:F1}%)");
        sb.AppendLine($"- **Pass-1 pass rate (Frontier Oracle `{oracleModel}`):** {pass1PassedByOracle}/{orderedIds.Length} ({100.0 * pass1PassedByOracle / orderedIds.Length:F1}%)");
        sb.AppendLine($"- **Cases triggering Regen #1:** {regen1Count}/{orderedIds.Length}");
        sb.AppendLine($"- **Cases triggering Regen #2:** {regen2Count}/{orderedIds.Length}");
        sb.AppendLine();

        // Per-dimension failure breakdown + Cheap Batched vs Parallel vs Oracle agreement
        sb.AppendLine("### Per-Dimension Failure Breakdown & Judge Reliability (Pass-1 Drafts, N=15)");
        sb.AppendLine();
        sb.AppendLine("| Dimension | Oracle Fails | Batched Cheap Fails | Parallel Cheap Fails | Batched Agree vs Oracle | Batched TP/FP/FN | Parallel Agree vs Oracle | Parallel TP/FP/FN |");
        sb.AppendLine("|---|---:|---:|---:|---:|---|---:|---|");

        foreach (var dim in Prompts.RubricDimensions)
        {
            int oFail = 0, bFail = 0, pFail = 0;
            int bAgree = 0, bTP = 0, bFP = 0, bFN = 0;
            int pAgree = 0, pTP = 0, pFP = 0, pFN = 0;

            foreach (var id in orderedIds)
            {
                var cmp = parCmp[id];
                var ov = cmp.OracleVerdicts.FirstOrDefault(v => v.Dimension == dim)?.Pass ?? true;
                var bv = cmp.BatchedVerdicts.FirstOrDefault(v => v.Dimension == dim)?.Pass ?? true;
                var pv = cmp.ParallelVerdicts.FirstOrDefault(v => v.Dimension == dim)?.Pass ?? true;

                if (!ov) oFail++;
                if (!bv) bFail++;
                if (!pv) pFail++;

                if (bv == ov) bAgree++;
                if (!bv && !ov) bTP++;
                if (!bv && ov) bFP++;
                if (bv && !ov) bFN++;

                if (pv == ov) pAgree++;
                if (!pv && !ov) pTP++;
                if (!pv && ov) pFP++;
                if (pv && !ov) pFN++;
            }

            sb.AppendLine($"| `{dim}` | {oFail} | {bFail} | {pFail} | {bAgree}/{orderedIds.Length} ({100.0 * bAgree / orderedIds.Length:F0}%) | TP={bTP} FP={bFP} FN={bFN} | {pAgree}/{orderedIds.Length} ({100.0 * pAgree / orderedIds.Length:F0}%) | TP={pTP} FP={pFP} FN={pFN} |");
        }
        sb.AppendLine();

        // Batched vs Parallel judge cost & latency
        var batchPromptTok = orderedIds.Sum(id => parCmp[id].BatchedCall.PromptTokens);
        var batchCompTok = orderedIds.Sum(id => parCmp[id].BatchedCall.CompletionTokens);
        var batchAvgMs = orderedIds.Average(id => parCmp[id].BatchedCall.LatencyMs);
        var parPromptTok = orderedIds.Sum(id => parCmp[id].ParallelCalls.Sum(x => x.PromptTokens));
        var parCompTok = orderedIds.Sum(id => parCmp[id].ParallelCalls.Sum(x => x.CompletionTokens));
        var parAvgWallMs = orderedIds.Average(id => parCmp[id].ParallelWallMs);

        sb.AppendLine("### Batched vs. Parallel Per-Dimension Judge Overhead (15 Pass-1 Drafts)");
        sb.AppendLine();
        sb.AppendLine("| Mode | Prompt Tokens | Completion Tokens | Total Tokens | Avg Wall Latency (ms) | Calls/Member |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|");
        sb.AppendLine($"| Batched (1 call) | {batchPromptTok:N0} | {batchCompTok:N0} | {batchPromptTok + batchCompTok:N0} | {batchAvgMs:F0} | 1 |");
        sb.AppendLine($"| Parallel (5 calls) | {parPromptTok:N0} | {parCompTok:N0} | {parPromptTok + parCompTok:N0} | {parAvgWallMs:F0} | 5 |");
        sb.AppendLine();

        // 3. Per-case breakdown
        sb.AppendLine("## 3. Per-Case Breakdown");
        sb.AppendLine();
        sb.AppendLine("| Case | Cat | Claims (A / B / C / D) | Err (A/B/C/D) | Leak (A/B/C/D) | DocTok (A/B/C/D) | C Regens | BlackBox (A / B / C / D) |");
        sb.AppendLine("|---|---|---|---|---|---|---:|---|");
        foreach (var id in orderedIds)
        {
            var c = Corpus.All.First(x => x.Id == id);
            var ea = oracleEvals[$"{id}:A"]; var eb = oracleEvals[$"{id}:B"]; var ec = oracleEvals[$"{id}:C"]; var ed = oracleEvals[$"{id}:D"];
            var ba = bbTests[$"{id}:A"]; var bb = bbTests[$"{id}:B"]; var bc = bbTests[$"{id}:C"]; var bd = bbTests[$"{id}:D"];
            var regs = pC[id].RegenHistory.Count(s => s.RegenCall is not null);
            sb.AppendLine($"| `{id}` | {c.Category} | {ea.CoveredCount}/{ea.TotalClaims} / {eb.CoveredCount}/{eb.TotalClaims} / {ec.CoveredCount}/{ec.TotalClaims} / {ed.CoveredCount}/{ed.TotalClaims} | {ea.IncorrectCount}/{eb.IncorrectCount}/{ec.IncorrectCount}/{ed.IncorrectCount} | {ea.ImplLeakCount}/{eb.ImplLeakCount}/{ec.ImplLeakCount}/{ed.ImplLeakCount} | {pA[id].ApproxDocTokens}/{pB[id].ApproxDocTokens}/{pC[id].ApproxDocTokens}/{pD[id].ApproxDocTokens} | {regs} | {ba.Outcome} / {bb.Outcome} / {bc.Outcome} / {bd.Outcome} |");
        }
        sb.AppendLine();

        // 4. Detailed side-by-side generated comments & regen trajectories
        sb.AppendLine("## 4. Side-by-Side Generated Comments & Regen Details");
        sb.AppendLine();
        foreach (var id in orderedIds)
        {
            var c = Corpus.All.First(x => x.Id == id);
            sb.AppendLine($"### {id} (`{c.Kind}`)");
            sb.AppendLine($"- **Planted defect (F):** {c.PlantedDefectDescription}");
            foreach (var p in new[] { "A", "B", "C", "D" })
            {
                var run = p switch { "A" => pA[id], "B" => pB[id], "C" => pC[id], _ => pD[id] };
                var ev = oracleEvals[$"{id}:{p}"];
                var bb = bbTests[$"{id}:{p}"];
                sb.AppendLine($"\n**Pipeline {p}** (valid={run.Validation.IsValid}, docTokens={run.ApproxDocTokens}, claims={ev.CoveredCount}/{ev.TotalClaims}, err={ev.IncorrectCount}, leak={ev.ImplLeakCount}, blackBox={bb.Outcome}):");
                sb.AppendLine("```csharp");
                sb.AppendLine(run.FinalXml);
                sb.AppendLine("```");
                if (ev.ClaimEval.IncorrectOrInventedClaims.Length > 0)
                    sb.AppendLine($"- *Oracle Incorrect/Invented:* {string.Join(" | ", ev.ClaimEval.IncorrectOrInventedClaims)}");
                if (ev.ClaimEval.UnnecessaryOrImplDetailClaims.Length > 0)
                    sb.AppendLine($"- *Oracle Impl/Filler Leaks:* {string.Join(" | ", ev.ClaimEval.UnnecessaryOrImplDetailClaims)}");
                var missed = ev.ClaimEval.ClaimScores.Where(s => !s.Covered).Select(s => s.Claim).ToArray();
                if (missed.Length > 0)
                    sb.AppendLine($"- *Oracle Missed Claims:* {string.Join(" | ", missed)}");
                if (bb.Outcome != BlackBoxOutcome.CaughtDefect)
                    sb.AppendLine($"- *BlackBox Diagnostic:* {bb.Diagnostic}");
            }

            if (pC[id].RegenHistory.Any(h => h.RegenCall is not null))
            {
                sb.AppendLine("\n**Pipeline C Regen Trajectory:**");
                foreach (var step in pC[id].RegenHistory)
                {
                    var fails = step.JudgeVerdicts.Where(v => !v.Pass).Select(v => $"{v.Dimension}: {v.Critique}").ToArray();
                    sb.AppendLine($"- Attempt {step.Attempt} ({step.ApproxDocTokens} tok): {(fails.Length == 0 && step.Validation.IsValid ? "ALL PASS" : string.Join(" ; ", step.Validation.Errors.Concat(fails)))}");
                }
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string? GetArg(string[] args, string name)
    {
        var idx = Array.IndexOf(args, name);
        return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
    }
}
