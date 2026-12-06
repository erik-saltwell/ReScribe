namespace ReScribe.Spike13.Canonicalization.Corpus;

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

public static class AdversarialCases
{
    public static IReadOnlyList<AdversarialCase> Suite1MustMatch { get; } =
    [
        new(
            "S1-01a",
            "Indentation shift (4 spaces -> 8 spaces)",
            CaseDomain.Both,
            ExpectSameHash: true,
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

        new(
            "S1-01b",
            "Indentation shift (spaces -> tabs)",
            CaseDomain.Both,
            ExpectSameHash: true,
            "public class Calculator\n{\n    /// <summary>Adds two integers.</summary>\n    public int Add(int a, int b)\n    {\n        return a + b;\n    }\n}\n",
            "public class Calculator\n{\n\t/// <summary>Adds two integers.</summary>\n\tpublic int Add(int a, int b)\n\t{\n\t\treturn a + b;\n\t}\n}\n"),

        new(
            "S1-01c",
            "Indentation shift (4 -> 8 spaces) with multi-line raw string & XML <code>",
            CaseDomain.Both,
            ExpectSameHash: true,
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

        new(
            "S1-01d",
            "Indentation shift (4 -> 8 spaces) with interpolated multi-line raw string ($$\"\"\"...\"\"\")",
            CaseDomain.Code,
            ExpectSameHash: true,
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

        new(
            "S1-02",
            "Line endings (LF <-> CRLF)",
            CaseDomain.Both,
            ExpectSameHash: true,
            "public class Sample\n{\n    /// <summary>\n    /// Computes a value.\n    /// </summary>\n    public int Run(int x)\n    {\n        return x * 2;\n    }\n}\n",
            "public class Sample\r\n{\r\n    /// <summary>\r\n    /// Computes a value.\r\n    /// </summary>\r\n    public int Run(int x)\r\n    {\r\n        return x * 2;\r\n    }\r\n}\r\n"),

        new(
            "S1-03",
            "Added/removed blank lines and trailing spaces",
            CaseDomain.Code,
            ExpectSameHash: true,
            "public class Sample\n{\n    public int Compute(int x)\n    {\n        var y = x + 1;\n        return y * 2;\n    }\n}\n",
            "public class Sample\n{\n    public int Compute(int x)   \n    {   \n\n        var y = x + 1;   \n\n\n        return y * 2;\n\n    }\n}\n"),

        new(
            "S1-04",
            "Rewrapped method signature, parameter list, and multi-line LINQ chain",
            CaseDomain.Code,
            ExpectSameHash: true,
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

        new(
            "S1-05",
            "Brace style change (Allman <-> K&R)",
            CaseDomain.Code,
            ExpectSameHash: true,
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

        new(
            "S1-06a",
            "XML prefix spacing: ///<summary> vs ///   <summary>",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
            """
            public class Docs
            {
                ///<summary>Does X.</summary>
                public void Run() { }
            }
            """,
            """
            public class Docs
            {
                ///   <summary>Does X.</summary>
                public void Run() { }
            }
            """),

        new(
            "S1-06b",
            "XML doc style: /// <summary> vs /** <summary> */",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
            """
            public class Docs
            {
                /// <summary>Does X.</summary>
                public void Run() { }
            }
            """,
            """
            public class Docs
            {
                /** <summary>Does X.</summary> */
                public void Run() { }
            }
            """),

        new(
            "S1-07",
            "Single-line <summary>Does X.</summary> vs multi-line <summary>",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
            """
            public class Docs
            {
                /// <summary>Does X.</summary>
                public void Run() { }
            }
            """,
            """
            public class Docs
            {
                /// <summary>
                /// Does X.
                /// </summary>
                public void Run() { }
            }
            """),

        new(
            "S1-08",
            "Rewrapped prose lines inside <summary>, <param>, and <returns>",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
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

        new(
            "S1-09",
            "Extra blank /// lines and trailing spaces in doc comments",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
            "public class Docs\n{\n    /// <summary>Does X.</summary>\n    /// <param name=\"x\">The input.</param>\n    public void Run(int x) { }\n}\n",
            "public class Docs\n{\n    /// <summary>Does X.</summary>   \n    ///\n    ///   \n    /// <param name=\"x\">The input.</param>  \n    ///\n    public void Run(int x) { }\n}\n"),

        new(
            "S1-10",
            "Self-closing <see cref=\"Foo\"/> vs <see cref=\"Foo\"></see>",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
            """
            public class Docs
            {
                /// <summary>Uses <see cref="Foo"/> internally.</summary>
                public void Run() { }
            }
            """,
            """
            public class Docs
            {
                /// <summary>Uses <see cref="Foo"></see> internally.</summary>
                public void Run() { }
            }
            """),

        new(
            "S1-11",
            "XML attribute order & quote/entity equivalence (&lt; vs &#60;)",
            CaseDomain.XmlDoc,
            ExpectSameHash: true,
            """
            public class Docs
            {
                /// <summary>Checks x &lt; 10 with <see cref="Foo" langword="null"/>.</summary>
                public void Run() { }
            }
            """,
            """
            public class Docs
            {
                /// <summary>Checks x &#60; 10 with <see langword='null' cref='Foo'/>.</summary>
                public void Run() { }
            }
            """),
    ];

    public static IReadOnlyList<AdversarialCase> Suite2MustDiffer { get; } =
    [
        new(
            "S2-01",
            "Whitespace change inside verbatim string (@\"a  b\" vs @\"a b\")",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Strings
            {
                public string Get() => @"a  b";
            }
            """,
            """
            public class Strings
            {
                public string Get() => @"a b";
            }
            """),

        new(
            "S2-02a",
            "Whitespace/indentation change inside raw string literal (\"\"\"...\"\"\")",
            CaseDomain.Code,
            ExpectSameHash: false,
            """"
            public class RawStrings
            {
                public string Get()
                {
                    return """
                        line1
                          indented
                        """;
                }
            }
            """",
            """"
            public class RawStrings
            {
                public string Get()
                {
                    return """
                        line1
                            indented
                        """;
                }
            }
            """"),

        new(
            "S2-02b",
            "Whitespace change inside interpolated raw string literal ($$\"\"\"...\"\"\")",
            CaseDomain.Code,
            ExpectSameHash: false,
            """"
            public class RawInterp
            {
                public string Format(int x)
                {
                    return $$"""
                        value: {{x}}
                        """;
                }
            }
            """",
            """"
            public class RawInterp
            {
                public string Format(int x)
                {
                    return $$"""
                        value:  {{x}}
                        """;
                }
            }
            """"),

        new(
            "S2-03",
            "Whitespace/indentation change inside XML <code> block",
            CaseDomain.XmlDoc,
            ExpectSameHash: false,
            """
            public class Docs
            {
                /// <summary>
                /// Example:
                /// <code>
                ///   var x = 1;
                /// </code>
                /// </summary>
                public void Run() { }
            }
            """,
            """
            public class Docs
            {
                /// <summary>
                /// Example:
                /// <code>
                ///     var x = 1;
                /// </code>
                /// </summary>
                public void Run() { }
            }
            """),

        new(
            "S2-04a",
            "Single-character semantic edit: T -> T?",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Semantic
            {
                public string GetName(string input) => input;
            }
            """,
            """
            public class Semantic
            {
                public string? GetName(string input) => input;
            }
            """),

        new(
            "S2-04b",
            "Single-character semantic edit: < -> <=",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Semantic
            {
                public bool InRange(int x, int max) => x < max;
            }
            """,
            """
            public class Semantic
            {
                public bool InRange(int x, int max) => x <= max;
            }
            """),

        new(
            "S2-04c",
            "Single-character semantic edit: true -> false",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Semantic
            {
                public bool IsEnabled() => true;
            }
            """,
            """
            public class Semantic
            {
                public bool IsEnabled() => false;
            }
            """),

        new(
            "S2-04d",
            "Single-character semantic edit: && -> ||",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Semantic
            {
                public bool Check(bool a, bool b) => a && b;
            }
            """,
            """
            public class Semantic
            {
                public bool Check(bool a, bool b) => a || b;
            }
            """),

        new(
            "S2-05",
            "Renamed parameter or local variable",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Naming
            {
                public int Offset(int startIndex)
                {
                    var count = startIndex + 1;
                    return count;
                }
            }
            """,
            """
            public class Naming
            {
                public int Offset(int endIndex)
                {
                    var count = endIndex + 1;
                    return count;
                }
            }
            """),

        new(
            "S2-06a",
            "Added/changed #if DEBUG directive INSIDE member",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Directives
            {
                public int Run(int x)
                {
                    return x;
                }
            }
            """,
            """
            public class Directives
            {
                public int Run(int x)
                {
            #if DEBUG
                    System.Diagnostics.Debug.Assert(x >= 0);
            #endif
                    return x;
                }
            }
            """),

        new(
            "S2-06b",
            "Added #nullable enable directive AROUND member (file-level)",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Directives
            {
                public string Echo(string s) => s;
            }
            """,
            """
            #nullable enable
            public class Directives
            {
                public string Echo(string s) => s;
            }
            """),

        new(
            "S2-06c",
            "Changed preprocessor symbol (DEBUG defined vs undefined) for #if around member",
            CaseDomain.Code,
            ExpectSameHash: false,
            """
            public class Directives
            {
            #if DEBUG
                public int Run(int x) => x;
            #endif
            }
            """,
            """
            public class Directives
            {
            #if DEBUG
                public int Run(int x) => x;
            #endif
            }
            """,
            SymbolsA: ["DEBUG"],
            SymbolsB: ["DEBUG", "TRACE"]),

        new(
            "S2-07a",
            "Changed word inside <summary>",
            CaseDomain.XmlDoc,
            ExpectSameHash: false,
            """
            public class Docs
            {
                /// <summary>Returns values strictly less than max.</summary>
                public int Run(int max) => max;
            }
            """,
            """
            public class Docs
            {
                /// <summary>Returns values up to and including max.</summary>
                public int Run(int max) => max;
            }
            """),

        new(
            "S2-07b",
            "Changed cref target inside <exception>",
            CaseDomain.XmlDoc,
            ExpectSameHash: false,
            """
            public class Docs
            {
                /// <summary>Parses input.</summary>
                /// <exception cref="System.ArgumentNullException">Input is null.</exception>
                public int Parse(string s) => 0;
            }
            """,
            """
            public class Docs
            {
                /// <summary>Parses input.</summary>
                /// <exception cref="System.FormatException">Input is invalid.</exception>
                public int Parse(string s) => 0;
            }
            """),

        new(
            "S2-08",
            "Malformed XML doc comment (unclosed <summary>) must not crash and must detect text edit",
            CaseDomain.XmlDoc,
            ExpectSameHash: false,
            """
            public class Malformed
            {
                /// <summary>Does A.
                public void Run() { }
            }
            """,
            """
            public class Malformed
            {
                /// <summary>Does B.
                public void Run() { }
            }
            """),
    ];
}
