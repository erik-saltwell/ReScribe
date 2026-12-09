using System.Text;
using ReScribe.Core.Analysis;
using ReScribe.Core.Config;
using ReScribe.Core.Editing;
using Tomlyn;
using Tomlyn.Model;

namespace ReScribe.Core.Affirmations;

/// <summary>
/// Represents a recorded affirmation that <paramref name="Claim"/> holds for the member identified by <paramref name="Member"/> at the code state identified by <paramref name="CodeHash"/>. Equality compares all four properties, including <paramref name="Reason"/>, and an omitted <paramref name="Reason"/> is <see langword="null"/>.
/// </summary>
/// <param name="Member">Identifier of the code member to which the claim applies.</param>
/// <param name="Claim">Statement asserted about the member.</param>
/// <param name="CodeHash">Hash of the member's code at the time the claim was affirmed.</param>
/// <param name="Reason">
/// Optional explanation for the claim, or <see langword="null"/> when none is supplied.
/// </param>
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
    /// <summary>
    /// Specifies the schema version number of the affirmations store format, currently <c>1</c>. Callers can compare this value against a persisted store's version to detect format compatibility.
    /// </summary>
    public const int CurrentSchemaVersion = 1;
    /// <summary>
    /// Specifies the repository-relative path, <c>.rescribe/affirmations.toml</c>, of the affirmations configuration file used by <see cref="AffirmationsStore"/>.
    /// </summary>
    public const string RelativePath = ".rescribe/affirmations.toml";

    private readonly string _filePath;
    private readonly List<AffirmationEntry> _entries;

    private AffirmationsStore(string filePath, List<AffirmationEntry> entries)
    {
        _filePath = Path.GetFullPath(filePath);
        _entries = entries;
        SortInPlace();
    }

    /// <summary>
    /// Gets the full absolute file path that backs this store, resolved from the path supplied when the store was created.
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Returns <see langword="true"/> if the file at the full path captured from the constructor's file path exists on disk at the time of access; otherwise <see langword="false"/>. The check is evaluated on each access and does not create or modify the file. Returns <see langword="false"/> if the path is invalid or the caller lacks permission to read the file, without throwing.
    /// </summary>
    public bool ExistsOnDisk => File.Exists(_filePath);

    /// <summary>
    /// Returns a read-only view of the affirmation entries held by this store, in the order maintained by the store's internal sort. The view reflects subsequent changes to the store's entries.
    /// </summary>
    public IReadOnlyList<AffirmationEntry> Entries => _entries;

    /// <summary>
    /// Resolves the canonical `.rescribe/affirmations.toml` path anchored beside `rescribe.toml`
    /// (or at the provided workspace/solution root when no `rescribe.toml` exists).
    /// </summary>
    /// <param name="configAnchorDirectory">
    /// The optional directory that anchors the <c>.rescribe</c> folder, typically the directory containing <c>rescribe.toml</c>. When it is <see langword="null" />, empty, or white space, <paramref name="workspaceRoot"/> is used instead.
    /// </param>
    /// <param name="workspaceRoot">
    /// The workspace or solution root directory used as the anchor when <paramref name="configAnchorDirectory"/> is <see langword="null" />, empty, or white space.
    /// </param>
    /// <returns>The full path to the <c>.rescribe/affirmations.toml</c> file.</returns>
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
    /// <param name="filePath">
    /// The path of the affirmations file. It is resolved to an absolute path; if the file does not exist, an empty store is returned.
    /// </param>
    /// <returns>
    /// A store containing the entries parsed from the file, or an empty in-memory store when the file does not exist.
    /// </returns>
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

    /// <summary>
    /// Parses the TOML text in <paramref name="tomlContent"/> into an <see cref="AffirmationsStore"/> whose entries are ordered by member and then by claim using ordinal comparison. The document must contain a <c>schema_version</c> equal to <see cref="CurrentSchemaVersion"/> and may contain only the top-level keys <c>schema_version</c> and <c>affirmation</c>. Each <c>affirmation</c> must be an array of tables whose entries contain only <c>member</c>, <c>claim</c>, <c>code_hash</c>, and optional <c>reason</c> keys. <c>member</c>, <c>claim</c>, and <c>code_hash</c> must be non-empty, non-whitespace strings. <c>claim</c> is normalized by collapsing whitespace runs, <c>code_hash</c> is normalized with a lowercase <c>sha256:</c> prefix, and <c>reason</c> is trimmed or becomes <see langword="null"/> when empty or whitespace-only. Throws <see cref="ConfigurationException"/> if the TOML is malformed or empty, the schema version is missing or unsupported, an unknown key is present, <c>affirmation</c> is not an array of tables, a required string is missing or blank, or <c>reason</c> is not a string.
    /// </summary>
    /// <param name="tomlContent">
    /// The TOML document text to parse. Malformed or empty content causes a <see cref="ConfigurationException"/> to be thrown.
    /// </param>
    /// <param name="filePath">
    /// The source file path used in error messages and resolved to an absolute path on the returned store.
    /// </param>
    /// <returns>
    /// A new <see cref="AffirmationsStore"/> containing the validated affirmation entries from the document, or an empty store when no <c>affirmation</c> entries are present.
    /// </returns>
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

    /// <summary>
    /// Returns <see langword="true"/> if any stored affirmation entry has a <c>Member</c> value that matches <paramref name="memberDocId"/> using ordinal, case-sensitive comparison; otherwise, <see langword="false"/>. Returns <see langword="false"/> when no entries are stored. Does not modify the store.
    /// </summary>
    /// <param name="memberDocId">
    /// The documentation identifier of the member to search for. A <see langword="null"/> value matches only entries whose member is <see langword="null"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if at least one entry matches <paramref name="memberDocId"/>; otherwise, <see langword="false"/>.
    /// </returns>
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
    /// <param name="memberDocId">
    /// The documentation identifier of the code member whose expired affirmations are collected. Compared using ordinal equality against each entry's member identifier.
    /// </param>
    /// <param name="currentCodeHash">
    /// The current code hash of the member, normalized before comparison with each entry's recorded code hash. Entries whose normalized hash differs are treated as expired.
    /// </param>
    /// <returns>
    /// The reasons from expired affirmations, each prefixed with the affirmed claim, joined into a single string; or null when no expired affirmation with a non-empty reason exists.
    /// </returns>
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
    /// <param name="entry">The affirmation to insert or update. Must not be null.</param>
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
    /// <param name="memberStillExists">
    /// A delegate that returns <see langword="true"/> if a member with the given identifier still exists. Affirmation entries for which it returns <see langword="false"/> are removed.
    /// </param>
    /// <returns>The number of pruned entries that were removed from the store.</returns>
    public int PruneDeadMembers(Func<string, bool> memberStillExists)
    {
        ArgumentNullException.ThrowIfNull(memberStillExists);
        var before = _entries.Count;
        _entries.RemoveAll(e => !memberStillExists(e.Member));
        return before - _entries.Count;
    }

    /// <summary>
    /// Sorts the stored entries in place by <c>Member</c>, then <c>Claim</c>, using ordinal comparison, and returns them as a TOML document beginning with <c>schema_version = 1</c> followed by one <c>[[affirmation]]</c> table per entry. Each table emits <c>member</c>, <c>claim</c>, and <c>code_hash</c> (normalized via <see cref="NormalizeCodeHash(string)"/>) as escaped basic strings, and emits <c>reason</c> only when the entry's reason is neither <see langword="null"/> nor whitespace-only. Does not modify the store's state beyond the sort order.
    /// </summary>
    /// <returns>
    /// The TOML document text, using <c>\n</c> line endings, with a blank line preceding each affirmation table.
    /// </returns>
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

    /// <summary>
    /// Writes the store's TOML document, produced by formatting the current entries, to the file path supplied at construction. Creates the parent directory if it does not exist and atomically replaces the target file, using the existing file's byte order mark encoding or UTF-8 without a byte order mark when the file is absent. Sorts the stored entries in place by Member and then Claim using ordinal comparison. Propagates exceptions from directory creation and file writing, including <see cref="System.IO.IOException"/> and <see cref="System.UnauthorizedAccessException"/>.
    /// </summary>
    /// <param name="cancellationToken">
    /// Token forwarded to the file write and flush operations. Cancellation is observed during the write and is not applied to directory creation.
    /// </param>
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

    /// <summary>
    /// Trims leading and trailing whitespace from <paramref name="rawHash"/>, removes a leading "sha256:" prefix matched case-insensitively, and returns the remainder lowercased using invariant culture with the canonical "sha256:" prefix. A value without the prefix is prefixed as-is after lowercasing. Input is not validated for hexadecimal content or length.
    /// </summary>
    /// <param name="rawHash">
    /// The hash text to normalize, optionally including a case-insensitive "sha256:" prefix and surrounding whitespace.
    /// </param>
    /// <returns>
    /// The normalized hash in the form <c>sha256:</c> followed by the lowercase invariant-culture hash text.
    /// </returns>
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
