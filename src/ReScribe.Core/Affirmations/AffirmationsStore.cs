using System.Text;
using ReScribe.Core.Analysis;
using ReScribe.Core.Config;
using ReScribe.Core.Editing;
using Tomlyn;
using Tomlyn.Model;

namespace ReScribe.Core.Affirmations;

public sealed record AffirmationEntry(
    string Member,
    string Claim,
    string CodeHash,
    string? Reason = null);

/// <summary>
/// Manages committed developer affirmations stored in `.rescribe/affirmations.toml` (Functional Spec §2.3, §7.4):
/// - Anchored at the workspace root (next to `rescribe.toml`, or workspace/solution root when absent).
/// - Never created on disk until the first `rescribe accept`.
/// - TOML `schema_version = 1` with `[[affirmation]]` sorted deterministically by `(member, claim)` and
///   zero volatile fields (no timestamps, usernames, or line numbers).
/// - Exact matching on `(member, normalizedClaim, code_hash)`; expired affirmations feed their recorded
///   `reason` into `ContextPacketBuilder`; dead members are pruned on full `update`.
/// </summary>
public sealed class AffirmationsStore
{
    public const int CurrentSchemaVersion = 1;
    public const string RelativePath = ".rescribe/affirmations.toml";

    private readonly string _filePath;
    private readonly List<AffirmationEntry> _entries;

    private AffirmationsStore(string filePath, List<AffirmationEntry> entries)
    {
        _filePath = Path.GetFullPath(filePath);
        _entries = entries;
        SortInPlace();
    }

    public string FilePath => _filePath;

    public bool ExistsOnDisk => File.Exists(_filePath);

    public IReadOnlyList<AffirmationEntry> Entries => _entries;

    /// <summary>
    /// Resolves the canonical `.rescribe/affirmations.toml` path anchored beside `rescribe.toml`
    /// (or at the provided workspace/solution root when no `rescribe.toml` exists).
    /// </summary>
    public static string ResolveFilePath(string? configAnchorDirectory, string workspaceRoot)
    {
        var anchor = !string.IsNullOrWhiteSpace(configAnchorDirectory)
            ? configAnchorDirectory
            : workspaceRoot;
        return Path.Combine(Path.GetFullPath(anchor), ".rescribe", "affirmations.toml");
    }

    /// <summary>
    /// Loads `.rescribe/affirmations.toml` if present, or returns an empty in-memory store without
    /// creating any files on disk.
    /// </summary>
    public static AffirmationsStore Load(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            return new AffirmationsStore(fullPath, []);
        }

