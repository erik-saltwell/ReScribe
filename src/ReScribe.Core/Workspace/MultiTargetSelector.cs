using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Selects the multi-targeted project candidate with the highest target framework, ranking modern .NET above .NET Standard above .NET Framework, then by version and then by project name ordinally.
/// </summary>
public sealed partial class MultiTargetSelector
{
    /// <summary>
    /// Selects the candidate with the highest target framework rank, ordering by framework family, then version, then project name using ordinal comparison. A single candidate is returned as-is. Throws <see cref="ArgumentException"/> if <paramref name="candidates"/> contains no projects.
    /// </summary>
    /// <param name="candidates">The multi-targeted projects to rank. Must contain at least one project.</param>
    /// <param name="infoLogs">
    /// An optional list that receives one message naming the selected project, its chosen TFM label, and the ranked TFM labels. No message is added when only one candidate is provided or when this is <see langword="null"/>.
    /// </param>
    /// <returns>The highest-ranked candidate project.</returns>
    public Project SelectHighestTfmProject(IEnumerable<Project> candidates, IList<string>? infoLogs = null)
    {
        var list = candidates.ToList();
        if (list.Count == 0)
        {
            throw new ArgumentException("Candidate project list cannot be empty.", nameof(candidates));
        }

        if (list.Count == 1)
        {
            return list[0];
        }

        var ordered = list
            .Select(p => (Project: p, Rank: GetTfmRank(p)))
            .OrderByDescending(x => x.Rank.FamilyRank)
            .ThenByDescending(x => x.Rank.Version)
            .ThenBy(x => x.Project.Name, StringComparer.Ordinal)
            .ToList();

        var chosen = ordered[0];
        infoLogs?.Add(
            $"Multi-targeted project '{Path.GetFileName(chosen.Project.FilePath ?? chosen.Project.Name)}': " +
            $"selected TFM '{chosen.Rank.Label}' from [{string.Join(", ", ordered.Select(x => x.Rank.Label))}].");

        return chosen.Project;
    }

    /// <summary>
    /// Determines the target framework rank, version, and label of <paramref name="project"/> from a trailing parenthesized TFM suffix in its name when present, otherwise from its preprocessor symbols. Modern .NET (NET5_0 through NET20_0) ranks above .NET Standard (NETSTANDARD2_0 or NETSTANDARD2_1), which ranks above .NET Framework, and unrecognized targets rank 0.
    /// </summary>
    /// <param name="project">
    /// The project whose name suffix or <c>ParseOptions.PreprocessorSymbolNames</c> identify its target framework. When <c>ParseOptions</c> is <see langword="null"/>, no preprocessor symbols are considered.
    /// </param>
    /// <returns>
    /// A tuple where <c>FamilyRank</c> is 3 for modern .NET, 2 for .NET Standard, 1 for .NET Framework, or 0 when unrecognized; <c>Version</c> is the parsed framework version (0.0 when unrecognized); and <c>Label</c> is the lowercased TFM, or the project name when no target is identified from symbols.
    /// </returns>
    public static (int FamilyRank, Version Version, string Label) GetTfmRank(Project project)
    {
        var match = TfmSuffixRegex().Match(project.Name);
        if (match.Success)
        {
            var tfm = match.Groups[1].Value.ToLowerInvariant();
            var mNet = ModernNetTfmRegex().Match(tfm);
            if (mNet.Success && Version.TryParse(mNet.Groups[1].Value, out var v))
            {
                return (3, v, tfm);
            }

            var mStd = NetStandardTfmRegex().Match(tfm);
            if (mStd.Success && Version.TryParse(mStd.Groups[1].Value, out var vs))
            {
                return (2, vs, tfm);
            }

            var mFx = NetFrameworkTfmRegex().Match(tfm);
            if (mFx.Success)
            {
                var digits = mFx.Groups[1].Value;
                var major = digits[0] - '0';
                var minor = digits.Length > 1 ? int.Parse(digits[1..], CultureInfo.InvariantCulture) : 0;
                return (1, new Version(major, minor), tfm);
            }

            return (0, new Version(0, 0), tfm);
        }

        var symbols = project.ParseOptions?.PreprocessorSymbolNames ?? [];
        for (var major = 20; major >= 5; major--)
        {
            if (symbols.Contains($"NET{major}_0"))
            {
                return (3, new Version(major, 0), $"net{major}.0");
            }
        }

        if (symbols.Contains("NETSTANDARD2_1"))
        {
            return (2, new Version(2, 1), "netstandard2.1");
        }

        if (symbols.Contains("NETSTANDARD2_0"))
        {
            return (2, new Version(2, 0), "netstandard2.0");
        }

        return (0, new Version(0, 0), project.Name);
    }

    [GeneratedRegex(@"\(([^()]+)\)\s*$", RegexOptions.Compiled)]
    private static partial Regex TfmSuffixRegex();

    [GeneratedRegex(@"^net(\d+\.\d+)(?:-.+)?$", RegexOptions.Compiled)]
    private static partial Regex ModernNetTfmRegex();

    [GeneratedRegex(@"^netstandard(\d+\.\d+)$", RegexOptions.Compiled)]
    private static partial Regex NetStandardTfmRegex();

    [GeneratedRegex(@"^net(\d{2,3})$", RegexOptions.Compiled)]
    private static partial Regex NetFrameworkTfmRegex();
}
