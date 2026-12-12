using ReScribe.Core.Affirmations;
using ReScribe.Core.Caching;
using ReScribe.Core.Config;

namespace ReScribe.Core.Pipeline;

/// <summary>
/// Represents a finding that has been accepted for a specific member, identified by <paramref name="FindingId"/> and tied to the <paramref name="CodeHash"/> of the code it was evaluated against.
/// </summary>
/// <param name="FindingId">The identifier of the accepted finding.</param>
/// <param name="Member">The identifier of the member the finding applies to.</param>
/// <param name="Claim">The claim text that the finding asserts.</param>
/// <param name="CodeHash">The hash of the member code at the time the finding was accepted.</param>
/// <param name="Reason">
/// The optional justification for accepting the finding, or <see langword="null"/> if none was provided.
/// </param>
public sealed record AcceptedFindingResult(
    string FindingId,
    string Member,
    string Claim,
    string CodeHash,
    string? Reason);

/// <summary>
/// Represents the result of accepting findings into an affirmations file, identifying the target file and the findings that were accepted.
/// </summary>
/// <param name="AffirmationsFilePath">
/// The path of the affirmations file that the accepted findings were written to.
/// </param>
/// <param name="Accepted">The findings that were accepted during the run.</param>
public sealed record AcceptRunResult(
    string AffirmationsFilePath,
    IReadOnlyList<AcceptedFindingResult> Accepted);

/// <summary>
/// Resolves one or more pending finding IDs from the local ReScribe cache and records them as accepted affirmations in the affirmations file at <paramref name="affirmationsFilePath"/>. Resolution is all-or-nothing: no affirmations are written if any ID is empty, unknown, stale, or ambiguous. Throws <see cref="ArgumentNullException"/> if <paramref name="findingIds"/> is <see langword="null"/>, or <see cref="ArgumentException"/> if <paramref name="cacheDirectory"/> or <paramref name="affirmationsFilePath"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
public sealed class AcceptRunner
{
    /// <summary>
    /// Accepts the pending findings identified by <paramref name="findingIds"/> by recording an affirmation for each in the affirmations file at <paramref name="affirmationsFilePath"/>, then saves the file and increments the accepted-affirmations counter in the cache at <paramref name="cacheDirectory"/>. Finding IDs may be unique prefixes and are trimmed, and duplicate resolved findings are accepted once. All IDs are resolved before the affirmations file is modified, so a failure leaves it unchanged. Throws <see cref="ArgumentNullException"/> if <paramref name="findingIds"/> is <see langword="null"/>, or <see cref="ArgumentException"/> if <paramref name="cacheDirectory"/> or <paramref name="affirmationsFilePath"/> is <see langword="null"/>, empty, or white space. Throws <see cref="ConfigurationException"/> if <paramref name="findingIds"/> is empty, no cache exists at <paramref name="cacheDirectory"/>, or any ID is empty, unknown, or ambiguous.
    /// </summary>
    /// <param name="findingIds">
    /// The finding IDs or unique ID prefixes to accept. Must contain at least one entry.
    /// </param>
    /// <param name="reason">
    /// The optional justification recorded with each accepted affirmation. Stored as <see langword="null"/> when <see langword="null"/>, empty, or white space; otherwise trimmed.
    /// </param>
    /// <param name="cacheDirectory">
    /// The directory containing an existing local ReScribe cache. The run fails if no cache database exists there.
    /// </param>
    /// <param name="affirmationsFilePath">
    /// The path of the affirmations file to load, update, and save. Its code hashes are normalized to the sha256: form.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to observe during cache lookups, the affirmations save, and the counter update.
    /// </param>
    /// <returns>
    /// An <see cref="AcceptRunResult"/> containing the full path of the affirmations file and the findings accepted in this run.
    /// </returns>
    public async Task<AcceptRunResult> RunAsync(
        IReadOnlyList<string> findingIds,
        string? reason,
        string cacheDirectory,
        string affirmationsFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(findingIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(affirmationsFilePath);

        if (findingIds.Count == 0)
        {
            throw new ConfigurationException(
                "At least one <FINDING-ID> is required. Usage: rescribe accept <FINDING-ID>... [--reason TEXT]");
        }

        await using var cacheStore = await SqliteCacheStore.TryOpenExistingAsync(cacheDirectory, cancellationToken)
            .ConfigureAwait(false);

        if (cacheStore is null)
        {
            throw new ConfigurationException(
                $"No local ReScribe cache found at '{cacheDirectory}'. Run 'rescribe check' or 'rescribe update' first to generate finding IDs.");
        }

        // Resolve all requested finding IDs up front before mutating `.rescribe/affirmations.toml` (all-or-nothing).
        var resolved = new List<PendingFindingRecord>(findingIds.Count);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawId in findingIds)
        {
            var id = rawId.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ConfigurationException("Finding ID cannot be empty.");
            }

            var matches = await cacheStore.ResolvePendingFindingAsync(id, cancellationToken)
                .ConfigureAwait(false);

            if (matches.Count == 0)
            {
                throw new ConfigurationException(
                    $"Unknown or stale finding ID '{id}'. Re-run 'rescribe check' or 'rescribe update' to refresh finding IDs.");
            }

            if (matches.Count > 1)
            {
                var ids = string.Join(", ", matches.Select(m => m.FindingId));
                throw new ConfigurationException(
                    $"Ambiguous finding ID prefix '{id}' matches multiple findings ({ids}). Specify more characters.");
            }

            if (seenIds.Add(matches[0].FindingId))
            {
                resolved.Add(matches[0]);
            }
        }

        var store = AffirmationsStore.Load(affirmationsFilePath);
        var accepted = new List<AcceptedFindingResult>(resolved.Count);

        foreach (var rec in resolved)
        {
            var normalizedHash = AffirmationsStore.NormalizeCodeHash(rec.CodeHash);
            var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            store.Upsert(new AffirmationEntry(rec.MemberDocId, rec.ClaimText, normalizedHash, trimmedReason));
            accepted.Add(new AcceptedFindingResult(
                rec.FindingId,
                rec.MemberDocId,
                rec.ClaimText,
                normalizedHash,
                trimmedReason));
        }

        await store.SaveAsync(cancellationToken).ConfigureAwait(false);
        await cacheStore.IncrementCounterAsync(
            SqliteCacheStore.AffirmationsAcceptedCounterKey,
            accepted.Count,
            cancellationToken).ConfigureAwait(false);

        return new AcceptRunResult(store.FilePath, accepted);
    }
}