        var content = File.ReadAllText(fullPath, Encoding.UTF8);
        return Parse(content, fullPath);
    }

    public static AffirmationsStore Parse(string tomlContent, string filePath)
    {
        TomlTable table;
        try
        {
            table = TomlSerializer.Deserialize<TomlTable>(tomlContent)
                ?? throw new ConfigurationException(
                    $"Failed to parse affirmations file '{filePath}': empty TOML document.",
                    filePath);
        }
        catch (ConfigurationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ConfigurationException(
                $"Malformed TOML in affirmations file '{filePath}': {ex.Message}",
                filePath);
        }

        if (!table.TryGetValue("schema_version", out var svObj) || svObj is not long sv || sv != CurrentSchemaVersion)
        {
            throw new ConfigurationException(
                $"Unsupported or missing 'schema_version' in '{filePath}'. Expected schema_version = {CurrentSchemaVersion}.",
                filePath);
        }

        foreach (var key in table.Keys)
        {
            if (key is not ("schema_version" or "affirmation"))
            {
                throw new ConfigurationException(
                    $"Unknown top-level key '{key}' in affirmations file '{filePath}'.",
                    filePath);
            }
        }

        var entries = new List<AffirmationEntry>();
        if (table.TryGetValue("affirmation", out var affObj))
        {
            if (affObj is not TomlTableArray arr)
            {
                throw new ConfigurationException(
                    $"'affirmation' in '{filePath}' must be a TOML array of tables ([[affirmation]]).",
                    filePath);
            }

            foreach (var item in arr)
            {
                foreach (var k in item.Keys)
                {
                    if (k is not ("member" or "claim" or "code_hash" or "reason"))
                    {
                        throw new ConfigurationException(
                            $"Unknown key '{k}' in [[affirmation]] entry in '{filePath}'.",
                            filePath);
                    }
                }

                var member = RequireNonEmptyString(item, "member", filePath);
                var claim = RequireNonEmptyString(item, "claim", filePath);
                var codeHash = NormalizeCodeHash(RequireNonEmptyString(item, "code_hash", filePath));
                string? reason = null;
                if (item.TryGetValue("reason", out var reasonObj))
                {
                    if (reasonObj is not string rStr)
                    {
                        throw new ConfigurationException(
                            $"'reason' in [[affirmation]] entry in '{filePath}' must be a string.",
                            filePath);
                    }

                    reason = string.IsNullOrWhiteSpace(rStr) ? null : rStr.Trim();
                }

                entries.Add(new AffirmationEntry(member, FindingIdGenerator.NormalizeClaimText(claim), codeHash, reason));
            }
        }

        return new AffirmationsStore(filePath, entries);
    }

    public bool HasAnyForMember(string memberDocId) =>
        _entries.Any(e => string.Equals(e.Member, memberDocId, StringComparison.Ordinal));

    /// <summary>
    /// Returns true when an active affirmation matches `(member, normalizedClaim, currentCodeHash)` exactly.
    /// </summary>
    public bool IsAffirmed(string memberDocId, string? claimText, string currentCodeHash)
    {
        if (string.IsNullOrWhiteSpace(claimText))
        {
            return false;
        }

        var normalizedClaim = FindingIdGenerator.NormalizeClaimText(claimText);
        var normalizedHash = NormalizeCodeHash(currentCodeHash);

        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Member, memberDocId, StringComparison.Ordinal) &&
                string.Equals(FindingIdGenerator.NormalizeClaimText(entry.Claim), normalizedClaim, StringComparison.Ordinal) &&
                string.Equals(NormalizeCodeHash(entry.CodeHash), normalizedHash, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns combined developer-recorded reasons from expired affirmations on <paramref name="memberDocId"/>
    /// (entries whose `code_hash` no longer matches <paramref name="currentCodeHash"/>), to be injected
    /// into the analysis context packet when re-evaluating the changed member.
    /// </summary>
    public string? GetExpiredAffirmationReason(string memberDocId, string currentCodeHash)
    {
        var normalizedHash = NormalizeCodeHash(currentCodeHash);
        var reasons = new List<string>();

        foreach (var entry in _entries)
        {
            if (!string.Equals(entry.Member, memberDocId, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(NormalizeCodeHash(entry.CodeHash), normalizedHash, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(entry.Reason))
            {
                reasons.Add($"Previously affirmed claim \"{entry.Claim}\": {entry.Reason}");
            }
        }

        return reasons.Count == 0 ? null : string.Join("\n", reasons);
    }

    /// <summary>
    /// Inserts or updates an affirmation for `(entry.Member, normalizedClaim)` and maintains deterministic
    /// ordinal sorting by `(member, claim)`.
    /// </summary>
    public void Upsert(AffirmationEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var normalizedClaim = FindingIdGenerator.NormalizeClaimText(entry.Claim);
        var normalizedHash = NormalizeCodeHash(entry.CodeHash);
        var trimmedReason = string.IsNullOrWhiteSpace(entry.Reason) ? null : entry.Reason.Trim();
        var canonical = new AffirmationEntry(entry.Member, normalizedClaim, normalizedHash, trimmedReason);

        var existingIdx = _entries.FindIndex(e =>
            string.Equals(e.Member, canonical.Member, StringComparison.Ordinal) &&
            string.Equals(FindingIdGenerator.NormalizeClaimText(e.Claim), canonical.Claim, StringComparison.Ordinal));

        if (existingIdx >= 0)
        {
            _entries[existingIdx] = canonical;
        }
        else
        {
            _entries.Add(canonical);
        }

        SortInPlace();
    }

    /// <summary>
    /// Removes affirmations for members that no longer exist according to <paramref name="memberStillExists"/>.
    /// Returns the count of pruned entries.
    /// </summary>
    public int PruneDeadMembers(Func<string, bool> memberStillExists)
    {
        ArgumentNullException.ThrowIfNull(memberStillExists);
        var before = _entries.Count;
        _entries.RemoveAll(e => !memberStillExists(e.Member));
        return before - _entries.Count;
    }

    public string FormatToml()
    {
        SortInPlace();
        var sb = new StringBuilder();
        sb.Append("schema_version = ").Append(CurrentSchemaVersion).Append('\n');

        foreach (var entry in _entries)
        {
            sb.Append('\n');
            sb.Append("[[affirmation]]\n");
            sb.Append("member = ").Append(EscapeTomlString(entry.Member)).Append('\n');
            sb.Append("claim = ").Append(EscapeTomlString(entry.Claim)).Append('\n');
            sb.Append("code_hash = ").Append(EscapeTomlString(NormalizeCodeHash(entry.CodeHash))).Append('\n');
            if (!string.IsNullOrWhiteSpace(entry.Reason))
            {
                sb.Append("reason = ").Append(EscapeTomlString(entry.Reason)).Append('\n');
            }
        }

        return sb.ToString();
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var content = FormatToml();
        await AtomicFileWriter.WriteAtomicAsync(_filePath, content, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    public static string NormalizeCodeHash(string rawHash)
    {
        var trimmed = rawHash.Trim();
        return trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? "sha256:" + trimmed[7..].ToLowerInvariant()
            : "sha256:" + trimmed.ToLowerInvariant();
    }

    private void SortInPlace()
    {
        _entries.Sort((a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(a.Member, b.Member);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Claim, b.Claim);
        });
    }

    private static string RequireNonEmptyString(TomlTable table, string key, string filePath)
    {
        if (!table.TryGetValue(key, out var val) || val is not string s || string.IsNullOrWhiteSpace(s))
        {
            throw new ConfigurationException(
                $"Missing or invalid '{key}' in [[affirmation]] entry in '{filePath}'.",
                filePath);
        }

        return s;
    }

    private static string EscapeTomlString(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\b': sb.Append("\\b"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\f': sb.Append("\\f"); break;
                case '\r': sb.Append("\\r"); break;
                default:
                    if (ch < 0x20)
                    {
                        sb.Append($"\\u{(int)ch:x4}");
                    }
                    else
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
