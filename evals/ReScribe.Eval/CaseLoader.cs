using ReScribe.Eval.Models;
using Tomlyn;
using Tomlyn.Model;

namespace ReScribe.Eval;

/// <summary>
/// Loads Problem 2 evaluation cases from `evals/cases/&lt;id&gt;/` and any `--extra-cases-dir` directories.
/// </summary>
public static class CaseLoader
{
    public static IReadOnlyList<EvalCaseDefinition> LoadAll(
        string primaryCasesDir,
        IEnumerable<string>? extraCasesDirs = null,
        string? caseFilter = null)
    {
        var dirsToScan = new List<string>();
        if (!string.IsNullOrWhiteSpace(primaryCasesDir))
        {
            dirsToScan.Add(Path.GetFullPath(primaryCasesDir));
        }

        if (extraCasesDirs is not null)
        {
            foreach (var extra in extraCasesDirs)
            {
                if (!string.IsNullOrWhiteSpace(extra))
                {
                    var fullExtra = Path.GetFullPath(extra);
                    if (!Directory.Exists(fullExtra))
                    {
                        throw new DirectoryNotFoundException($"Extra cases directory not found: '{fullExtra}'.");
                    }

                    dirsToScan.Add(fullExtra);
                }
            }
        }

        var loaded = new Dictionary<string, EvalCaseDefinition>(StringComparer.OrdinalIgnoreCase);

        foreach (var rootDir in dirsToScan)
        {
            if (!Directory.Exists(rootDir))
            {
                throw new DirectoryNotFoundException($"Cases directory not found: '{rootDir}'.");
            }

            foreach (var caseDir in Directory.EnumerateDirectories(rootDir).OrderBy(d => d, StringComparer.Ordinal))
            {
                var manifestPath = Path.Combine(caseDir, "case.toml");
                if (!File.Exists(manifestPath))
                {
                    continue;
                }

                var def = LoadSingleCase(caseDir, manifestPath);
                if (!string.IsNullOrWhiteSpace(caseFilter) &&
                    !def.Id.Contains(caseFilter, StringComparison.OrdinalIgnoreCase) &&
                    !def.Category.Contains(caseFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (loaded.ContainsKey(def.Id))
                {
                    throw new InvalidOperationException($"Duplicate evaluation case id '{def.Id}' found in '{caseDir}'.");
                }

                loaded[def.Id] = def;
            }
        }

        return loaded.Values
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public static EvalCaseDefinition LoadSingleCase(string caseDir, string manifestPath)
    {
        var tomlText = File.ReadAllText(manifestPath);
        var model = TomlSerializer.Deserialize<TomlTable>(tomlText)
            ?? throw new InvalidOperationException($"Failed to parse '{manifestPath}'.");

        var id = RequireString(model, "id", manifestPath);
        var kindStr = RequireString(model, "kind", manifestPath);
        var kind = kindStr.ToLowerInvariant() switch
        {
            "triplet" => EvalCaseKind.Triplet,
            "unverifiable" => EvalCaseKind.Unverifiable,
            "safe_edit" => EvalCaseKind.SafeEdit,
            _ => throw new InvalidOperationException($"Unsupported case kind '{kindStr}' in '{manifestPath}'.")
        };

        var category = GetOptionalString(model, "category") ?? kind.ToString();
        var memberName = RequireString(model, "member_name", manifestPath);
        var targetType = GetOptionalString(model, "target_type");

        var rPath = Path.Combine(caseDir, "R.cs");
        if (!File.Exists(rPath))
        {
            throw new FileNotFoundException($"Missing required R.cs for case '{id}'.", rPath);
        }

        var referenceSource = NormalizeLf(File.ReadAllText(rPath));
        string? refactoredSource = null;
        string? faultySource = null;

        if (kind == EvalCaseKind.Triplet)
        {
            var pPath = Path.Combine(caseDir, "P.cs");
            var fPath = Path.Combine(caseDir, "F.cs");
            if (!File.Exists(pPath))
            {
                throw new FileNotFoundException($"Missing required P.cs for triplet case '{id}'.", pPath);
            }

            if (!File.Exists(fPath))
            {
                throw new FileNotFoundException($"Missing required F.cs for triplet case '{id}'.", fPath);
            }

            refactoredSource = NormalizeLf(File.ReadAllText(pPath));
            faultySource = NormalizeLf(File.ReadAllText(fPath));
        }

        var plantedDefect = GetOptionalString(model, "planted_defect");
        var atomicClaims = GetOptionalStringArray(model, "atomic_claims");
        var sanityFakes = GetOptionalString(model, "sanity_fakes");
        var sanityTest = GetOptionalString(model, "sanity_test");
        var expectedContradictions = GetOptionalInt(model, "expected_contradictions", kind == EvalCaseKind.Triplet ? 0 : 0);
        var expectsEdits = GetOptionalBool(model, "expects_edits", kind == EvalCaseKind.SafeEdit);
        var expectedBehavior = GetOptionalString(model, "expected_behavior");
        var ignoredSections = GetOptionalStringArray(model, "ignored_sections");
        var mustPreserve = GetOptionalStringArray(model, "must_preserve");
        var mustContainAfterEdit = GetOptionalStringArray(model, "must_contain_after_edit");
        var mustNotContainAfterEdit = GetOptionalStringArray(model, "must_not_contain_after_edit");

        return new EvalCaseDefinition(
            Id: id,
            Kind: kind,
            Category: category,
            MemberName: memberName,
            TargetType: targetType,
            CaseDirectory: caseDir,
            ReferenceSource: referenceSource,
            RefactoredSource: refactoredSource,
            FaultySource: faultySource,
            PlantedDefect: plantedDefect,
            AtomicClaims: atomicClaims,
            SanityFakes: sanityFakes,
            SanityTest: sanityTest,
            ExpectedContradictions: expectedContradictions,
            ExpectsEdits: expectsEdits,
            ExpectedBehavior: expectedBehavior,
            IgnoredSections: ignoredSections,
            MustPreserve: mustPreserve,
            MustContainAfterEdit: mustContainAfterEdit,
            MustNotContainAfterEdit: mustNotContainAfterEdit);
    }

    private static string RequireString(TomlTable table, string key, string path)
    {
        if (!table.TryGetValue(key, out var val) || val is not string s || string.IsNullOrWhiteSpace(s))
        {
            throw new InvalidOperationException($"Missing required string key '{key}' in '{path}'.");
        }

        return s;
    }

    private static string? GetOptionalString(TomlTable table, string key) =>
        table.TryGetValue(key, out var val) && val is string s ? s : null;

    private static int GetOptionalInt(TomlTable table, string key, int fallback) =>
        table.TryGetValue(key, out var val) && val is long l ? (int)l : fallback;

    private static bool GetOptionalBool(TomlTable table, string key, bool fallback) =>
        table.TryGetValue(key, out var val) && val is bool b ? b : fallback;

    private static string[] GetOptionalStringArray(TomlTable table, string key)
    {
        if (!table.TryGetValue(key, out var val) || val is not TomlArray arr)
        {
            return [];
        }

        return arr.OfType<string>().ToArray();
    }

    private static string NormalizeLf(string text) => text.Replace("\r\n", "\n");
}
