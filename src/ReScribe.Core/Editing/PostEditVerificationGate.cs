using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Canonicalization;

namespace ReScribe.Core.Editing;

/// <summary>
/// Hard 3-part post-edit verification gate (Functional Spec §9.4) run before any file is written to disk:
/// 1. Byte-identical outside approved owned XML spans (and zero overlap with protected/ignored spans).
/// 2. Identical non-documentation C# tokens and compilation-affecting preprocessor directives when
///    reparsed with identical <see cref="CSharpParseOptions"/>.
/// 3. Zero new syntax or XML documentation diagnostics under <see cref="DocumentationMode.Diagnose"/>.
/// </summary>
public sealed class PostEditVerificationGate
{
    public PostEditGateResult Verify(
        SourceText originalText,
        SourceText updatedText,
        CSharpParseOptions parseOptions,
        IReadOnlyList<TextChange> appliedChanges,
        IReadOnlyList<TextSpan>? protectedSpans = null)
    {
        ArgumentNullException.ThrowIfNull(originalText);
        ArgumentNullException.ThrowIfNull(updatedText);
        ArgumentNullException.ThrowIfNull(parseOptions);
        ArgumentNullException.ThrowIfNull(appliedChanges);

        var errors = new List<string>();
        var origString = originalText.ToString();
        var updString = updatedText.ToString();

        // Invariant 1: Byte-identical outside owned spans + protected spans untouched.
        var untouchedByteIdentical = VerifyByteIdenticalOutsideOwnedSpans(
            origString,
            updString,
            appliedChanges,
            protectedSpans ?? [],
            errors);

        // Invariant 2: Identical non-doc C# tokens and compilation-affecting directives.
        var diagnoseOpts = parseOptions.WithDocumentationMode(DocumentationMode.Diagnose);
        var origTree = CSharpSyntaxTree.ParseText(originalText, diagnoseOpts);
        var updTree = CSharpSyntaxTree.ParseText(updatedText, diagnoseOpts);

        var tokensAndDirectivesIdentical = VerifyTokensAndDirectivesIdentical(origTree, updTree, errors);

        // Invariant 3: Zero new syntax or XML doc diagnostics (CS1570..CS1573).
        var zeroNewDiags = VerifyZeroNewDiagnostics(origTree, updTree, errors);

        return new PostEditGateResult(
            Passed: untouchedByteIdentical && tokensAndDirectivesIdentical && zeroNewDiags,
            UntouchedSpansByteIdentical: untouchedByteIdentical,
            ExecutableTokensAndDirectivesIdentical: tokensAndDirectivesIdentical,
            ZeroNewDiagnostics: zeroNewDiags,
            Errors: errors);
    }

    public void VerifyOrThrow(
        string filePath,
        SourceText originalText,
        SourceText updatedText,
        CSharpParseOptions parseOptions,
        IReadOnlyList<TextChange> appliedChanges,
        IReadOnlyList<TextSpan>? protectedSpans = null)
    {
        var result = Verify(originalText, updatedText, parseOptions, appliedChanges, protectedSpans);
        if (!result.Passed)
        {
            throw new PostEditVerificationException(filePath, result.Errors);
        }
    }

