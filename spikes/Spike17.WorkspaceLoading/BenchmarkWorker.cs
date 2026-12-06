using System.Diagnostics;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace Spike17.WorkspaceLoading;

/// <summary>
/// Executes a single isolated Strategy A or Strategy B run inside a fresh process
/// so startup, MSBuildLocator, BuildHost, compilation, packet building, and Peak RSS are realistic.
/// </summary>
public static class BenchmarkWorker
{
    public static async Task<BenchmarkRunResult> ExecuteAsync(
        string strategy,
        string workloadName,
        string runKind,
        int runIndex,
        string benchRoot,
        string[] targetFiles,
        long processStartTimestamp)
    {
        using var memSampler = new ProcessMemorySampler();
        var swTotal = Stopwatch.StartNew();

        // Stage 1: MSBuildLocator.RegisterDefaults()
        var swLocator = Stopwatch.StartNew();
        if (!MSBuildLocator.IsRegistered)
            MSBuildLocator.RegisterDefaults();
        swLocator.Stop();

        var fullTargetFiles = targetFiles
            .Select(f => Path.IsPathRooted(f) ? Path.GetFullPath(f) : Path.GetFullPath(Path.Combine(benchRoot, f)))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        int wsErrors = 0;
        int wsWarnings = 0;

        // Stage 2: Discovery & Pre-Check
        var swDiscovery = Stopwatch.StartNew();
        string? slnxPath = null;
        List<string> owningProjectsToOpen = [];

        if (strategy == "A")
        {
            slnxPath = WorkspaceDiscovery.FindNearestSolution(fullTargetFiles[0])
                       ?? throw new InvalidOperationException("No solution found for Strategy A");
        }
        else if (strategy is "B" or "B+")
        {
            var ownership = WorkspaceDiscovery.ResolveOwningProjectsLight(fullTargetFiles);
            if (ownership.AmbiguousFiles.Count > 0)
                throw new InvalidOperationException($"E4 linked-file ambiguity detected: {string.Join(", ", ownership.AmbiguousFiles)}");

            owningProjectsToOpen = ownership.FileToOwningProjects.Values
                .SelectMany(v => v)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

            var restore = WorkspaceDiscovery.CheckRestoredTransitive(owningProjectsToOpen);
            if (!restore.IsRestored)
                throw new InvalidOperationException($"Missing restore assets: {string.Join(", ", restore.MissingAssetFiles)}");
        }
        else
        {
            throw new ArgumentException($"Unknown strategy '{strategy}'");
        }
        swDiscovery.Stop();

        // Stage 3: Workspace Open
        var swOpen = Stopwatch.StartNew();
        using var workspace = MSBuildWorkspace.Create();
        workspace.RegisterWorkspaceFailedHandler(args =>
        {
            if (args.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                Interlocked.Increment(ref wsErrors);
            else
                Interlocked.Increment(ref wsWarnings);
        });

        Solution solution;
        string? tempSubsetSlnx = null;
        try
        {
            if (strategy == "A")
            {
                solution = await workspace.OpenSolutionAsync(slnxPath!);
            }
            else if (strategy == "B+" && owningProjectsToOpen.Count > 1)
            {
                // Single BuildHost startup: synthesize a tiny temporary .slnx containing only the owning projects
                // (plus their transitive <ProjectReference>s discovered from .csproj XML so OpenSolutionAsync loads the exact closure).
                var closure = CollectTransitiveProjectClosure(owningProjectsToOpen);
                tempSubsetSlnx = Path.Combine(Path.GetTempPath(), $"rescribe-subset-{Guid.NewGuid():N}.slnx");
                var lines = new List<string> { "<Solution>" };
                foreach (var p in closure)
                    lines.Add($"  <Project Path=\"{p}\" />");
                lines.Add("</Solution>");
                File.WriteAllLines(tempSubsetSlnx, lines);
                solution = await workspace.OpenSolutionAsync(tempSubsetSlnx);
            }
            else
            {
                foreach (var csproj in owningProjectsToOpen)
                    await workspace.OpenProjectAsync(csproj);
                solution = workspace.CurrentSolution;
            }
        }
        finally
        {
            if (tempSubsetSlnx is not null && File.Exists(tempSubsetSlnx))
                File.Delete(tempSubsetSlnx);
        }
        swOpen.Stop();
        memSampler.SampleOnce();

        int loadedProjectCount = solution.Projects.Count();

        // Map each target file to its owning Document(s), applying highest-TFM deduplication per csproj
        var targetDocs = new List<(Document Doc, Project Project)>();
        foreach (var file in fullTargetFiles)
        {
            var docIds = solution.GetDocumentIdsWithFilePath(file);
            var byCsproj = docIds
                .Select(id => (Doc: solution.GetDocument(id)!, Proj: solution.GetProject(id.ProjectId)!))
                .GroupBy(x => x.Proj.FilePath ?? x.Proj.Name, StringComparer.Ordinal)
                .ToList();

            if (byCsproj.Count == 0)
                throw new InvalidOperationException($"Target file not found in workspace: {file}");
            if (byCsproj.Count > 1)
                throw new InvalidOperationException($"Ambiguous multi-project ownership for {file}");

            var chosenProj = WorkspaceDiscovery.SelectHighestTfmProject(byCsproj[0].Select(x => x.Proj));
            var chosenDoc = byCsproj[0].First(x => x.Proj.Id == chosenProj.Id).Doc;
            targetDocs.Add((chosenDoc, chosenProj));
        }

        // Stage 4: Project.GetCompilationAsync() for owning project(s)
        var swCompile = Stopwatch.StartNew();
        var compilations = new Dictionary<ProjectId, Compilation>();
        foreach (var proj in targetDocs.Select(x => x.Project).DistinctBy(p => p.Id))
        {
            var comp = await proj.GetCompilationAsync()
                       ?? throw new InvalidOperationException($"Compilation returned null for {proj.Name}");
            compilations[proj.Id] = comp;
        }
        swCompile.Stop();
        memSampler.SampleOnce();

        // Stage 5: Problem 3 deterministic analysis packet construction
        var swPackets = Stopwatch.StartNew();
        var allPackets = new List<MemberPacket>();
        foreach (var (doc, proj) in targetDocs)
        {
            var packets = await Problem3PacketBuilder.BuildPacketsForDocumentAsync(doc, compilations[proj.Id]);
            allPackets.AddRange(packets);
        }
        swPackets.Stop();
        swTotal.Stop();

        var memStats = memSampler.StopAndCollect();
        var processWallMs = Stopwatch.GetElapsedTime(processStartTimestamp).TotalMilliseconds;

        var timing = new TimingBreakdown(
            LocatorRegisterMs: Math.Round(swLocator.Elapsed.TotalMilliseconds, 1),
            DiscoveryAndPreCheckMs: Math.Round(swDiscovery.Elapsed.TotalMilliseconds, 1),
            WorkspaceOpenMs: Math.Round(swOpen.Elapsed.TotalMilliseconds, 1),
            CompilationMs: Math.Round(swCompile.Elapsed.TotalMilliseconds, 1),
            PacketBuildMs: Math.Round(swPackets.Elapsed.TotalMilliseconds, 1),
            TotalPipelineMs: Math.Round(swTotal.Elapsed.TotalMilliseconds, 1),
            ProcessWallMs: Math.Round(processWallMs, 1));

        var packetSummaries = allPackets
            .OrderBy(p => p.FilePath, StringComparer.Ordinal)
            .ThenBy(p => p.DocId, StringComparer.Ordinal)
            .Select(p => new MemberPacketSummary(
                p.DocId,
                Path.GetRelativePath(benchRoot, p.FilePath).Replace('\\', '/'),
                p.Sha256Hex,
                p.CharLength))
            .ToList();

        return new BenchmarkRunResult(
            Strategy: strategy,
            WorkloadName: workloadName,
            RunKind: runKind,
            RunIndex: runIndex,
            LoadedProjectCount: loadedProjectCount,
            CompiledProjectCount: compilations.Count,
            TargetFileCount: fullTargetFiles.Length,
            TargetMemberCount: packetSummaries.Count,
            WorkspaceErrorCount: wsErrors,
            WorkspaceWarningCount: wsWarnings,
            Timing: timing,
            Memory: memStats,
            Packets: packetSummaries);
    }

    private static List<string> CollectTransitiveProjectClosure(IEnumerable<string> roots)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var r in roots.Select(Path.GetFullPath))
            if (visited.Add(r)) queue.Enqueue(r);

        while (queue.Count > 0)
        {
            var csproj = queue.Dequeue();
            if (!File.Exists(csproj)) continue;
            var dir = Path.GetDirectoryName(csproj)!;
            try
            {
                var doc = System.Xml.Linq.XDocument.Load(csproj);
                foreach (var pref in doc.Descendants("ProjectReference"))
                {
                    var inc = pref.Attribute("Include")?.Value;
                    if (string.IsNullOrWhiteSpace(inc)) continue;
                    var full = Path.GetFullPath(Path.Combine(dir, inc.Replace('\\', Path.DirectorySeparatorChar)));
                    if (visited.Add(full)) queue.Enqueue(full);
                }
            }
            catch { }
        }
        return visited.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }
}
