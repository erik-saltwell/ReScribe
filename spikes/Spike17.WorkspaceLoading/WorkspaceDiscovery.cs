using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Spike17.WorkspaceLoading;

/// <summary>
/// Lightweight, pre-MSBuild discovery helpers for Strategy A (solution-first) and
/// Strategy B (owning-project-first with cheap E4 linked-file detection and E5 restore pre-check).
/// </summary>
public static partial class WorkspaceDiscovery
{
    public sealed record OwnershipResolution(
        string? SolutionPath,
        Dictionary<string, List<string>> FileToOwningProjects,
        List<string> AmbiguousFiles);

    public sealed record RestoreCheckResult(
        bool IsRestored,
        List<string> MissingAssetFiles);

    /// <summary>
    /// Walks upward from startPath to find the nearest .slnx or .sln file.
    /// </summary>
    public static string? FindNearestSolution(string startPath)
    {
        var dir = Directory.Exists(startPath) ? startPath : Path.GetDirectoryName(Path.GetFullPath(startPath));
        while (!string.IsNullOrEmpty(dir))
        {
            var slnx = Directory.GetFiles(dir, "*.slnx");
            var sln = Directory.GetFiles(dir, "*.sln");
            var all = slnx.Concat(sln).OrderBy(p => p, StringComparer.Ordinal).ToList();
            if (all.Count == 1)
                return all[0];
            if (all.Count > 1)
                throw new InvalidOperationException($"Multiple solution files found in {dir}: {string.Join(", ", all.Select(Path.GetFileName))}");

            var parent = Directory.GetParent(dir);
            dir = parent?.FullName;
        }
        return null;
    }

