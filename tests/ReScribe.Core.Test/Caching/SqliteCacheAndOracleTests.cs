using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.AI;
using ReScribe.Core.Caching;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Context;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Caching;

public sealed class SqliteCacheAndOracleTests
{
    /// <summary>
    /// Deterministic pure-function IChatClient for the Problem 6 differential cache oracle:
    /// output is a pure function of the incoming prompt bytes, counting every real invocation.
    /// </summary>
    private sealed class DeterministicFakeChatClient : IChatClient
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            var combined = string.Join("\n---\n", messages.Select(m => $"{m.Role}:{m.Text}"));
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(combined)));
            var json = $"{{\"verdict\":\"ok\",\"prompt_sha256\":\"{digest}\"}}";
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    [Fact]
    public async Task SqliteCacheStore_CreatesSelfIgnoringGitIgnore_SupportsParallelWrites_Clean_AndManualEditStats()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rescribe-cache-test-{Guid.NewGuid():N}");
        var cacheDir = Path.Combine(tempDir, ".rescribe", "cache");
        try
        {
            // 1. Disabled mode creates nothing on disk.
            await using (var disabled = await SqliteCacheStore.OpenAsync(cacheDir, CacheAccessMode.Disabled))
            {
                await disabled.PutCachedAnalysisAsync("k1", "M:Foo", "{}");
                Assert.Null(await disabled.TryGetCachedAnalysisAsync("k1"));
            }

            Assert.False(Directory.Exists(cacheDir));

            // 2. ReadWrite mode creates cache dir, self-ignoring .gitignore, and WAL DB.
            await using (var store = await SqliteCacheStore.OpenAsync(cacheDir, CacheAccessMode.ReadWrite))
            {
                var gitIgnorePath = Path.Combine(cacheDir, ".gitignore");
                Assert.True(File.Exists(gitIgnorePath));
                Assert.Contains("*", await File.ReadAllTextAsync(gitIgnorePath));

                // Parallel writes across 16 tasks must succeed cleanly with zero SQLITE_BUSY.
                await Parallel.ForEachAsync(Enumerable.Range(0, 16), async (i, ct) =>
                {
                    await store.PutCachedAnalysisAsync($"key-{i}", $"M:Demo.M{i}", $"{{\"i\":{i}}}", ct);
                });

                Assert.Equal("{\"i\":7}", await store.TryGetCachedAnalysisAsync("key-7"));

                // Pending findings exact & unique prefix lookup.
                await store.UpsertPendingFindingsAsync([
                    new PendingFindingRecord("f-9a3c1e4b", "M:Demo.M0", "Claim A", "sha256:aaa", "Demo.cs")
                ]);
                var byPrefix = await store.ResolvePendingFindingAsync("f-9a3c");
                Assert.Single(byPrefix);
                Assert.Equal("f-9a3c1e4b", byPrefix[0].FindingId);

                // Usage runs, counters, and hand-edit detection.
                await store.RecordUsageRunAsync(new UsageRunRecord("check", 2, 10, 6, 1, Completed: true));
                await store.IncrementCounterAsync(SqliteCacheStore.AffirmationsAcceptedCounterKey, 2);
                await store.TrackGeneratedDocAsync("M:Demo.M0", "sha256:code1", "sha256:doc1");

                // Unchanged code + changed doc -> increments manual_edit_count once (not double-counted).
                Assert.True(await store.CheckAndRecordManualEditAsync("M:Demo.M0", "sha256:code1", "sha256:doc2"));
                Assert.False(await store.CheckAndRecordManualEditAsync("M:Demo.M0", "sha256:code1", "sha256:doc2"));

                var stats = await store.GetStatsAsync();
                Assert.Equal(1, stats.TotalRuns);
                Assert.Equal(10, stats.MembersEvaluated);
                Assert.Equal(6, stats.CacheHits);
                Assert.Equal(0.6, stats.CacheHitRate, precision: 3);
                Assert.Equal(2, stats.AffirmationsAccepted);
                Assert.Equal(1, stats.GeneratedDocsTracked);
                Assert.Equal(1, stats.ManuallyEditedWithoutCodeChange);

                // Clean (without --all): clears analysis_cache & pending_findings, preserves stats & .gitignore.
                await store.CleanAsync(includeStats: false);
                Assert.Null(await store.TryGetCachedAnalysisAsync("key-7"));
                Assert.Empty(await store.ResolvePendingFindingAsync("f-9a3c1e4b"));
                var statsAfterClean = await store.GetStatsAsync();
                Assert.Equal(1, statsAfterClean.TotalRuns);
                Assert.Equal(2, statsAfterClean.AffirmationsAccepted);
                Assert.True(File.Exists(gitIgnorePath));

                // Clean --all: clears stats too, still preserves .gitignore.
                await store.CleanAsync(includeStats: true);
                var statsAfterCleanAll = await store.GetStatsAsync();
                Assert.Equal(0, statsAfterCleanAll.TotalRuns);
                Assert.Equal(0, statsAfterCleanAll.AffirmationsAccepted);
                Assert.True(File.Exists(gitIgnorePath));
            }

            // 3. ForceRefresh bypasses reads while writing new values.
            await using (var rw = await SqliteCacheStore.OpenAsync(cacheDir, CacheAccessMode.ReadWrite))
            {
                await rw.PutCachedAnalysisAsync("k-force", "M:Demo.F", "{\"v\":1}");
            }

            await using (var forced = await SqliteCacheStore.OpenAsync(cacheDir, CacheAccessMode.ForceRefresh))
            {
                Assert.Null(await forced.TryGetCachedAnalysisAsync("k-force"));
                await forced.PutCachedAnalysisAsync("k-force", "M:Demo.F", "{\"v\":2}");
            }

            await using (var verify = await SqliteCacheStore.OpenAsync(cacheDir, CacheAccessMode.ReadWrite))
            {
                Assert.Equal("{\"v\":2}", await verify.TryGetCachedAnalysisAsync("k-force"));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public async Task Problem6_DifferentialCacheOracle_IncrementalMatchesCleanByteForByteAcrossAllMutations()
    {
        var cacheDir = Path.Combine(Path.GetTempPath(), $"rescribe-oracle-{Guid.NewGuid():N}");
        try
        {
            await using var incrementalStore = await SqliteCacheStore.OpenAsync(cacheDir, CacheAccessMode.ReadWrite);
            var incrementalLlm = new DeterministicFakeChatClient();

            // Helper: runs analysis on a snapshot with either persistent incremental cache or fresh empty cache.
            async Task<Dictionary<string, string>> RunSnapshotAsync(
                (string Path, string Code)[] files,
                string[] symbols,
                Dictionary<string, ResolvedFileConfig> fileConfigs,
                SqliteCacheStore? store,
                DeterministicFakeChatClient llm)
            {
                var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose, preprocessorSymbols: symbols);
                var trees = files.Select(f => CSharpSyntaxTree.ParseText(f.Code, parseOpts, path: f.Path)).ToArray();
                var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!
                    .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
                var refs = trusted
                    .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll")
                    .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
                    .ToList();

                var comp = CSharpCompilation.Create(
                    "OracleAsm",
                    trees,
                    refs,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

                var collector = new MemberCollector();
                var packetBuilder = new ContextPacketBuilder();
                var projectId = ProjectId.CreateNewId();
                var cacheInputs = new CacheKeyInputs("prompt-v1", "schema-v1", HashBuilder.CurrentExtractorVersion, "fake-model");
                var outputs = new Dictionary<string, string>(StringComparer.Ordinal);

                for (var i = 0; i < trees.Length; i++)
                {
                    var tree = trees[i];
                    var path = files[i].Path;
                    var model = comp.GetSemanticModel(tree);
                    var members = collector.CollectFromDocument(
                        DocumentId.CreateNewId(projectId),
                        path,
                        tree,
                        model,
                        comp,
                        fileConfigs[path]);

                    foreach (var m in members)
                    {
                        var packet = packetBuilder.Build(m, model, comp);
                        var hashes = HashBuilder.ComputeHashes(m, packet, parseOpts, cacheInputs);

                        string? cached = store is not null
                            ? await store.TryGetCachedAnalysisAsync(hashes.LlmCacheKey)
                            : null;

                        if (cached is null)
                        {
                            var policySig = HashBuilder.SerializeEffectivePolicy(m.EffectiveConfig);
                            var resp = await llm.GetResponseAsync([
                                new ChatMessage(ChatRole.System, $"policy:{policySig}"),
                                new ChatMessage(ChatRole.User, packet.PromptPayload)
                            ]);
                            cached = resp.Text;

                            if (store is not null)
                            {
                                await store.PutCachedAnalysisAsync(hashes.LlmCacheKey, m.DocId, cached);
                            }
                        }

                        outputs[m.DocId] = cached;
                    }
                }

                return outputs;
            }

            async Task AssertIncrementalMatchesCleanAsync(
                (string Path, string Code)[] files,
                string[] symbols,
                Dictionary<string, ResolvedFileConfig> configs)
            {
                var incResult = await RunSnapshotAsync(files, symbols, configs, incrementalStore, incrementalLlm);
                var cleanLlm = new DeterministicFakeChatClient();
                var cleanResult = await RunSnapshotAsync(files, symbols, configs, store: null, cleanLlm);

                Assert.Equal(cleanResult.Keys.OrderBy(k => k), incResult.Keys.OrderBy(k => k));
                foreach (var key in cleanResult.Keys)
                {
                    Assert.Equal(cleanResult[key], incResult[key]);
                }
            }

            const string calleeV1 = """
                namespace Oracle;
                /// <summary>Computes tax.</summary>
                public static class Callee
                {
                    /// <summary>Returns 10% tax.</summary>
                    /// <param name="amount">Base amount.</param>
                    /// <returns>Tax amount.</returns>
                    public static int ComputeTax(int amount) => amount / 10;

                    /// <summary>Generic processor.</summary>
                    /// <param name="item">Item.</param>
                    /// <returns>Code.</returns>
                    public static int Process(object item) => 1;
                }
                """;

            const string callerV1 = """
                namespace Oracle;
                /// <summary>Order caller.</summary>
                public static class Caller
                {
                    /// <summary>Calculates total.</summary>
                    /// <param name="subtotal">Subtotal.</param>
                    /// <returns>Total.</returns>
                    public static int Total(int subtotal) => subtotal + Callee.ComputeTax(subtotal);

                    /// <summary>Handles value.</summary>
                    /// <param name="x">Value.</param>
                    /// <returns>Result.</returns>
                    public static int Handle(int x)
                    {
                #if DEBUG
                        var extra = 1;
                #else
                        var extra = 0;
                #endif
                        return Callee.Process(x) + extra;
                    }
                }
                """;

            var defaultConfigs = new Dictionary<string, ResolvedFileConfig>
            {
                ["Callee.cs"] = RoslynTestHelper.DefaultConfig("Callee.cs"),
                ["Caller.cs"] = RoslynTestHelper.DefaultConfig("Caller.cs")
            };

            // Step 0: Initial cold run
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeV1), ("Caller.cs", callerV1)], [], defaultConfigs);
            var callsAfterCold = incrementalLlm.CallCount;
            Assert.True(callsAfterCold > 0);

            // Step 0b: Re-run unchanged -> 0 additional LLM calls!
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeV1), ("Caller.cs", callerV1)], [], defaultConfigs);
            Assert.Equal(callsAfterCold, incrementalLlm.CallCount);

            // Scenario 1: Internal refactor of documented Callee.ComputeTax (doc unchanged!) ->
            // ComputeTax misses, Caller.Total gets EARLY CUTOFF CACHE HIT!
            var calleeRefactored = calleeV1.Replace("=> amount / 10;", "=> (amount * 1) / 10;");
            var callsBeforeRefactor = incrementalLlm.CallCount;
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeRefactored), ("Caller.cs", callerV1)], [], defaultConfigs);
            // Only Callee class + ComputeTax changed (NOT Caller.Total!).
            var refactorNewCalls = incrementalLlm.CallCount - callsBeforeRefactor;
            Assert.InRange(refactorNewCalls, 1, 2);

            // Scenario 2: Callee.ComputeTax XML doc edit -> Caller.Total MUST miss cache and match clean!
            var calleeDocChanged = calleeRefactored.Replace("Returns 10% tax.", "Returns 15% tax.");
            var callsBeforeDocEdit = incrementalLlm.CallCount;
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeDocChanged), ("Caller.cs", callerV1)], [], defaultConfigs);
            Assert.True(incrementalLlm.CallCount > callsBeforeDocEdit + 1); // ComputeTax + Caller.Total both invalidated

            // Scenario 3: #if DEBUG symbol toggle -> cache miss and matches clean!
            var callsBeforeIfToggle = incrementalLlm.CallCount;
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeDocChanged), ("Caller.cs", callerV1)], ["DEBUG"], defaultConfigs);
            Assert.True(incrementalLlm.CallCount > callsBeforeIfToggle);

            // Scenario 4: Per-file .editorconfig policy change on Caller.cs ONLY -> Caller misses, Callee hits!
            var modifiedConfigs = new Dictionary<string, ResolvedFileConfig>
            {
                ["Callee.cs"] = RoslynTestHelper.DefaultConfig("Callee.cs"),
                ["Caller.cs"] = RoslynTestHelper.DefaultConfig("Caller.cs", overrides: new Dictionary<DocSection, SectionPolicy>
                {
                    [DocSection.Value] = SectionPolicy.Required
                })
            };
            var callsBeforePolicyEdit = incrementalLlm.CallCount;
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeDocChanged), ("Caller.cs", callerV1)], ["DEBUG"], modifiedConfigs);
            // Exactly the 3 members in Caller.cs (Caller, Total, Handle) missed; all 3 in Callee.cs hit!
            Assert.Equal(3, incrementalLlm.CallCount - callsBeforePolicyEdit);

            // Scenario 5: Overload rebinding without ANY text edit to Caller.cs!
            // Adding Process(int) causes Caller.Handle's Callee.Process(x) to bind to Process(int) instead of Process(object).
            var calleeNewOverload = calleeDocChanged.Replace(
                "public static int Process(object item) => 1;",
                """
                public static int Process(object item) => 1;
                    /// <summary>Int processor.</summary>
                    /// <param name="item">Int item.</param>
                    /// <returns>Int code.</returns>
                    public static int Process(int item) => 2;
                """);
            var callsBeforeOverload = incrementalLlm.CallCount;
            await AssertIncrementalMatchesCleanAsync([("Callee.cs", calleeNewOverload), ("Caller.cs", callerV1)], ["DEBUG"], modifiedConfigs);
            // Caller.Handle MUST have invalidated despite zero text changes to Caller.cs!
            Assert.True(incrementalLlm.CallCount >= callsBeforeOverload + 2);
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                try { Directory.Delete(cacheDir, recursive: true); } catch (IOException) { }
            }
        }
    }
}
