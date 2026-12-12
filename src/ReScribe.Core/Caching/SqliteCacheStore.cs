using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace ReScribe.Core.Caching;

/// <summary>
/// Specifies the cache access policy for an operation: <c>ReadWrite</c> uses the cache normally, <c>ForceRefresh</c> requests a refreshed value, and <c>Disabled</c> turns cache use off.
/// </summary>
public enum CacheAccessMode
{
    /// <summary>Indicates that cache entries can be both read from and written to.</summary>
    ReadWrite,
    /// <summary>
    /// Specifies a cache access mode that requests a refresh of the cached value rather than reuse of an existing entry.
    /// </summary>
    ForceRefresh,
    /// <summary>
    /// Indicates that cache lookups and writes are bypassed, so every request is served without reading from or storing to the cache.
    /// </summary>
    Disabled
}

/// <summary>
/// Represents a pending analysis finding awaiting persistence, identified by <paramref name="FindingId"/> and scoped to a member and source file by <paramref name="MemberDocId"/> and <paramref name="FilePath"/>.
/// </summary>
/// <param name="FindingId">The unique identifier of the finding.</param>
/// <param name="MemberDocId">The documentation ID of the member the finding applies to.</param>
/// <param name="ClaimText">The text of the claim made by the finding.</param>
/// <param name="CodeHash">The hash of the member source code the finding was produced from.</param>
/// <param name="FilePath">The path of the source file containing the member.</param>
public sealed record PendingFindingRecord(
    string FindingId,
    string MemberDocId,
    string ClaimText,
    string CodeHash,
    string FilePath);

/// <summary>Represents the summary counters and completion state of a single usage analysis run.</summary>
/// <param name="Command">The name of the command that produced the run.</param>
/// <param name="FilesChecked">The number of files checked during the run.</param>
/// <param name="MembersAnalyzed">The number of members analyzed during the run.</param>
/// <param name="CacheHits">The number of members whose analysis was satisfied from the cache.</param>
/// <param name="ReviewItems">The number of review items produced by the run.</param>
/// <param name="Completed">
/// <see langword="true"/> if the run finished; otherwise, <see langword="false"/>.
/// </param>
public sealed record UsageRunRecord(
    string Command,
    int FilesChecked,
    int MembersAnalyzed,
    int CacheHits,
    int ReviewItems,
    bool Completed);

/// <summary>
/// Immutable snapshot of aggregate usage counters for documentation generation runs. Derived rates are available through <see cref="CacheHitRate"/>, <see cref="AvgReviewItemsPerRun"/>, and <see cref="ManualEditRate"/>.
/// </summary>
/// <param name="TotalRuns">The total number of generation runs recorded.</param>
/// <param name="MembersEvaluated">The total number of members evaluated across all runs.</param>
/// <param name="CacheHits">The number of member evaluations satisfied from the cache.</param>
/// <param name="TotalReviewItems">The total number of review items produced across all runs.</param>
/// <param name="AffirmationsAccepted">The number of affirmations accepted.</param>
/// <param name="GeneratedDocsTracked">The number of generated documentation entries being tracked.</param>
/// <param name="ManuallyEditedWithoutCodeChange">
/// The number of tracked generated documentation entries manually edited without a corresponding code change.
/// </param>
public sealed record UsageStatsSnapshot(
    long TotalRuns,
    long MembersEvaluated,
    long CacheHits,
    long TotalReviewItems,
    long AffirmationsAccepted,
    long GeneratedDocsTracked,
    long ManuallyEditedWithoutCodeChange)
{
    /// <summary>
    /// Returns the ratio of <see cref="CacheHits"/> to <see cref="MembersEvaluated"/>, or <c>0.0</c> when <see cref="MembersEvaluated"/> is zero or negative.
    /// </summary>
    public double CacheHitRate => MembersEvaluated > 0
        ? (double)CacheHits / MembersEvaluated
        : 0.0;

    /// <summary>
    /// Gets the average number of review items per run, computed as <see cref="TotalReviewItems"/> divided by <see cref="TotalRuns"/>, or <c>0.0</c> when <see cref="TotalRuns"/> is not greater than zero.
    /// </summary>
    public double AvgReviewItemsPerRun => TotalRuns > 0
        ? (double)TotalReviewItems / TotalRuns
        : 0.0;

    /// <summary>
    /// Returns the fraction of tracked generated docs that were manually edited without a code change, or <c>0.0</c> when no generated docs have been tracked.
    /// </summary>
    public double ManualEditRate => GeneratedDocsTracked > 0
        ? (double)ManuallyEditedWithoutCodeChange / GeneratedDocsTracked
        : 0.0;
}

