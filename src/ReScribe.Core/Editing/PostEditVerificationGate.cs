using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Canonicalization;

namespace ReScribe.Core.Editing;

/// <summary>
/// Verifies that an edit from <paramref name="originalText"/> to <paramref name="updatedText"/> changes only the applied <paramref name="appliedChanges"/> regions, leaves protected spans untouched, preserves the executable token stream and preprocessor directives, and introduces no new error or XML documentation diagnostics (CS1570 through CS1573).
/// </summary>
public sealed class PostEditVerificationGate
{
    /// <summary>
    /// Verifies that an edit from <paramref name="originalText"/> to <paramref name="updatedText"/> preserves untouched text outside <paramref name="appliedChanges"/>, avoids overlapping <paramref name="protectedSpans"/>, keeps the non-documentation token stream and preprocessor directives identical, and introduces no new XML documentation or syntax diagnostics. Throws <see cref="ArgumentNullException"/> if <paramref name="originalText"/>, <paramref name="updatedText"/>, <paramref name="parseOptions"/>, or <paramref name="appliedChanges"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="originalText">The source text before the edit.</param>
    /// <param name="updatedText">The source text after the edit.</param>
    /// <param name="parseOptions">
    /// The parse options used to parse both texts; documentation mode is overridden to diagnose mode for verification.
    /// </param>
    /// <param name="appliedChanges">
    /// The text changes applied to produce <paramref name="updatedText"/>; changes that overlap a protected span cause verification to fail.
    /// </param>
    /// <param name="protectedSpans">
    /// Spans of the original text that must not be overlapped by any change, or <see langword="null"/> for none.
    /// </param>
    /// <returns>
    /// A <see cref="PostEditGateResult"/> reporting the overall pass or fail status, each individual check result, and the error messages for failed checks.
    /// </returns>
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

    /// <summary>
    /// Runs post-edit verification on <paramref name="originalText"/> and <paramref name="updatedText"/> and throws <see cref="PostEditVerificationException"/> if any gate check fails.
    /// </summary>
    /// <param name="filePath">
    /// The path of the file being edited, included in the thrown <see cref="PostEditVerificationException"/>.
    /// </param>
    /// <param name="originalText">The source text before the edit.</param>
    /// <param name="updatedText">The source text after the edit.</param>
    /// <param name="parseOptions">The parse options used to parse both texts during verification.</param>
    /// <param name="appliedChanges">
    /// The text changes that produced <paramref name="updatedText"/>. A change that overlaps a protected span causes verification to fail.
    /// </param>
    /// <param name="protectedSpans">
    /// Spans of <paramref name="originalText"/> that no change may overlap, or <see langword="null"/> for none.
    /// </param>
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
