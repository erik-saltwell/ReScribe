using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Build.Locator;
using Spike17.WorkspaceLoading;

var processStartTs = Stopwatch.GetTimestamp();

var jsonOpts = new JsonSerializerOptions
{
    WriteIndented = true,
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
};

if (args.Length > 0 && args[0] == "worker")
{
    return await RunWorkerCommandAsync(args, processStartTs, jsonOpts);
}

if (args.Length > 0 && args[0] == "probe-diags")
{
    MSBuildLocator.RegisterDefaults();
    var slnx = args[1];
    using var ws = Microsoft.CodeAnalysis.MSBuild.MSBuildWorkspace.Create();
    ws.RegisterWorkspaceFailedHandler(e => Console.WriteLine($"[HANDLER][{e.Diagnostic.Kind}] {e.Diagnostic.Message}"));
    var sol = await ws.OpenSolutionAsync(slnx);
    Console.WriteLine($"Loaded {sol.Projects.Count()} projects, ws.Diagnostics={ws.Diagnostics.Count}");
    foreach (var d in ws.Diagnostics)
        Console.WriteLine($"[DIAG][{d.Kind}] {d.Message}");
    return 0;
}

if (args.Length > 0 && args[0] == "probe-no-locator")
{
    var slnx = args[1];
    var sw = Stopwatch.StartNew();
    using var ws = Microsoft.CodeAnalysis.MSBuild.MSBuildWorkspace.Create();
    var sol = await ws.OpenSolutionAsync(slnx);
    sw.Stop();
    Console.WriteLine($"NO-LOCATOR OPEN OK ({sw.ElapsedMilliseconds} ms): projects={sol.Projects.Count()}, ws.Diagnostics={ws.Diagnostics.Count}");
    foreach (var p in sol.Projects)
    {
        var comp = await p.GetCompilationAsync();
        var errs = comp?.GetDiagnostics().Count(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error) ?? -1;
        Console.WriteLine($"  {p.Name}: refs={p.MetadataReferences.Count}, compileErrors={errs}");
    }
    return 0;
}

var spikeDir = ResolveSpikeDir();
var repoRoot = Path.GetFullPath(Path.Combine(spikeDir, "..", ".."));
var fixturesRoot = Path.Combine(spikeDir, "fixtures");
var resultsDir = Path.Combine(spikeDir, "results");
Directory.CreateDirectory(resultsDir);

var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "all";

if (mode == "edge-cases")
{
    MSBuildLocator.RegisterDefaults();
    var edgeRoot = EdgeCaseFixtures.GenerateAll(fixturesRoot);
    var edgeResults = await EdgeCaseRunner.RunAllAsync(edgeRoot, repoRoot);
    PrintEdgeCaseTable(edgeResults);
    File.WriteAllText(Path.Combine(resultsDir, "edge-cases.json"), JsonSerializer.Serialize(edgeResults, jsonOpts));
    return edgeResults.All(r => r.Passed) ? 0 : 1;
}

if (mode == "benchmark")
{
    var benchRoot = BenchmarkSolutionGenerator.Generate(fixturesRoot, forceRegenerate: args.Contains("--regen"));
    var (summaries, equiv) = await RunAllBenchmarksAsync(benchRoot, jsonOpts);
    PrintBenchmarkTables(summaries, equiv);
    File.WriteAllText(Path.Combine(resultsDir, "benchmark.json"), JsonSerializer.Serialize(new { summaries, equiv }, jsonOpts));
    return equiv.All(e => e.IsFullyEquivalent) ? 0 : 1;
}

