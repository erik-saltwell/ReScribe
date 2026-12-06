using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Models;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Canonicalization;

public sealed class Spike13CanonicalizationTests
{
    public enum CaseDomain
    {
        Code,
        XmlDoc,
        Both
    }

    public sealed record AdversarialCase(
        string Id,
        string Description,
        CaseDomain Domain,
        bool ExpectSameHash,
        string SourceA,
        string SourceB,
        string[]? SymbolsA = null,
        string[]? SymbolsB = null);

    public static IEnumerable<object[]> Suite1MustMatchData() =>
        Suite1MustMatch.Select(c => new object[] { c.Id, c });

    public static IEnumerable<object[]> Suite2MustDifferData() =>
        Suite2MustDiffer.Select(c => new object[] { c.Id, c });

    [Theory]
    [MemberData(nameof(Suite1MustMatchData))]
    public void Spike13_Suite1_MustMatch_ZeroFalseMisses(string caseId, AdversarialCase testCase)
    {
        _ = caseId;
        var (nodeA, optsA) = ExtractPrimaryMember(testCase.SourceA, testCase.SymbolsA);
        var (nodeB, optsB) = ExtractPrimaryMember(testCase.SourceB, testCase.SymbolsB);

        if (testCase.Domain is CaseDomain.Code or CaseDomain.Both)
        {
            var codeA = CodeCanonicalizer.ComputeHash(nodeA, optsA);
            var codeB = CodeCanonicalizer.ComputeHash(nodeB, optsB);
            Assert.Equal(codeA, codeB);
        }

        if (testCase.Domain is CaseDomain.XmlDoc or CaseDomain.Both)
        {
            var xmlA = XmlDocCanonicalizer.ComputeDeclarationHash(nodeA);
            var xmlB = XmlDocCanonicalizer.ComputeDeclarationHash(nodeB);
            Assert.Equal(xmlA, xmlB);
        }
    }

    [Theory]
    [MemberData(nameof(Suite2MustDifferData))]
    public void Spike13_Suite2_MustDiffer_ZeroFalseHits(string caseId, AdversarialCase testCase)
    {
        _ = caseId;
        var (nodeA, optsA) = ExtractPrimaryMember(testCase.SourceA, testCase.SymbolsA);
        var (nodeB, optsB) = ExtractPrimaryMember(testCase.SourceB, testCase.SymbolsB);

        if (testCase.Domain is CaseDomain.Code or CaseDomain.Both)
        {
            var codeA = CodeCanonicalizer.ComputeHash(nodeA, optsA);
            var codeB = CodeCanonicalizer.ComputeHash(nodeB, optsB);
            Assert.NotEqual(codeA, codeB);
        }

        if (testCase.Domain is CaseDomain.XmlDoc or CaseDomain.Both)
        {
            var xmlA = XmlDocCanonicalizer.ComputeDeclarationHash(nodeA);
            var xmlB = XmlDocCanonicalizer.ComputeDeclarationHash(nodeB);
            Assert.NotEqual(xmlA, xmlB);
        }
    }

    [Fact]
    public void HashBuilder_AffirmationCodeHash_IsIndependentOfXmlModelPromptAndPolicy()
    {
        const string codeV1 = """
            namespace Demo;
            /// <summary>Version one doc.</summary>
            /// <param name="x">Input.</param>
            /// <returns>Result.</returns>
            public class Calc { public int Inc(int x) => x + 1; }
            """;

        const string codeV2 = """
            namespace Demo;
            /// <summary>Completely rewritten summary text.</summary>
            /// <param name="x">Different param text.</param>
            /// <returns>Different return text.</returns>
            public class Calc { public int Inc(int x) => x + 1; }
            """;

        var cfg1 = RoslynTestHelper.DefaultConfig();
        var cfg2 = RoslynTestHelper.DefaultConfig(overrides: new Dictionary<DocSection, SectionPolicy>
        {
            [DocSection.Exception] = SectionPolicy.Remove
        });

        var m1 = RoslynTestHelper.CollectFromSource(codeV1, cfg1).Single(m => m.Symbol.Name == "Inc");
        var m2 = RoslynTestHelper.CollectFromSource(codeV2, cfg2).Single(m => m.Symbol.Name == "Inc");

        var opts1 = (CSharpParseOptions)m1.DeclarationNode.SyntaxTree.Options;
        var opts2 = (CSharpParseOptions)m2.DeclarationNode.SyntaxTree.Options;

        var pkt1 = new ContextPacket(
            m1.DocId,
            CodeCanonicalizer.ComputeHash(m1.DeclarationNode, opts1),
            XmlDocCanonicalizer.CanonicalizeDeclaration(m1.DeclarationNode),
            "payload",
            ["DEP:A"],
            false);

        var pkt2 = new ContextPacket(
            m2.DocId,
            CodeCanonicalizer.ComputeHash(m2.DeclarationNode, opts2),
            XmlDocCanonicalizer.CanonicalizeDeclaration(m2.DeclarationNode),
            "payload",
            ["DEP:A"],
            false);

        var h1 = HashBuilder.ComputeHashes(m1, pkt1, opts1, new CacheKeyInputs("p1", "s1", "e1", "gpt-5.4-mini"));
        var h2 = HashBuilder.ComputeHashes(m2, pkt2, opts2, new CacheKeyInputs("p2", "s2", "e1", "claude-sonnet"));

        // AffirmationCodeHash must remain identical across XML doc, policy, prompt, schema, and model changes!
        Assert.StartsWith("sha256:", h1.AffirmationCodeHash);
        Assert.Equal(h1.AffirmationCodeHash, h2.AffirmationCodeHash);

        // LlmCacheKey MUST differ!
        Assert.NotEqual(h1.LlmCacheKey, h2.LlmCacheKey);
    }

