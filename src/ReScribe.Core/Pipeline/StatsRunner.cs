using ReScribe.Core.Caching;

namespace ReScribe.Core.Pipeline;

public sealed record StatsRunResult(
    string CacheDirectory,
    bool CacheExisted,
    UsageStatsSnapshot Stats);

/// <summary>
/// Executes `rescribe stats`: reads local supervision and cache usage statistics from SQLite
/// without creating a database if none exists yet.
/// </summary>
public sealed class StatsRunner
{
    public async Task<StatsRunResult> RunAsync(
        string cacheDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        var fullDir = Path.GetFullPath(cacheDirectory);
        await using var store = await SqliteCacheStore.TryOpenExistingAsync(fullDir, cancellationToken)
            .ConfigureAwait(false);

        if (store is null)
        {
            return new StatsRunResult(
                fullDir,
                CacheExisted: false,
                new UsageStatsSnapshot(0, 0, 0, 0, 0, 0, 0));
        }

        var snapshot = await store.GetStatsAsync(cancellationToken).ConfigureAwait(false);
        return new StatsRunResult(fullDir, CacheExisted: true, snapshot);
    }
}