if (mode == "all")
{
    Console.WriteLine("=== Spike 17: .NET 11 MSBuildWorkspace .slnx Validation & Latency Benchmark ===");
    Console.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription} | OS: {RuntimeInformation.OSDescription}");
    Console.WriteLine();

    // Part 1: Edge cases in-process (after MSBuildLocator.RegisterDefaults)
    Console.WriteLine("[Part 1] Generating E1-E6 torture-test fixtures...");
    var edgeRoot = EdgeCaseFixtures.GenerateAll(fixturesRoot);
    if (!MSBuildLocator.IsRegistered)
        MSBuildLocator.RegisterDefaults();

    Console.WriteLine("[Part 1] Running E1-E6 verification matrix...");
    var edgeResults = await EdgeCaseRunner.RunAllAsync(edgeRoot, repoRoot);
    PrintEdgeCaseTable(edgeResults);

    // Part 2: Benchmark via fresh child processes
    Console.WriteLine();
    Console.WriteLine("[Part 2] Generating / verifying 20-project synthetic .NET 11 solution (~240 .cs files)...");
    var benchRoot = BenchmarkSolutionGenerator.Generate(fixturesRoot, forceRegenerate: args.Contains("--regen"));
    var (summaries, equiv) = await RunAllBenchmarksAsync(benchRoot, jsonOpts);
    PrintBenchmarkTables(summaries, equiv);

    var report = new FullSpikeReport(
        TimestampUtc: DateTimeOffset.UtcNow,
        DotNetVersion: RuntimeInformation.FrameworkDescription,
        OsDescription: RuntimeInformation.OSDescription,
        EdgeCases: edgeResults,
        BenchmarkSummaries: summaries,
        EquivalenceReports: equiv);

    var reportPath = Path.Combine(resultsDir, "spike17-results.json");
    File.WriteAllText(reportPath, JsonSerializer.Serialize(report, jsonOpts));
    Console.WriteLine($"\nSaved full JSON results to: {reportPath}");
    return 0;
}

Console.Error.WriteLine($"Unknown mode '{mode}'. Use: all | edge-cases | benchmark | worker");
return 2;

static async Task<int> RunWorkerCommandAsync(string[] args, long processStartTs, JsonSerializerOptions jsonOpts)
{
    string strategy = "";
    string workload = "";
    string runKind = "warm";
    int runIndex = 0;
    string benchRoot = "";
    string[] files = [];
    string? outFile = null;

    for (int i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--strategy": strategy = args[++i]; break;
            case "--workload": workload = args[++i]; break;
            case "--kind": runKind = args[++i]; break;
            case "--index": runIndex = int.Parse(args[++i]); break;
            case "--root": benchRoot = args[++i]; break;
            case "--files": files = args[++i].Split(';', StringSplitOptions.RemoveEmptyEntries); break;
            case "--out": outFile = args[++i]; break;
        }
    }

    var result = await BenchmarkWorker.ExecuteAsync(strategy, workload, runKind, runIndex, benchRoot, files, processStartTs);
    var json = JsonSerializer.Serialize(result, jsonOpts);
    if (!string.IsNullOrEmpty(outFile))
        File.WriteAllText(outFile, json);
    else
        Console.WriteLine(json);
    return 0;
}

