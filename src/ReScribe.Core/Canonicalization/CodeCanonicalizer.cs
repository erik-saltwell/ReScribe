using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Core.Canonicalization;

/// <summary>
/// Provides static methods that compute a deterministic SHA-256 hash and a canonical text representation of a Roslyn declaration node, incorporating its normalized tokens, preprocessor directive context derived from the syntax tree, and parse options. Ordinary comments are included only when <paramref name="includeOrdinaryComments"/> is requested by the caller of the relevant member, and the canonicalizer version is exposed as <see cref="CanonicalizerVersion"/>.
/// </summary>
public static class CodeCanonicalizer
{
    /// <summary>
    /// Identifies the version of the code canonicalization rules, <c>code-v1</c>, applied by <see cref="CodeCanonicalizer"/> when producing canonical code output.
    /// </summary>
    public const string CanonicalizerVersion = "code-v1";

    private static readonly ConditionalWeakTable<CSharpParseOptions, CachedParseOptionsStrings> ParseOptionsCache = new();
    private static readonly ConditionalWeakTable<SyntaxTree, IReadOnlyList<DirectiveTriviaSyntax>> TreeDirectivesCache = new();

    private sealed record CachedParseOptionsStrings(string EnclosingPrefix, string ParseOptionsHeader);

    /// <summary>
    /// Computes a lowercase hexadecimal SHA-256 hash of the canonical form of <paramref name="declarationNode"/> combined with its enclosing directive context from <paramref name="parseOptions"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="declarationNode"/> or <paramref name="parseOptions"/> is <c>null</c>.
    /// </summary>
    /// <param name="declarationNode">
    /// The syntax node to hash. A variable declarator of a field is normalized to its containing field declaration before hashing.
    /// </param>
    /// <param name="parseOptions">
    /// The C# parse options whose language version and preprocessor symbols contribute to the hash.
    /// </param>
    /// <param name="includeOrdinaryComments">
    /// <c>true</c> to include single-line and multi-line ordinary comments in the hash; <c>false</c> to ignore them.
    /// </param>
    /// <returns>A 64-character lowercase hexadecimal string representing the SHA-256 digest.</returns>
    public static string ComputeHash(
        SyntaxNode declarationNode,
        CSharpParseOptions parseOptions,
        bool includeOrdinaryComments = false)
    {
        ArgumentNullException.ThrowIfNull(declarationNode);
        ArgumentNullException.ThrowIfNull(parseOptions);

        var targetNode = NormalizeDeclarationNode(declarationNode);
        var enclosingContext = ExtractEnclosingDirectiveContext(targetNode, parseOptions);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        FeedString(hasher, 0x01, enclosingContext);

        var isFirstToken = true;
        foreach (var token in targetNode.DescendantTokens(descendIntoTrivia: false))
        {
            FeedRelevantTrivia(hasher, token.LeadingTrivia, skipDocComments: isFirstToken, includeOrdinaryComments);
            isFirstToken = false;

            FeedToken(hasher, token);
            FeedRelevantTrivia(hasher, token.TrailingTrivia, skipDocComments: false, includeOrdinaryComments);
        }

        Span<byte> digest = stackalloc byte[32];
        hasher.GetHashAndReset(digest);
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// Returns the canonical text form of <paramref name="declarationNode"/>, consisting of the enclosing directive context, a <c>---</c> separator, and one line per token that includes its kind and payload along with relevant directive trivia. A variable declarator within a field declaration is normalized to the enclosing field declaration. Throws <see cref="ArgumentNullException"/> if <paramref name="declarationNode"/> or <paramref name="parseOptions"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="declarationNode">
    /// The syntax node to canonicalize. A variable declarator whose parent is a field declaration is replaced by that field declaration.
    /// </param>
    /// <param name="parseOptions">
    /// The parse options whose language version and preprocessor symbols are included in the enclosing context.
    /// </param>
    /// <param name="includeOrdinaryComments">
    /// <see langword="true"/> to include single-line and multi-line ordinary comments in the output; otherwise, <see langword="false"/>.
    /// </param>
    /// <returns>
    /// The newline-delimited canonical representation of the node, with each line terminated by a newline character.
    /// </returns>
    public static string GetCanonicalRepresentation(
        SyntaxNode declarationNode,
        CSharpParseOptions parseOptions,
        bool includeOrdinaryComments = false)
    {
        ArgumentNullException.ThrowIfNull(declarationNode);
        ArgumentNullException.ThrowIfNull(parseOptions);

        var targetNode = NormalizeDeclarationNode(declarationNode);
        var enclosingContext = ExtractEnclosingDirectiveContext(targetNode, parseOptions);

        var sb = new StringBuilder();
        sb.Append(enclosingContext);
        sb.Append("---\n");

        var isFirstToken = true;
        foreach (var token in targetNode.DescendantTokens(descendIntoTrivia: false))
        {
            AppendRelevantTrivia(sb, token.LeadingTrivia, skipDocComments: isFirstToken, includeOrdinaryComments);
            isFirstToken = false;
            sb.Append((int)token.Kind()).Append(':').Append(GetCanonicalTokenPayload(token)).Append('\n');
            AppendRelevantTrivia(sb, token.TrailingTrivia, skipDocComments: false, includeOrdinaryComments);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Builds the canonical enclosing-context text for <paramref name="declarationNode"/> from the parse options and the preprocessor directives in its syntax tree that precede the node's start position.
    /// </summary>
    /// <param name="declarationNode">
    /// The syntax node whose position determines which preprocessor directives apply. Directives starting at or after its start are excluded.
    /// </param>
    /// <param name="parseOptions">
    /// The C# parse options whose language version and preprocessor symbol names are included in the returned text.
    /// </param>
    /// <returns>
    /// Newline-terminated text beginning with version, language version, and sorted preprocessor symbol lines, followed by a nullable=&lt;state&gt; line (<c>default</c> when no preceding nullable directive exists), and optional if= and pragma= lines. When the node has no syntax tree, only the leading version, language version, and symbol lines are returned.
    /// </returns>
    public static string ExtractEnclosingDirectiveContext(SyntaxNode declarationNode, CSharpParseOptions parseOptions)
    {
        var cachedOpts = GetCachedParseOptions(parseOptions);

        var tree = declarationNode.SyntaxTree;
        var directives = tree is not null ? GetTreeDirectives(tree) : [];
        if (directives.Count == 0)
        {
            return tree is not null
                ? cachedOpts.EnclosingPrefix + "nullable=default\n"
                : cachedOpts.EnclosingPrefix;
        }

        var sb = new StringBuilder(cachedOpts.EnclosingPrefix.Length + 64);
        sb.Append(cachedOpts.EnclosingPrefix);

        var memberCodeStart = declarationNode.SpanStart;
        var nullableState = "default";
        var activeIfStack = new Stack<string>();
        var pragmaDirectives = new List<string>();

        for (var i = 0; i < directives.Count; i++)
        {
            var directive = directives[i];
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
                case ElseDirectiveTriviaSyntax:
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

    /// <summary>
    /// Returns the parse-options header string that identifies the canonicalizer version, language version, and sorted preprocessor symbols of <paramref name="parseOptions"/>. Results are computed once per distinct <paramref name="parseOptions"/> instance and reused on later calls.
    /// </summary>
    /// <param name="parseOptions">The C# parse options whose header is extracted.</param>
    /// <returns>
    /// A pipe-delimited header string containing the canonicalizer version, language version, and semicolon-free comma-separated preprocessor symbols.
    /// </returns>
    public static string ExtractParseOptionsHeader(CSharpParseOptions parseOptions) =>
        GetCachedParseOptions(parseOptions).ParseOptionsHeader;

    private static CachedParseOptionsStrings GetCachedParseOptions(CSharpParseOptions parseOptions) =>
        ParseOptionsCache.GetValue(parseOptions, static opts =>
        {
            var syms = string.Join(",", opts.PreprocessorSymbolNames.OrderBy(s => s, StringComparer.Ordinal));
            var prefix = $"ver={CanonicalizerVersion}\nlang={opts.LanguageVersion}\nsyms={syms}\n";
            var header = $"{CanonicalizerVersion}|lang={opts.LanguageVersion}|syms={syms}";
            return new CachedParseOptionsStrings(prefix, header);
        });

    private static IReadOnlyList<DirectiveTriviaSyntax> GetTreeDirectives(SyntaxTree tree) =>
        TreeDirectivesCache.GetValue(tree, static t =>
        {
            if (t.GetRoot() is not CompilationUnitSyntax root || !root.ContainsDirectives)
            {
                return [];
            }

            var list = new List<DirectiveTriviaSyntax>();
            for (var directive = root.GetFirstDirective(); directive is not null; directive = directive.GetNextDirective())
            {
                if (directive is NullableDirectiveTriviaSyntax
                    or IfDirectiveTriviaSyntax
                    or ElifDirectiveTriviaSyntax
                    or ElseDirectiveTriviaSyntax
                    or EndIfDirectiveTriviaSyntax
                    or PragmaWarningDirectiveTriviaSyntax)
                {
                    list.Add(directive);
                }
            }

            return list.Count == 0 ? [] : list;
        });

    /// <summary>
    /// Determines whether <paramref name="trivia"/> is a single-line or multi-line XML documentation comment trivia.
    /// </summary>
    /// <param name="trivia">The syntax trivia to test.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="trivia"/> is a <c>SingleLineDocumentationCommentTrivia</c> or <c>MultiLineDocumentationCommentTrivia</c> kind; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsDocCommentTrivia(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
        trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    /// <summary>
    /// Returns the text of the descendant tokens of <paramref name="directiveNode"/> joined by single spaces, excluding end-of-directive tokens. Tokens are read from the node itself without descending into trivia.
    /// </summary>
    /// <param name="directiveNode">
    /// The preprocessor directive syntax node whose descendant tokens are rendered.
    /// </param>
    /// <returns>
    /// A string containing the token texts of <paramref name="directiveNode"/> separated by single space characters, or an empty string when no tokens remain after exclusions.
    /// </returns>
    public static string CanonicalizeDirectiveTokens(SyntaxNode directiveNode)
    {
        var sb = new StringBuilder();
        var first = true;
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

    private static SyntaxNode NormalizeDeclarationNode(SyntaxNode declarationNode)
    {
        if (declarationNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax fieldDecl } })
        {
            return fieldDecl;
        }

        return declarationNode;
    }

    private static void FeedRelevantTrivia(
        IncrementalHash hasher,
        SyntaxTriviaList triviaList,
        bool skipDocComments,
        bool includeOrdinaryComments)
    {
        foreach (var trivia in triviaList)
        {
            if (skipDocComments && IsDocCommentTrivia(trivia))
            {
                continue;
            }

            if (trivia.IsDirective)
            {
                var kind = trivia.Kind();
                if (kind is SyntaxKind.RegionDirectiveTrivia or SyntaxKind.EndRegionDirectiveTrivia)
                {
                    continue;
                }

                var structure = trivia.GetStructure();
                var text = structure is not null
                    ? CanonicalizeDirectiveTokens(structure)
                    : trivia.ToString().Trim();
                FeedTagged(hasher, (ushort)kind, text);
            }
            else if (includeOrdinaryComments &&
                     (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) ||
                      trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)))
            {
                FeedTagged(hasher, (ushort)trivia.Kind(), trivia.ToString().Replace("\r\n", "\n").Trim());
            }
        }
    }

    private static void AppendRelevantTrivia(
        StringBuilder sb,
        SyntaxTriviaList triviaList,
        bool skipDocComments,
        bool includeOrdinaryComments)
    {
        foreach (var trivia in triviaList)
        {
            if (skipDocComments && IsDocCommentTrivia(trivia))
            {
                continue;
            }

            if (trivia.IsDirective)
            {
                var kind = trivia.Kind();
                if (kind is SyntaxKind.RegionDirectiveTrivia or SyntaxKind.EndRegionDirectiveTrivia)
                {
                    continue;
                }

                var structure = trivia.GetStructure();
                var text = structure is not null
                    ? CanonicalizeDirectiveTokens(structure)
                    : trivia.ToString().Trim();
                sb.Append("DIR:").Append((int)kind).Append(':').Append(text).Append('\n');
            }
            else if (includeOrdinaryComments &&
                     (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) ||
                      trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)))
            {
                sb.Append("CMT:").Append((int)trivia.Kind()).Append(':')
                    .Append(trivia.ToString().Replace("\r\n", "\n").Trim()).Append('\n');
            }
        }
    }

