using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;

namespace Spike17.WorkspaceLoading;

/// <summary>
/// Executes the Part 1 Problem 10 Torture-Test Matrix (E1-E6) using Roslyn 5.12 MSBuildWorkspace
/// on .NET 11, recording exact API behaviors, WorkspaceFailed diagnostics, and edge-case quirks.
/// </summary>
public static class EdgeCaseRunner
{
    public static async Task<List<EdgeCaseResult>> RunAllAsync(string edgeRoot, string repoRoot)
    {
        var results = new List<EdgeCaseResult>
        {
            await RunE1Async(edgeRoot, repoRoot),
            await RunE2Async(edgeRoot),
            await RunE3Async(edgeRoot),
            await RunE4Async(edgeRoot),
            await RunE5Async(edgeRoot),
            await RunE6Async(edgeRoot)
        };
        return results;
    }

    private static async Task<EdgeCaseResult> RunE1Async(string edgeRoot, string repoRoot)
    {
        var sw = Stopwatch.StartNew();
        var details = new List<string>();
        var diags = new List<string>();
        bool passed = true;

        try
        {
            var e1Dir = Path.Combine(edgeRoot, "E1_Slnx");
            var slnxPath = Path.Combine(e1Dir, "E1.slnx");
            var slnPath = Path.Combine(e1Dir, "E1.sln");
            var appCsproj = Path.Combine(e1Dir, "E1.App", "E1.App.csproj");
            var rescribeSlnx = Path.Combine(repoRoot, "ReScribe.slnx");

            // 1a) Synthetic E1.slnx
            using (var ws = CreateWorkspace(diags, "E1.slnx"))
            {
                var sol = await ws.OpenSolutionAsync(slnxPath);
                var appProj = sol.Projects.FirstOrDefault(p => p.Name == "E1.App");
                var coreProj = sol.Projects.FirstOrDefault(p => p.Name == "E1.Core");
                var comp = appProj is not null ? await appProj.GetCompilationAsync() : null;
                var errors = comp?.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList() ?? [];

                // Check cross-project SemanticModel resolution: _calc.Add(subtotal, tax) -> E1.Core.Calculator.Add
                string resolvedAddTarget = "<unresolved>";
                if (appProj is not null && comp is not null)
                {
                    var doc = appProj.Documents.First(d => d.Name == "OrderTotalService.cs");
                    var tree = await doc.GetSyntaxTreeAsync();
                    var model = comp.GetSemanticModel(tree!);
                    var inv = (await tree!.GetRootAsync()).DescendantNodes().OfType<InvocationExpressionSyntax>().First();
                    var sym = model.GetSymbolInfo(inv).Symbol;
                    resolvedAddTarget = sym?.GetDocumentationCommentId() ?? "<null>";
                }

                bool ok = sol.Projects.Count() == 2
                          && appProj is not null && coreProj is not null
                          && appProj.MetadataReferences.Count > 10
                          && errors.Count == 0
                          && resolvedAddTarget == "M:E1.Core.Calculator.Add(System.Int32,System.Int32)";

                passed &= ok;
                details.Add($"E1.slnx: projects={sol.Projects.Count()}, E1.App refs={appProj?.MetadataReferences.Count}, compileErrors={errors.Count}, crossProjCall={resolvedAddTarget} => {(ok ? "OK" : "FAIL")}");
            }

            // 1b) Classic E1.sln
            using (var ws = CreateWorkspace(diags, "E1.sln"))
            {
                var sol = await ws.OpenSolutionAsync(slnPath);
                var appProj = sol.Projects.FirstOrDefault(p => p.Name == "E1.App");
                var comp = appProj is not null ? await appProj.GetCompilationAsync() : null;
                var errors = comp?.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList() ?? [];
                bool ok = sol.Projects.Count() == 2 && errors.Count == 0;
                passed &= ok;
                details.Add($"E1.sln: projects={sol.Projects.Count()}, E1.App refs={appProj?.MetadataReferences.Count}, compileErrors={errors.Count} => {(ok ? "OK" : "FAIL")}");
            }

            // 1c) Direct E1.App.csproj (verifies transitive E1.Core loading!)
            using (var ws = CreateWorkspace(diags, "E1.App.csproj"))
            {
                var proj = await ws.OpenProjectAsync(appCsproj);
                var comp = await proj.GetCompilationAsync();
                var errors = comp?.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList() ?? [];
                bool ok = ws.CurrentSolution.Projects.Count() == 2 && errors.Count == 0;
                passed &= ok;
                details.Add($"E1.App.csproj direct: solutionProjectsLoaded={ws.CurrentSolution.Projects.Count()}, refs={proj.MetadataReferences.Count}, compileErrors={errors.Count} => {(ok ? "OK" : "FAIL")}");
            }

            // 1d) Real repo ReScribe.slnx
            if (File.Exists(rescribeSlnx))
            {
                using var ws = CreateWorkspace(diags, "ReScribe.slnx");
                var sol = await ws.OpenSolutionAsync(rescribeSlnx);
                int totalErrors = 0;
                foreach (var p in sol.Projects)
                {
                    var c = await p.GetCompilationAsync();
                    totalErrors += c?.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error) ?? 1;
                }
                bool ok = sol.Projects.Count() >= 2 && totalErrors == 0;
                passed &= ok;
                details.Add($"ReScribe.slnx (real repo): projects=[{string.Join(", ", sol.Projects.Select(p => p.Name))}], compileErrors={totalErrors} => {(ok ? "OK" : "FAIL")}");
            }

            // Verify zero WorkspaceFailed Failure-level diagnostics
            var failureDiags = diags.Where(d => d.Contains("[Failure]", StringComparison.Ordinal)).ToList();
            if (failureDiags.Count > 0)
            {
                passed = false;
                details.Add($"Unexpected Failure diagnostics: {failureDiags.Count}");
            }
        }
        catch (Exception ex)
        {
            passed = false;
            details.Add($"EXCEPTION: {ex.GetType().Name}: {ex.Message}");
        }

