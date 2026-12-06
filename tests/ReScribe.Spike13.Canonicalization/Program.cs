using System.Diagnostics;
using CSharpier.Core;
using CSharpier.Core.CSharp;
using CSharpier.Core.Xml;
using Microsoft.CodeAnalysis.CSharp;
using ReScribe.Spike13.Canonicalization.Canonicalizers;
using ReScribe.Spike13.Canonicalization.Corpus;

namespace ReScribe.Spike13.Canonicalization;

public static class Program
{
    public static void Main(string[] args)
    {
        Console.WriteLine("=== SPIKE 13: C# Member Code & XML Doc Canonicalization ===");
        Console.WriteLine();

        RunPart1Probes();
        RunAdversarialSuites();
        RunLatencyBenchmarks();
    }

    private static void RunPart1Probes()
    {
        Console.WriteLine("----------------------------------------------------------------");
        Console.WriteLine("PART 1 EMPIRICAL PROBES");
        Console.WriteLine("----------------------------------------------------------------");

        // Probe 1: CSharpier on bare member snippet vs dummy class wrapper
        var bareMethod = "public int Add(int a, int b) { return a + b; }";
        var bareResult = CSharpFormatter.Format(bareMethod);
        Console.WriteLine($"[Probe 1] CSharpier bare member snippet errors: {bareResult.ErrorDiagnostics.Count()}");
        foreach (var err in bareResult.ErrorDiagnostics)
        {
            Console.WriteLine($"          Error: {err.Id}: {err.GetMessage()}");
        }
        Console.WriteLine($"          Bare output changed? {!string.Equals(bareMethod, bareResult.Code, StringComparison.Ordinal)}");

        // Probe 2: NormalizeWhitespace on raw string literal with 4-space vs 8-space indent
        var raw4 = RoslynMemberExtractor.Extract(""""
            public class C
            {
                public string S() => """
                    hello
                    world
                    """;
            }
            """");
        var raw8 = RoslynMemberExtractor.Extract(""""
            public class C
            {
                    public string S() => """
                        hello
                        world
                        """;
            }
            """");
        var nw = new NormalizeWhitespaceCodeCanonicalizer();
        var ts = new TokenStreamCodeCanonicalizer();
        var cs = new CSharpierCodeCanonicalizer();
        Console.WriteLine($"[Probe 2] Raw string literal indent shift (4 -> 8 spaces):");
        Console.WriteLine($"          NormalizeWhitespace same hash? {nw.ComputeHash(raw4) == nw.ComputeHash(raw8)}");
        Console.WriteLine($"          Token-Stream        same hash? {ts.ComputeHash(raw4) == ts.ComputeHash(raw8)}");
        Console.WriteLine($"          CSharpier           same hash? {cs.ComputeHash(raw4) == cs.ComputeHash(raw8)}");

        // Probe 3: Interpolated multi-line raw string literal with 4-space vs 8-space indent
        var iraw4 = RoslynMemberExtractor.Extract(""""
            public class C
            {
                public string S(int x) => $$"""
                    val={{x}}
                    end
                    """;
            }
            """");
        var iraw8 = RoslynMemberExtractor.Extract(""""
            public class C
            {
                    public string S(int x) => $$"""
                        val={{x}}
                        end
                        """;
            }
            """");
        Console.WriteLine($"[Probe 3] Interpolated multi-line raw string indent shift (4 -> 8 spaces):");
        Console.WriteLine($"          NormalizeWhitespace same hash? {nw.ComputeHash(iraw4) == nw.ComputeHash(iraw8)}");
        Console.WriteLine($"          Token-Stream        same hash? {ts.ComputeHash(iraw4) == ts.ComputeHash(iraw8)}");
        Console.WriteLine($"          CSharpier           same hash? {cs.ComputeHash(iraw4) == cs.ComputeHash(iraw8)}");

        // Probe 4: Ordinary // and /* */ comments
        var cmtA = RoslynMemberExtractor.Extract("""
            public class C
            {
                public int Run(int x)
                {
                    // original comment
                    return x + 1;
                }
            }
            """);
        var cmtB = RoslynMemberExtractor.Extract("""
            public class C
            {
                public int Run(int x)
                {
                    /* edited comment */
                    return x + 1;
                }
            }
            """);
        var tsWithCmt = new TokenStreamCodeCanonicalizer(includeOrdinaryComments: true);
        Console.WriteLine($"[Probe 4] Ordinary comment edit (// vs /* */) changes hash?:");
        Console.WriteLine($"          NormalizeWhitespace (stock)  changes? {nw.ComputeHash(cmtA) != nw.ComputeHash(cmtB)}");
        Console.WriteLine($"          Token-Stream (exclude cmts)  changes? {ts.ComputeHash(cmtA) != ts.ComputeHash(cmtB)}");
        Console.WriteLine($"          Token-Stream (include cmts)  changes? {tsWithCmt.ComputeHash(cmtA) != tsWithCmt.ComputeHash(cmtB)}");
        Console.WriteLine($"          CSharpier (stock)            changes? {cs.ComputeHash(cmtA) != cs.ComputeHash(cmtB)}");

        // Probe 5: CSharpier XmlFormatter on single-line vs multi-line <summary> & <see/> vs <see></see>
        var x1 = XmlFormatter.Format("<doc><summary>Does X.</summary><see cref=\"Foo\"/></doc>");
        var x2 = XmlFormatter.Format("<doc>\n<summary>\nDoes X.\n</summary>\n<see cref=\"Foo\"></see>\n</doc>");
        Console.WriteLine($"[Probe 5] CSharpier XmlFormatter on single-line vs multi-line + <see/> vs <see></see>:");
        Console.WriteLine($"          Output 1: {x1.Code.Replace("\n", "\\n")}");
        Console.WriteLine($"          Output 2: {x2.Code.Replace("\n", "\\n")}");
        Console.WriteLine($"          Identical? {x1.Code == x2.Code}");

        Console.WriteLine();
    }

    private static void RunAdversarialSuites()
    {
        Console.WriteLine("----------------------------------------------------------------");
        Console.WriteLine("PART 2 ADVERSARIAL TEST MATRIX");
        Console.WriteLine("----------------------------------------------------------------");

        var codeCandidates = new ICodeCanonicalizer[]
        {
            new NormalizeWhitespaceCodeCanonicalizer(includeEnclosingContext: false),
            new NormalizeWhitespaceCodeCanonicalizer(includeEnclosingContext: true),
            new TokenStreamCodeCanonicalizer(includeOrdinaryComments: false),
            new CSharpierCodeCanonicalizer(includeEnclosingContext: false),
            new CSharpierCodeCanonicalizer(includeEnclosingContext: true),
        };

        var xmlCandidates = new IXmlDocCanonicalizer[]
        {
            new CustomXDocumentXmlCanonicalizer(),
            new W3cC14nXmlCanonicalizer(preNormalizeProse: false),
            new W3cC14nXmlCanonicalizer(preNormalizeProse: true),
            new CSharpierXmlCanonicalizer(),
        };

        // Combined pipeline candidates matching Spike 13's table
        var pipelines = new (string Label, ICodeCanonicalizer Code, IXmlDocCanonicalizer Xml)[]
        {
            ("A  (Roslyn NW stock + Custom XDoc)", codeCandidates[0], xmlCandidates[0]),
            ("A+ (Roslyn NW +ctx  + Custom XDoc)", codeCandidates[1], xmlCandidates[0]),
            ("B  (Token-Stream    + Custom XDoc)", codeCandidates[2], xmlCandidates[0]),
            ("B1 (Token-Stream    + Raw W3C C14N)", codeCandidates[2], xmlCandidates[1]),
            ("B2 (Token-Stream    + Norm W3C C14N)", codeCandidates[2], xmlCandidates[2]),
            ("C  (CSharpier stock + CSharpier XML)", codeCandidates[3], xmlCandidates[3]),
            ("C+ (CSharpier +ctx  + Custom XDoc)", codeCandidates[4], xmlCandidates[0]),
        };

        Console.WriteLine($"{"Pipeline",-38} | {"Suite 1 (False Miss)",-22} | {"Suite 2 (False Hit)",-22}");
        Console.WriteLine(new string('-', 88));

        foreach (var p in pipelines)
        {
            var misses = EvaluateSuite(AdversarialCases.Suite1MustMatch, p.Code, p.Xml);
            var hits = EvaluateSuite(AdversarialCases.Suite2MustDiffer, p.Code, p.Xml);
            Console.WriteLine($"{p.Label,-38} | {misses.Count,2}/{AdversarialCases.Suite1MustMatch.Count,-19} | {hits.Count,2}/{AdversarialCases.Suite2MustDiffer.Count,-19}");

            foreach (var fail in misses)
            {
                Console.WriteLine($"    [FALSE MISS] {fail}");
            }
            foreach (var fail in hits)
            {
                Console.WriteLine($"    [FALSE HIT ] {fail}");
            }
        }

        Console.WriteLine();
    }

    private static List<string> EvaluateSuite(
        IReadOnlyList<AdversarialCase> cases,
        ICodeCanonicalizer codeCanon,
        IXmlDocCanonicalizer xmlCanon)
    {
        var failures = new List<string>();
        foreach (var c in cases)
        {
            var exA = RoslynMemberExtractor.Extract(c.SourceA, preprocessorSymbols: c.SymbolsA);
            var exB = RoslynMemberExtractor.Extract(c.SourceB, preprocessorSymbols: c.SymbolsB);

            string hashA = c.Domain switch
            {
                CaseDomain.Code => codeCanon.ComputeHash(exA),
                CaseDomain.XmlDoc => xmlCanon.ComputeHash(exA),
                CaseDomain.Both => $"{codeCanon.ComputeHash(exA)}|{xmlCanon.ComputeHash(exA)}",
                _ => throw new ArgumentOutOfRangeException()
            };

            string hashB = c.Domain switch
            {
                CaseDomain.Code => codeCanon.ComputeHash(exB),
                CaseDomain.XmlDoc => xmlCanon.ComputeHash(exB),
                CaseDomain.Both => $"{codeCanon.ComputeHash(exB)}|{xmlCanon.ComputeHash(exB)}",
                _ => throw new ArgumentOutOfRangeException()
            };

            bool same = string.Equals(hashA, hashB, StringComparison.Ordinal);
            if (same != c.ExpectSameHash)
            {
                failures.Add($"{c.Id}: {c.Description} (domain={c.Domain})");
            }
        }
        return failures;
    }

    private static void RunLatencyBenchmarks()
    {
        Console.WriteLine("----------------------------------------------------------------");
        Console.WriteLine("PART 2 LATENCY BENCHMARK (100 realistic C# members, 30 rounds after warmup)");
        Console.WriteLine("----------------------------------------------------------------");

        var members = RealisticMemberCorpus.Build100Members();
        Console.WriteLine($"Loaded corpus: {members.Count} members ({members.Count(m => m.HasDocComment)} documented, {members.Count(m => !m.HasDocComment)} undocumented)");
        Console.WriteLine();

        var codeRunners = new ICodeCanonicalizer[]
        {
            new NormalizeWhitespaceCodeCanonicalizer(includeEnclosingContext: true),
            new TokenStreamCodeCanonicalizer(includeOrdinaryComments: false),
            new CSharpierCodeCanonicalizer(includeEnclosingContext: true),
        };

        var xmlRunners = new IXmlDocCanonicalizer[]
        {
            new CustomXDocumentXmlCanonicalizer(),
            new W3cC14nXmlCanonicalizer(preNormalizeProse: false),
            new W3cC14nXmlCanonicalizer(preNormalizeProse: true),
            new CSharpierXmlCanonicalizer(),
        };

        Console.WriteLine("--- Code Canonicalizers (per-member latency) ---");
        Console.WriteLine($"{"Candidate",-40} | {"Median (us)",12} | {"p95 (us)",12} | {"Mean (us)",12} | {"Alloc/mem (KB)",14}");
        Console.WriteLine(new string('-', 100));
        foreach (var r in codeRunners)
        {
            Measure(r.Name, members, m => r.ComputeHash(m));
        }

        Console.WriteLine();
        Console.WriteLine("--- XML Doc Canonicalizers (per-member latency) ---");
        Console.WriteLine($"{"Candidate",-40} | {"Median (us)",12} | {"p95 (us)",12} | {"Mean (us)",12} | {"Alloc/mem (KB)",14}");
        Console.WriteLine(new string('-', 100));
        foreach (var r in xmlRunners)
        {
            Measure(r.Name, members, m => r.ComputeHash(m));
        }

        Console.WriteLine();
        Console.WriteLine("--- Combined Pipelines (Code + XML per member) ---");
        Console.WriteLine($"{"Pipeline",-40} | {"Median (us)",12} | {"p95 (us)",12} | {"Mean (us)",12} | {"Alloc/mem (KB)",14}");
        Console.WriteLine(new string('-', 100));

        var combined = new (string Name, ICodeCanonicalizer Code, IXmlDocCanonicalizer Xml)[]
        {
            ("A: Roslyn NW + Custom XDoc", codeRunners[0], xmlRunners[0]),
            ("B: Token-Stream + Custom XDoc", codeRunners[1], xmlRunners[0]),
            ("B2: Token-Stream + Norm W3C C14N", codeRunners[1], xmlRunners[2]),
            ("C: CSharpier Code + CSharpier XML", codeRunners[2], xmlRunners[3]),
        };

        foreach (var c in combined)
        {
            Measure(c.Name, members, m => c.Code.ComputeHash(m) + c.Xml.ComputeHash(m));
        }
    }

    private static void Measure(string name, IReadOnlyList<ExtractedMember> members, Func<ExtractedMember, string> action)
    {
        // Warmup (10 full passes so Tier-1 PGO JIT stabilizes)
        for (int w = 0; w < 10; w++)
        {
            foreach (var m in members)
            {
                _ = action(m);
            }
        }

        // Measure allocations on 1 clean pass
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        foreach (var m in members)
        {
            _ = action(m);
        }
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        double kbPerMember = (allocAfter - allocBefore) / 1024.0 / members.Count;

        // Measure per-member timings across 30 passes (3000 samples)
        const int rounds = 30;
        var samplesUs = new List<double>(members.Count * rounds);
        double tickToUs = 1_000_000.0 / Stopwatch.Frequency;

        for (int r = 0; r < rounds; r++)
        {
            foreach (var m in members)
            {
                long start = Stopwatch.GetTimestamp();
                _ = action(m);
                long elapsed = Stopwatch.GetTimestamp() - start;
                samplesUs.Add(elapsed * tickToUs);
            }
        }

        samplesUs.Sort();
        double median = samplesUs[samplesUs.Count / 2];
        double p95 = samplesUs[(int)(samplesUs.Count * 0.95)];
        double mean = samplesUs.Average();

        Console.WriteLine($"{name,-40} | {median,12:F2} | {p95,12:F2} | {mean,12:F2} | {kbPerMember,14:F2}");
    }
}
