using System.Xml.Linq;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Checks that the <c>project.assets.json</c> restore output exists for each project in the transitive closure of the specified root <c>.csproj</c> files, and reports or throws when any is missing. Projects whose <c>BaseIntermediateOutputPath</c> contains an MSBuild property expression are skipped, as are projects that are missing or malformed in XML. Constructing an instance with <see langword="null"/> uses a default <c>WorkspaceDiscovery</c>.
/// </summary>
public sealed class RestoreAssetsChecker
{
    private readonly WorkspaceDiscovery _discovery;

    /// <summary>
    /// Creates a checker that uses <paramref name="discovery"/> to locate workspace assets, or a default <see cref="WorkspaceDiscovery"/> instance when <paramref name="discovery"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="discovery">
    /// The workspace discovery service to use, or <see langword="null"/> to use a newly created default instance.
    /// </param>
    public RestoreAssetsChecker(WorkspaceDiscovery? discovery = null)
    {
        _discovery = discovery ?? new WorkspaceDiscovery();
    }

    /// <summary>
    /// Checks whether the expected <c>project.assets.json</c> file exists for every existing project in the transitive closure of the root projects, skipping projects whose assets path cannot be determined statically.
    /// </summary>
    /// <param name="rootCsprojPaths">
    /// The root project file paths from which the transitive <c>ProjectReference</c> closure is collected. Referenced projects that do not exist on disk are not checked.
    /// </param>
    /// <returns>
    /// A <see cref="RestoreCheckResult"/> whose <c>IsRestored</c> is <see langword="true"/> when no checked project lacks its expected assets file, and whose <c>MissingAssets</c> lists each project and its expected assets path that is missing.
    /// </returns>
    public RestoreCheckResult CheckRestoredTransitive(IEnumerable<string> rootCsprojPaths)
    {
        var closure = _discovery.CollectTransitiveProjectClosure(rootCsprojPaths);
        var missing = new List<MissingRestoreAsset>();

        foreach (var csproj in closure)
        {
            if (!File.Exists(csproj))
            {
                continue;
            }

            var expected = ResolveExpectedAssetsPath(csproj);
            if (expected is null)
            {
                // Dynamic MSBuild expression in BaseIntermediateOutputPath; defer to MSBuild health check.
                continue;
            }

            if (!File.Exists(expected))
            {
                missing.Add(new MissingRestoreAsset(csproj, expected));
            }
        }

        return new RestoreCheckResult(missing.Count == 0, missing);
    }

    /// <summary>
    /// Throws <see cref="WorkspaceLoadException"/> if any project in the transitive closure of <paramref name="rootCsprojPaths"/> lacks its expected <c>project.assets.json</c> file, identifying the first missing asset path and the distinct names of the affected projects; otherwise returns without effect.
    /// </summary>
    /// <param name="rootCsprojPaths">
    /// The root project file paths from which the transitive project reference closure is checked for restored assets.
    /// </param>
    public void EnsureRestoredOrThrow(IEnumerable<string> rootCsprojPaths)
    {
        var result = CheckRestoredTransitive(rootCsprojPaths);
        if (result.IsRestored)
        {
            return;
        }

        var first = result.MissingAssets[0];
        var projectNames = result.MissingAssets
            .Select(m => Path.GetFileNameWithoutExtension(m.ProjectPath))
            .Distinct(StringComparer.Ordinal);

        throw new WorkspaceLoadException(
            $"Missing restore assets ('{first.ExpectedAssetsPath}') for project(s): {string.Join(", ", projectNames)}. Run 'dotnet restore' first.",
            first.ProjectPath);
    }

    private static string? ResolveExpectedAssetsPath(string csprojPath)
    {
        var projDir = Path.GetDirectoryName(csprojPath)!;
        string? baseIntermediate = null;

        try
        {
            var doc = XDocument.Load(csprojPath);
            var prop = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "BaseIntermediateOutputPath");
            if (prop is not null && !string.IsNullOrWhiteSpace(prop.Value))
            {
                baseIntermediate = prop.Value.Trim();
            }
        }
        catch
        {
            // Malformed csproj: skip assets check so MSBuild/ProjectHealthVerifier surfaces the XML error.
            return null;
        }

        if (baseIntermediate is null)
        {
            baseIntermediate = TryFindBaseIntermediateInDirectoryBuildProps(projDir);
        }

        if (string.IsNullOrWhiteSpace(baseIntermediate))
        {
            return Path.Combine(projDir, "obj", "project.assets.json");
        }

        // If the path uses MSBuild properties (e.g., $(MSBuildProjectName)), do not guess.
        if (baseIntermediate.Contains("$(", StringComparison.Ordinal))
        {
            return null;
        }

        var normalized = baseIntermediate.Replace('\\', Path.DirectorySeparatorChar);
        var fullIntermediateDir = Path.IsPathRooted(normalized)
            ? Path.GetFullPath(normalized)
            : Path.GetFullPath(Path.Combine(projDir, normalized));

        return Path.Combine(fullIntermediateDir, "project.assets.json");
    }

    private static string? TryFindBaseIntermediateInDirectoryBuildProps(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir is not null)
        {
            var propsPath = Path.Combine(dir.FullName, "Directory.Build.props");
            if (File.Exists(propsPath))
            {
                try
                {
                    var doc = XDocument.Load(propsPath);
                    var prop = doc.Descendants()
                        .FirstOrDefault(e => e.Name.LocalName == "BaseIntermediateOutputPath");
                    if (prop is not null && !string.IsNullOrWhiteSpace(prop.Value))
                    {
                        return prop.Value.Trim();
                    }
                }
                catch
                {
                    return null;
                }

                // Standard MSBuild stops walking Directory.Build.props at the first one unless explicitly imported.
                return null;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