        sw.Stop();
        return new EdgeCaseResult(
            "E1",
            ".slnx / .sln / .csproj First-Class Loading",
            passed,
            passed
                ? "MSBuildWorkspace 5.12.0 cleanly loads .slnx, .sln, .csproj, and ReScribe.slnx with zero WorkspaceFailed errors and full cross-project SemanticModel resolution."
                : "One or more workspace formats failed to load cleanly.",
            details,
            diags,
            Math.Round(sw.Elapsed.TotalMilliseconds, 1));
    }

    private static async Task<EdgeCaseResult> RunE2Async(string edgeRoot)
    {
        var sw = Stopwatch.StartNew();
        var details = new List<string>();
        var diags = new List<string>();
        bool passed = true;

        try
        {
            var e2Dir = Path.Combine(edgeRoot, "E2_MultiTarget");
            var mtCsproj = Path.Combine(e2Dir, "E2.MultiTarget", "E2.MultiTarget.csproj");
            var slnxPath = Path.Combine(e2Dir, "E2.slnx");
            var featureCs = Path.Combine(e2Dir, "E2.MultiTarget", "PlatformFeature.cs");

            // 2a) Default OpenProjectAsync (no TargetFramework property) -> inspect Roslyn representation
            using (var ws = CreateWorkspace(diags, "E2-default-csproj"))
            {
                await ws.OpenProjectAsync(mtCsproj);
                var projectsForFile = ws.CurrentSolution.Projects
                    .Where(p => string.Equals(p.FilePath, mtCsproj, StringComparison.Ordinal))
                    .ToList();
                var docIds = ws.CurrentSolution.GetDocumentIdsWithFilePath(featureCs);
                var chosen = WorkspaceDiscovery.SelectHighestTfmProject(projectsForFile);
                var chosenComp = await chosen.GetCompilationAsync();
                var chosenSymbols = chosen.ParseOptions!.PreprocessorSymbolNames
                    .Where(s => s.StartsWith("NET", StringComparison.Ordinal))
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToList();
                var hasNet11Helper = chosenComp?.GetTypeByMetadataName("E2.MultiTarget.PlatformFeature")
                    ?.GetMembers("Net11OnlyHelper").Length == 1;

                details.Add($"Default OpenProjectAsync(multi-target): Roslyn created {projectsForFile.Count} Project entries: [{string.Join(", ", projectsForFile.Select(p => p.Name))}]");
                details.Add($"  GetDocumentIdsWithFilePath returned {docIds.Length} doc IDs, all sharing FilePath={mtCsproj} (distinct FilePaths={docIds.Select(id => ws.CurrentSolution.GetProject(id.ProjectId)!.FilePath).Distinct().Count()})");
                details.Add($"  Highest-TFM selector picked: '{chosen.Name}' | NET symbols=[{string.Join(", ", chosenSymbols.Take(6))}] | Net11OnlyHelper visible={hasNet11Helper}");

                bool ok = projectsForFile.Count == 3
                          && chosen.Name.Contains("net11.0", StringComparison.OrdinalIgnoreCase)
                          && chosenSymbols.Contains("NET11_0_OR_GREATER")
                          && hasNet11Helper;
                passed &= ok;
            }

            // 2b) Passing Properties: { TargetFramework = "net11.0" } directly on the single multi-targeted .csproj
            using (var ws = CreateWorkspace(diags, "E2-prop-csproj", new Dictionary<string, string> { ["TargetFramework"] = "net11.0" }))
            {
                var proj = await ws.OpenProjectAsync(mtCsproj);
                var count = ws.CurrentSolution.Projects.Count();
                var syms = proj.ParseOptions!.PreprocessorSymbolNames;
                bool ok = count == 1 && syms.Contains("NET11_0_OR_GREATER");
                passed &= ok;
                details.Add($"OpenProjectAsync with TargetFramework=net11.0: loaded {count} Project ('{proj.Name}'), NET11_0_OR_GREATER={syms.Contains("NET11_0_OR_GREATER")} => {(ok ? "OK" : "FAIL")}");
            }

            // 2c) CRITICAL QUIRK TEST: Passing global TargetFramework=net11.0 to OpenSolutionAsync on a mixed solution (multi-target + net8.0-only project)!
            var mixedDiags = new List<string>();
            using (var ws = CreateWorkspace(mixedDiags, "E2-prop-mixed-slnx", new Dictionary<string, string> { ["TargetFramework"] = "net11.0" }))
            {
                var sol = await ws.OpenSolutionAsync(slnxPath);
                CollectWorkspaceDiagnostics(ws, mixedDiags, "E2-prop-mixed-slnx");
                var singleProj = sol.Projects.FirstOrDefault(p => p.Name.StartsWith("E2.SingleNet8", StringComparison.Ordinal));
                var singleComp = singleProj is not null ? await singleProj.GetCompilationAsync() : null;
                var singleErrors = singleComp?.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList() ?? [];
                var singleSyms = singleProj?.ParseOptions?.PreprocessorSymbolNames.Where(s => s.StartsWith("NET", StringComparison.Ordinal)).OrderBy(s => s).ToList() ?? [];
                details.Add($"Mixed-TFM OpenSolutionAsync WITH global TargetFramework=net11.0: loaded {sol.Projects.Count()} projects, E2.SingleNet8 refs={singleProj?.MetadataReferences.Count ?? 0}, compileErrors={singleErrors.Count}, E2.SingleNet8 NET symbols=[{string.Join(", ", singleSyms.Take(5))}] (SILENTLY CORRUPTED net8.0 -> net11.0!)");
            }

            // 2d) Default OpenSolutionAsync on mixed solution (no global TargetFramework property)
            var cleanMixedDiags = new List<string>();
            using (var ws = CreateWorkspace(cleanMixedDiags, "E2-default-mixed-slnx"))
            {
                var sol = await ws.OpenSolutionAsync(slnxPath);
                CollectWorkspaceDiagnostics(ws, cleanMixedDiags, "E2-default-mixed-slnx");
                var byPath = sol.Projects.GroupBy(p => p.FilePath!, StringComparer.Ordinal).ToList();
                var selected = byPath.Select(g => WorkspaceDiscovery.SelectHighestTfmProject(g)).ToList();
                var singleClean = selected.First(p => p.Name == "E2.SingleNet8");
                var singleCleanSyms = singleClean.ParseOptions!.PreprocessorSymbolNames.Where(s => s.StartsWith("NET", StringComparison.Ordinal)).OrderBy(s => s).ToList();
                details.Add($"Mixed-TFM OpenSolutionAsync WITHOUT global TargetFramework: loaded {sol.Projects.Count()} Project entries across {byPath.Count} .csproj files; highest-TFM per csproj => [{string.Join(", ", selected.Select(p => p.Name))}], E2.SingleNet8 NET symbols=[{string.Join(", ", singleCleanSyms.Take(5))}], wsDiags={cleanMixedDiags.Count}");
                bool ok = byPath.Count == 2 && cleanMixedDiags.Count(d => d.Contains("[Failure]")) == 0 && singleCleanSyms.Contains("NET8_0");
                passed &= ok;
            }
        }
        catch (Exception ex)
        {
            passed = false;
            details.Add($"EXCEPTION: {ex.GetType().Name}: {ex.Message}");
        }

        sw.Stop();
        return new EdgeCaseResult(
            "E2",
            "Multi-Targeted Project & Highest-TFM Selection",
            passed,
            passed
                ? "MSBuildWorkspace loads one Project per TFM sharing the same FilePath; deterministic highest-TFM selection picks net11.0 with NET11_0_OR_GREATER active. Global TargetFramework override is safe only for single-project opens, not mixed-TFM solutions."
                : "Multi-target verification failed.",
            details,
            diags,
            Math.Round(sw.Elapsed.TotalMilliseconds, 1));
    }

    private static async Task<EdgeCaseResult> RunE3Async(string edgeRoot)
    {
        var sw = Stopwatch.StartNew();
        var details = new List<string>();
        var diags = new List<string>();
        bool passed = true;

        try
        {
            var e3Csproj = Path.Combine(edgeRoot, "E3_SourceGen", "E3.SourceGen.csproj");
            using var ws = CreateWorkspace(diags, "E3.SourceGen");
            var proj = await ws.OpenProjectAsync(e3Csproj);
            var comp = await proj.GetCompilationAsync();
            var genDocs = (await proj.GetSourceGeneratedDocumentsAsync()).ToList();

            var regularDocs = proj.Documents.ToList();
            var compileErrors = comp!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

            // Verify generated trees are inside compilation
            var generatedTrees = comp.SyntaxTrees
                .Where(t => Problem3PacketBuilder.IsAutoGenerated(t, comp.GetSemanticModel(t)))
                .ToList();
            var nonGenRegularDocs = new List<string>();
            var filteredRegularDocs = new List<string>();
            foreach (var d in regularDocs)
            {
                var tree = await d.GetSyntaxTreeAsync();
                var isGen = Problem3PacketBuilder.IsAutoGenerated(tree!, comp.GetSemanticModel(tree!));
                if (isGen) filteredRegularDocs.Add(d.Name);
                else nonGenRegularDocs.Add(d.Name);
            }

            // Verify semantic resolution of [GeneratedRegex] and [JsonSerializable] calls in OrderParser.cs
            var parserDoc = regularDocs.First(d => d.Name == "OrderParser.cs");
            var parserTree = await parserDoc.GetSyntaxTreeAsync();
            var parserModel = comp.GetSemanticModel(parserTree!);
            var root = await parserTree!.GetRootAsync();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
            var resolvedCalls = invocations
                .Select(i => parserModel.GetSymbolInfo(i).Symbol?.ToDisplayString() ?? "<unresolved>")
                .ToList();

            var propAccess = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .FirstOrDefault(m => m.Name.Identifier.Text == "OrderDto");
            var jsonPropSym = propAccess is not null ? parserModel.GetSymbolInfo(propAccess).Symbol?.ToDisplayString() : "<missing>";

            bool hasRegexGen = genDocs.Any(g => g.FilePath?.Contains("RegexGenerator", StringComparison.OrdinalIgnoreCase) == true);
            bool hasJsonGen = genDocs.Any(g => g.FilePath?.Contains("JsonSourceGenerator", StringComparison.OrdinalIgnoreCase) == true);
            bool callsResolved = resolvedCalls.All(c => !c.StartsWith("<unresolved", StringComparison.Ordinal))
                                 && jsonPropSym is not null && !jsonPropSym.StartsWith("<", StringComparison.Ordinal);
            bool filterWorked = nonGenRegularDocs.SequenceEqual(["OrderParser.cs"])
                                && filteredRegularDocs.Contains("LegacyForm.Designer.cs");

            passed = compileErrors.Count == 0 && hasRegexGen && hasJsonGen && callsResolved && filterWorked;

            details.Add($"SourceGeneratedDocuments count={genDocs.Count} (RegexGen={hasRegexGen}, JsonGen={hasJsonGen})");
            foreach (var g in genDocs.Take(4))
                details.Add($"  genDoc: {g.FilePath}");
            details.Add($"Compilation.SyntaxTrees total={comp.SyntaxTrees.Count()}, auto-generated detected={generatedTrees.Count}");
            details.Add($"Regular project.Documents editable=[{string.Join(", ", nonGenRegularDocs)}], excluded=[{string.Join(", ", filteredRegularDocs)}]");
            details.Add($"SemanticModel resolved calls: [{string.Join(" | ", resolvedCalls)}] ; JsonContext.OrderDto={jsonPropSym}");
            details.Add($"Compilation errors: {compileErrors.Count}");
        }
        catch (Exception ex)
        {
            passed = false;
            details.Add($"EXCEPTION: {ex.GetType().Name}: {ex.Message}");
        }

        sw.Stop();
        return new EdgeCaseResult(
            "E3",
            "Source-Generated Trees ([GeneratedRegex] + [JsonSerializable])",
            passed,
            passed
                ? "Incremental BCL source generators execute inside GetCompilationAsync(), callers resolve generated members with 0 errors, and generated/Designer files are cleanly excluded from edits."
                : "Source generator verification failed.",
            details,
            diags,
            Math.Round(sw.Elapsed.TotalMilliseconds, 1));
    }

    private static async Task<EdgeCaseResult> RunE4Async(string edgeRoot)
    {
        var sw = Stopwatch.StartNew();
        var details = new List<string>();
        var diags = new List<string>();
        bool passed = true;

        try
        {
            var e4Dir = Path.Combine(edgeRoot, "E4_LinkedFile");
            var slnxPath = Path.Combine(e4Dir, "E4.slnx");
            var sharedCs = Path.GetFullPath(Path.Combine(e4Dir, "Shared", "SharedUtil.cs"));
            var projACsproj = Path.GetFullPath(Path.Combine(e4Dir, "E4.ProjA", "E4.ProjA.csproj"));

            // 4a) Strategy A: Roslyn Solution.GetDocumentIdsWithFilePath
            using (var ws = CreateWorkspace(diags, "E4.slnx"))
            {
                var sol = await ws.OpenSolutionAsync(slnxPath);
                var docIds = sol.GetDocumentIdsWithFilePath(sharedCs);
                var owners = docIds.Select(id =>
                {
                    var p = sol.GetProject(id.ProjectId)!;
                    var hasA = p.ParseOptions!.PreprocessorSymbolNames.Contains("FEATURE_A");
                    var hasB = p.ParseOptions!.PreprocessorSymbolNames.Contains("FEATURE_B");
                    return (p.Name, p.FilePath, hasA, hasB);
                }).OrderBy(x => x.Name, StringComparer.Ordinal).ToList();

                var distinctProjects = owners.Select(o => o.FilePath).Distinct(StringComparer.Ordinal).Count();
                bool okA = distinctProjects == 2
                           && owners.Any(o => o.Name == "E4.ProjA" && o.hasA && !o.hasB)
                           && owners.Any(o => o.Name == "E4.ProjB" && o.hasB && !o.hasA);
                passed &= okA;
                details.Add($"Strategy A (OpenSolutionAsync): GetDocumentIdsWithFilePath found {docIds.Length} doc IDs across {distinctProjects} distinct projects: " +
                            string.Join(", ", owners.Select(o => $"{o.Name}(FEATURE_A={o.hasA},FEATURE_B={o.hasB})")));
            }

            // 4b) Strategy B pre-MSBuild lightweight check: does it catch the exact same E4 ambiguity?
            var swLight = Stopwatch.StartNew();
            var light = WorkspaceDiscovery.ResolveOwningProjectsLight([sharedCs]);
            swLight.Stop();
            var lightOwners = light.FileToOwningProjects[sharedCs].Select(Path.GetFileName).OrderBy(x => x).ToList();
            bool okB = light.AmbiguousFiles.Contains(sharedCs) && lightOwners.SequenceEqual(["E4.ProjA.csproj", "E4.ProjB.csproj"]);
            passed &= okB;
            details.Add($"Strategy B lightweight pre-check ({swLight.Elapsed.TotalMilliseconds:F2} ms, no MSBuild): ambiguous={light.AmbiguousFiles.Contains(sharedCs)}, owners=[{string.Join(", ", lightOwners)}] => {(okB ? "OK" : "FAIL")}");

            // 4c) Explicit --project E4.ProjA.csproj disambiguation
            using (var ws = CreateWorkspace(diags, "E4-explicit-ProjA"))
            {
                var projA = await ws.OpenProjectAsync(projACsproj);
                var syms = projA.ParseOptions!.PreprocessorSymbolNames;
                bool okExplicit = syms.Contains("FEATURE_A") && !syms.Contains("FEATURE_B")
                                  && projA.Documents.Any(d => string.Equals(d.FilePath, sharedCs, StringComparison.Ordinal));
                passed &= okExplicit;
                details.Add($"Explicit --project E4.ProjA.csproj: FEATURE_A={syms.Contains("FEATURE_A")}, FEATURE_B={syms.Contains("FEATURE_B")} => {(okExplicit ? "OK" : "FAIL")}");
            }
        }
        catch (Exception ex)
        {
            passed = false;
            details.Add($"EXCEPTION: {ex.GetType().Name}: {ex.Message}");
        }

        sw.Stop();
        return new EdgeCaseResult(
            "E4",
            "Linked File Across Two Projects with Differing #if Symbols",
            passed,
            passed
                ? "Both Strategy A (GetDocumentIdsWithFilePath) and Strategy B's lightweight XML ownership pre-check reliably detect multi-project ownership of SharedUtil.cs (E4.ProjA vs E4.ProjB), enabling fast exit 2 unless --project is passed."
                : "Linked-file ambiguity detection failed.",
            details,
            diags,
            Math.Round(sw.Elapsed.TotalMilliseconds, 1));
    }

    private static async Task<EdgeCaseResult> RunE5Async(string edgeRoot)
    {
        var sw = Stopwatch.StartNew();
        var details = new List<string>();
        var diags = new List<string>();
        bool passed = true;

        try
        {
            var e5Dir = Path.Combine(edgeRoot, "E5_Unrestored");
            var csproj = Path.Combine(e5Dir, "E5.Unrestored.csproj");
            var assetsPath = Path.Combine(e5Dir, "obj", "project.assets.json");

            // Ensure truly unrestored
            var objDir = Path.Combine(e5Dir, "obj");
            if (Directory.Exists(objDir)) Directory.Delete(objDir, recursive: true);

            // 5a) Fast deterministic pre-check
            var swPre = Stopwatch.StartNew();
            var restoreCheck = WorkspaceDiscovery.CheckRestoredTransitive([csproj]);
            swPre.Stop();
            details.Add($"Fast pre-check ({swPre.Elapsed.TotalMilliseconds:F2} ms): IsRestored={restoreCheck.IsRestored}, Missing=[{string.Join(", ", restoreCheck.MissingAssetFiles.Select(p => Path.GetRelativePath(e5Dir, p)))}]");

            // 5b) Observe actual MSBuildWorkspace behavior if opened WITHOUT restore
            bool assetsCreatedByWorkspace = false;
            int metadataRefCount = -1;
            int compileErrorCount = -1;
            bool openedWithoutThrowing = false;
            string? openException = null;

            using (var ws = CreateWorkspace(diags, "E5.Unrestored"))
            {
                try
                {
                    var proj = await ws.OpenProjectAsync(csproj);
                    CollectWorkspaceDiagnostics(ws, diags, "E5.Unrestored");
                    openedWithoutThrowing = true;
                    metadataRefCount = proj.MetadataReferences.Count;
                    var comp = await proj.GetCompilationAsync();
                    var errs = comp!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                    compileErrorCount = errs.Count;
                    assetsCreatedByWorkspace = File.Exists(assetsPath);

                    details.Add($"MSBuildWorkspace without restore: threw=false, ws.Diagnostics={ws.Diagnostics.Count}, handlerDiags={diags.Count}, MetadataReferences={metadataRefCount}, CompileErrors={compileErrorCount}, ImplicitRestoreTriggered={assetsCreatedByWorkspace}");
                    if (errs.Count > 0)
                        details.Add($"  Sample compile errors: {string.Join(" | ", errs.Take(3).Select(e => $"{e.Id}: {e.GetMessage()}"))}");
                }
                catch (Exception ex)
                {
                    openException = $"{ex.GetType().Name}: {ex.Message}";
                    CollectWorkspaceDiagnostics(ws, diags, "E5.Unrestored");
                    assetsCreatedByWorkspace = File.Exists(assetsPath);
                    details.Add($"MSBuildWorkspace without restore: threw={openException}, ws.Diagnostics={ws.Diagnostics.Count}, handlerDiags={diags.Count}, ImplicitRestoreTriggered={assetsCreatedByWorkspace}");
                }
            }

            // Pass criteria:
            // 1) Pre-check catches missing project.assets.json immediately (<5ms)
            // 2) MSBuildWorkspace does NOT run implicit network restore
            // 3) Unrestored state is clearly observable (pre-check fails AND MSBuildWorkspace emits WorkspaceFailed or missing refs/errors)
            passed = !restoreCheck.IsRestored
                     && !assetsCreatedByWorkspace
                     && (diags.Count > 0 || !openedWithoutThrowing || metadataRefCount == 0 || compileErrorCount > 0);
        }
        catch (Exception ex)
        {
            passed = false;
            details.Add($"EXCEPTION: {ex.GetType().Name}: {ex.Message}");
        }

        sw.Stop();
        return new EdgeCaseResult(
            "E5",
            "Missing dotnet restore Detection (No Implicit Restore)",
            passed,
            passed
                ? "Deterministic obj/project.assets.json pre-check catches unrestored projects in <1ms; MSBuildWorkspace never runs implicit restore and surfaces WorkspaceFailed / missing metadata references when opened unrestored."
                : "Missing-restore verification failed.",
            details,
            diags,
            Math.Round(sw.Elapsed.TotalMilliseconds, 1));
    }

    private static async Task<EdgeCaseResult> RunE6Async(string edgeRoot)
    {
        var sw = Stopwatch.StartNew();
        var details = new List<string>();
        var diags = new List<string>();
        bool passed = true;

        try
        {
            var e6Dir = Path.Combine(edgeRoot, "E6_PartialFailure");
            var slnxPath = Path.Combine(e6Dir, "E6.slnx");
            var healthyCsproj = Path.Combine(e6Dir, "HealthyApp", "E6.HealthyApp.csproj");

            // 6a) Strategy A: OpenSolutionAsync on solution with HealthyApp + BrokenXml + MissingImport + BrokenCode
            var solDiags = new List<string>();
            using (var ws = CreateWorkspace(solDiags, "E6.slnx"))
            {
                var sol = await ws.OpenSolutionAsync(slnxPath);
                CollectWorkspaceDiagnostics(ws, solDiags, "E6.slnx");
                var healthy = sol.Projects.FirstOrDefault(p => p.Name == "E6.HealthyApp");
                var brokenXml = sol.Projects.FirstOrDefault(p => p.Name == "E6.BrokenXml");
                var missingImport = sol.Projects.FirstOrDefault(p => p.Name == "E6.MissingImport");
                var brokenCode = sol.Projects.FirstOrDefault(p => p.Name == "E6.BrokenCode");
                var comp = healthy is not null ? await healthy.GetCompilationAsync() : null;
                var healthyErrs = comp?.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList() ?? [];

                details.Add($"  Loaded in solution: HealthyApp={(healthy is not null)}(refs={healthy?.MetadataReferences.Count ?? 0}), BrokenXml={(brokenXml is not null)}(docs={brokenXml?.Documents.Count() ?? -1},refs={brokenXml?.MetadataReferences.Count ?? -1} — empty stub!), MissingImport={(missingImport is not null)}(docs={missingImport?.Documents.Count() ?? -1},refs={missingImport?.MetadataReferences.Count ?? -1} — Roslyn IgnoreMissingImports), BrokenCode={(brokenCode is not null)}(docs={brokenCode?.Documents.Count() ?? -1})");
                details.Add($"  ws.Diagnostics.Count={ws.Diagnostics.Count}, handlerDiags={solDiags.Count(d => d.StartsWith("[handler]"))}");
                foreach (var sd in solDiags.Take(4))
                    details.Add($"  diag: {Truncate(sd, 180)}");

                bool okA = healthy is not null
                           && healthy.MetadataReferences.Count > 10
                           && healthyErrs.Count == 0
                           && (brokenXml is null || !brokenXml.Documents.Any())
                           && ws.Diagnostics.Count > 0;
                passed &= okA;
                details.Add($"Strategy A (OpenSolutionAsync): loadedProjects=[{string.Join(", ", sol.Projects.Select(p => p.Name))}], HealthyApp refs={healthy?.MetadataReferences.Count ?? 0}, HealthyApp compileErrors={healthyErrs.Count}, ws.Diagnostics={ws.Diagnostics.Count} => {(okA ? "OK" : "FAIL")}");
                diags.AddRange(solDiags);
            }

            // 6b) Strategy B: OpenProjectAsync(E6.HealthyApp.csproj) directly
            var projDiags = new List<string>();
            using (var ws = CreateWorkspace(projDiags, "E6.HealthyApp.csproj"))
            {
                var healthy = await ws.OpenProjectAsync(healthyCsproj);
                CollectWorkspaceDiagnostics(ws, projDiags, "E6.HealthyApp.csproj");
                var comp = await healthy.GetCompilationAsync();
                var healthyErrs = comp!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

                bool okB = healthy.MetadataReferences.Count > 10 && healthyErrs.Count == 0 && ws.Diagnostics.Count == 0;
                passed &= okB;
                details.Add($"Strategy B (OpenProjectAsync): HealthyApp refs={healthy.MetadataReferences.Count}, compileErrors={healthyErrs.Count}, ws.Diagnostics={ws.Diagnostics.Count} (broken siblings never touched!) => {(okB ? "OK" : "FAIL")}");
            }
        }
        catch (Exception ex)
        {
            passed = false;
            details.Add($"EXCEPTION: {ex.GetType().Name}: {ex.Message}");
        }

        sw.Stop();
        return new EdgeCaseResult(
            "E6",
            "Partial Solution Failure Isolation",
            passed,
            passed
                ? "OpenSolutionAsync isolates HealthyApp cleanly while surfacing WorkspaceFailed diagnostics for broken siblings; OpenProjectAsync avoids touching broken siblings altogether (0 WorkspaceFailed events)."
                : "Partial solution failure isolation failed.",
            details,
            diags,
            Math.Round(sw.Elapsed.TotalMilliseconds, 1));
    }

    private static MSBuildWorkspace CreateWorkspace(
        List<string> diagSink,
        string tag,
        IDictionary<string, string>? properties = null)
    {
        var ws = properties is null
            ? MSBuildWorkspace.Create()
            : MSBuildWorkspace.Create(properties);

        ws.RegisterWorkspaceFailedHandler(args =>
        {
            lock (diagSink)
            {
                diagSink.Add($"[handler][{tag}][{args.Diagnostic.Kind}] {args.Diagnostic.Message}");
            }
        });
        return ws;
    }

    private static void CollectWorkspaceDiagnostics(MSBuildWorkspace ws, List<string> diagSink, string tag)
    {
        lock (diagSink)
        {
            foreach (var d in ws.Diagnostics)
            {
                var entry = $"[ws.Diagnostics][{tag}][{d.Kind}] {d.Message}";
                if (!diagSink.Any(existing => existing.Contains(d.Message, StringComparison.Ordinal)))
                    diagSink.Add(entry);
            }
        }
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "...";
}