static async Task<(List<WorkloadSummary> Summaries, List<SemanticEquivalenceReport> Equivalence)> RunAllBenchmarksAsync(
    string benchRoot,
    JsonSerializerOptions jsonOpts)
{
    var workloads = new (string Name, string[] Files)[]
    {
        (
            "1-file-midstack (OrderHandler.cs)",
            ["src/Bench.App.OrderService/OrderHandler.cs"]
        ),
        (
            "5-files-2proj (OrderService + ReportingService)",
            [
                "src/Bench.App.OrderService/OrderHandler.cs",
                "src/Bench.App.OrderService/OrderPricingService.cs",
                "src/Bench.App.OrderService/OrderValidator.cs",
                "src/Bench.App.ReportingService/ReportGenerator.cs",
                "src/Bench.App.ReportingService/ReportFormatter.cs"
            ]
        ),
        (
            "1-file-leaf (Domain.Orders/Order.cs)",
            ["src/Bench.Domain.Orders/Order.cs"]
        )
    };

    const int warmRunCount = 5;
    var summaries = new List<WorkloadSummary>();
    var equivReports = new List<SemanticEquivalenceReport>();

    foreach (var (workloadName, files) in workloads)
    {
        Console.WriteLine($"\n--- Workload: {workloadName} ({files.Length} file(s)) ---");
        var strategyResults = new Dictionary<string, (BenchmarkRunResult Cold, List<BenchmarkRunResult> Warm)>();

        var strategies = files.Length > 1 ? new[] { "A", "B", "B+" } : new[] { "A", "B" };
        foreach (var strategy in strategies)
        {
            // Cold run: shut down dotnet build servers first!
            Console.Write($"  Strategy {strategy} [cold] (after build-server shutdown)... ");
            ShutdownBuildServers();
            var cold = await InvokeWorkerChildAsync(strategy, workloadName, "cold", 0, benchRoot, files, jsonOpts);
            Console.WriteLine($"{cold.Timing.TotalPipelineMs:F0} ms (open={cold.Timing.WorkspaceOpenMs:F0}, compile={cold.Timing.CompilationMs:F0}, pkts={cold.Timing.PacketBuildMs:F0}, projs={cold.LoadedProjectCount}, RSS={cold.Memory.MainPeakRssMb:F0}/{cold.Memory.CombinedPeakRssMb:F0} MB)");

            var warms = new List<BenchmarkRunResult>();
            for (int r = 1; r <= warmRunCount; r++)
            {
                Console.Write($"  Strategy {strategy} [warm #{r}]... ");
                var warm = await InvokeWorkerChildAsync(strategy, workloadName, "warm", r, benchRoot, files, jsonOpts);
                warms.Add(warm);
                Console.WriteLine($"{warm.Timing.TotalPipelineMs:F0} ms (open={warm.Timing.WorkspaceOpenMs:F0}, compile={warm.Timing.CompilationMs:F0}, pkts={warm.Timing.PacketBuildMs:F0}, projs={warm.LoadedProjectCount}, RSS={warm.Memory.MainPeakRssMb:F0}/{warm.Memory.CombinedPeakRssMb:F0} MB)");
            }

            strategyResults[strategy] = (cold, warms);

            summaries.Add(new WorkloadSummary(
                WorkloadName: workloadName,
                Strategy: strategy,
                LoadedProjectCount: cold.LoadedProjectCount,
                CompiledProjectCount: cold.CompiledProjectCount,
                TargetMemberCount: cold.TargetMemberCount,
                ColdRun: cold,
                WarmRuns: warms,
                WarmMedianTotalMs: Median(warms.Select(w => w.Timing.TotalPipelineMs)),
                WarmP95TotalMs: Percentile(warms.Select(w => w.Timing.TotalPipelineMs), 0.95),
                WarmMedianOpenMs: Median(warms.Select(w => w.Timing.WorkspaceOpenMs)),
                WarmMedianCompileMs: Median(warms.Select(w => w.Timing.CompilationMs)),
                WarmMedianPacketMs: Median(warms.Select(w => w.Timing.PacketBuildMs)),
                WarmMedianDiscoveryMs: Median(warms.Select(w => w.Timing.DiscoveryAndPreCheckMs)),
                WarmMedianLocatorMs: Median(warms.Select(w => w.Timing.LocatorRegisterMs)),
                WarmMedianMainRssMb: Median(warms.Select(w => w.Memory.MainPeakRssMb)),
                WarmMedianCombinedRssMb: Median(warms.Select(w => w.Memory.CombinedPeakRssMb))));
        }

        // Semantic equivalence check: Strategy A warm #1 vs Strategy B (and B+) warm #1
        var packetsA = strategyResults["A"].Warm[0].Packets;
        var packetsB = strategyResults["B"].Warm[0].Packets;
        var equiv = ComparePackets($"{workloadName} [A vs B]", packetsA, packetsB);
        equivReports.Add(equiv);
        Console.WriteLine($"  Semantic equivalence A vs B: {(equiv.IsFullyEquivalent ? "PASS (100% byte-identical)" : "DIFF")} ({equiv.ExactByteMatches}/{equiv.StrategyAMemberCount} members)");

        if (strategyResults.TryGetValue("B+", out var bPlus))
        {
            var equivPlus = ComparePackets($"{workloadName} [A vs B+]", packetsA, bPlus.Warm[0].Packets);
            equivReports.Add(equivPlus);
            Console.WriteLine($"  Semantic equivalence A vs B+: {(equivPlus.IsFullyEquivalent ? "PASS (100% byte-identical)" : "DIFF")} ({equivPlus.ExactByteMatches}/{equivPlus.StrategyAMemberCount} members)");
        }
    }

    return (summaries, equivReports);
}

