using System.Reflection;
using System.Runtime.Loader;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Spike16.MaintenanceLoop;

public static class SanityVerifier
{
    private static readonly Lazy<MetadataReference[]> DefaultReferences = new(() =>
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        return tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => MetadataReference.CreateFromFile(p))
            .ToArray<MetadataReference>();
    });

    private static string GetSanityFakes(string caseId) => caseId switch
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

    public static void VerifyAll(IReadOnlyList<MaintenanceCase> triplets, IReadOnlyList<EdgeMaintenanceCase> edges)
    {
        foreach (var c in triplets)
        {
            var rSrc = c.RenderWithDoc(c.ReferenceSourceTemplate);
            var pSrc = c.RenderWithDoc(c.RefactoredSourceTemplate);
            var fSrc = c.RenderWithDoc(c.FaultySourceTemplate);

            VerifyXmlDocDiagnostics(c.Id + ":R", rSrc);
            VerifyXmlDocDiagnostics(c.Id + ":P", pSrc);
            VerifyXmlDocDiagnostics(c.Id + ":F", fSrc);

            var fakes = GetSanityFakes(c.Id);
            var r = CompileAndRun(rSrc, fakes, c.SanityTestCode);
            if (!r.Passed)
                throw new InvalidOperationException($"Sanity failed on Reference R for {c.Id}: {r.Error}");

            var p = CompileAndRun(pSrc, fakes, c.SanityTestCode);
            if (!p.Passed)
                throw new InvalidOperationException($"Sanity failed on Refactored P for {c.Id}: {p.Error}");

            var f = CompileAndRun(fSrc, fakes, c.SanityTestCode);
            if (f.Passed)
                throw new InvalidOperationException($"Sanity failed: Faulty F was NOT killed by sanity test for {c.Id}!");
        }

        foreach (var e in edges)
        {
            VerifyCompiles(e.Id, e.SourceWithDoc);
        }
    }

    private static void VerifyXmlDocDiagnostics(string label, string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose));
        var compilation = CSharpCompilation.Create(
            "Check_" + Guid.NewGuid().ToString("N"),
            [tree],
            DefaultReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errs = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            .ToArray();
        if (errs.Length > 0)
            throw new InvalidOperationException($"Roslyn/XML diagnostics on {label}:\n" + string.Join("\n", errs.Select(d => d.ToString())));
    }

    private static void VerifyCompiles(string label, string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose));
        var compilation = CSharpCompilation.Create(
            "CheckEdge_" + Guid.NewGuid().ToString("N"),
            [tree],
            DefaultReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errs = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS1570")
            .ToArray();
        if (errs.Length > 0)
            throw new InvalidOperationException($"Compile error on edge case {label}:\n" + string.Join("\n", errs.Select(d => d.ToString())));
    }

    private sealed record RunOutcome(bool Passed, string? Error);

    private static RunOutcome CompileAndRun(string subjectSource, string fakesSource, string testBody)
    {
        var harnessSource = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;

            {{fakesSource}}

            public static class SanityRunner
            {
                public static void Run()
                {
                    {{testBody}}
                }
            }
            """;

        var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);
        var trees = new[]
        {
            CSharpSyntaxTree.ParseText(subjectSource, parseOpts),
            CSharpSyntaxTree.ParseText(harnessSource, parseOpts)
        };

        var compilation = CSharpCompilation.Create(
            "Sanity_" + Guid.NewGuid().ToString("N"),
            trees,
            DefaultReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        if (!emit.Success)
        {
            var msg = string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()));
            return new RunOutcome(false, msg);
        }

        ms.Position = 0;
        var alc = new AssemblyLoadContext("SanityAlc_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        try
        {
            var asm = alc.LoadFromStream(ms);
            var runner = asm.GetType("SanityRunner")!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!;
            runner.Invoke(null, null);
            return new RunOutcome(true, null);
        }
        catch (TargetInvocationException tie)
        {
            return new RunOutcome(false, tie.InnerException?.Message ?? tie.Message);
        }
        catch (Exception ex)
        {
            return new RunOutcome(false, ex.Message);
        }
        finally
        {
            alc.Unload();
        }
    }
}