    /// <summary>
    /// Parses project paths from a .slnx (XML) or .sln (text) file without invoking MSBuild.
    /// </summary>
    public static List<string> ParseSolutionProjectPaths(string solutionPath)
    {
        var fullSlnPath = Path.GetFullPath(solutionPath);
        var slnDir = Path.GetDirectoryName(fullSlnPath)!;
        var results = new List<string>();

        if (fullSlnPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            var doc = XDocument.Load(fullSlnPath);
            foreach (var elem in doc.Descendants("Project"))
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

        return results.Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Strategy B lightweight file-to-project ownership resolution:
    /// 1) Finds nearest .slnx/.sln (if any) to enumerate all candidate projects in the solution.
    /// 2) Checks both default SDK directory ownership AND explicit &lt;Compile Include="..."/&gt; links
    ///    across all projects in the solution (without launching MSBuild!), so E4 linked-file ambiguity
    ///    is caught cheaply before opening only the owning .csproj(s).
    /// </summary>
    public static OwnershipResolution ResolveOwningProjectsLight(IEnumerable<string> targetCsFiles)
    {
        var fullFiles = targetCsFiles.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToList();
        if (fullFiles.Count == 0)
            return new OwnershipResolution(null, new(), []);

        var solutionPath = FindNearestSolution(fullFiles[0]);
        List<string> candidateProjects;
        if (solutionPath is not null)
        {
            candidateProjects = ParseSolutionProjectPaths(solutionPath);
        }
        else
        {
            // Fallback: walk up from each file to nearest .csproj
            candidateProjects = [];
            foreach (var f in fullFiles)
            {
                var csproj = FindNearestCsproj(f);
                if (csproj is not null && !candidateProjects.Contains(csproj, StringComparer.Ordinal))
                    candidateProjects.Add(csproj);
            }
        }

        // Parse each candidate .csproj XML cheaply to detect explicit <Compile Include> and <Compile Remove>
        var projectInfos = candidateProjects
            .Where(File.Exists)
            .Select(ParseProjectOwnershipHints)
            .ToList();

        var mapping = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var ambiguous = new List<string>();

        foreach (var file in fullFiles)
        {
            var owners = new List<string>();
            foreach (var proj in projectInfos)
            {
                if (ProjectOwnsFile(proj, file))
                    owners.Add(proj.ProjectPath);
            }

            mapping[file] = owners;
            if (owners.Count > 1)
                ambiguous.Add(file);
        }

        return new OwnershipResolution(solutionPath, mapping, ambiguous);
    }

    private sealed record ProjectOwnershipHints(
        string ProjectPath,
        string ProjectDir,
        bool EnableDefaultCompileItems,
        HashSet<string> ExplicitIncludes,
        HashSet<string> ExplicitRemoves,
        List<string> IncludeGlobs);

    private static ProjectOwnershipHints ParseProjectOwnershipHints(string csprojPath)
    {
        var projDir = Path.GetDirectoryName(csprojPath)!;
        var includes = new HashSet<string>(StringComparer.Ordinal);
        var removes = new HashSet<string>(StringComparer.Ordinal);
        var globs = new List<string>();
        bool enableDefault = true;

        try
        {
            var doc = XDocument.Load(csprojPath);
            foreach (var prop in doc.Descendants("EnableDefaultCompileItems"))
            {
                if (string.Equals(prop.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                    enableDefault = false;
            }

            foreach (var comp in doc.Descendants("Compile"))
            {
                var inc = comp.Attribute("Include")?.Value;
                if (!string.IsNullOrWhiteSpace(inc))
                {
                    foreach (var item in inc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var norm = item.Replace('\\', Path.DirectorySeparatorChar);
                        if (norm.Contains('*') || norm.Contains('?'))
                            globs.Add(norm);
                        else
                            includes.Add(Path.GetFullPath(Path.Combine(projDir, norm)));
                    }
                }

                var rem = comp.Attribute("Remove")?.Value;
                if (!string.IsNullOrWhiteSpace(rem))
                {
                    foreach (var item in rem.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var norm = item.Replace('\\', Path.DirectorySeparatorChar);
                        if (!norm.Contains('*') && !norm.Contains('?'))
                            removes.Add(Path.GetFullPath(Path.Combine(projDir, norm)));
                    }
                }
            }
        }
        catch
        {
            // Malformed csproj (e.g., E6 broken sibling): ignore during lightweight ownership scan.
        }

        return new ProjectOwnershipHints(csprojPath, projDir, enableDefault, includes, removes, globs);
    }

    private static bool ProjectOwnsFile(ProjectOwnershipHints proj, string fullFilePath)
    {
        if (proj.ExplicitRemoves.Contains(fullFilePath))
            return false;

        if (proj.ExplicitIncludes.Contains(fullFilePath))
            return true;

        // Check wildcard explicit includes (e.g., ../Shared/**/*.cs)
        foreach (var glob in proj.IncludeGlobs)
        {
            if (MatchesSimpleCsprojGlob(proj.ProjectDir, glob, fullFilePath))
                return true;
        }

        if (!proj.EnableDefaultCompileItems)
            return false;

        // SDK-style default: any .cs under ProjectDir (excluding bin/ and obj/)
        var dirPrefix = proj.ProjectDir.EndsWith(Path.DirectorySeparatorChar)
            ? proj.ProjectDir
            : proj.ProjectDir + Path.DirectorySeparatorChar;

        if (!fullFilePath.StartsWith(dirPrefix, StringComparison.Ordinal))
            return false;

        var rel = fullFilePath[dirPrefix.Length..];
        var segments = rel.Split(Path.DirectorySeparatorChar);
        if (segments.Any(s => s.Equals("bin", StringComparison.OrdinalIgnoreCase) || s.Equals("obj", StringComparison.OrdinalIgnoreCase)))
            return false;

        return true;
    }

    private static bool MatchesSimpleCsprojGlob(string projDir, string glob, string fullFilePath)
    {
        // Basic support for patterns like "../Shared/**/*.cs" or "../Shared/*.cs"
        var wildcardIdx = glob.IndexOf('*');
        if (wildcardIdx < 0) return false;
        var baseRel = glob[..wildcardIdx].TrimEnd(Path.DirectorySeparatorChar);
        var baseFull = Path.GetFullPath(Path.Combine(projDir, baseRel));
        var prefix = baseFull.EndsWith(Path.DirectorySeparatorChar) ? baseFull : baseFull + Path.DirectorySeparatorChar;
        if (!fullFilePath.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        if (glob.Contains("**", StringComparison.Ordinal))
            return fullFilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

        // Single-level *
        var remainder = fullFilePath[prefix.Length..];
        return !remainder.Contains(Path.DirectorySeparatorChar) && remainder.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindNearestCsproj(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        while (!string.IsNullOrEmpty(dir))
        {
            var projs = Directory.GetFiles(dir, "*.csproj");
            if (projs.Length == 1) return projs[0];
            if (projs.Length > 1)
                throw new InvalidOperationException($"Multiple .csproj files in {dir}");
            dir = Directory.GetParent(dir)?.FullName;
        }
        return null;
    }

    /// <summary>
    /// Fast deterministic pre-check for E5: verifies obj/project.assets.json exists for each project
    /// and its transitive &lt;ProjectReference&gt; closure before launching MSBuild.
    /// </summary>
    public static RestoreCheckResult CheckRestoredTransitive(IEnumerable<string> rootCsprojPaths)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var p in rootCsprojPaths.Select(Path.GetFullPath))
        {
            if (visited.Add(p)) queue.Enqueue(p);
        }

        var missing = new List<string>();
        while (queue.Count > 0)
        {
            var csproj = queue.Dequeue();
            if (!File.Exists(csproj)) continue;

            var projDir = Path.GetDirectoryName(csproj)!;
            var assetsPath = Path.Combine(projDir, "obj", "project.assets.json");
            if (!File.Exists(assetsPath))
                missing.Add(assetsPath);

            try
            {
                var doc = XDocument.Load(csproj);
                foreach (var pref in doc.Descendants("ProjectReference"))
                {
                    var inc = pref.Attribute("Include")?.Value;
                    if (string.IsNullOrWhiteSpace(inc)) continue;
                    var refFull = Path.GetFullPath(Path.Combine(projDir, inc.Replace('\\', Path.DirectorySeparatorChar)));
                    if (visited.Add(refFull))
                        queue.Enqueue(refFull);
                }
            }
            catch
            {
                // Ignore malformed csproj here; MSBuild will report it.
            }
        }

        return new RestoreCheckResult(missing.Count == 0, missing);
    }

    /// <summary>
    /// Given all Roslyn Projects loaded for the same .csproj FilePath (from multi-targeting),
    /// deterministically picks the highest TFM using preprocessor symbols (NET11_0 > NET10_0 > NET9_0 > NET8_0 > ...)
    /// or the TFM suffix in Project.Name (e.g., "MyLib (net11.0)").
    /// </summary>
    public static Project SelectHighestTfmProject(IEnumerable<Project> candidates)
    {
        return candidates
            .OrderByDescending(GetTfmRank)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .First();
    }

    public static (int FamilyRank, Version Version, string Label) GetTfmRank(Project project)
    {
        // Extract from Name suffix like "E2.MultiTarget (net11.0)"
        var match = TfmSuffixRegex().Match(project.Name);
        if (match.Success)
        {
            var tfm = match.Groups[1].Value.ToLowerInvariant();
            var mNet = ModernNetTfmRegex().Match(tfm);
            if (mNet.Success && Version.TryParse(mNet.Groups[1].Value, out var v))
                return (3, v, tfm);
            var mStd = NetStandardTfmRegex().Match(tfm);
            if (mStd.Success && Version.TryParse(mStd.Groups[1].Value, out var vs))
                return (2, vs, tfm);
            var mFx = NetFrameworkTfmRegex().Match(tfm);
            if (mFx.Success)
                return (1, new Version(4, int.Parse(mFx.Groups[1].Value)), tfm);
            return (0, new Version(0, 0), tfm);
        }

        // Fallback: inspect preprocessor symbols
        var symbols = project.ParseOptions?.PreprocessorSymbolNames ?? [];
        for (int major = 20; major >= 5; major--)
        {
            if (symbols.Contains($"NET{major}_0"))
                return (3, new Version(major, 0), $"net{major}.0");
        }
        return (0, new Version(0, 0), project.Name);
    }

    [GeneratedRegex(@"Project\(""[^""]+""\)\s*=\s*""[^""]+"",\s*""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex SlnProjectRegex();

    [GeneratedRegex(@"\(([^()]+)\)\s*$", RegexOptions.Compiled)]
    private static partial Regex TfmSuffixRegex();

    [GeneratedRegex(@"^net(\d+\.\d+)(?:-.+)?$", RegexOptions.Compiled)]
    private static partial Regex ModernNetTfmRegex();

    [GeneratedRegex(@"^netstandard(\d+\.\d+)$", RegexOptions.Compiled)]
    private static partial Regex NetStandardTfmRegex();

    [GeneratedRegex(@"^net(\d{2,3})$", RegexOptions.Compiled)]
    private static partial Regex NetFrameworkTfmRegex();
}