static async Task<BenchmarkRunResult> InvokeWorkerChildAsync(
    string strategy,
    string workloadName,
    string runKind,
    int runIndex,
    string benchRoot,
    string[] files,
    JsonSerializerOptions jsonOpts)
{
    var dllPath = typeof(BenchmarkWorker).Assembly.Location;
    var tmpOut = Path.Combine(Path.GetTempPath(), $"spike17-{Guid.NewGuid():N}.json");
    try
    {
        var filesArg = string.Join(";", files);
        var psi = new ProcessStartInfo("dotnet",
            $"\"{dllPath}\" worker --strategy {strategy} --workload \"{workloadName}\" --kind {runKind} --index {runIndex} --root \"{benchRoot}\" --files \"{filesArg}\" --out \"{tmpOut}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start worker process");
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderrTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (p.ExitCode != 0)
            throw new InvalidOperationException($"Worker failed (exit {p.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");

        var json = await File.ReadAllTextAsync(tmpOut);
        return JsonSerializer.Deserialize<BenchmarkRunResult>(json, jsonOpts)
               ?? throw new InvalidOperationException("Worker output JSON was null");
    }
    finally
    {
        if (File.Exists(tmpOut)) File.Delete(tmpOut);
    }
}

static void ShutdownBuildServers()
{
    var psi = new ProcessStartInfo("dotnet", "build-server shutdown")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    };
    using var p = Process.Start(psi);
    p?.WaitForExit();
}

static SemanticEquivalenceReport ComparePackets(
    string workloadName,
    List<MemberPacketSummary> a,
    List<MemberPacketSummary> b)
{
    var mapA = a.ToDictionary(x => $"{x.FilePath}::{x.DocId}", StringComparer.Ordinal);
    var mapB = b.ToDictionary(x => $"{x.FilePath}::{x.DocId}", StringComparer.Ordinal);
    var diffs = new List<string>();
    int exact = 0;

    foreach (var kv in mapA)
    {
        if (!mapB.TryGetValue(kv.Key, out var bItem))
            diffs.Add($"Missing in B: {kv.Key}");
        else if (kv.Value.Sha256Hex != bItem.Sha256Hex)
            diffs.Add($"Hash mismatch for {kv.Key}: A={kv.Value.Sha256Hex[..12]}({kv.Value.CharLength}c) vs B={bItem.Sha256Hex[..12]}({bItem.CharLength}c)");
        else
            exact++;
    }

    foreach (var kv in mapB)
    {
        if (!mapA.ContainsKey(kv.Key))
            diffs.Add($"Extra in B: {kv.Key}");
    }

    return new SemanticEquivalenceReport(
        workloadName,
        a.Count,
        b.Count,
        exact,
        diffs.Count == 0 && a.Count == b.Count,
        diffs);
}

