using ReScribe.Core.Affirmations;
using ReScribe.Core.Caching;
using ReScribe.Core.Config;

namespace ReScribe.Core.Pipeline;

public sealed record AcceptedFindingResult(
    string FindingId,
    string Member,
    string Claim,
    string CodeHash,
    string? Reason);

public sealed record AcceptRunResult(
    string AffirmationsFilePath,
    IReadOnlyList<AcceptedFindingResult> Accepted);

/// <summary>
/// Resolves finding IDs (`f-&lt;8hex&gt;` or unique prefix) from local SQLite pending findings,
/// records deterministic committed affirmations in `.rescribe/affirmations.toml` (creating the
/// file only on first accept), and updates local `affirmations_accepted` telemetry.
/// </summary>
public sealed class AcceptRunner
{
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
