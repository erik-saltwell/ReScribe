using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CSharpier.Core;
using CSharpier.Core.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Spike13.Canonicalization.Canonicalizers;

public interface ICodeCanonicalizer
{
    string Name { get; }
    string ComputeHash(ExtractedMember extracted);
    string? GetCanonicalRepresentation(ExtractedMember extracted);
}

/// <summary>
/// Candidate A: Roslyn SyntaxNode.NormalizeWhitespace() (with leading XML doc trivia stripped).
/// </summary>
public sealed class NormalizeWhitespaceCodeCanonicalizer(
    bool includeEnclosingContext = false,
    bool stripOrdinaryComments = false) : ICodeCanonicalizer
{
    public string Name => includeEnclosingContext
        ? "A: Roslyn NormalizeWhitespace (+ctx)"
        : "A: Roslyn NormalizeWhitespace (stock)";

    public string? GetCanonicalRepresentation(ExtractedMember extracted)
    {
        var stripped = RoslynMemberExtractor.StripLeadingDocComments(extracted.Member);
        if (stripOrdinaryComments)
        {
            stripped = (MemberDeclarationSyntax)new OrdinaryCommentStripper().Visit(stripped)!;
        }

        var normalized = stripped.NormalizeWhitespace(indentation: "    ", eol: "\n").ToFullString();
        if (includeEnclosingContext)
        {
            return extracted.EnclosingDirectiveContext + "---\n" + normalized;
        }
        return normalized;
    }

    public string ComputeHash(ExtractedMember extracted)
    {
        var canonical = GetCanonicalRepresentation(extracted)!;
        return HashHelper.Sha256Hex(canonical);
    }

    private sealed class OrdinaryCommentStripper : CSharpSyntaxRewriter
    {
        public OrdinaryCommentStripper() : base(visitIntoStructuredTrivia: false) { }

        public override SyntaxTrivia VisitTrivia(SyntaxTrivia trivia)
        {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) ||
                trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            {
                return default;
            }
            return base.VisitTrivia(trivia);
        }
    }
}

/// <summary>
/// Candidate B: Roslyn Token-Stream Canonicalizer.
/// Streams (SyntaxKind, length, UTF-8 bytes) + directives + enclosing context directly into SHA-256.
/// Zero AST rewriting and zero pretty-printing.
/// </summary>
public sealed class TokenStreamCodeCanonicalizer(bool includeOrdinaryComments = false) : ICodeCanonicalizer
{
    public string Name => includeOrdinaryComments
        ? "B: Roslyn Token-Stream (+comments)"
        : "B: Roslyn Token-Stream";

    public string ComputeHash(ExtractedMember extracted)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        // 1. Enclosing compilation & directive context (parse options, #nullable, enclosing #if, #pragma)
        FeedString(hasher, 0x01, extracted.EnclosingDirectiveContext);

        // 2. Walk member tokens in exact lexical order (skipping leading doc comments on first token)
        bool isFirstToken = true;
        foreach (var token in extracted.Member.DescendantTokens(descendIntoTrivia: false))
        {
            FeedRelevantTrivia(hasher, token.LeadingTrivia, skipDocComments: isFirstToken);
            isFirstToken = false;

            FeedToken(hasher, token);

            FeedRelevantTrivia(hasher, token.TrailingTrivia, skipDocComments: false);
        }

