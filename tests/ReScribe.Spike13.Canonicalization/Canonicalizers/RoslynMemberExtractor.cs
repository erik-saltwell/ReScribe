using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Spike13.Canonicalization.Canonicalizers;

public sealed record ExtractedMember(
    SyntaxTree Tree,
    CSharpParseOptions ParseOptions,
    MemberDeclarationSyntax Member,
    string? RawDocXml,
    bool HasDocComment,
    string EnclosingDirectiveContext);

public static class RoslynMemberExtractor
{
    public static ExtractedMember Extract(
        string sourceCode,
        string? memberName = null,
        IEnumerable<string>? preprocessorSymbols = null,
        LanguageVersion languageVersion = LanguageVersion.CSharp14)
    {
        var parseOptions = new CSharpParseOptions(
            languageVersion: languageVersion,
            documentationMode: DocumentationMode.Parse,
            kind: SourceCodeKind.Regular,
            preprocessorSymbols: preprocessorSymbols ?? []);

        var tree = CSharpSyntaxTree.ParseText(sourceCode, parseOptions);
        var root = tree.GetCompilationUnitRoot();

        MemberDeclarationSyntax member = memberName is null
            ? FindPrimaryMember(root)
            : FindNamedMember(root, memberName);

        var (hasDoc, rawDocXml) = ExtractLeadingDocXml(member);
        var enclosingContext = ExtractEnclosingDirectiveContext(root, member, parseOptions);

        return new ExtractedMember(tree, parseOptions, member, rawDocXml, hasDoc, enclosingContext);
    }

    public static IReadOnlyList<ExtractedMember> ExtractAllMembers(
        string sourceCode,
        IEnumerable<string>? preprocessorSymbols = null,
        LanguageVersion languageVersion = LanguageVersion.CSharp14)
    {
        var parseOptions = new CSharpParseOptions(
            languageVersion: languageVersion,
            documentationMode: DocumentationMode.Parse,
            kind: SourceCodeKind.Regular,
            preprocessorSymbols: preprocessorSymbols ?? []);

        var tree = CSharpSyntaxTree.ParseText(sourceCode, parseOptions);
        var root = tree.GetCompilationUnitRoot();
        var results = new List<ExtractedMember>();

        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            // Skip container namespaces and outer wrapper types if we want leaf/documentable members,
            // or include all non-namespace declarations.
            if (member is BaseNamespaceDeclarationSyntax)
            {
                continue;
            }

            var (hasDoc, rawDocXml) = ExtractLeadingDocXml(member);
            var enclosingContext = ExtractEnclosingDirectiveContext(root, member, parseOptions);
            results.Add(new ExtractedMember(tree, parseOptions, member, rawDocXml, hasDoc, enclosingContext));
        }

