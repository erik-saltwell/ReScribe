using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Discovers workspace load plans from solution, project, <c>.cs</c> file, or directory inputs, and locates the nearest solution or project files by walking upward from a starting path. Throws <see cref="WorkspaceLoadException"/> when inputs are ambiguous, missing, or cannot be resolved to a workspace to load.
/// </summary>
public sealed partial class WorkspaceDiscovery
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Determines which solution or project files to load for the given inputs, with an explicit <paramref name="explicitProjectPath"/> taking precedence over positional paths, and otherwise walking upward from the working directory or input directories to the nearest solution or project. Throws <see cref="ArgumentException"/> if <paramref name="workingDirectory"/> is <see langword="null"/>, empty, or whitespace, or <see cref="ArgumentNullException"/> if <paramref name="rawInputPaths"/> or <paramref name="selectedCsFiles"/> is <see langword="null"/>. Throws <see cref="WorkspaceLoadException"/> for a missing or non-.csproj explicit project, multiple solutions among the inputs, a file owned by multiple projects, a file with no owning project or solution, or when no solution or project is found.
    /// </summary>
    /// <param name="workingDirectory">
    /// The base directory against which relative paths are resolved. Must not be <see langword="null"/> or whitespace.
    /// </param>
    /// <param name="rawInputPaths">
    /// Positional input paths (files, directories, solutions, or projects). Null or whitespace entries are ignored. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="selectedCsFiles">
    /// The C# files to scope the load to. Each is converted to a full path, duplicates are removed, and the result is sorted in ordinal order. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="explicitProjectPath">
    /// An optional project path, resolved relative to <paramref name="workingDirectory"/> when not rooted. When non-whitespace, it must reference an existing <c>.csproj</c> file and overrides the other inputs.
    /// </param>
    /// <returns>
    /// A <see cref="WorkspaceLoadPlan"/> describing the load mode, the solution path (or <see langword="null"/>), the target project paths, the selected C# files, and whether the load is file-scoped.
    /// </returns>
    public WorkspaceLoadPlan BuildLoadPlan(
        string workingDirectory,
        IReadOnlyList<string> rawInputPaths,
        IReadOnlyList<string> selectedCsFiles,
        string? explicitProjectPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(rawInputPaths);
        ArgumentNullException.ThrowIfNull(selectedCsFiles);

        var fullWorkingDir = Path.GetFullPath(workingDirectory);
        var normalizedSelectedFiles = selectedCsFiles
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        // 1. Explicit --project takes top precedence.
        if (!string.IsNullOrWhiteSpace(explicitProjectPath))
        {
            var projPath = Path.IsPathRooted(explicitProjectPath)
                ? Path.GetFullPath(explicitProjectPath)
                : Path.GetFullPath(explicitProjectPath, fullWorkingDir);

            if (!File.Exists(projPath))
            {
                throw new WorkspaceLoadException($"Project file not found: '{projPath}'.", projPath);
            }

            if (!projPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                throw new WorkspaceLoadException(
                    $"Option '--project' must point to a '.csproj' file, got '{Path.GetFileName(projPath)}'.",
                    projPath);
            }

            return new WorkspaceLoadPlan(
                WorkspaceLoadMode.ExplicitProject,
                SolutionPath: null,
                TargetProjectPaths: [projPath],
                SelectedCsFiles: normalizedSelectedFiles,
                IsFileScoped: normalizedSelectedFiles.Count > 0);
        }

        // 2. Inspect positional inputs.
        var fullInputs = rawInputPaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.IsPathRooted(p) ? Path.GetFullPath(p) : Path.GetFullPath(p, fullWorkingDir))
            .ToList();

        var explicitSolutions = fullInputs
            .Where(p => File.Exists(p) && IsSolutionFile(p))
            .Distinct(PathComparer)
            .ToList();

        var explicitProjects = fullInputs
            .Where(p => File.Exists(p) && p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Distinct(PathComparer)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var explicitDirs = fullInputs.Where(Directory.Exists).ToList();
        var explicitCsInputs = fullInputs
            .Where(p => File.Exists(p) && p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Distinct(PathComparer)
            .ToList();

        if (explicitSolutions.Count > 1)
        {
            throw new WorkspaceLoadException(
                $"Multiple solution files specified: {string.Join(", ", explicitSolutions.Select(Path.GetFileName))}. Specify one solution at a time.");
        }

        if (explicitSolutions.Count == 1)
        {
            var slnPath = explicitSolutions[0];
            var allProjects = ParseSolutionProjectPaths(slnPath);
            return new WorkspaceLoadPlan(
                WorkspaceLoadMode.ExplicitSolution,
                SolutionPath: slnPath,
                TargetProjectPaths: allProjects,
                SelectedCsFiles: normalizedSelectedFiles,
                IsFileScoped: false);
        }

        if (explicitProjects.Count > 0 && explicitDirs.Count == 0 && explicitCsInputs.Count == 0)
        {
            var mode = explicitProjects.Count == 1
                ? WorkspaceLoadMode.SingleProject
                : WorkspaceLoadMode.SubsetSolution;
            return new WorkspaceLoadPlan(
                mode,
                SolutionPath: null,
                TargetProjectPaths: explicitProjects,
                SelectedCsFiles: normalizedSelectedFiles,
                IsFileScoped: false);
        }

        // 3. Pure .cs file-scoped invocation -> Strategy B+!
        if (explicitCsInputs.Count > 0 && explicitDirs.Count == 0 && explicitProjects.Count == 0)
        {
            if (normalizedSelectedFiles.Count == 0)
            {
                // All explicit .cs inputs were excluded (e.g. --force-exclude or auto-generated).
                return new WorkspaceLoadPlan(
                    WorkspaceLoadMode.SingleProject,
                    SolutionPath: null,
                    TargetProjectPaths: [],
                    SelectedCsFiles: [],
                    IsFileScoped: true);
            }

            var ownership = ResolveOwningProjectsLight(normalizedSelectedFiles);
            if (ownership.AmbiguousFiles.Count > 0)
            {
                var firstFile = ownership.AmbiguousFiles[0];
                var candidates = ownership.FileToOwningProjects[firstFile]
                    .Select(Path.GetFileName)
                    .OrderBy(n => n, StringComparer.Ordinal);
                throw new WorkspaceLoadException(
                    $"File '{firstFile}' belongs to multiple projects ({string.Join(", ", candidates)}). Specify '--project PATH' to disambiguate.",
                    firstFile);
            }

            if (ownership.UnmatchedFiles.Count > 0)
            {
                if (ownership.SolutionPath is not null)
                {
                    // Dynamic MSBuild <Compile> fallback to full solution.
                    var allProjects = ParseSolutionProjectPaths(ownership.SolutionPath);
                    return new WorkspaceLoadPlan(
                        WorkspaceLoadMode.FullSolution,
                        SolutionPath: ownership.SolutionPath,
                        TargetProjectPaths: allProjects,
                        SelectedCsFiles: normalizedSelectedFiles,
                        IsFileScoped: true);
                }

                throw new WorkspaceLoadException(
                    $"Could not locate an owning '.csproj' or solution for '{ownership.UnmatchedFiles[0]}'. Pass '--project PATH' if the file is compiled outside a standard project directory.",
                    ownership.UnmatchedFiles[0]);
            }

            var owningProjects = ownership.FileToOwningProjects.Values
                .SelectMany(v => v)
                .Distinct(PathComparer)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

            var mode = owningProjects.Count == 1
                ? WorkspaceLoadMode.SingleProject
                : WorkspaceLoadMode.SubsetSolution;

            return new WorkspaceLoadPlan(
                mode,
                SolutionPath: ownership.SolutionPath,
                TargetProjectPaths: owningProjects,
                SelectedCsFiles: normalizedSelectedFiles,
                IsFileScoped: true);
        }

        // 4. Empty paths or directory path(s) -> walk upward to nearest solution or project.
        var searchStart = explicitDirs.Count > 0 ? explicitDirs[0] : fullWorkingDir;
        var discoveredSolution = FindNearestSolution(searchStart);
        if (discoveredSolution is not null)
        {
            var allProjects = ParseSolutionProjectPaths(discoveredSolution);
            return new WorkspaceLoadPlan(
                WorkspaceLoadMode.FullSolution,
                SolutionPath: discoveredSolution,
                TargetProjectPaths: allProjects,
                SelectedCsFiles: normalizedSelectedFiles,
                IsFileScoped: false);
        }

        var discoveredProject = FindNearestCsproj(searchStart);
        if (discoveredProject is not null)
        {
            return new WorkspaceLoadPlan(
                WorkspaceLoadMode.SingleProject,
                SolutionPath: null,
                TargetProjectPaths: [discoveredProject],
                SelectedCsFiles: normalizedSelectedFiles,
                IsFileScoped: false);
        }

        throw new WorkspaceLoadException(
            $"No '.slnx', '.sln', or '.csproj' file found starting from '{searchStart}'.",
            searchStart);
    }

    /// <summary>
    /// Searches <paramref name="startPath"/> and then each parent directory upward for a solution file (<c>*.slnx</c> or <c>*.sln</c>) and returns the first directory's single solution file found. Throws <see cref="WorkspaceLoadException"/> if a directory contains more than one solution file.
    /// </summary>
    /// <param name="startPath">
    /// A directory or file path from which the search begins. If it is an existing directory, the search starts there; otherwise it starts at the file's containing directory. Relative paths are resolved against the current working directory.
    /// </param>
    /// <returns>
    /// The full path of the nearest solution file, or <see langword="null"/> if no solution file is found in the starting directory or any ancestor.
    /// </returns>
    public string? FindNearestSolution(string startPath)
    {
        var dir = Directory.Exists(startPath)
            ? Path.GetFullPath(startPath)
            : Path.GetDirectoryName(Path.GetFullPath(startPath));

        while (!string.IsNullOrEmpty(dir))
        {
            var slnx = Directory.GetFiles(dir, "*.slnx");
            var sln = Directory.GetFiles(dir, "*.sln");
            var all = slnx.Concat(sln).OrderBy(p => p, StringComparer.Ordinal).ToList();

            if (all.Count == 1)
            {
                return all[0];
            }

            if (all.Count > 1)
            {
                throw new WorkspaceLoadException(
                    $"Multiple solution files found in '{dir}': {string.Join(", ", all.Select(Path.GetFileName))}. Pass an explicit solution or '--project' path.",
                    dir);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    /// <summary>
    /// Returns the single <c>.csproj</c> file in <paramref name="startPath"/>'s directory, or in the nearest ancestor directory that contains one, searching upward until a project file is found or the root is reached. Throws <see cref="WorkspaceLoadException"/> if a directory contains more than one <c>.csproj</c> file.
    /// </summary>
    /// <param name="startPath">
    /// A file or directory path from which the search begins. If it is an existing directory, that directory is searched first; otherwise, the search begins at its containing directory.
    /// </param>
    /// <returns>
    /// The full path of the nearest <c>.csproj</c> file, or <see langword="null"/> if no directory from the starting point up to the root contains one.
    /// </returns>
    public string? FindNearestCsproj(string startPath)
    {
        var dir = Directory.Exists(startPath)
            ? Path.GetFullPath(startPath)
            : Path.GetDirectoryName(Path.GetFullPath(startPath));

        while (!string.IsNullOrEmpty(dir))
        {
            var projects = Directory.GetFiles(dir, "*.csproj")
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();

            if (projects.Count == 1)
            {
                return projects[0];
            }

            if (projects.Count > 1)
            {
                throw new WorkspaceLoadException(
                    $"Multiple '.csproj' files found in '{dir}': {string.Join(", ", projects.Select(Path.GetFileName))}. Specify '--project PATH'.",
                    dir);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    /// <summary>
    /// Returns the absolute paths of the C# project (.csproj) files referenced by a .sln or .slnx solution, resolved relative to the solution directory, deduplicated, and sorted in ordinal order. Throws <see cref="WorkspaceLoadException"/> if the solution file does not exist or a .slnx file cannot be parsed as XML.
    /// </summary>
    /// <param name="solutionPath">
    /// The path to the solution file, resolved to an absolute path before the existence check. Files with extensions other than .sln or .slnx yield an empty result.
    /// </param>
    /// <returns>
    /// The distinct absolute paths of referenced .csproj projects, sorted ordinally, or an empty list if the file is neither .sln nor .slnx.
    /// </returns>
    public IReadOnlyList<string> ParseSolutionProjectPaths(string solutionPath)
    {
        var fullSlnPath = Path.GetFullPath(solutionPath);
        if (!File.Exists(fullSlnPath))
        {
            throw new WorkspaceLoadException($"Solution file not found: '{fullSlnPath}'.", fullSlnPath);
        }

        var slnDir = Path.GetDirectoryName(fullSlnPath)!;
        var results = new List<string>();

        if (fullSlnPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            XDocument doc;
            try
            {
                doc = XDocument.Load(fullSlnPath);
            }
            catch (Exception ex)
            {
                throw new WorkspaceLoadException(
                    $"Failed to parse solution file '{fullSlnPath}': {ex.Message}",
                    fullSlnPath,
                    ex);
            }

            foreach (var elem in doc.Descendants().Where(e => e.Name.LocalName == "Project"))
            {
                var rel = elem.Attribute("Path")?.Value;
                if (!string.IsNullOrWhiteSpace(rel) && rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    var normalized = rel.Replace('\\', Path.DirectorySeparatorChar);
                    results.Add(Path.GetFullPath(Path.Combine(slnDir, normalized)));
                }
            }
        }
        else if (fullSlnPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
        {
            var text = File.ReadAllText(fullSlnPath);
            foreach (Match m in SlnProjectRegex().Matches(text))
            {
                var rel = m.Groups[1].Value;
                if (rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    var normalized = rel.Replace('\\', Path.DirectorySeparatorChar);
                    results.Add(Path.GetFullPath(Path.Combine(slnDir, normalized)));
                }
            }
        }

        return results.Distinct(PathComparer).OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Maps each C# file in <paramref name="targetCsFiles"/> to the projects that own it using lightweight <c>.sln</c>/<c>.slnx</c> and <c>.csproj</c> inspection without MSBuild evaluation. Throws <see cref="WorkspaceLoadException"/> if the solution or a project directory is invalid, as reported by the called discovery helpers.
    /// </summary>
    /// <param name="targetCsFiles">
    /// The C# file paths to classify. Each path is converted to a full path, duplicates are removed, and files are processed in ordinal order.
    /// </param>
    /// <param name="knownSolutionPath">
    /// The solution file to use for project discovery. If <see langword="null"/> or whitespace, the nearest solution to the first file is used; if none is found, the nearest <c>.csproj</c> of each file is used instead.
    /// </param>
    /// <returns>
    /// An <see cref="OwnershipResolution"/> containing the resolved solution path, a mapping from each full file path to its sorted owning project paths, and the files owned by more than one project or by none. If <paramref name="targetCsFiles"/> is empty, the mapping is empty and the solution path is <paramref name="knownSolutionPath"/> as supplied.
    /// </returns>
    public OwnershipResolution ResolveOwningProjectsLight(
        IEnumerable<string> targetCsFiles,
        string? knownSolutionPath = null)
    {
        var fullFiles = targetCsFiles
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        if (fullFiles.Count == 0)
        {
            return new OwnershipResolution(
                knownSolutionPath,
                new Dictionary<string, IReadOnlyList<string>>(PathComparer),
                [],
                []);
        }

        var solutionPath = !string.IsNullOrWhiteSpace(knownSolutionPath)
            ? Path.GetFullPath(knownSolutionPath)
            : FindNearestSolution(fullFiles[0]);
        List<string> candidateProjects;
        if (solutionPath is not null)
        {
            candidateProjects = ParseSolutionProjectPaths(solutionPath).ToList();
        }
        else
        {
            candidateProjects = [];
            foreach (var file in fullFiles)
            {
                var csproj = FindNearestCsproj(file);
                if (csproj is not null && !candidateProjects.Contains(csproj, PathComparer))
                {
                    candidateProjects.Add(csproj);
                }
            }
        }

        var projectInfos = candidateProjects
            .Where(File.Exists)
            .Select(ParseProjectOwnershipHints)
            .ToList();

        var mapping = new Dictionary<string, IReadOnlyList<string>>(PathComparer);
        var ambiguous = new List<string>();
        var unmatched = new List<string>();

        foreach (var file in fullFiles)
        {
            var owners = new List<string>();
            foreach (var proj in projectInfos)
            {
                if (ProjectOwnsFile(proj, file))
                {
                    owners.Add(proj.ProjectPath);
                }
            }

            owners.Sort(StringComparer.Ordinal);
            mapping[file] = owners;
            if (owners.Count > 1)
            {
                ambiguous.Add(file);
            }
            else if (owners.Count == 0)
            {
                unmatched.Add(file);
            }
        }

        return new OwnershipResolution(solutionPath, mapping, ambiguous, unmatched);
    }

    /// <summary>
    /// Returns the absolute paths of the specified project files and every project they transitively reference through <c>ProjectReference</c> <c>Include</c> attributes.
    /// </summary>
    /// <param name="rootCsprojPaths">
    /// The root project file paths. Each is resolved to an absolute path. Referenced projects are read only when their file exists, and referenced paths that do not exist are still included in the result. Project files that cannot be loaded as XML contribute no further references.
    /// </param>
    /// <returns>
    /// The distinct absolute project paths, including the roots and all transitive references, sorted in ordinal order. Paths are deduplicated case-insensitively on Windows and ordinally on other platforms.
    /// </returns>
    public IReadOnlyList<string> CollectTransitiveProjectClosure(IEnumerable<string> rootCsprojPaths)
    {
        var visited = new HashSet<string>(PathComparer);
        var queue = new Queue<string>();

        foreach (var path in rootCsprojPaths.Select(Path.GetFullPath))
        {
            if (visited.Add(path))
            {
                queue.Enqueue(path);
            }
        }

        while (queue.Count > 0)
        {
            var csproj = queue.Dequeue();
            if (!File.Exists(csproj))
            {
                continue;
            }

            var projDir = Path.GetDirectoryName(csproj)!;
            try
            {
                var doc = XDocument.Load(csproj);
                foreach (var pref in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                {
                    var inc = pref.Attribute("Include")?.Value;
                    if (string.IsNullOrWhiteSpace(inc))
                    {
                        continue;
                    }

                    var refFull = Path.GetFullPath(
                        Path.Combine(projDir, inc.Replace('\\', Path.DirectorySeparatorChar)));
                    if (visited.Add(refFull))
                    {
                        queue.Enqueue(refFull);
                    }
                }
            }
            catch
            {
                // Malformed csproj will be diagnosed when MSBuild attempts to load it.
            }
        }

        return visited.OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    private static bool IsSolutionFile(string path) =>
        path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase);

    private sealed record ProjectOwnershipHints(
        string ProjectPath,
        string ProjectDir,
        bool EnableDefaultCompileItems,
        HashSet<string> ExplicitIncludes,
        HashSet<string> ExplicitRemoves,
        List<string> IncludeGlobs,
        List<string> RemoveGlobs);

    private static ProjectOwnershipHints ParseProjectOwnershipHints(string csprojPath)
    {
        var projDir = Path.GetDirectoryName(csprojPath)!;
        var includes = new HashSet<string>(PathComparer);
        var removes = new HashSet<string>(PathComparer);
        var includeGlobs = new List<string>();
        var removeGlobs = new List<string>();
        var enableDefault = true;

        try
        {
            var doc = XDocument.Load(csprojPath);
            foreach (var prop in doc.Descendants().Where(e => e.Name.LocalName == "EnableDefaultCompileItems"))
            {
                if (string.Equals(prop.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                {
                    enableDefault = false;
                }
            }

            foreach (var comp in doc.Descendants().Where(e => e.Name.LocalName == "Compile"))
            {
                var inc = comp.Attribute("Include")?.Value;
                if (!string.IsNullOrWhiteSpace(inc))
                {
                    foreach (var item in inc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var norm = item.Replace('\\', Path.DirectorySeparatorChar);
                        if (norm.Contains('*') || norm.Contains('?'))
                        {
                            includeGlobs.Add(norm);
                        }
                        else
                        {
                            includes.Add(Path.GetFullPath(Path.Combine(projDir, norm)));
                        }
                    }
                }

                var rem = comp.Attribute("Remove")?.Value;
                if (!string.IsNullOrWhiteSpace(rem))
                {
                    foreach (var item in rem.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var norm = item.Replace('\\', Path.DirectorySeparatorChar);
                        if (norm.Contains('*') || norm.Contains('?'))
                        {
                            removeGlobs.Add(norm);
                        }
                        else
                        {
                            removes.Add(Path.GetFullPath(Path.Combine(projDir, norm)));
                        }
                    }
                }
            }
        }
        catch
        {
            // Malformed sibling csproj (e.g., E6 BrokenXml): ignore during lightweight ownership scan.
        }

        return new ProjectOwnershipHints(
            csprojPath,
            projDir,
            enableDefault,
            includes,
            removes,
            includeGlobs,
            removeGlobs);
    }

    private static bool ProjectOwnsFile(ProjectOwnershipHints proj, string fullFilePath)
    {
        if (proj.ExplicitRemoves.Contains(fullFilePath))
        {
            return false;
        }

        foreach (var remGlob in proj.RemoveGlobs)
        {
            if (MatchesSimpleCsprojGlob(proj.ProjectDir, remGlob, fullFilePath))
            {
                return false;
            }
        }

        if (proj.ExplicitIncludes.Contains(fullFilePath))
        {
            return true;
        }

        foreach (var glob in proj.IncludeGlobs)
        {
            if (MatchesSimpleCsprojGlob(proj.ProjectDir, glob, fullFilePath))
            {
                return true;
            }
        }

        if (!proj.EnableDefaultCompileItems)
        {
            return false;
        }

        var dirPrefix = proj.ProjectDir.EndsWith(Path.DirectorySeparatorChar)
            ? proj.ProjectDir
            : proj.ProjectDir + Path.DirectorySeparatorChar;

        if (!fullFilePath.StartsWith(dirPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return false;
        }

        var rel = fullFilePath[dirPrefix.Length..];
        var segments = rel.Split(Path.DirectorySeparatorChar);
        return !segments.Any(s =>
            s.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesSimpleCsprojGlob(string projDir, string glob, string fullFilePath)
    {
        var wildcardIdx = glob.IndexOf('*');
        if (wildcardIdx < 0)
        {
            return false;
        }

        var baseRel = glob[..wildcardIdx].TrimEnd(Path.DirectorySeparatorChar);
        var baseFull = Path.GetFullPath(Path.Combine(projDir, baseRel));
        var prefix = baseFull.EndsWith(Path.DirectorySeparatorChar)
            ? baseFull
            : baseFull + Path.DirectorySeparatorChar;

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullFilePath.StartsWith(prefix, comparison))
        {
            return false;
        }

        if (glob.Contains("**", StringComparison.Ordinal))
        {
            return fullFilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
        }

        var remainder = fullFilePath[prefix.Length..];
        return !remainder.Contains(Path.DirectorySeparatorChar) &&
               remainder.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"Project\(""[^""]+""\)\s*=\s*""[^""]+"",\s*""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex SlnProjectRegex();
}
