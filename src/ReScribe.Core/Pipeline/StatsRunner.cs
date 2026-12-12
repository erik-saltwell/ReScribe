using ReScribe.Core.Caching;

namespace ReScribe.Core.Pipeline;

/// <summary>
/// Represents the result of a usage statistics run, including the cache directory used, whether the cache already existed before the run, and the resulting statistics snapshot.
/// </summary>
/// <param name="CacheDirectory">The path of the cache directory used by the run.</param>
/// <param name="CacheExisted">
/// <see langword="true"/> if the cache directory already existed before the run; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Stats">The usage statistics snapshot produced by the run.</param>
public sealed record StatsRunResult(
    string CacheDirectory,
    bool CacheExisted,
    UsageStatsSnapshot Stats);

/// <summary>
/// Reads usage statistics from the existing cache directory at <paramref name="cacheDirectory"/> without creating it. Returns a result that reports whether the cache existed and, when it does, its statistics snapshot. Throws <see cref="ArgumentException"/> if <paramref name="cacheDirectory"/> is <see langword="null"/>, empty, or whitespace.
/// </summary>
public sealed class StatsRunner
{
    /// <summary>
    /// Returns usage statistics for the cache database in <paramref name="cacheDirectory"/>, resolved to a full path. If no existing cache database is found there, the result reports <see cref="StatsRunResult.CacheExisted"/> as <see langword="false"/> with all counters set to zero, and no database is created. Throws <see cref="ArgumentException"/> if <paramref name="cacheDirectory"/> is <see langword="null"/>, empty, or white space.
    /// </summary>
    /// <param name="cacheDirectory">
    /// The cache directory to inspect. It is resolved to a full path, and the result reports that resolved path.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests while the cache is opened and statistics are read. Cancellation surfaces as <see cref="System.OperationCanceledException"/>.
    /// </param>
    /// <returns>
    /// A <see cref="StatsRunResult"/> containing the resolved cache directory, whether the cache already existed, and the aggregated usage statistics.
    /// </returns>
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