    private static (MemberDeclarationSyntax Member, CSharpParseOptions ParseOptions) ExtractPrimaryMember(
        string source,
        string[]? symbols)
    {
        var opts = new CSharpParseOptions(
            LanguageVersion.Preview,
            DocumentationMode.Parse,
            SourceCodeKind.Regular,
            symbols ?? []);

        var tree = CSharpSyntaxTree.ParseText(source, opts);
        var root = tree.GetCompilationUnitRoot();
        var member = root.DescendantNodes()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(m => m is not BaseNamespaceDeclarationSyntax and not BaseTypeDeclarationSyntax)
            ?? root.DescendantNodes().OfType<MemberDeclarationSyntax>().First(m => m is not BaseNamespaceDeclarationSyntax);

        return (member, opts);
    }

    public static IReadOnlyList<AdversarialCase> Suite1MustMatch { get; } =
    [
        new("S1-01a", "Indentation shift (4 -> 8 spaces)", CaseDomain.Both, true,
            """
            public class Calculator
            {
                /// <summary>Adds two integers.</summary>
                public int Add(int a, int b)
                {
                    if (a < 0)
                    {
                        return b;
                    }
                    return a + b;
                }
            }
            """,
            """
            public class Calculator
            {
                    /// <summary>Adds two integers.</summary>
                    public int Add(int a, int b)
                    {
                        if (a < 0)
                        {
                            return b;
                        }
                        return a + b;
                    }
            }
            """),
        new("S1-01b", "Indentation shift (spaces -> tabs)", CaseDomain.Both, true,
            "public class Calculator\n{\n    /// <summary>Adds two integers.</summary>\n    public int Add(int a, int b)\n    {\n        return a + b;\n    }\n}\n",
            "public class Calculator\n{\n\t/// <summary>Adds two integers.</summary>\n\tpublic int Add(int a, int b)\n\t{\n\t\treturn a + b;\n\t}\n}\n"),
        new("S1-01c", "Indentation shift with multi-line raw string & XML <code>", CaseDomain.Both, true,
            """"
            public class Formatter
            {
                /// <summary>
                /// Formats a query.
                /// <code>
                ///   var q = Build();
                /// </code>
                /// </summary>
                public string Build()
                {
                    return """
                        SELECT id
                        FROM items
                        """;
                }
            }
            """",
            """"
            public class Formatter
            {
                    /// <summary>
                    /// Formats a query.
                    /// <code>
                    ///   var q = Build();
                    /// </code>
                    /// </summary>
                    public string Build()
                    {
                        return """
                            SELECT id
                            FROM items
                            """;
                    }
            }
            """"),
        new("S1-01d", "Indentation shift with interpolated multi-line raw string", CaseDomain.Code, true,
            """"
            public class InterpFormatter
            {
                public string Format(int x)
                {
                    return $$"""
                        val={{x}}
                        end
                        """;
                }
            }
            """",
            """"
            public class InterpFormatter
            {
                    public string Format(int x)
                    {
                        return $$"""
                            val={{x}}
                            end
                            """;
                    }
            }
            """"),
        new("S1-02", "Line endings (LF <-> CRLF)", CaseDomain.Both, true,
            "public class Sample\n{\n    /// <summary>\n    /// Computes a value.\n    /// </summary>\n    public int Run(int x)\n    {\n        return x * 2;\n    }\n}\n",
            "public class Sample\r\n{\r\n    /// <summary>\r\n    /// Computes a value.\r\n    /// </summary>\r\n    public int Run(int x)\r\n    {\r\n        return x * 2;\r\n    }\r\n}\r\n"),
        new("S1-03", "Added/removed blank lines and trailing spaces", CaseDomain.Code, true,
            "public class Sample\n{\n    public int Compute(int x)\n    {\n        var y = x + 1;\n        return y * 2;\n    }\n}\n",
            "public class Sample\n{\n    public int Compute(int x)   \n    {   \n\n        var y = x + 1;   \n\n\n        return y * 2;\n\n    }\n}\n"),
        new("S1-04", "Rewrapped signature and LINQ chain", CaseDomain.Code, true,
            """
            using System.Collections.Generic;
            using System.Linq;
            public class Queries
            {
                public List<string> SelectNames(IEnumerable<string> items, int minLength, int maxCount)
                {
                    return items.Where(x => x.Length >= minLength).OrderBy(x => x).Take(maxCount).ToList();
                }
            }
            """,
            """
            using System.Collections.Generic;
            using System.Linq;
            public class Queries
            {
                public List<string> SelectNames(
                    IEnumerable<string> items,
                    int minLength,
                    int maxCount)
                {
                    return items
                        .Where(x => x.Length >= minLength)
                        .OrderBy(x => x)
                        .Take(maxCount)
                        .ToList();
                }
            }
            """),
        new("S1-05", "Brace style change (Allman <-> K&R)", CaseDomain.Code, true,
            """
            public class Braces
            {
                public int Clamp(int value, int min, int max)
                {
                    if (value < min)
                    {
                        return min;
                    }
                    else if (value > max)
                    {
                        return max;
                    }
                    return value;
                }
            }
            """,
            """
            public class Braces {
                public int Clamp(int value, int min, int max) {
                    if (value < min) {
                        return min;
                    } else if (value > max) {
                        return max;
                    }
                    return value;
                }
            }
            """),
        new("S1-06a", "XML prefix spacing", CaseDomain.XmlDoc, true,
            "public class Docs\n{\n    ///<summary>Does X.</summary>\n    public void Run() { }\n}\n",
            "public class Docs\n{\n    ///   <summary>Does X.</summary>\n    public void Run() { }\n}\n"),
        new("S1-06b", "XML doc style /// vs /** */", CaseDomain.XmlDoc, true,
            "public class Docs\n{\n    /// <summary>Does X.</summary>\n    public void Run() { }\n}\n",
            "public class Docs\n{\n    /** <summary>Does X.</summary> */\n    public void Run() { }\n}\n"),
        new("S1-07", "Single-line vs multi-line <summary>", CaseDomain.XmlDoc, true,
            "public class Docs\n{\n    /// <summary>Does X.</summary>\n    public void Run() { }\n}\n",
            "public class Docs\n{\n    /// <summary>\n    /// Does X.\n    /// </summary>\n    public void Run() { }\n}\n"),
        new("S1-08", "Rewrapped prose lines inside tags", CaseDomain.XmlDoc, true,
            """
            public class Docs
            {
                /// <summary>Searches the collection for the first matching item in the given range.</summary>
                /// <param name="items">The sequence of items to inspect sequentially.</param>
                /// <returns>The matching item if found; otherwise <see langword="null"/>.</returns>
                public string? Find(string[] items) => null;
            }
            """,
            """
            public class Docs
            {
                /// <summary>
                /// Searches the collection for the first
                /// matching item in the given range.
                /// </summary>
                /// <param name="items">
                /// The sequence of items
                /// to inspect sequentially.
                /// </param>
                /// <returns>
                /// The matching item if found;
                /// otherwise <see langword="null"/>.
                /// </returns>
                public string? Find(string[] items) => null;
            }
            """),
        new("S1-09", "Extra blank /// lines and trailing spaces", CaseDomain.XmlDoc, true,
            "public class Docs\n{\n    /// <summary>Does X.</summary>\n    /// <param name=\"x\">The input.</param>\n    public void Run(int x) { }\n}\n",
            "public class Docs\n{\n    /// <summary>Does X.</summary>   \n    ///\n    ///   \n    /// <param name=\"x\">The input.</param>  \n    ///\n    public void Run(int x) { }\n}\n"),
        new("S1-10", "Self-closing vs empty-pair tag", CaseDomain.XmlDoc, true,
            "public class Docs\n{\n    /// <summary>Uses <see cref=\"Foo\"/> internally.</summary>\n    public void Run() { }\n}\n",
            "public class Docs\n{\n    /// <summary>Uses <see cref=\"Foo\"></see> internally.</summary>\n    public void Run() { }\n}\n"),
        new("S1-11", "XML attribute order & entity equivalence", CaseDomain.XmlDoc, true,
            "public class Docs\n{\n    /// <summary>Checks x &lt; 10 with <see cref=\"Foo\" langword=\"null\"/>.</summary>\n    public void Run() { }\n}\n",
            "public class Docs\n{\n    /// <summary>Checks x &#60; 10 with <see langword='null' cref='Foo'/>.</summary>\n    public void Run() { }\n}\n"),
    ];

    public static IReadOnlyList<AdversarialCase> Suite2MustDiffer { get; } =
    [
        new("S2-01", "Whitespace change inside verbatim string", CaseDomain.Code, false,
            "public class Strings { public string Get() => @\"a  b\"; }",
            "public class Strings { public string Get() => @\"a b\"; }"),
        new("S2-02a", "Whitespace change inside raw string literal", CaseDomain.Code, false,
            """"
            public class RawStrings { public string Get() { return """
                line1
                  indented
                """; } }
            """",
            """"
            public class RawStrings { public string Get() { return """
                line1
                    indented
                """; } }
            """"),
        new("S2-02b", "Whitespace change inside interpolated raw string", CaseDomain.Code, false,
            """"
            public class RawInterp { public string Format(int x) { return $$"""
                value: {{x}}
                """; } }
            """",
            """"
            public class RawInterp { public string Format(int x) { return $$"""
                value:  {{x}}
                """; } }
            """"),
        new("S2-03", "Whitespace change inside XML <code>", CaseDomain.XmlDoc, false,
            "public class Docs\n{\n    /// <summary>\n    /// <code>\n    ///   var x = 1;\n    /// </code>\n    /// </summary>\n    public void Run() { }\n}\n",
            "public class Docs\n{\n    /// <summary>\n    /// <code>\n    ///     var x = 1;\n    /// </code>\n    /// </summary>\n    public void Run() { }\n}\n"),
        new("S2-04a", "T -> T?", CaseDomain.Code, false,
            "public class Semantic { public string GetName(string input) => input; }",
            "public class Semantic { public string? GetName(string input) => input; }"),
        new("S2-04b", "< -> <=", CaseDomain.Code, false,
            "public class Semantic { public bool InRange(int x, int max) => x < max; }",
            "public class Semantic { public bool InRange(int x, int max) => x <= max; }"),
        new("S2-04c", "true -> false", CaseDomain.Code, false,
            "public class Semantic { public bool IsEnabled() => true; }",
            "public class Semantic { public bool IsEnabled() => false; }"),
        new("S2-04d", "&& -> ||", CaseDomain.Code, false,
            "public class Semantic { public bool Check(bool a, bool b) => a && b; }",
            "public class Semantic { public bool Check(bool a, bool b) => a || b; }"),
        new("S2-05", "Renamed parameter", CaseDomain.Code, false,
            "public class Naming { public int Offset(int startIndex) => startIndex + 1; }",
            "public class Naming { public int Offset(int endIndex) => endIndex + 1; }"),
        new("S2-06a", "Added #if DEBUG inside member", CaseDomain.Code, false,
            "public class Directives\n{\n    public int Run(int x)\n    {\n        return x;\n    }\n}\n",
            "public class Directives\n{\n    public int Run(int x)\n    {\n#if DEBUG\n        System.Diagnostics.Debug.Assert(x >= 0);\n#endif\n        return x;\n    }\n}\n"),
        new("S2-06b", "Added #nullable enable around member", CaseDomain.Code, false,
            "public class Directives { public string Echo(string s) => s; }",
            "#nullable enable\npublic class Directives { public string Echo(string s) => s; }"),
        new("S2-06c", "Changed preprocessor symbols", CaseDomain.Code, false,
            "public class Directives\n{\n#if DEBUG\n    public int Run(int x) => x;\n#endif\n}\n",
            "public class Directives\n{\n#if DEBUG\n    public int Run(int x) => x;\n#endif\n}\n",
            SymbolsA: ["DEBUG"],
            SymbolsB: ["DEBUG", "TRACE"]),
        new("S2-07a", "Changed word inside <summary>", CaseDomain.XmlDoc, false,
            "public class Docs\n{\n    /// <summary>Returns values strictly less than max.</summary>\n    public int Run(int max) => max;\n}\n",
            "public class Docs\n{\n    /// <summary>Returns values up to and including max.</summary>\n    public int Run(int max) => max;\n}\n"),
        new("S2-07b", "Changed cref target inside <exception>", CaseDomain.XmlDoc, false,
            "public class Docs\n{\n    /// <summary>Parses.</summary>\n    /// <exception cref=\"System.ArgumentNullException\">Null.</exception>\n    public int Parse(string s) => 0;\n}\n",
            "public class Docs\n{\n    /// <summary>Parses.</summary>\n    /// <exception cref=\"System.FormatException\">Bad.</exception>\n    public int Parse(string s) => 0;\n}\n"),
        new("S2-08", "Malformed XML doc edit", CaseDomain.XmlDoc, false,
            "public class Malformed\n{\n    /// <summary>Does A.\n    public void Run() { }\n}\n",
            "public class Malformed\n{\n    /// <summary>Does B.\n    public void Run() { }\n}\n"),
    ];
}
