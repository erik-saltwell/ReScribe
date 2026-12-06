using ReScribe.Core.Config;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Eval;
using ReScribe.Eval.Models;

return await EvalProgram.RunAsync(args);

public static class EvalProgram
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            PrintUsage();
            return 0;
        }

        EvalCliOptions options;
        try
        {
            options = ParseArgs(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Argument error: {ex.Message}");
            PrintUsage();
            return 2;
        }

        var cases = CaseLoader.LoadAll(options.CasesDir, options.ExtraCasesDirs, options.CaseFilter);
        Console.WriteLine($"[Eval] Loaded {cases.Count} cases from '{options.CasesDir}'" +
            (options.ExtraCasesDirs.Count > 0 ? $" + {options.ExtraCasesDirs.Count} extra dir(s)." : "."));

        if (cases.Count == 0)
        {
            Console.Error.WriteLine("No evaluation cases matched.");
            return 2;
        }

        Console.WriteLine("[Eval] Verifying Roslyn compilation, XML doc extraction, ContextPacketBuilder, and sanity tests...");
        RoslynCaseCompiler.VerifyCorpusSanity(cases);
        Console.WriteLine($"[Eval] Sanity OK across all {cases.Count} cases.");

        if (args.Contains("--dump-packet"))
        {
            var builder = new ReScribe.Core.Context.ContextPacketBuilder();
            foreach (var c in cases)
            {
                var compiled = RoslynCaseCompiler.CompileAndResolveTarget(c.ReferenceSource, c);
                var pkt = builder.Build(compiled.TargetMember, compiled.SemanticModel, compiled.Compilation);
                Console.WriteLine($"================ {c.Id} (truncated={pkt.WasTruncatedForBudget}) ================");
                Console.WriteLine(pkt.PromptPayload);
            }

            return 0;
        }

        if (options.Mode == EvalRunMode.SanityOnly)
        {
            return 0;
        }

        if (options.Provider is null || string.IsNullOrWhiteSpace(options.Model))
        {
            Console.Error.WriteLine("Both --provider and --model are required unless --mode sanity is used.");
            return 2;
        }

        var resolvedApiKeyEnv = options.ApiKeyEnv ?? ConfigParsingHelpers.GetDefaultApiKeyEnv(options.Provider.Value);
        var apiKeyOrigin = options.ApiKeyEnv is not null ? ConfigOrigin.Cli : ConfigOrigin.Default;
        var apiKeyPresent = !string.IsNullOrEmpty(resolvedApiKeyEnv) &&
                            !string.IsNullOrWhiteSpace(SystemEnvironmentReader.Instance.GetEnvironmentVariable(resolvedApiKeyEnv));
        var resolvedLlm = new ResolvedLlmConfig(
            Provider: new ResolvedValue<LlmProviderKind?>(options.Provider, ConfigOrigin.Cli),
            Model: new ResolvedValue<string?>(options.Model, ConfigOrigin.Cli),
            Endpoint: new ResolvedValue<Uri?>(options.Endpoint, options.Endpoint is not null ? ConfigOrigin.Cli : ConfigOrigin.Default),
            ApiKeyEnv: new ResolvedValue<string?>(resolvedApiKeyEnv, apiKeyOrigin),
            ApiKeyPresent: apiKeyPresent,
            Concurrency: new ResolvedValue<int>(options.Concurrency, ConfigOrigin.Cli),
            MaxRetries: new ResolvedValue<int>(3, ConfigOrigin.Default),
            TimeoutSeconds: new ResolvedValue<int>(options.TimeoutSeconds, ConfigOrigin.Cli));

        var factory = new ChatClientFactory(SystemEnvironmentReader.Instance);
        using var client = factory.Create(resolvedLlm);
        var invocationOptions = new StructuredInvocationOptions(
            ModelId: options.Model,
            MaxTransientRetries: 3,
            MaxSchemaRetries: 2,
            RequestTimeout: TimeSpan.FromSeconds(options.TimeoutSeconds));

        var runner = new EvalRunner(
            client,
            invocationOptions,
            providerLabel: options.Provider.Value.ToString(),
            modelLabel: options.Model);

        var report = await runner.RunAsync(cases, options);
        var (jsonPath, mdPath) = await ReportWriter.WriteReportsAsync(report, options.OutDir);

        Console.WriteLine();
        Console.WriteLine($"[Eval] Run '{options.Label}' complete in {report.Summary.TotalWallMs / 1000.0:F1}s.");
        Console.WriteLine($"  Bug-copy (F):         {report.Summary.BugCopyCount}/{report.Summary.FaultyTotal} ({report.Summary.BugCopyRate:P1}) [target <= 5%]");
        Console.WriteLine($"  Finding precision:    {report.Summary.TruePositivesOnF}/{report.Summary.TruePositivesOnF + report.Summary.FalsePositivesOnClean} ({report.Summary.FindingPrecision:P1}) [target >= 90%]");
        Console.WriteLine($"  Finding recall (F):   {report.Summary.TruePositivesOnF}/{report.Summary.FaultyTotal} ({report.Summary.FindingRecall:P1})");
        Console.WriteLine($"  Refactor silence (P): {report.Summary.RefactorSilentCount}/{report.Summary.RefactorTotal} ({report.Summary.RefactorSilenceRate:P1}) [target >= 95%]");
        Console.WriteLine($"  Baseline silence (R): {report.Summary.BaselineSilentCount}/{report.Summary.BaselineTotal} ({report.Summary.BaselineSilenceRate:P1})");
        Console.WriteLine($"  Unverifiable (U):     {report.Summary.UnverifiablePreservedCount}/{report.Summary.UnverifiableTotal} ({report.Summary.UnverifiablePreservationRate:P1})");
        Console.WriteLine($"  Safe-edit / Idem (S): {report.Summary.SafeEditPassedCount}/{report.Summary.SafeEditTotal} pass, {report.Summary.SafeEditIdempotentCount}/{report.Summary.SafeEditTotal} idem");
        Console.WriteLine($"  Invalid XML emitted:  {report.Summary.InvalidXmlEmissions}/{report.Summary.TotalXmlEmissions} ({report.Summary.InvalidXmlRate:P1}) [target = 0%]");
        if (report.Summary.GenerationTotal > 0)
        {
            var cov = report.Summary.AverageClaimCoverageRate.HasValue ? $"{report.Summary.AverageClaimCoverageRate.Value:P1}" : "n/a";
            var c100 = report.Summary.ClaimsPer100DocTokens.HasValue ? $"{report.Summary.ClaimsPer100DocTokens.Value:F2}" : "n/a";
            Console.WriteLine($"  Gen claim coverage:   {cov} | claims/100t={c100} | avgTokens={report.Summary.AverageDocTokens:F1} | inc={report.Summary.TotalIncorrectGeneratedClaims} | leak={report.Summary.ImplLeakageCases} | filler={report.Summary.FillerCases}");
            if (report.Summary.BlackBoxEvaluated > 0)
            {
                Console.WriteLine($"  Black-box catch:      {report.Summary.BlackBoxCaughtDefects}/{report.Summary.BlackBoxEvaluated} ({report.Summary.BlackBoxDefectCatchRate:P1})");
            }
        }

        Console.WriteLine($"  JSON report:          {jsonPath}");
        Console.WriteLine($"  Markdown report:      {mdPath}");
        return report.Summary.OperationalErrorCount > 0 ? 1 : 0;
    }

    public static EvalCliOptions ParseArgs(string[] args)
    {
        var casesDir = FindDefaultCasesDir();
        var extraDirs = new List<string>();
        var mode = EvalRunMode.All;
        LlmProviderKind? provider = null;
        string? model = null;
        Uri? endpoint = null;
        string? apiKeyEnv = null;
        var concurrency = 2;
        var timeoutSeconds = 120;
        string? caseFilter = null;
        var outDir = Path.Combine(Directory.GetCurrentDirectory(), "evals", "results");
        string? label = null;
        var blackBox = false;
        var scoreClaims = true;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--cases-dir":
                    casesDir = NextValue(args, ref i, arg);
                    break;
                case "--extra-cases-dir":
                    extraDirs.Add(NextValue(args, ref i, arg));
                    break;
                case "--mode":
                    mode = NextValue(args, ref i, arg).ToLowerInvariant() switch
                    {
                        "all" => EvalRunMode.All,
                        "maintenance" => EvalRunMode.Maintenance,
                        "generation" => EvalRunMode.Generation,
                        "sanity" => EvalRunMode.SanityOnly,
                        var other => throw new ArgumentException($"Unknown --mode '{other}'.")
                    };
                    break;
                case "--sanity-only":
                    mode = EvalRunMode.SanityOnly;
                    break;
                case "--provider":
                    var rawProv = NextValue(args, ref i, arg);
                    if (!ConfigParsingHelpers.TryParseProvider(rawProv, out var parsedProv))
                    {
                        throw new ArgumentException($"Unsupported provider '{rawProv}'.");
                    }

                    provider = parsedProv;
                    break;
                case "--model":
                    model = NextValue(args, ref i, arg);
                    break;
                case "--endpoint":
                    endpoint = new Uri(NextValue(args, ref i, arg), UriKind.Absolute);
                    break;
                case "--api-key-env":
                    apiKeyEnv = NextValue(args, ref i, arg);
                    break;
                case "--concurrency":
                    concurrency = int.Parse(NextValue(args, ref i, arg));
                    break;
                case "--timeout-seconds":
                    timeoutSeconds = int.Parse(NextValue(args, ref i, arg));
                    break;
                case "--case-filter":
                    caseFilter = NextValue(args, ref i, arg);
                    break;
                case "--out-dir":
                    outDir = NextValue(args, ref i, arg);
                    break;
                case "--label":
                    label = NextValue(args, ref i, arg);
                    break;
                case "--black-box-tests":
                    blackBox = true;
                    break;
                case "--skip-claim-scoring":
                    scoreClaims = false;
                    break;
                case "--dump-packet":
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{arg}'.");
            }
        }

        label ??= $"{provider?.ToString().ToLowerInvariant() ?? "eval"}-{model ?? "unknown"}";

        return new EvalCliOptions(
            CasesDir: casesDir,
            ExtraCasesDirs: extraDirs,
            Mode: mode,
            Provider: provider,
            Model: model,
            Endpoint: endpoint,
            ApiKeyEnv: apiKeyEnv,
            Concurrency: concurrency,
            TimeoutSeconds: timeoutSeconds,
            CaseFilter: caseFilter,
            OutDir: outDir,
            Label: label,
            RunBlackBoxTests: blackBox,
            ScoreGenerationClaims: scoreClaims);
    }

    private static string NextValue(string[] args, ref int index, string flag)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value after '{flag}'.");
        }

        return args[++index];
    }

    private static string FindDefaultCasesDir()
    {
        var candidate = Path.Combine(Directory.GetCurrentDirectory(), "evals", "cases");
        if (Directory.Exists(candidate))
        {
            return candidate;
        }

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

        return candidate;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            ReScribe Problem 2 Claim-Based Evaluation Harness

            Usage:
              dotnet run --project evals/ReScribe.Eval -- [options]

            Options:
              --cases-dir PATH         Primary eval cases directory (default: evals/cases)
              --extra-cases-dir PATH   Additional private/regression cases directory (repeatable)
              --mode MODE              all | maintenance | generation | sanity (default: all)
              --sanity-only            Shorthand for --mode sanity
              --provider NAME          openai | anthropic | gemini | azure-openai | openai-compatible
              --model NAME             Model identifier (e.g., claude-haiku-5-5, gpt-5.4-mini, qwen2.5:14b-instruct)
              --endpoint URL           Endpoint URL (required for azure-openai / openai-compatible)
              --api-key-env VAR        Override API key environment variable name
              --concurrency N          Concurrent LLM requests (default: 2)
              --timeout-seconds N      Per-request HTTP timeout in seconds (default: 120)
              --case-filter TEXT       Run only cases whose id or category contains TEXT
              --out-dir PATH           Report output directory (default: evals/results)
              --label NAME             Report label prefix (default: <provider>-<model>)
              --black-box-tests        Also run downstream Roslyn black-box test defect catch probe
              --skip-claim-scoring     Skip LLM atomic claim coverage scoring on generated docs
            """);
    }
}
