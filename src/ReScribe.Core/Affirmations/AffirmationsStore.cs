using System.Text;
using ReScribe.Core.Analysis;
using ReScribe.Core.Config;
using ReScribe.Core.Editing;
using Tomlyn;
using Tomlyn.Model;

namespace ReScribe.Core.Affirmations;

/// <summary>
/// Represents an affirmation that a stated <paramref name="Claim"/> about a member holds for the code identified by <paramref name="CodeHash"/>, with an optional justification.
/// </summary>
/// <param name="Member">The identifier of the member the affirmation applies to.</param>
/// <param name="Claim">The statement asserted about the member.</param>
/// <param name="CodeHash">The hash of the member's code that the claim was affirmed against.</param>
/// <param name="Reason">
/// The optional justification for the claim, or <see langword="null"/> when none is provided.
/// </param>
public sealed record AffirmationEntry(
    string Member,
    string Claim,
    string CodeHash,
    string? Reason = null);

/// <summary>
/// Represents an affirmations file at a caller-supplied path (conventionally <c>.rescribe/affirmations.toml</c>; see <see cref="ResolveFilePath"/>), loading, parsing, validating, querying, mutating, and saving <see cref="AffirmationEntry"/> records that tie a member's claim to the hash of its code. Entries are kept sorted by member and then claim, and loading or parsing throws <see cref="ConfigurationException"/> for a missing or unsupported <c>schema_version</c>, unknown keys, or malformed entries.
/// </summary>
public sealed class AffirmationsStore
{
    /// <summary>
    /// Specifies the schema version number of the affirmations store format that this version of <see cref="AffirmationsStore"/> reads and writes.
    /// </summary>
    public const int CurrentSchemaVersion = 1;
    /// <summary>
    /// Relative path, from a repository root, of the TOML file that stores affirmations for <see cref="AffirmationsStore"/>.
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
    /// Gets the full path of the file that <see cref="AffirmationsStore"/> persists its entries to, as normalized by <see cref="System.IO.Path.GetFullPath(string)"/> when the store was created.
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Indicates whether the file at the full path captured at construction currently exists on disk. Returns <see langword="false"/> if the path is invalid or the caller lacks read permission to it.
    /// </summary>
    public bool ExistsOnDisk => File.Exists(_filePath);

    /// <summary>
    /// Returns a read-only view of the affirmation entries held by this store, in the order maintained by the store.
    /// </summary>
    public IReadOnlyList<AffirmationEntry> Entries => _entries;

    /// <summary>
    /// Resolves the absolute path of the affirmations TOML file located in a <c>.rescribe</c> directory beneath the config anchor directory, or beneath <paramref name="workspaceRoot"/> when the anchor is <see langword="null"/> or whitespace. The method does not verify that the file or directory exists.
    /// </summary>
    /// <param name="configAnchorDirectory">
    /// Preferred base directory for resolving the file path. When <see langword="null"/>, empty, or whitespace-only, <paramref name="workspaceRoot"/> is used instead.
    /// </param>
    /// <param name="workspaceRoot">
    /// Fallback base directory used when <paramref name="configAnchorDirectory"/> is not usable.
    /// </param>
    /// <returns>
    /// The full path of the <c>affirmations.toml</c> file within the <c>.rescribe</c> subdirectory of the resolved base directory.
    /// </returns>
    public static string ResolveFilePath(string? configAnchorDirectory, string workspaceRoot)
    {
        var anchor = !string.IsNullOrWhiteSpace(configAnchorDirectory)
            ? configAnchorDirectory
            : workspaceRoot;
        return Path.Combine(Path.GetFullPath(anchor), ".rescribe", "affirmations.toml");
    }

    /// <summary>
    /// Reads the affirmations file at <paramref name="filePath"/> as UTF-8 and parses it into a store, or returns an empty store bound to the full path when the file does not exist. Throws <see cref="ConfigurationException"/> if the file content cannot be parsed as a valid affirmations file.
    /// </summary>
    /// <param name="filePath">
    /// The path of the affirmations file to load. Relative paths are resolved to their full path, which is stored on the returned store.
    /// </param>
    /// <returns>The store parsed from the file contents, or an empty store if the file does not exist.</returns>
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
    /// Parses the TOML text of an affirmations file into an <see cref="AffirmationsStore"/> whose entries are sorted by member and then by claim using ordinal comparison. Throws <see cref="ConfigurationException"/> if the content is empty or malformed TOML, <c>schema_version</c> is missing or not <see cref="CurrentSchemaVersion"/>, an unknown top-level or <c>[[affirmation]]</c> key is present, or an affirmation entry lacks a non-empty <c>member</c>, <c>claim</c>, or <c>code_hash</c>, or has a non-string <c>reason</c>.
    /// </summary>
    /// <param name="tomlContent">
    /// The TOML text to parse. Each <c>[[affirmation]]</c> entry has its <c>code_hash</c> normalized and its <c>claim</c> whitespace-normalized, and a blank <c>reason</c> is stored as <see langword="null"/>.
    /// </param>
    /// <param name="filePath">
    /// The path of the source file, used in error messages and stored as the full path of the resulting store.
    /// </param>
    /// <returns>A new <see cref="AffirmationsStore"/> containing the parsed entries and the full file path.</returns>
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
    /// Returns <see langword="true"/> if the store contains at least one affirmation entry whose member identifier matches <paramref name="memberDocId"/> using ordinal, case-sensitive comparison.
    /// </summary>
    /// <param name="memberDocId">
    /// The member documentation identifier to match against each entry's member identifier.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if at least one stored entry has a member identifier equal to <paramref name="memberDocId"/>; otherwise, <see langword="false"/>.
    /// </returns>
    public bool HasAnyForMember(string memberDocId) =>
        _entries.Any(e => string.Equals(e.Member, memberDocId, StringComparison.Ordinal));