/// <summary>
/// SQLite-backed store for ReScribe's analysis cache, pending findings, usage statistics, and generated-doc tracking, created via <see cref="OpenAsync(string, CacheAccessMode, CancellationToken)"/> or <see cref="TryOpenExistingAsync(string, CancellationToken)"/>. Stores data in <see cref="DatabaseFileName"/> within the cache directory, and all operations are no-ops when <see cref="Mode"/> is <see cref="CacheAccessMode.Disabled"/>.
/// </summary>
public sealed class SqliteCacheStore : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// The file name of the SQLite database used by <see cref="SqliteCacheStore"/> to persist cache entries, relative to the store's configured cache directory.
    /// </summary>
    public const string DatabaseFileName = "cache.db";
    /// <summary>
    /// The file name <c>.gitignore</c> used to exclude the cache store's database files from source control.
    /// </summary>
    public const string GitIgnoreFileName = ".gitignore";
    /// <summary>
    /// Specifies the schema version identifier that <see cref="SqliteCacheStore"/> writes to and expects in its SQLite cache database.
    /// </summary>
    public const int CurrentSchemaVersion = 1;
    /// <summary>
    /// Identifies the counter row in the SQLite cache store that tracks the number of accepted affirmations.
    /// </summary>
    public const string AffirmationsAcceptedCounterKey = "affirmations_accepted";

    private const string SelfIgnoringGitIgnoreContent = "# Automatically created by ReScribe.\n*\n";

    private readonly string _cacheDirectory;
    private readonly string _databasePath;
    private readonly CacheAccessMode _mode;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> _trackedMemberIds = new(StringComparer.Ordinal);
    private SqliteConnection? _connection;
    private bool _disposed;

    private SqliteCacheStore(string cacheDirectory, CacheAccessMode mode)
    {
        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        _databasePath = Path.Combine(_cacheDirectory, DatabaseFileName);
        _mode = mode;
    }

    /// <summary>
    /// Gets the full path of the directory that contains the cache database, as resolved when the store was created.
    /// </summary>
    public string CacheDirectory => _cacheDirectory;

    /// <summary>
    /// Gets the full path of the SQLite database file backing this cache store, which is the database file located within the full cache directory path supplied when the store was created.
    /// </summary>
    public string DatabasePath => _databasePath;

    /// <summary>
    /// Gets the <see cref="CacheAccessMode"/> that this store was opened with, which controls whether it permits reads only or both reads and writes.
    /// </summary>
    public CacheAccessMode Mode => _mode;

    /// <summary>
    /// Opens a <see cref="SqliteCacheStore"/> rooted at <paramref name="cacheDirectory"/>. When <paramref name="mode"/> is not <c>CacheAccessMode.Disabled</c>, it creates the directory, writes a self-ignoring git ignore file, opens the SQLite database, and ensures the schema exists. Throws <see cref="ArgumentNullException"/> if <paramref name="cacheDirectory"/> is <see langword="null"/>, or <see cref="ArgumentException"/> if it is empty or whitespace.
    /// </summary>
    /// <param name="cacheDirectory">
    /// Directory that holds the cache database. It is resolved to an absolute path.
    /// </param>
    /// <param name="mode">
    /// Access mode for the store. <c>CacheAccessMode.Disabled</c> skips all file and database initialization.
    /// </param>
    /// <param name="cancellationToken">
    /// Token that cancels the initialization I/O and database operations performed when the store is initialized.
    /// </param>
    /// <returns>The opened cache store.</returns>
    public static async Task<SqliteCacheStore> OpenAsync(
        string cacheDirectory,
        CacheAccessMode mode = CacheAccessMode.ReadWrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        var store = new SqliteCacheStore(cacheDirectory, mode);
        if (mode != CacheAccessMode.Disabled)
        {
            await store.InitializeAsync(cancellationToken).ConfigureAwait(false);
        }

        return store;
    }

    /// <summary>
    /// Opens the existing cache database in <paramref name="cacheDirectory"/> for read-write access and initializes the schema if needed. Returns <see langword="null"/> without creating anything if no cache database file exists there. Throws <see cref="ArgumentException"/> if <paramref name="cacheDirectory"/> is <see langword="null"/>, empty, or white space.
    /// </summary>
    /// <param name="cacheDirectory">
    /// The cache directory to open. It is resolved to a full path before the database file is checked.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests during store initialization.
    /// </param>
    /// <returns>The initialized store, or <see langword="null"/> if the cache database file does not exist.</returns>
    public static async Task<SqliteCacheStore?> TryOpenExistingAsync(
        string cacheDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);

        var fullDir = Path.GetFullPath(cacheDirectory);
        var dbPath = Path.Combine(fullDir, DatabaseFileName);
        if (!File.Exists(dbPath))
        {
            return null;
        }

        var store = new SqliteCacheStore(fullDir, CacheAccessMode.ReadWrite);
        await store.InitializeAsync(cancellationToken).ConfigureAwait(false);
        return store;
    }

    /// <summary>
    /// Returns the cached analysis response JSON stored under <paramref name="cacheKey"/>, or <see langword="null"/> when no entry exists or the store is not opened in read-write mode. Waits for exclusive access to the underlying connection before querying, and the query is cancelable via <paramref name="cancellationToken"/>.
    /// </summary>
    /// <param name="cacheKey">The key identifying the cached analysis entry to look up.</param>
    /// <param name="cancellationToken">A token to cancel the wait for access and the cache lookup.</param>
    /// <returns>
    /// The cached response JSON string, or <see langword="null"/> if no matching entry exists or caching is unavailable.
    /// </returns>
    public async Task<string?> TryGetCachedAnalysisAsync(
        string cacheKey,
        CancellationToken cancellationToken = default)
    {
        if (_mode != CacheAccessMode.ReadWrite || _connection is null)
        {
            return null;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT response_json FROM analysis_cache WHERE cache_key = $key LIMIT 1;";
            cmd.Parameters.AddWithValue("$key", cacheKey);
            var result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return result is string json ? json : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Inserts or replaces the cached analysis response for <paramref name="cacheKey"/>, storing <paramref name="memberDocId"/> and <paramref name="responseJson"/> with the current UTC timestamp. Does nothing when the store is disabled or has no open connection.
    /// </summary>
    /// <param name="cacheKey">
    /// The key identifying the cache entry; an existing entry with the same key is overwritten.
    /// </param>
    /// <param name="memberDocId">The documentation ID of the member the cached analysis applies to.</param>
    /// <param name="responseJson">The serialized analysis response to store.</param>
    /// <param name="cancellationToken">A token to cancel the wait for the store lock and the write operation.</param>
    public async Task PutCachedAnalysisAsync(
        string cacheKey,
        string memberDocId,
        string responseJson,
        CancellationToken cancellationToken = default)
    {
        if (_mode == CacheAccessMode.Disabled || _connection is null)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO analysis_cache (cache_key, member_doc_id, response_json, created_utc)
                VALUES ($key, $member, $json, $now)
                ON CONFLICT(cache_key) DO UPDATE SET
                    member_doc_id = excluded.member_doc_id,
                    response_json = excluded.response_json,
                    created_utc = excluded.created_utc;
                """;
            cmd.Parameters.AddWithValue("$key", cacheKey);
            cmd.Parameters.AddWithValue("$member", memberDocId);
            cmd.Parameters.AddWithValue("$json", responseJson);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Inserts or updates each pending finding in the <c>pending_findings</c> table, keyed by finding ID, stamping each row with the current UTC time within a single transaction. Does nothing when the store is disabled, not connected, or <paramref name="findings"/> is empty.
    /// </summary>
    /// <param name="findings">
    /// The pending findings to insert or update. A row with the same <c>FindingId</c> as an existing row overwrites that row's member, claim, hash, and file path values.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that cancels the wait for the store lock and the database operations. Cancellation surfaces as <see cref="OperationCanceledException"/>.
    /// </param>
    public async Task UpsertPendingFindingsAsync(
        IEnumerable<PendingFindingRecord> findings,
        CancellationToken cancellationToken = default)
    {
        if (_mode == CacheAccessMode.Disabled || _connection is null)
        {
            return;
        }

        var list = findings.ToList();
        if (list.Count == 0)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO pending_findings (finding_id, member_doc_id, claim_text, code_hash, file_path, updated_utc)
                VALUES ($id, $member, $claim, $hash, $file, $now)
                ON CONFLICT(finding_id) DO UPDATE SET
                    member_doc_id = excluded.member_doc_id,
                    claim_text = excluded.claim_text,
                    code_hash = excluded.code_hash,
                    file_path = excluded.file_path,
                    updated_utc = excluded.updated_utc;
                """;

            var pId = cmd.Parameters.Add("$id", SqliteType.Text);
            var pMember = cmd.Parameters.Add("$member", SqliteType.Text);
            var pClaim = cmd.Parameters.Add("$claim", SqliteType.Text);
            var pHash = cmd.Parameters.Add("$hash", SqliteType.Text);
            var pFile = cmd.Parameters.Add("$file", SqliteType.Text);
            var pNow = cmd.Parameters.Add("$now", SqliteType.Text);
            var now = DateTimeOffset.UtcNow.ToString("O");

            foreach (var f in list)
            {
                pId.Value = f.FindingId;
                pMember.Value = f.MemberDocId;
                pClaim.Value = f.ClaimText;
                pHash.Value = f.CodeHash;
                pFile.Value = f.FilePath;
                pNow.Value = now;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Returns pending findings whose finding ID exactly matches <paramref name="findingIdOrPrefix"/>, or, when no exact match exists, those whose finding ID starts with that value, ordered by finding ID. Returns an empty list when the store has no open connection.
    /// </summary>
    /// <param name="findingIdOrPrefix">
    /// The full finding ID or ID prefix to match. Prefix matching is applied only when no exact match is found.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to observe while waiting for the store lock and while querying the database.
    /// </param>
    /// <returns>
    /// The matching pending finding records, or an empty list if none match or the store has no open connection.
    /// </returns>
    public async Task<IReadOnlyList<PendingFindingRecord>> ResolvePendingFindingAsync(
        string findingIdOrPrefix,
        CancellationToken cancellationToken = default)
    {
        if (_connection is null)
        {
            return [];
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Try exact match first.
            var exact = await QueryPendingFindingsAsync(
                "SELECT finding_id, member_doc_id, claim_text, code_hash, file_path FROM pending_findings WHERE finding_id = $val;",
                findingIdOrPrefix,
                cancellationToken).ConfigureAwait(false);
            if (exact.Count > 0)
            {
                return exact;
            }

            // Fall back to unique prefix match.
            return await QueryPendingFindingsAsync(
                "SELECT finding_id, member_doc_id, claim_text, code_hash, file_path FROM pending_findings WHERE finding_id LIKE $val ORDER BY finding_id;",
                findingIdOrPrefix + "%",
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Inserts a usage run record into the usage_runs table, stamped with the current UTC time, when the cache store is not disabled and has an open connection. Does nothing otherwise.
    /// </summary>
    /// <param name="run">
    /// The usage run whose command name, file, member, cache hit, review item counts, and completion status are persisted.
    /// </param>
    /// <param name="cancellationToken">
    /// A token to cancel the wait for the store's access lock and the database write.
    /// </param>
    public async Task RecordUsageRunAsync(UsageRunRecord run, CancellationToken cancellationToken = default)
    {
        if (_mode == CacheAccessMode.Disabled || _connection is null)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO usage_runs (command, files_checked, members_analyzed, cache_hits, review_items, completed, timestamp_utc)
                VALUES ($cmd, $files, $members, $hits, $review, $completed, $now);
                """;
            cmd.Parameters.AddWithValue("$cmd", run.Command);
            cmd.Parameters.AddWithValue("$files", run.FilesChecked);
            cmd.Parameters.AddWithValue("$members", run.MembersAnalyzed);
            cmd.Parameters.AddWithValue("$hits", run.CacheHits);
            cmd.Parameters.AddWithValue("$review", run.ReviewItems);
            cmd.Parameters.AddWithValue("$completed", run.Completed ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Records or updates the tracking row for <paramref name="memberDocId"/> with the supplied <paramref name="codeHash"/> and <paramref name="writtenDocHash"/>, starting its manual edit count at zero for a newly tracked member and preserving the existing count for one that is already tracked, and marks the member as tracked. Does nothing when the store is disabled or not open. Waits for exclusive access to the store before writing, and observes <paramref name="cancellationToken"/> during the wait and the write.
    /// </summary>
    /// <param name="memberDocId">
    /// The documentation ID of the member whose generated documentation is being tracked.
    /// </param>
    /// <param name="codeHash">The hash of the member's code at the time its documentation was generated.</param>
    /// <param name="writtenDocHash">The hash of the documentation text that was written for the member.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    public async Task TrackGeneratedDocAsync(
        string memberDocId,
        string codeHash,
        string writtenDocHash,
        CancellationToken cancellationToken = default)
    {
        if (_mode == CacheAccessMode.Disabled || _connection is null)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO generated_doc_tracking (member_doc_id, code_hash, written_doc_hash, manual_edit_count)
                VALUES ($member, $codeHash, $docHash, 0)
                ON CONFLICT(member_doc_id) DO UPDATE SET
                    code_hash = excluded.code_hash,
                    written_doc_hash = excluded.written_doc_hash;
                """;
            cmd.Parameters.AddWithValue("$member", memberDocId);
            cmd.Parameters.AddWithValue("$codeHash", codeHash);
            cmd.Parameters.AddWithValue("$docHash", writtenDocHash);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _trackedMemberIds.TryAdd(memberDocId, 0);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Detects whether a tracked member's documentation was manually edited since generation and, if so, records the current documentation hash and increments the member's manual edit count.
    /// </summary>
    /// <param name="memberDocId">
    /// The documentation ID of the member to check. Untracked members are not checked and yield <see langword="false"/>.
    /// </param>
    /// <param name="currentCodeHash">
    /// The current hash of the member's code, compared with the stored code hash.
    /// </param>
    /// <param name="currentDocHash">
    /// The current hash of the member's documentation, compared with the stored written documentation hash and recorded when an edit is detected.
    /// </param>
    /// <param name="cancellationToken">
    /// A token to cancel the operation. Cancellation surfaces as <see cref="OperationCanceledException"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the stored code hash equals <paramref name="currentCodeHash"/> and the stored documentation hash differs from <paramref name="currentDocHash"/>, in which case the stored documentation hash is updated; otherwise <see langword="false"/>, including when caching is disabled, the connection is unavailable, or no tracking record exists.
    /// </returns>
    public async Task<bool> CheckAndRecordManualEditAsync(
        string memberDocId,
        string currentCodeHash,
        string currentDocHash,
        CancellationToken cancellationToken = default)
    {
        if (_mode == CacheAccessMode.Disabled || _connection is null || !_trackedMemberIds.ContainsKey(memberDocId))
        {
            return false;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? storedCodeHash = null;
            string? storedDocHash = null;

            await using (var selectCmd = _connection.CreateCommand())
            {
                selectCmd.CommandText = """
                    SELECT code_hash, written_doc_hash
                    FROM generated_doc_tracking
                    WHERE member_doc_id = $member
                    LIMIT 1;
                    """;
                selectCmd.Parameters.AddWithValue("$member", memberDocId);
                await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }

                storedCodeHash = reader.GetString(0);
                storedDocHash = reader.GetString(1);
            }

            if (string.Equals(storedCodeHash, currentCodeHash, StringComparison.Ordinal) &&
                !string.Equals(storedDocHash, currentDocHash, StringComparison.Ordinal))
            {
                await using var updateCmd = _connection.CreateCommand();
                updateCmd.CommandText = """
                    UPDATE generated_doc_tracking
                    SET written_doc_hash = $newDocHash,
                        manual_edit_count = manual_edit_count + 1
                    WHERE member_doc_id = $member;
                    """;
                updateCmd.Parameters.AddWithValue("$newDocHash", currentDocHash);
                updateCmd.Parameters.AddWithValue("$member", memberDocId);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Adds <paramref name="delta"/> to the usage counter identified by <paramref name="key"/>, creating the counter with that value if it does not exist. Does nothing when the store is disabled or has no open connection.
    /// </summary>
    /// <param name="key">The counter name to increment. Used as the lookup key in the usage counters table.</param>
    /// <param name="delta">The amount added to the counter's current value.</param>
    /// <param name="cancellationToken">
    /// A token that cancels the wait for the store's lock and the database command.
    /// </param>
    public async Task IncrementCounterAsync(
        string key,
        long delta = 1,
        CancellationToken cancellationToken = default)
    {
        if (_mode == CacheAccessMode.Disabled || _connection is null)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO usage_counters (key, value)
                VALUES ($key, $delta)
                ON CONFLICT(key) DO UPDATE SET value = value + excluded.value;
                """;
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$delta", delta);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Returns aggregate usage statistics for generation runs, including run totals, affirmations accepted, and tracked generated documentation counts, read from the underlying SQLite store. Returns zero-valued statistics when the store has no open connection.
    /// </summary>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests while waiting for the store lock and executing the queries. Cancellation surfaces as <see cref="System.OperationCanceledException"/>.
    /// </param>
    /// <returns>A <see cref="UsageStatsSnapshot"/> containing the aggregated usage counters.</returns>
    public async Task<UsageStatsSnapshot> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        if (_connection is null)
        {
            return new UsageStatsSnapshot(0, 0, 0, 0, 0, 0, 0);
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long totalRuns = 0, membersEvaluated = 0, cacheHits = 0, totalReviewItems = 0;
            await using (var runCmd = _connection.CreateCommand())
            {
                runCmd.CommandText = """
                    SELECT COUNT(*),
                           COALESCE(SUM(members_analyzed), 0),
                           COALESCE(SUM(cache_hits), 0),
                           COALESCE(SUM(review_items), 0)
                    FROM usage_runs;
                    """;
                await using var r = await runCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    totalRuns = r.GetInt64(0);
                    membersEvaluated = r.GetInt64(1);
                    cacheHits = r.GetInt64(2);
                    totalReviewItems = r.GetInt64(3);
                }
            }

            long affirmationsAccepted = 0;
            await using (var ctrCmd = _connection.CreateCommand())
            {
                ctrCmd.CommandText = "SELECT value FROM usage_counters WHERE key = $key LIMIT 1;";
                ctrCmd.Parameters.AddWithValue("$key", AffirmationsAcceptedCounterKey);
                var val = await ctrCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (val is long l)
                {
                    affirmationsAccepted = l;
                }
            }

            long tracked = 0, manualEdits = 0;
            await using (var trackCmd = _connection.CreateCommand())
            {
                trackCmd.CommandText = """
                    SELECT COUNT(*), COALESCE(SUM(manual_edit_count), 0)
                    FROM generated_doc_tracking;
                    """;
                await using var r = await trackCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    tracked = r.GetInt64(0);
                    manualEdits = r.GetInt64(1);
                }
            }

            return new UsageStatsSnapshot(
                totalRuns,
                membersEvaluated,
                cacheHits,
                totalReviewItems,
                affirmationsAccepted,
                tracked,
                manualEdits);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Deletes cached analysis and pending findings data from the SQLite store and then runs <c>VACUUM</c> to reclaim database space. When <paramref name="includeStats"/> is <see langword="true"/>, also deletes usage runs, generated doc tracking, and usage counters, and clears the tracked member identifiers. Does nothing if the connection is not open.
    /// </summary>
    /// <param name="includeStats">
    /// <see langword="true"/> to also delete usage statistics and tracking data; otherwise, <see langword="false"/> to preserve them.
    /// </param>
    /// <param name="cancellationToken">
    /// A token to cancel the asynchronous clean operation while waiting for the store lock or executing the SQL commands.
    /// </param>
    public async Task CleanAsync(bool includeStats = false, CancellationToken cancellationToken = default)
    {
        if (_connection is null)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = includeStats
                    ? """
                      DELETE FROM analysis_cache;
                      DELETE FROM pending_findings;
                      DELETE FROM usage_runs;
                      DELETE FROM generated_doc_tracking;
                      DELETE FROM usage_counters;
                      """
                    : """
                      DELETE FROM analysis_cache;
                      DELETE FROM pending_findings;
                      """;
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var vac = _connection.CreateCommand())
            {
                vac.CommandText = "VACUUM;";
                await vac.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (includeStats)
            {
                _trackedMemberIds.Clear();
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_cacheDirectory);

        var gitIgnorePath = Path.Combine(_cacheDirectory, GitIgnoreFileName);
        if (!File.Exists(gitIgnorePath))
        {
            await File.WriteAllTextAsync(gitIgnorePath, SelfIgnoringGitIgnoreContent, cancellationToken)
                .ConfigureAwait(false);
        }

        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

        _connection = new SqliteConnection(connStr);
        await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using (var pragmaCmd = _connection.CreateCommand())
        {
            pragmaCmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA busy_timeout = 5000;
                PRAGMA synchronous = NORMAL;
                """;
            await pragmaCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        long userVersion;
        await using (var verCmd = _connection.CreateCommand())
        {
            verCmd.CommandText = "PRAGMA user_version;";
            userVersion = Convert.ToInt64(await verCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }

        if (userVersion < CurrentSchemaVersion)
        {
            await using var schemaCmd = _connection.CreateCommand();
            schemaCmd.CommandText = $"""
                CREATE TABLE IF NOT EXISTS analysis_cache (
                    cache_key TEXT PRIMARY KEY,
                    member_doc_id TEXT NOT NULL,
                    response_json TEXT NOT NULL,
                    created_utc TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_analysis_cache_member
                    ON analysis_cache (member_doc_id);

                CREATE TABLE IF NOT EXISTS pending_findings (
                    finding_id TEXT PRIMARY KEY,
                    member_doc_id TEXT NOT NULL,
                    claim_text TEXT NOT NULL,
                    code_hash TEXT NOT NULL,
                    file_path TEXT NOT NULL,
                    updated_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS usage_runs (
                    run_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    command TEXT NOT NULL,
                    files_checked INTEGER NOT NULL,
                    members_analyzed INTEGER NOT NULL,
                    cache_hits INTEGER NOT NULL,
                    review_items INTEGER NOT NULL,
                    completed INTEGER NOT NULL,
                    timestamp_utc TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS generated_doc_tracking (
                    member_doc_id TEXT PRIMARY KEY,
                    code_hash TEXT NOT NULL,
                    written_doc_hash TEXT NOT NULL,
                    manual_edit_count INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS usage_counters (
                    key TEXT PRIMARY KEY,
                    value INTEGER NOT NULL
                );

                PRAGMA user_version = {CurrentSchemaVersion};
                """;
            await schemaCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Preload tracked member IDs so CheckAndRecordManualEditAsync can skip SQLite lock/query
        // for untracked members in O(1) without touching disk.
        await using (var loadTrackedCmd = _connection.CreateCommand())
        {
            loadTrackedCmd.CommandText = "SELECT member_doc_id FROM generated_doc_tracking;";
            await using var reader = await loadTrackedCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _trackedMemberIds.TryAdd(reader.GetString(0), 0);
            }
        }
    }

    private async Task<List<PendingFindingRecord>> QueryPendingFindingsAsync(
        string sql,
        string value,
        CancellationToken cancellationToken)
    {
        var results = new List<PendingFindingRecord>();
        await using var cmd = _connection!.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$val", value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new PendingFindingRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4)));
        }

        return results;
    }

    /// <summary>
    /// Releases the underlying database connection asynchronously and disposes the internal lock. Subsequent calls after the first have no effect.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }

        _lock.Dispose();
    }

    /// <summary>Releases the SQLite connection and the internal lock. Subsequent calls have no effect.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connection?.Dispose();
        _connection = null;
        _lock.Dispose();
    }
}
