using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.MSBuild;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Loads MSBuild projects or solutions into a Roslyn <see cref="LoadedWorkspace"/> for the target files of a <see cref="WorkspaceLoadPlan"/>, deduplicating multi-targeted projects, enforcing restore checks, and enabling XML documentation diagnostics. Callers should dispose the returned workspace when finished, and a failed load disposes the workspace before rethrowing.
/// </summary>
public sealed class MsBuildWorkspaceLoader
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly WorkspaceDiscovery _discovery;
    private readonly RestoreAssetsChecker _restoreChecker;
    private readonly MultiTargetSelector _tfmSelector;
    private readonly ProjectHealthVerifier _healthVerifier;

    /// <summary>
    /// Creates a loader that uses the supplied collaborators, substituting a default instance of each one that is <see langword="null"/>. The restore checker, when defaulted, is created with the effective discovery service.
    /// </summary>
    /// <param name="discovery">
    /// The workspace discovery service to use, or <see langword="null"/> to use a newly created <see cref="WorkspaceDiscovery"/>.
    /// </param>
    /// <param name="restoreChecker">
    /// The restore assets checker to use, or <see langword="null"/> to create a <see cref="RestoreAssetsChecker"/> that uses the effective discovery service.
    /// </param>
    /// <param name="tfmSelector">
    /// The multi-target framework selector to use, or <see langword="null"/> to use a newly created <see cref="MultiTargetSelector"/>.
    /// </param>
    /// <param name="healthVerifier">
    /// The project health verifier to use, or <see langword="null"/> to use a newly created <see cref="ProjectHealthVerifier"/>.
    /// </param>
    public MsBuildWorkspaceLoader(
        WorkspaceDiscovery? discovery = null,
        RestoreAssetsChecker? restoreChecker = null,
        MultiTargetSelector? tfmSelector = null,
        ProjectHealthVerifier? healthVerifier = null)
    {
        _discovery = discovery ?? new WorkspaceDiscovery();
        _restoreChecker = restoreChecker ?? new RestoreAssetsChecker(_discovery);
        _tfmSelector = tfmSelector ?? new MultiTargetSelector();
        _healthVerifier = healthVerifier ?? new ProjectHealthVerifier();
    }

    /// <summary>
    /// Builds a load plan from <paramref name="workingDirectory"/>, <paramref name="rawInputPaths"/>, <paramref name="selectedCsFiles"/>, and <paramref name="explicitProjectPath"/>, then loads the resulting MSBuild workspace. Propagates exceptions from plan construction, including <see cref="ArgumentException"/> if <paramref name="workingDirectory"/> is <see langword="null"/>, empty, or whitespace, <see cref="ArgumentNullException"/> if <paramref name="rawInputPaths"/> or <paramref name="selectedCsFiles"/> is <see langword="null"/>, and <see cref="WorkspaceLoadException"/> when no solution or project can be determined.
    /// </summary>
    /// <param name="workingDirectory">
    /// The base directory against which relative input paths are resolved. Must not be <see langword="null"/> or whitespace.
    /// </param>
    /// <param name="rawInputPaths">
    /// Positional input paths (files, directories, solutions, or projects) used to locate the solution or project to load. Null or whitespace entries are ignored.
    /// </param>
    /// <param name="selectedCsFiles">
    /// The C# files to scope the load to. Each is converted to a full path, and the load is file-scoped.
    /// </param>
    /// <param name="explicitProjectPath">
    /// An optional project path, resolved relative to <paramref name="workingDirectory"/> when not rooted. When non-whitespace, it must reference an existing .csproj file and takes precedence over <paramref name="rawInputPaths"/>.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the load operation.</param>
    /// <returns>
    /// The loaded workspace containing the target documents, their per-project compilations, and collected warnings and info logs.
    /// </returns>
    public async Task<LoadedWorkspace> LoadAsync(
        string workingDirectory,
        IReadOnlyList<string> rawInputPaths,
        IReadOnlyList<string> selectedCsFiles,
        string? explicitProjectPath = null,
        CancellationToken cancellationToken = default)
    {
        var plan = _discovery.BuildLoadPlan(workingDirectory, rawInputPaths, selectedCsFiles, explicitProjectPath);
        return await LoadAsync(plan, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the solution or project(s) described by <paramref name="plan"/> in an MSBuild workspace and builds the compilations for the target documents, excluding auto-generated files. Throws <see cref="ArgumentNullException"/> if <paramref name="plan"/> is <see langword="null"/>, <see cref="ArgumentOutOfRangeException"/> if the plan's mode is unsupported, or <see cref="WorkspaceLoadException"/> if a target project's compilation cannot be built. Disposes the workspace and rethrows if loading fails.
    /// </summary>
    /// <param name="plan">
    /// The load plan that specifies the load mode, target project paths, solution path, and selected C# files.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that cancels the file write and workspace, compilation, and syntax tree operations.
    /// </param>
    /// <returns>
    /// The loaded workspace containing the target documents, their per-project compilations, and collected warnings and info logs.
    /// </returns>
    public async Task<LoadedWorkspace> LoadAsync(
        WorkspaceLoadPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var warnings = new List<string>();
        var infoLogs = new List<string>();

        // If all files were excluded and no explicit solution/project target remains, short-circuit cleanly.
        if (plan.SelectedCsFiles.Count == 0 && plan.TargetProjectPaths.Count == 0 && plan.SolutionPath is null)
        {
            var emptyWs = MSBuildWorkspace.Create();
            return new LoadedWorkspace(
                emptyWs,
                emptyWs.CurrentSolution,
                plan,
                [],
                new Dictionary<ProjectId, Compilation>(),
                warnings,
                infoLogs);
        }

        // Fast <1ms restore pre-check for target projects (never auto-runs dotnet restore).
        var projectsToRestoreCheck = DetermineRestoreCheckTargets(plan);
        if (projectsToRestoreCheck.Count > 0)
        {
            _restoreChecker.EnsureRestoredOrThrow(projectsToRestoreCheck);
        }

        var workspaceDiagnostics = new List<string>();
        // Never pass global TargetFramework to MSBuildWorkspace (Spike 17 E2 finding) and never use Microsoft.Build.Locator.
        var workspace = MSBuildWorkspace.Create();
        workspace.RegisterWorkspaceFailedHandler(args =>
        {
            lock (workspaceDiagnostics)
            {
                workspaceDiagnostics.Add($"[{args.Diagnostic.Kind}] {args.Diagnostic.Message}");
            }
        });

        string? tempSubsetSlnx = null;
        try
        {
            Solution solution;
            switch (plan.Mode)
            {
                case WorkspaceLoadMode.ExplicitProject:
                case WorkspaceLoadMode.SingleProject:
                    infoLogs.Add($"Workspace Strategy B+: opening single project '{Path.GetFileName(plan.TargetProjectPaths[0])}'.");
                    await workspace.OpenProjectAsync(plan.TargetProjectPaths[0], cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    solution = workspace.CurrentSolution;
                    break;

                case WorkspaceLoadMode.SubsetSolution:
                {
                    var closure = _discovery.CollectTransitiveProjectClosure(plan.TargetProjectPaths);
                    tempSubsetSlnx = Path.Combine(Path.GetTempPath(), $"rescribe-subset-{Guid.NewGuid():N}.slnx");
                    var lines = new List<string>(closure.Count + 2) { "<Solution>" };
                    foreach (var projPath in closure)
                    {
                        lines.Add($"  <Project Path=\"{System.Security.SecurityElement.Escape(projPath)}\" />");
                    }

                    lines.Add("</Solution>");
                    await File.WriteAllLinesAsync(tempSubsetSlnx, lines, cancellationToken).ConfigureAwait(false);

                    infoLogs.Add(
                        $"Workspace Strategy B+: opening temp subset .slnx ({plan.TargetProjectPaths.Count} owning project(s), {closure.Count} in transitive closure).");
                    solution = await workspace.OpenSolutionAsync(tempSubsetSlnx, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    break;
                }

                case WorkspaceLoadMode.ExplicitSolution:
                case WorkspaceLoadMode.FullSolution:
                    infoLogs.Add($"Workspace load: opening solution '{Path.GetFileName(plan.SolutionPath!)}'.");
                    solution = await workspace.OpenSolutionAsync(plan.SolutionPath!, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(plan), plan.Mode, "Unsupported workspace load mode.");
            }

            // Ensure DocumentationMode.Diagnose on all C# projects so XML doc comments and CS1570 are always parsed.
            solution = EnableDocumentationDiagnoseMode(solution);

            // Deduplicate multi-targeted projects by canonical FilePath, picking highest TFM deterministically.
            var selectedProjectsByPath = new Dictionary<string, Project>(PathComparer);
            foreach (var group in solution.Projects
                         .Where(p => p.Language == LanguageNames.CSharp)
                         .GroupBy(p => p.FilePath is not null ? Path.GetFullPath(p.FilePath) : p.Name, PathComparer))
            {
                var chosen = _tfmSelector.SelectHighestTfmProject(group, infoLogs);
                selectedProjectsByPath[group.Key] = chosen;
            }

            // Resolve selected files -> (Document, Project).
            var targetDocEntries = ResolveTargetDocuments(plan, solution, selectedProjectsByPath, warnings);

            // Compile each target project once (in parallel across projects) and verify health.
            var compilations = new Dictionary<ProjectId, Compilation>();
            var docsByProject = targetDocEntries.GroupBy(x => x.Project.Id).ToList();

            List<string> diagSnapshot;
            lock (workspaceDiagnostics)
            {
                diagSnapshot = [.. workspaceDiagnostics];
            }

            var compiledProjects = await Task.WhenAll(docsByProject.Select(async group =>
            {
                var project = group.First().Project;
                var compilation = await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new WorkspaceLoadException(
                        $"Failed to build Roslyn compilation for project '{project.Name}'.",
                        project.FilePath);

                var trees = new List<SyntaxTree>();
                foreach (var entry in group)
                {
                    var tree = await entry.Document.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
                    if (tree is not null)
                    {
                        trees.Add(tree);
                    }
                }

                _healthVerifier.VerifyTargetProjectHealth(project, compilation, trees, diagSnapshot);
                return (project.Id, Compilation: compilation);
            })).ConfigureAwait(false);

            foreach (var (projId, compilation) in compiledProjects)
            {
                compilations[projId] = compilation;
            }

            // On full-solution runs, warn about unrelated broken sibling projects without failing healthy targets.
            if (plan.Mode is WorkspaceLoadMode.FullSolution or WorkspaceLoadMode.ExplicitSolution)
            {
                var targetProjectIds = new HashSet<ProjectId>(compilations.Keys);
                foreach (var proj in selectedProjectsByPath.Values)
                {
                    if (targetProjectIds.Contains(proj.Id))
                    {
                        continue;
                    }

                    if (proj.MetadataReferences.Count == 0 || !proj.Documents.Any())
                    {
                        warnings.Add($"Unrelated sibling project '{proj.Name}' failed to load cleanly and was skipped.");
                    }
                }
            }

            // Build LoadedTargetDocument list, filtering out auto-generated syntax trees.
            var loadedDocs = new List<LoadedTargetDocument>();
            foreach (var (filePath, doc, project) in targetDocEntries.OrderBy(x => x.FilePath, StringComparer.Ordinal))
            {
                var compilation = compilations[project.Id];
                var tree = await doc.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
                if (tree is null)
                {
                    continue;
                }

                var semanticModel = compilation.GetSemanticModel(tree);
                if (GeneratedCodeDetector.IsAutoGeneratedTree(tree, semanticModel))
                {
                    continue;
                }

                loadedDocs.Add(new LoadedTargetDocument(filePath, doc, project, compilation, tree, semanticModel));
            }

            return new LoadedWorkspace(
                workspace,
                solution,
                plan,
                loadedDocs,
                compilations,
                warnings,
                infoLogs);
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
        finally
        {
            if (tempSubsetSlnx is not null && File.Exists(tempSubsetSlnx))
            {
                try
                {
                    File.Delete(tempSubsetSlnx);
                }
                catch (IOException)
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private IReadOnlyList<string> DetermineRestoreCheckTargets(WorkspaceLoadPlan plan)
    {
        if (plan.Mode is WorkspaceLoadMode.ExplicitProject or WorkspaceLoadMode.SingleProject or WorkspaceLoadMode.SubsetSolution)
        {
            return plan.TargetProjectPaths;
        }

        // For FullSolution / ExplicitSolution, only check restore assets for projects owning selected files
        // so unrelated broken siblings (Spike 17 E6) don't block healthy selected targets.
        if (plan.SelectedCsFiles.Count > 0)
        {
            var ownership = _discovery.ResolveOwningProjectsLight(plan.SelectedCsFiles, plan.SolutionPath);
            var owners = ownership.FileToOwningProjects.Values
                .SelectMany(v => v)
                .Distinct(PathComparer)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

            if (owners.Count > 0)
            {
                return owners;
            }
        }

        return plan.TargetProjectPaths;
    }

    private static Solution EnableDocumentationDiagnoseMode(Solution solution)
    {
        var updated = solution;
        foreach (var project in solution.Projects)
        {
            if (project.ParseOptions is CSharpParseOptions csharpOpts &&
                csharpOpts.DocumentationMode != DocumentationMode.Diagnose)
            {
                updated = updated.WithProjectParseOptions(
                    project.Id,
                    csharpOpts.WithDocumentationMode(DocumentationMode.Diagnose));
            }
        }

        return updated;
    }

    private List<(string FilePath, Document Document, Project Project)> ResolveTargetDocuments(
        WorkspaceLoadPlan plan,
        Solution solution,
        Dictionary<string, Project> selectedProjectsByPath,
        List<string> warnings)
    {
        var results = new List<(string FilePath, Document Document, Project Project)>();

        if (plan.Mode == WorkspaceLoadMode.ExplicitProject)
        {
            var targetCsproj = Path.GetFullPath(plan.TargetProjectPaths[0]);
            if (!selectedProjectsByPath.TryGetValue(targetCsproj, out var explicitProj))
            {
                throw new WorkspaceLoadException(
                    $"Failed to load project '{targetCsproj}'.",
                    targetCsproj);
            }

            if (plan.SelectedCsFiles.Count == 0)
            {
                foreach (var doc in explicitProj.Documents)
                {
                    if (!string.IsNullOrEmpty(doc.FilePath))
                    {
                        results.Add((Path.GetFullPath(doc.FilePath), doc, explicitProj));
                    }
                }

                return results;
            }

            var docsByPath = explicitProj.Documents
                .Where(d => !string.IsNullOrEmpty(d.FilePath))
                .ToDictionary(d => Path.GetFullPath(d.FilePath!), d => d, PathComparer);

            foreach (var file in plan.SelectedCsFiles)
            {
                if (!docsByPath.TryGetValue(file, out var doc))
                {
                    throw new WorkspaceLoadException(
                        $"File '{file}' does not belong to specified project '{explicitProj.Name}'.",
                        file);
                }

                results.Add((file, doc, explicitProj));
            }

            return results;
        }

        if (plan.SelectedCsFiles.Count == 0)
        {
            // No specific files selected -> analyze all documents in deduplicated target projects.
            var allowedPaths = plan.TargetProjectPaths.Count > 0
                ? new HashSet<string>(plan.TargetProjectPaths.Select(Path.GetFullPath), PathComparer)
                : null;

            foreach (var (projPath, proj) in selectedProjectsByPath)
            {
                if (allowedPaths is not null && !allowedPaths.Contains(projPath))
                {
                    continue;
                }

                foreach (var doc in proj.Documents)
                {
                    if (!string.IsNullOrEmpty(doc.FilePath))
                    {
                        results.Add((Path.GetFullPath(doc.FilePath), doc, proj));
                    }
                }
            }

            return results;
        }

        // Map each selected file to its deduplicated owning project.
        foreach (var file in plan.SelectedCsFiles)
        {
            var docIds = solution.GetDocumentIdsWithFilePath(file);
            var matchedProjects = docIds
                .Select(id => (Doc: solution.GetDocument(id)!, Proj: solution.GetProject(id.ProjectId)!))
                .Where(x => x.Proj.Language == LanguageNames.CSharp)
                .GroupBy(x => x.Proj.FilePath is not null ? Path.GetFullPath(x.Proj.FilePath) : x.Proj.Name, PathComparer)
                .ToList();

            if (matchedProjects.Count == 0)
            {
                if (plan.IsFileScoped)
                {
                    throw new WorkspaceLoadException(
                        $"Selected file '{file}' was not found in any loaded project.",
                        file);
                }

                warnings.Add($"File '{file}' is not compiled by any loaded project and was skipped.");
                continue;
            }

            if (matchedProjects.Count > 1)
            {
                var names = matchedProjects
                    .Select(g => Path.GetFileName(g.Key))
                    .OrderBy(n => n, StringComparer.Ordinal);
                throw new WorkspaceLoadException(
                    $"File '{file}' belongs to multiple projects ({string.Join(", ", names)}). Specify '--project PATH' to disambiguate.",
                    file);
            }

            var projKey = matchedProjects[0].Key;
            var chosenProject = selectedProjectsByPath[projKey];
            var chosenDoc = matchedProjects[0].First(x => x.Proj.Id == chosenProject.Id).Doc;
            results.Add((file, chosenDoc, chosenProject));
        }

        return results;
    }
}
