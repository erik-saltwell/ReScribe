using ReScribe.Core.Caching;

namespace ReScribe.Core.Pipeline;

/// <summary>
/// Represents the outcome of a cache clean run, including the cache location and whether the cache existed and statistics were included.
/// </summary>
/// <param name="CacheDirectory">The path of the cache directory targeted by the clean run.</param>
/// <param name="CacheExisted">
/// <see langword="true"/> if the cache directory existed when the clean run was performed; otherwise, <see langword="false"/>.
/// </param>
/// <param name="IncludedStats">
/// <see langword="true"/> if statistics were included in the clean run result; otherwise, <see langword="false"/>.
/// </param>
public sealed record CleanRunResult(
    string CacheDirectory,
    bool CacheExisted,
    bool IncludedStats);

/// <summary>
/// Cleans an existing SQLite cache directory through <c>RunAsync</c>, reporting whether the cache existed and whether stats were included. The method resolves <c>cacheDirectory</c> to a full path and does not create a cache when none exists there. Throws <see cref="ArgumentNullException"/> if the directory is <see langword="null"/>, or <see cref="ArgumentException"/> if it is empty or whitespace.
/// </summary>
public sealed class CleanRunner
{
    /// <summary>
    /// Clears cached analysis data in the cache at <paramref name="cacheDirectory"/> when it exists, optionally including usage statistics and tracking data, and reports whether the cache was present. Throws <see cref="ArgumentException"/> if <paramref name="cacheDirectory"/> is <see langword="null"/>, empty, or white space.
    /// </summary>
    /// <param name="cacheDirectory">
    /// The cache directory to clean. It is resolved to a full path, which is reported in the returned result.
    /// </param>
    /// <param name="includeStats">
    /// <see langword="true"/> to also delete usage statistics and tracking data; otherwise, <see langword="false"/> to preserve them. Applied only when the cache exists.
    /// </param>
    /// <param name="cancellationToken">
    /// A token to cancel the clean operation while it is opening the store or executing cleanup commands.
    /// </param>
    /// <returns>
    /// A <see cref="CleanRunResult"/> containing the full cache directory path, whether the cache existed, and whether statistics were included.
    /// </returns>
    public async Task<CleanRunResult> RunAsync(
        string cacheDirectory,
        bool includeStats = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        var fullDir = Path.GetFullPath(cacheDirectory);
        await using var store = await SqliteCacheStore.TryOpenExistingAsync(fullDir, cancellationToken)
            .ConfigureAwait(false);

        if (store is null)
        {
            return new CleanRunResult(fullDir, CacheExisted: false, IncludedStats: includeStats);
        }

        await store.CleanAsync(includeStats, cancellationToken).ConfigureAwait(false);
        return new CleanRunResult(fullDir, CacheExisted: true, IncludedStats: includeStats);
    }
}
