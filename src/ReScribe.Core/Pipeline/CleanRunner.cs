using ReScribe.Core.Caching;

namespace ReScribe.Core.Pipeline;

public sealed record CleanRunResult(
    string CacheDirectory,
    bool CacheExisted,
    bool IncludedStats);

/// <summary>
/// Executes `rescribe clean [--all]`: clears cached analysis entries and pending findings while
/// preserving local supervision statistics unless `--all` is specified.
/// </summary>
public sealed class CleanRunner
{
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