    /// <summary>
    /// Returns <see langword="true"/> when a stored affirmation exists for <paramref name="memberDocId"/> whose normalized claim text matches <paramref name="claimText"/> and whose normalized code hash matches <paramref name="currentCodeHash"/>. Returns <see langword="false"/> when <paramref name="claimText"/> is <see langword="null"/>, empty, or whitespace-only.
    /// </summary>
    /// <param name="memberDocId">
    /// The documentation identifier of the member to check; matched by ordinal comparison.
    /// </param>
    /// <param name="claimText">The claim to look up; compared after whitespace normalization.</param>
    /// <param name="currentCodeHash">
    /// The current hash of the member's code; compared after normalization to the <c>sha256:</c> form, ignoring case and surrounding whitespace.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if a matching affirmation is stored; otherwise, <see langword="false"/>.
    /// </returns>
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
    /// Returns the reasons of previously affirmed claims for <paramref name="memberDocId"/> whose recorded code hash differs from <paramref name="currentCodeHash"/>, one per line, or <see langword="null"/> if none qualify. Hashes are compared after normalization, and entries without a reason are excluded.
    /// </summary>
    /// <param name="memberDocId">
    /// The documentation identifier of the member whose affirmation entries are evaluated, compared by ordinal equality.
    /// </param>
    /// <param name="currentCodeHash">
    /// The current hash of the member's code, normalized before comparison against each entry's recorded hash.
    /// </param>
    /// <returns>
    /// A newline-separated list of entries formatted as <c>Previously affirmed claim "{claim}": {reason}</c>, or <see langword="null"/> when no stale entry with a non-whitespace reason exists.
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
    /// Inserts <paramref name="entry"/> into the store or replaces the existing entry with the same member and normalized claim text, storing a canonical copy with a normalized code hash, trimmed reason, and normalized claim text, then keeps the entries sorted. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="entry">
    /// The affirmation to add or replace. Its code hash is normalized to the <c>sha256:</c> form, its reason is trimmed and stored as <see langword="null"/> when empty or whitespace-only, and its claim is normalized before matching by member and claim.
    /// </param>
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
    /// Removes every affirmation entry whose <c>Member</c> value makes <paramref name="memberStillExists"/> return <see langword="false"/>, and keeps the remaining entries. Throws <see cref="ArgumentNullException"/> if <paramref name="memberStillExists"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="memberStillExists">
    /// Predicate invoked with each entry's member name. Entries for which it returns <see langword="false"/> are removed.
    /// </param>
    /// <returns>The number of entries removed.</returns>
    public int PruneDeadMembers(Func<string, bool> memberStillExists)
    {
        ArgumentNullException.ThrowIfNull(memberStillExists);
        var before = _entries.Count;
        _entries.RemoveAll(e => !memberStillExists(e.Member));
        return before - _entries.Count;
    }

    /// <summary>
    /// Serializes the stored affirmations, sorted by member and then claim using ordinal comparison, as a TOML document with a <c>schema_version</c> header followed by one <c>[[affirmation]]</c> table per entry. Each member, claim, and normalized code hash is written as an escaped TOML string, and <c>reason</c> is written only when it is not null, empty, or whitespace-only.
    /// </summary>
    /// <returns>The TOML document text, using <c>\n</c> line endings.</returns>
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
    /// Writes the current affirmations to the store's file as TOML, creating the parent directory if it does not exist and replacing any existing file atomically.
    /// </summary>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests during the write operation.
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
    /// Trims leading and trailing whitespace from <paramref name="rawHash"/>, lowercases the hash value using invariant culture, and ensures the result begins with the <c>sha256:</c> prefix, treating an existing prefix case-insensitively.
    /// </summary>
    /// <param name="rawHash">The hash value to normalize, with or without a <c>sha256:</c> prefix.</param>
    /// <returns>The normalized hash in the form <c>sha256:</c> followed by the lowercase hash value.</returns>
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
