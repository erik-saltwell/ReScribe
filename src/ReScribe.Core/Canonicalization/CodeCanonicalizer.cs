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
/// Production port of Spike 13 Candidate B: Roslyn Token-Stream Canonicalizer.
/// Streams length-prefixed UTF-8 token payloads, non-#region directives, and enclosing parse/directive
/// context directly into SHA-256 with zero AST rewriting and zero external formatting dependencies.
/// </summary>
public static class CodeCanonicalizer
{
    public const string CanonicalizerVersion = "code-v1";

    private static readonly ConditionalWeakTable<CSharpParseOptions, CachedParseOptionsStrings> ParseOptionsCache = new();
    private static readonly ConditionalWeakTable<SyntaxTree, IReadOnlyList<DirectiveTriviaSyntax>> TreeDirectivesCache = new();

    private sealed record CachedParseOptionsStrings(string EnclosingPrefix, string ParseOptionsHeader);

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

    public static bool IsDocCommentTrivia(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
        trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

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