    private static bool VerifyByteIdenticalOutsideOwnedSpans(
        string originalSource,
        string updatedSource,
        IReadOnlyList<TextChange> appliedChanges,
        IReadOnlyList<TextSpan> protectedSpans,
        List<string> errors)
    {
        var ok = true;
        var sortedChanges = appliedChanges
            .OrderBy(c => c.Span.Start)
            .ThenBy(c => c.Span.Length)
            .ToList();

        // Verify no change overlaps any protected (ignore / custom / <include> / <inheritdoc>) span.
        foreach (var protectedSpan in protectedSpans)
        {
            foreach (var ch in sortedChanges)
            {
                if (ch.Span.Length > 0 && ch.Span.OverlapsWith(protectedSpan))
                {
                    ok = false;
                    errors.Add($"Edit span {ch.Span} overlaps protected span {protectedSpan}.");
                }
                else if (ch.Span.Length == 0 &&
                         ch.Span.Start > protectedSpan.Start &&
                         ch.Span.Start < protectedSpan.End)
                {
                    ok = false;
                    errors.Add($"Insertion at {ch.Span.Start} splits protected span {protectedSpan}.");
                }
            }
        }

        // Verify every untouched slice between owned spans is bit-for-bit identical.
        var origCursor = 0;
        var updCursor = 0;

        foreach (var ch in sortedChanges)
        {
            if (ch.Span.Start < origCursor || ch.Span.End > originalSource.Length)
            {
                ok = false;
                errors.Add($"Invalid or overlapping edit span {ch.Span}.");
                return false;
            }

            var unchangedLen = ch.Span.Start - origCursor;
            if (unchangedLen > 0)
            {
                if (updCursor + unchangedLen > updatedSource.Length ||
                    !originalSource.AsSpan(origCursor, unchangedLen).SequenceEqual(updatedSource.AsSpan(updCursor, unchangedLen)))
                {
                    ok = false;
                    errors.Add($"Untouched span mismatch before offset {ch.Span.Start}.");
                }
            }

            origCursor = ch.Span.End;
            updCursor += unchangedLen + (ch.NewText?.Length ?? 0);
        }

        var remainingOrig = originalSource.Length - origCursor;
        var remainingUpd = updatedSource.Length - updCursor;
        if (remainingOrig != remainingUpd ||
            (remainingOrig > 0 && !originalSource.AsSpan(origCursor).SequenceEqual(updatedSource.AsSpan(updCursor))))
        {
            ok = false;
            errors.Add("Untouched trailing span mismatch outside owned edit spans.");
        }

        return ok;
    }

    private static bool VerifyTokensAndDirectivesIdentical(
        SyntaxTree origTree,
        SyntaxTree updTree,
        List<string> errors)
    {
        var ok = true;
        var origRoot = origTree.GetCompilationUnitRoot();
        var updRoot = updTree.GetCompilationUnitRoot();

        // 1. Non-documentation C# tokens.
        var origTokens = origRoot.DescendantTokens(descendIntoTrivia: false)
            .Select(t => (t.Kind(), t.Text))
            .ToList();
        var updTokens = updRoot.DescendantTokens(descendIntoTrivia: false)
            .Select(t => (t.Kind(), t.Text))
            .ToList();

        if (!origTokens.SequenceEqual(updTokens))
        {
            ok = false;
            errors.Add($"Executable C# token stream changed (original: {origTokens.Count} tokens, updated: {updTokens.Count} tokens).");
        }

        // 2. Compilation-affecting directives (#if, #elif, #else, #endif, #pragma, #nullable, #region, #endregion, etc.).
        var origDirectives = ExtractDirectives(origRoot);
        var updDirectives = ExtractDirectives(updRoot);

        if (!origDirectives.SequenceEqual(updDirectives))
        {
            ok = false;
            errors.Add($"Preprocessor directives changed (original: {origDirectives.Count}, updated: {updDirectives.Count}).");
        }

        return ok;
    }

    private static List<(SyntaxKind Kind, string CanonicalText)> ExtractDirectives(CompilationUnitSyntax root)
    {
        var list = new List<(SyntaxKind, string)>();
        for (var directive = root.GetFirstDirective(); directive is not null; directive = directive.GetNextDirective())
        {
            list.Add((directive.Kind(), CodeCanonicalizer.CanonicalizeDirectiveTokens(directive)));
        }

        return list;
    }

    private static bool VerifyZeroNewDiagnostics(
        SyntaxTree origTree,
        SyntaxTree updTree,
        List<string> errors)
    {
        var origCounts = CountRelevantDiagnostics(origTree);
        var updCounts = CountRelevantDiagnostics(updTree);

        var ok = true;
        foreach (var (key, updCount) in updCounts)
        {
            origCounts.TryGetValue(key, out var origCount);
            if (updCount > origCount)
            {
                ok = false;
                errors.Add($"Introduced new Roslyn diagnostic: {key}");
            }
        }

        return ok;
    }

    private static Dictionary<string, int> CountRelevantDiagnostics(SyntaxTree tree)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in tree.GetDiagnostics())
        {
            if (d.Severity == DiagnosticSeverity.Error ||
                d.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            {
                var key = $"{d.Id}: {d.GetMessage()}";
                counts[key] = counts.TryGetValue(key, out var c) ? c + 1 : 1;
            }
        }

        return counts;
    }
}
