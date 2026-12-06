using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Spike14.CommentQuality;

public sealed record GeneratedTestPayload(
    [property: JsonPropertyName("helper_types")] string HelperTypes,
    [property: JsonPropertyName("test_body")] string TestBody);

public static class BlackBoxTestRunner
{
    private static readonly Lazy<MetadataReference[]> DefaultReferences = new(() =>
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        return tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => MetadataReference.CreateFromFile(p))
            .ToArray<MetadataReference>();
    });

    private static string GetSanityFakesForCase(string caseId) => caseId switch
    {
        "M04_TryConfirmOrderAsync" => """
            sealed class FakeStore : EvalSubject.IOrderStore
            {
                private readonly EvalSubject.OrderRecord? _order;
                public int Saves { get; private set; }
                public FakeStore(EvalSubject.OrderRecord? o) => _order = o;
                public Task<EvalSubject.OrderRecord?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(_order is not null && _order.Id == id ? _order : null);
                public Task SaveAsync(EvalSubject.OrderRecord o, CancellationToken ct) { Saves++; return Task.CompletedTask; }
            }
            sealed class FakeBus : EvalSubject.IEventBus
            {
                public int Published { get; private set; }
                public Task PublishAsync(EvalSubject.OrderConfirmedEvent e, CancellationToken ct) { Published++; return Task.CompletedTask; }
            }
            """,
        "M05_RateLimiterTryAcquire" => """
            sealed class FakeClock : EvalSubject.IClock
            {
                public DateTimeOffset UtcNow { get; set; }
                public FakeClock(DateTimeOffset t) => UtcNow = t;
            }
            """,
        "M06_OpaqueAuditDispatcher" => """
            sealed class NoopSink : EvalSubject.IAuditSink
            {
                public Task WriteAsync(EvalSubject.AuditEntry e, CancellationToken ct) => Task.CompletedTask;
            }
            """,
        "M08_ThinWrapperRetryPolicy" => """
            sealed class RecordingRetryExecutor : EvalSubject.IRetryExecutor
            {
                public int LastMaxAttempts { get; private set; }
                public Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> op, int maxAttempts, CancellationToken ct)
                {
                    LastMaxAttempts = maxAttempts;
                    return op(ct);
                }
            }
            """,
        "M12_AsyncPurgeExpired" => """
            sealed class FakeLeaseRepo : EvalSubject.ILeaseRepository
            {
                private readonly IReadOnlyList<EvalSubject.LeaseItem> _items;
                public List<string> Deleted { get; } = new();
                public FakeLeaseRepo(IReadOnlyList<EvalSubject.LeaseItem> items) => _items = items;
                public Task<IReadOnlyList<EvalSubject.LeaseItem>> ListAsync(CancellationToken ct) => Task.FromResult(_items);
                public Task DeleteAsync(string id, CancellationToken ct) { Deleted.Add(id); return Task.CompletedTask; }
            }
            """,
        _ => ""
    };

    public static void VerifyCorpusSanity(IReadOnlyList<EvalCase> cases)
    {
        foreach (var c in cases)
        {
            var fakes = GetSanityFakesForCase(c.Id);
            var r = CompileAndRun(c.ReferenceAssemblySource, fakes, c.SanityTestCode);
            if (!r.Passed)
                throw new InvalidOperationException($"Corpus sanity failed on Reference R for {c.Id}: {r.Error}");

            var f = CompileAndRun(c.FaultyAssemblySource, fakes, c.SanityTestCode);
            if (f.Passed)
                throw new InvalidOperationException($"Corpus sanity: Faulty mutant F was NOT killed by sanity test for {c.Id}!");
        }
    }

    public static BlackBoxTestResult EvaluateGeneratedTest(EvalCase evalCase, string pipelineName, GeneratedTestPayload testPayload)
    {
        var fullTestText = $"{testPayload.HelperTypes}\n\n// --- Test Body ---\n{testPayload.TestBody}";

        var refRes = CompileAndRun(evalCase.ReferenceAssemblySource, testPayload.HelperTypes, testPayload.TestBody);
        if (refRes.CompileFailed)
        {
            return new BlackBoxTestResult(
                evalCase.Id, pipelineName, BlackBoxOutcome.CompileError,
                PassedReference: false, PassedFaulty: false,
                GeneratedTestCode: fullTestText,
                Diagnostic: refRes.Error);
        }
        if (refRes.TimedOut)
        {
            return new BlackBoxTestResult(
                evalCase.Id, pipelineName, BlackBoxOutcome.RuntimeTimeout,
                PassedReference: false, PassedFaulty: false,
                GeneratedTestCode: fullTestText,
                Diagnostic: "Timed out on reference implementation.");
        }
        if (!refRes.Passed)
        {
            return new BlackBoxTestResult(
                evalCase.Id, pipelineName, BlackBoxOutcome.FailedOnReference,
                PassedReference: false, PassedFaulty: false,
                GeneratedTestCode: fullTestText,
                Diagnostic: refRes.Error);
        }

        var faultyRes = CompileAndRun(evalCase.FaultyAssemblySource, testPayload.HelperTypes, testPayload.TestBody);
        if (faultyRes.TimedOut)
        {
            return new BlackBoxTestResult(
                evalCase.Id, pipelineName, BlackBoxOutcome.CaughtDefect,
                PassedReference: true, PassedFaulty: false,
                GeneratedTestCode: fullTestText,
                Diagnostic: "Passed R; timed out on F.");
        }

        var outcome = faultyRes.Passed ? BlackBoxOutcome.MissedDefect : BlackBoxOutcome.CaughtDefect;
        return new BlackBoxTestResult(
            evalCase.Id, pipelineName, outcome,
            PassedReference: true, PassedFaulty: faultyRes.Passed,
            GeneratedTestCode: fullTestText,
            Diagnostic: faultyRes.Passed ? "Passed both R and F (defect missed)." : $"Caught defect on F: {faultyRes.Error}");
    }

    private sealed record RunResult(bool Passed, bool CompileFailed, bool TimedOut, string Error);

    private static RunResult CompileAndRun(string subjectSource, string helperTypes, string testBody)
    {
        var runnerSource = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;
            using EvalSubject;

            namespace TestHarness
            {
                public static class Runner
                {
                    {{helperTypes}}

                    public static void Execute()
                    {
                        {{testBody}}
                    }
                }
            }
            """;

        var parseOpts = new CSharpParseOptions(LanguageVersion.CSharp13);
        var subjectTree = CSharpSyntaxTree.ParseText(subjectSource, parseOpts);
        var runnerTree = CSharpSyntaxTree.ParseText(runnerSource, parseOpts);

        var compilation = CSharpCompilation.Create(
            assemblyName: $"Eval_{Guid.NewGuid():N}",
            syntaxTrees: [subjectTree, runnerTree],
            references: DefaultReferences.Value,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug));

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        if (!emit.Success)
        {
            var diags = string.Join("; ", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()));
            return new RunResult(Passed: false, CompileFailed: true, TimedOut: false, Error: diags);
        }

        ms.Position = 0;
        var alc = new CollectibleAlc();
        try
        {
            var asm = alc.LoadFromStream(ms);
            var method = asm.GetType("TestHarness.Runner")?.GetMethod("Execute", BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException("Runner.Execute not found");

            Exception? caught = null;
            var task = Task.Run(() =>
            {
                try { method.Invoke(null, null); }
                catch (TargetInvocationException tie) { caught = tie.InnerException ?? tie; }
                catch (Exception ex) { caught = ex; }
            });

            if (!task.Wait(TimeSpan.FromSeconds(3)))
                return new RunResult(Passed: false, CompileFailed: false, TimedOut: true, Error: "Timeout (>3s)");

            return caught is null
                ? new RunResult(Passed: true, CompileFailed: false, TimedOut: false, Error: "")
                : new RunResult(Passed: false, CompileFailed: false, TimedOut: false, Error: $"{caught.GetType().Name}: {caught.Message}");
        }
        finally
        {
            alc.Unload();
        }
    }

    private sealed class CollectibleAlc() : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }
}