    private static void FeedToken(IncrementalHash hasher, SyntaxToken token)
    {
        var payload = GetCanonicalTokenPayload(token);
        FeedTagged(hasher, (ushort)token.RawKind, payload);
    }

    private static string GetCanonicalTokenPayload(SyntaxToken token)
    {
        var kind = token.Kind();

        if (kind is SyntaxKind.MultiLineRawStringLiteralToken
            or SyntaxKind.Utf8MultiLineRawStringLiteralToken
            or SyntaxKind.InterpolatedStringTextToken)
        {
            return token.ValueText.Replace("\r\n", "\n");
        }

        if (kind is SyntaxKind.InterpolatedMultiLineRawStringStartToken
            or SyntaxKind.InterpolatedRawStringEndToken)
        {
            return token.Text.Trim();
        }

        if (kind is SyntaxKind.StringLiteralToken && token.Text.StartsWith("@\"", StringComparison.Ordinal))
        {
            return token.Text.Replace("\r\n", "\n");
        }

        return token.Text;
    }

    private static void FeedString(IncrementalHash hasher, byte tag, string value)
    {
        var maxBytes = Encoding.UTF8.GetMaxByteCount(value.Length);
        if (maxBytes <= 256)
        {
            Span<byte> buf = stackalloc byte[5 + maxBytes];
            buf[0] = tag;
            var written = Encoding.UTF8.GetBytes(value, buf[5..]);
            BinaryPrimitives.WriteInt32LittleEndian(buf[1..5], written);
            hasher.AppendData(buf[..(5 + written)]);
        }
        else
        {
            var rented = ArrayPool<byte>.Shared.Rent(5 + maxBytes);
            try
            {
                rented[0] = tag;
                var written = Encoding.UTF8.GetBytes(value, rented.AsSpan(5));
                BinaryPrimitives.WriteInt32LittleEndian(rented.AsSpan(1, 4), written);
                hasher.AppendData(rented.AsSpan(0, 5 + written));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static void FeedTagged(IncrementalHash hasher, ushort kind, string payload)
    {
        var maxBytes = Encoding.UTF8.GetMaxByteCount(payload.Length);
        if (maxBytes <= 256)
        {
            Span<byte> buf = stackalloc byte[6 + maxBytes];
            BinaryPrimitives.WriteUInt16LittleEndian(buf[0..2], kind);
            var written = Encoding.UTF8.GetBytes(payload, buf[6..]);
            BinaryPrimitives.WriteInt32LittleEndian(buf[2..6], written);
            hasher.AppendData(buf[..(6 + written)]);
        }
        else
        {
            var rented = ArrayPool<byte>.Shared.Rent(6 + maxBytes);
            try
            {
                BinaryPrimitives.WriteUInt16LittleEndian(rented.AsSpan(0, 2), kind);
                var written = Encoding.UTF8.GetBytes(payload, rented.AsSpan(6));
                BinaryPrimitives.WriteInt32LittleEndian(rented.AsSpan(2, 4), written);
                hasher.AppendData(rented.AsSpan(0, 6 + written));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }
}
