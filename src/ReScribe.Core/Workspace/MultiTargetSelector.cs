using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace ReScribe.Core.Workspace;

public sealed partial class MultiTargetSelector
{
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
