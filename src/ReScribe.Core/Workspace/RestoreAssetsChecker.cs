using System.Xml.Linq;

namespace ReScribe.Core.Workspace;

public sealed class RestoreAssetsChecker
{
    private readonly WorkspaceDiscovery _discovery;

    public RestoreAssetsChecker(WorkspaceDiscovery? discovery = null)
    {
        _discovery = discovery ?? new WorkspaceDiscovery();
    }

    /// <summary>
    /// Fast deterministic pre-check (&lt;1 ms) verifying <c>obj/project.assets.json</c> (honoring
    /// <c>BaseIntermediateOutputPath</c> if declared) across <paramref name="rootCsprojPaths"/> and
    /// their transitive <c>&lt;ProjectReference&gt;</c> closure before invoking MSBuild.
    /// </summary>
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