        Span<byte> digest = stackalloc byte[32];
        hasher.GetHashAndReset(digest);
        return Convert.ToHexStringLower(digest);
    }

    public string? GetCanonicalRepresentation(ExtractedMember extracted)
    {
        var sb = new StringBuilder();
        sb.Append(extracted.EnclosingDirectiveContext);
        sb.Append("---\n");

        bool isFirstToken = true;
        foreach (var token in extracted.Member.DescendantTokens(descendIntoTrivia: false))
        {
            AppendRelevantTrivia(sb, token.LeadingTrivia, skipDocComments: isFirstToken);
            isFirstToken = false;
            sb.Append((int)token.Kind()).Append(':').Append(GetCanonicalTokenPayload(token)).Append('\n');
            AppendRelevantTrivia(sb, token.TrailingTrivia, skipDocComments: false);
        }

        return sb.ToString();
    }

    private void FeedRelevantTrivia(IncrementalHash hasher, SyntaxTriviaList triviaList, bool skipDocComments)
    {
        foreach (var trivia in triviaList)
        {
            if (skipDocComments && RoslynMemberExtractor.IsDocCommentTrivia(trivia))
            {
                continue;
            }

            if (trivia.IsDirective)
            {
                var kind = trivia.Kind();
                // #region / #endregion have zero semantic or compilation effect
                if (kind is SyntaxKind.RegionDirectiveTrivia or SyntaxKind.EndRegionDirectiveTrivia)
                {
                    continue;
                }

                var structure = trivia.GetStructure();
                var text = structure is not null
                    ? RoslynMemberExtractor.CanonicalizeDirectiveTokens(structure)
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

    private void AppendRelevantTrivia(StringBuilder sb, SyntaxTriviaList triviaList, bool skipDocComments)
    {
        foreach (var trivia in triviaList)
        {
            if (skipDocComments && RoslynMemberExtractor.IsDocCommentTrivia(trivia))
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
                    ? RoslynMemberExtractor.CanonicalizeDirectiveTokens(structure)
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

        // Multi-line raw string literals & interpolated raw string text:
        // Roslyn's ValueText already strips the closing delimiter's common indentation, so shifting
        // the containing method's indentation produces the exact same ValueText, while any edit to
        // internal whitespace or relative indentation changes ValueText!
        if (kind is SyntaxKind.MultiLineRawStringLiteralToken
            or SyntaxKind.Utf8MultiLineRawStringLiteralToken
            or SyntaxKind.InterpolatedStringTextToken)
        {
            return token.ValueText.Replace("\r\n", "\n");
        }

        // Interpolated multi-line raw string delimiters include the opening/closing newline and
        // closing indentation in Text; trim leading/trailing whitespace so method indentation shifts
        // and CRLF<->LF do not change the delimiter payload (the quote/dollar count is preserved).
        if (kind is SyntaxKind.InterpolatedMultiLineRawStringStartToken
            or SyntaxKind.InterpolatedRawStringEndToken)
        {
            return token.Text.Trim();
        }

        // Verbatim string literals: normalize file line endings (\r\n -> \n) only, preserving all spaces/tabs.
        if (kind is SyntaxKind.StringLiteralToken && token.Text.StartsWith("@\"", StringComparison.Ordinal))
        {
            return token.Text.Replace("\r\n", "\n");
        }

        return token.Text;
    }

    private static void FeedString(IncrementalHash hasher, byte tag, string value)
    {
        int maxBytes = Encoding.UTF8.GetMaxByteCount(value.Length);
        if (maxBytes <= 256)
        {
            Span<byte> buf = stackalloc byte[5 + maxBytes];
            buf[0] = tag;
            int written = Encoding.UTF8.GetBytes(value, buf[5..]);
            BinaryPrimitives.WriteInt32LittleEndian(buf[1..5], written);
            hasher.AppendData(buf[..(5 + written)]);
        }
        else
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(5 + maxBytes);
            try
            {
                rented[0] = tag;
                int written = Encoding.UTF8.GetBytes(value, rented.AsSpan(5));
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
        int maxBytes = Encoding.UTF8.GetMaxByteCount(payload.Length);
        if (maxBytes <= 256)
        {
            Span<byte> buf = stackalloc byte[6 + maxBytes];
            BinaryPrimitives.WriteUInt16LittleEndian(buf[0..2], kind);
            int written = Encoding.UTF8.GetBytes(payload, buf[6..]);
            BinaryPrimitives.WriteInt32LittleEndian(buf[2..6], written);
            hasher.AppendData(buf[..(6 + written)]);
        }
        else
        {
            byte[] rented = ArrayPool<byte>.Shared.Rent(6 + maxBytes);
            try
            {
                BinaryPrimitives.WriteUInt16LittleEndian(rented.AsSpan(0, 2), kind);
                int written = Encoding.UTF8.GetBytes(payload, rented.AsSpan(6));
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

/// <summary>
/// Candidate C: CSharpier.Core (CSharpFormatter.Format) on a dummy-wrapped member snippet.
/// </summary>
public sealed class CSharpierCodeCanonicalizer(bool includeEnclosingContext = false) : ICodeCanonicalizer
{
    private static readonly CodeFormatterOptions Options = new()
    {
        Width = 100,
        IndentStyle = IndentStyle.Spaces,
        IndentSize = 4,
        EndOfLine = EndOfLine.LF
    };

    public string Name => includeEnclosingContext
        ? "C: CSharpier.Core (+ctx)"
        : "C: CSharpier.Core (stock)";

    public string? GetCanonicalRepresentation(ExtractedMember extracted)
    {
        var stripped = RoslynMemberExtractor.StripLeadingDocComments(extracted.Member);
        var memberText = stripped.ToFullString();

        // Top-level types can be formatted directly; type members need a dummy class wrapper
        // because C# does not permit accessibility modifiers (e.g. 'public') on top-level methods.
        string input = stripped is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax
            ? memberText
            : $"class __SpikeWrapper\n{{\n{memberText}\n}}\n";

        var result = CSharpFormatter.Format(input, Options);
        var formatted = result.Code;

        if (includeEnclosingContext)
        {
            return extracted.EnclosingDirectiveContext + "---\n" + formatted;
        }
        return formatted;
    }

    public string ComputeHash(ExtractedMember extracted)
    {
        var canonical = GetCanonicalRepresentation(extracted)!;
        return HashHelper.Sha256Hex(canonical);
    }
}

public static class HashHelper
{
    public static string Sha256Hex(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(bytes, digest);
        return Convert.ToHexStringLower(digest);
    }
}