static void PrintEdgeCaseTable(List<EdgeCaseResult> results)
{
    Console.WriteLine("\n================ PART 1: EDGE-CASE MATRIX (E1-E6) ================");
    foreach (var r in results)
    {
        Console.WriteLine($"[{r.Id}] {(r.Passed ? "PASS" : "FAIL")} ({r.ElapsedMs:F0} ms) - {r.Name}");
        Console.WriteLine($"     {r.Summary}");
        foreach (var d in r.Details)
            Console.WriteLine($"     - {d}");
        if (r.WorkspaceDiagnostics.Count > 0)
            Console.WriteLine($"     - WorkspaceFailed diagnostics ({r.WorkspaceDiagnostics.Count}): {string.Join(" | ", r.WorkspaceDiagnostics.Take(2))}");
    }
}

static void PrintBenchmarkTables(List<WorkloadSummary> summaries, List<SemanticEquivalenceReport> equivs)
{
    Console.WriteLine("\n================ PART 2: LATENCY & MEMORY BENCHMARK ================");
    Console.WriteLine($"{"Workload",-48} {"Str",3} {"Proj",4} {"Cold(ms)",9} {"Med(ms)",8} {"P95(ms)",8} {"Open",6} {"Comp",6} {"Pkt",5} {"RSS(Self/Tot)",14}");
    Console.WriteLine(new string('-', 120));
    foreach (var s in summaries)
    {
        Console.WriteLine(
            $"{s.WorkloadName,-48} {s.Strategy,3} {s.LoadedProjectCount,4} {s.ColdRun.Timing.TotalPipelineMs,9:F0} {s.WarmMedianTotalMs,8:F0} {s.WarmP95TotalMs,8:F0} {s.WarmMedianOpenMs,6:F0} {s.WarmMedianCompileMs,6:F0} {s.WarmMedianPacketMs,5:F0} {$"{s.WarmMedianMainRssMb:F0}/{s.WarmMedianCombinedRssMb:F0} MB",14}");
    }

    Console.WriteLine("\n================ SEMANTIC EQUIVALENCE (A vs B) ================");
    foreach (var e in equivs)
    {
        Console.WriteLine($"- {e.WorkloadName}: {(e.IsFullyEquivalent ? "PASS" : "FAIL")} ({e.ExactByteMatches}/{e.StrategyAMemberCount} exact SHA-256 matches)");
        foreach (var d in e.Differences)
            Console.WriteLine($"    DIFF: {d}");
    }
}

static double Median(IEnumerable<double> values)
{
    var sorted = values.OrderBy(v => v).ToArray();
    if (sorted.Length == 0) return 0;
    int mid = sorted.Length / 2;
    return Math.Round(sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0, 1);
}

static double Percentile(IEnumerable<double> values, double p)
{
    var sorted = values.OrderBy(v => v).ToArray();
    if (sorted.Length == 0) return 0;
    var idx = (int)Math.Ceiling(p * sorted.Length) - 1;
    idx = Math.Clamp(idx, 0, sorted.Length - 1);
    return Math.Round(sorted[idx], 1);
}

static string ResolveSpikeDir()
{
    var dir = Directory.GetCurrentDirectory();
    if (File.Exists(Path.Combine(dir, "Spike17.WorkspaceLoading.csproj")))
        return dir;
    var candidate = Path.Combine(dir, "spikes", "Spike17.WorkspaceLoading");
    if (File.Exists(Path.Combine(candidate, "Spike17.WorkspaceLoading.csproj")))
        return candidate;
    // Fallback from assembly location
    var asmDir = Path.GetDirectoryName(typeof(BenchmarkWorker).Assembly.Location)!;
    var walk = new DirectoryInfo(asmDir);
    while (walk is not null)
    {
        if (File.Exists(Path.Combine(walk.FullName, "Spike17.WorkspaceLoading.csproj")))
            return walk.FullName;
        walk = walk.Parent;
    }
    throw new DirectoryNotFoundException("Could not locate Spike17.WorkspaceLoading directory.");
}