        return results;
    }

    private static MemberDeclarationSyntax FindPrimaryMember(CompilationUnitSyntax root)
    {
        // Prefer the first non-type, non-namespace member (method/property/ctor/indexer/field);
        // fall back to the first type declaration.
        var nonType = root.DescendantNodes()
            .OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(m => m is not BaseNamespaceDeclarationSyntax and not BaseTypeDeclarationSyntax);

        if (nonType is not null)
        {
            return nonType;
        }

        return root.DescendantNodes()
            .OfType<MemberDeclarationSyntax>()
            .First(m => m is not BaseNamespaceDeclarationSyntax);
    }

    private static MemberDeclarationSyntax FindNamedMember(CompilationUnitSyntax root, string name)
    {
        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            var id = member switch
            {
                MethodDeclarationSyntax m => m.Identifier.ValueText,
                PropertyDeclarationSyntax p => p.Identifier.ValueText,
                ConstructorDeclarationSyntax c => c.Identifier.ValueText,
                BaseTypeDeclarationSyntax t => t.Identifier.ValueText,
                DelegateDeclarationSyntax d => d.Identifier.ValueText,
                FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.ValueText,
                EventDeclarationSyntax e => e.Identifier.ValueText,
                _ => null
            };

            if (string.Equals(id, name, StringComparison.Ordinal))
            {
                return member;
            }
        }

        throw new InvalidOperationException($"Member '{name}' not found in source.");
    }

    /// <summary>
    /// Strips leading XML documentation comment trivia from a member node so code hashing
    /// does not depend on XML doc comments (required for Problem 1/6 affirmation code hash).
    /// </summary>
    public static MemberDeclarationSyntax StripLeadingDocComments(MemberDeclarationSyntax member)
    {
        var leading = member.GetLeadingTrivia();
        if (!leading.Any(IsDocCommentTrivia))
        {
            return member;
        }

        var filtered = new List<SyntaxTrivia>(leading.Count);
        for (int i = 0; i < leading.Count; i++)
        {
            var t = leading[i];
            if (IsDocCommentTrivia(t))
            {
                // Also drop the indentation whitespace immediately preceding a doc comment trivia
                if (filtered.Count > 0 && filtered[^1].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    filtered.RemoveAt(filtered.Count - 1);
                }
                continue;
            }
            filtered.Add(t);
        }

        return member.WithLeadingTrivia(SyntaxFactory.TriviaList(filtered));
    }

    public static bool IsDocCommentTrivia(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
        trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// Extracts the raw XML interior of the member's leading XML documentation comment(s),
    /// handling both /// (single-line) and /** ... */ (multi-line) doc comments.
    /// Removes the exterior indentation + /// (or /** * */) prefix and at most one leading space
    /// per line so shifting member indentation never alters internal &lt;code&gt; indentation,
    /// while edits to internal &lt;code&gt; indentation are preserved verbatim.
    /// </summary>
    public static (bool HasDoc, string? RawXml) ExtractLeadingDocXml(MemberDeclarationSyntax member)
    {
        var docTrivias = member.GetLeadingTrivia()
            .Where(IsDocCommentTrivia)
            .ToList();

        if (docTrivias.Count == 0)
        {
            return (false, null);
        }

        var sb = new StringBuilder();
        foreach (var trivia in docTrivias)
        {
            if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                AppendSingleLineDocComment(trivia, sb);
            }
            else if (trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
            {
                AppendMultiLineDocComment(trivia, sb);
            }
        }

        return (true, sb.ToString());
    }

    private static void AppendSingleLineDocComment(SyntaxTrivia trivia, StringBuilder sb)
    {
        // Work from the trivia's full string (which starts at '///' and runs through the last line's newline).
        // Splitting lines and stripping optional leading whitespace + "///" + at most one space
        // is completely resilient even when the XML is malformed!
        var text = trivia.ToFullString().Replace("\r\n", "\n").Replace("\r", "\n");
        var lines = text.Split('\n');

        // A single-line doc trivia typically ends with a trailing newline, producing a trailing empty segment.
        int count = lines.Length;
        if (count > 0 && lines[count - 1].Length == 0)
        {
            count--;
        }

        for (int i = 0; i < count; i++)
        {
            var line = lines[i];
            int pos = 0;
            while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t'))
            {
                pos++;
            }

            if (pos + 3 <= line.Length && line[pos] == '/' && line[pos + 1] == '/' && line[pos + 2] == '/')
            {
                pos += 3;
                // Strip at most one single space immediately following '///'
                if (pos < line.Length && line[pos] == ' ')
                {
                    pos++;
                }
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }
            sb.Append(line, pos, line.Length - pos);
        }
    }

    private static void AppendMultiLineDocComment(SyntaxTrivia trivia, StringBuilder sb)
    {
        var text = trivia.ToFullString().Replace("\r\n", "\n").Replace("\r", "\n");

        // Strip opening "/**" and closing "*/"
        if (text.StartsWith("/**", StringComparison.Ordinal))
        {
            text = text[3..];
        }
        int endIdx = text.LastIndexOf("*/", StringComparison.Ordinal);
        if (endIdx >= 0)
        {
            text = text[..endIdx];
        }

        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            int pos = 0;
            if (i > 0)
            {
                while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t'))
                {
                    pos++;
                }
                // Strip optional leading '*' on continuation lines of /** ... */
                if (pos < line.Length && line[pos] == '*')
                {
                    pos++;
                    if (pos < line.Length && line[pos] == ' ')
                    {
                        pos++;
                    }
                }
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }
            sb.Append(line, pos, line.Length - pos);
        }
    }

    /// <summary>
    /// Captures compilation-affecting context around the member:
    /// - Language version &amp; sorted preprocessor symbols from ParseOptions
    /// - Active enclosing #nullable / #pragma / #if directives preceding the member in the SyntaxTree
    /// </summary>
    private static string ExtractEnclosingDirectiveContext(
        CompilationUnitSyntax root,
        MemberDeclarationSyntax member,
        CSharpParseOptions parseOptions)
    {
        var sb = new StringBuilder();
        sb.Append("lang=").Append(parseOptions.LanguageVersion).Append('\n');

        var symbols = parseOptions.PreprocessorSymbolNames
            .OrderBy(s => s, StringComparer.Ordinal);
        sb.Append("syms=").Append(string.Join(",", symbols)).Append('\n');

        // Track active directives up to the member's first non-trivia token start.
        int memberCodeStart = member.SpanStart;
        string nullableState = "default";
        var activeIfStack = new Stack<string>();
        var pragmaDirectives = new List<string>();

        for (var directive = root.GetFirstDirective(); directive is not null; directive = directive.GetNextDirective())
        {
            if (directive.SpanStart >= memberCodeStart)
            {
                break;
            }

            switch (directive)
            {
                case NullableDirectiveTriviaSyntax nd:
                    nullableState = CanonicalizeDirectiveTokens(nd);
                    break;
                case IfDirectiveTriviaSyntax ifd:
                    activeIfStack.Push(CanonicalizeDirectiveTokens(ifd));
                    break;
                case ElifDirectiveTriviaSyntax elifd:
                    if (activeIfStack.Count > 0) activeIfStack.Pop();
                    activeIfStack.Push(CanonicalizeDirectiveTokens(elifd));
                    break;
                case ElseDirectiveTriviaSyntax elsed:
                    if (activeIfStack.Count > 0)
                    {
                        var prev = activeIfStack.Pop();
                        activeIfStack.Push($"!({prev})");
                    }
                    else
                    {
                        activeIfStack.Push("#else");
                    }
                    break;
                case EndIfDirectiveTriviaSyntax:
                    if (activeIfStack.Count > 0) activeIfStack.Pop();
                    break;
                case PragmaWarningDirectiveTriviaSyntax pwd:
                    pragmaDirectives.Add(CanonicalizeDirectiveTokens(pwd));
                    break;
            }
        }

        sb.Append("nullable=").Append(nullableState).Append('\n');
        if (activeIfStack.Count > 0)
        {
            sb.Append("if=").Append(string.Join(" && ", activeIfStack.Reverse())).Append('\n');
        }
        if (pragmaDirectives.Count > 0)
        {
            sb.Append("pragma=").Append(string.Join(";", pragmaDirectives)).Append('\n');
        }

        return sb.ToString();
    }

    internal static string CanonicalizeDirectiveTokens(SyntaxNode directiveNode)
    {
        var sb = new StringBuilder();
        bool first = true;
        foreach (var tok in directiveNode.DescendantTokens(descendIntoTrivia: false))
        {
            if (tok.IsKind(SyntaxKind.EndOfDirectiveToken))
            {
                continue;
            }
            if (!first)
            {
                sb.Append(' ');
            }
            sb.Append(tok.Text);
            first = false;
        }
        return sb.ToString();
    }
}
