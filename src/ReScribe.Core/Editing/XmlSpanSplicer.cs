using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;

namespace ReScribe.Core.Editing;

/// <summary>
/// Plans and applies approved XML documentation span edits to a <see cref="SourceText"/> for a set of target members, returning a <see cref="SplicePlanResult"/> that contains the original text, the updated text, the merged text changes, protected spans, and the applied edits. Returns the original text unchanged when no edits apply, and throws <see cref="ArgumentNullException"/> if <paramref name="originalText"/> or <paramref name="memberEdits"/> is <see langword="null"/>.
/// </summary>
public sealed class XmlSpanSplicer
{
    /// <summary>
    /// Plans splice edits for each member whose edit list is non-empty and whose <see cref="ReScribe.Core.Models.TargetMember.HasMalformedXml"/> flag is <see langword="false"/>, then applies the coalesced, position-sorted text changes to <paramref name="originalText"/>. Throws <see cref="System.ArgumentNullException"/> if <paramref name="originalText"/> or <paramref name="memberEdits"/> is <see langword="null"/>, or <see cref="System.InvalidOperationException"/> if planned edit spans overlap.
    /// </summary>
    /// <param name="originalText">
    /// The source text to splice. Returned unchanged in the result's original text when no changes are planned.
    /// </param>
    /// <param name="memberEdits">
    /// Pairs of target member and its approved span edits. Members with no edits or malformed existing XML documentation are skipped.
    /// </param>
    /// <returns>
    /// A <see cref="ReScribe.Core.Editing.SplicePlanResult"/> containing the original text, the updated text, the applied text changes, the protected spans, and the applied edits.
    /// </returns>
    public SplicePlanResult ApplyEdits(
        SourceText originalText,
        IReadOnlyList<(TargetMember Member, IReadOnlyList<ApprovedSpanEdit> Edits)> memberEdits)
    {
        ArgumentNullException.ThrowIfNull(originalText);
        ArgumentNullException.ThrowIfNull(memberEdits);

        var eol = DetectLineEnding(originalText);
        var rawChanges = new List<TextChange>();
        var protectedSpans = new List<TextSpan>();
        var appliedEdits = new List<AppliedEdit>();

        foreach (var (member, edits) in memberEdits)
        {
            if (edits.Count == 0 || member.HasMalformedXml)
            {
                continue;
            }

            PlanMemberEdits(originalText, member, edits, eol, rawChanges, protectedSpans, appliedEdits);
        }

        if (rawChanges.Count == 0)
        {
            return new SplicePlanResult(originalText, originalText, [], protectedSpans, []);
        }

        var mergedChanges = CoalesceAndSortChanges(rawChanges);
        var updatedText = originalText.WithChanges(mergedChanges);

        return new SplicePlanResult(
            originalText,
            updatedText,
            mergedChanges,
            protectedSpans,
            appliedEdits);
    }

    private static void PlanMemberEdits(
        SourceText originalText,
        TargetMember member,
        IReadOnlyList<ApprovedSpanEdit> edits,
        string eol,
        List<TextChange> changes,
        List<TextSpan> protectedSpans,
        List<AppliedEdit> appliedEdits)
    {
        var hostNode = XmlDocSyntaxHelper.GetTriviaHostNode(member.DeclarationNode);
        var hostStartLine = originalText.Lines.GetLineFromPosition(hostNode.SpanStart);
        var indent = ExtractLeadingIndentation(hostStartLine.ToString());
        var docTrivia = XmlDocSyntaxHelper.GetDocumentationCommentTrivia(member.DeclarationNode);
        var applicability = ApplicabilityAnalyzer.Analyze(member.Symbol, member.DeclarationNode);

        // Case 1: Brand-new documentation block (no existing doc comment).
        if (docTrivia is null)
        {
            var insertPos = hostStartLine.Start;
            const string docPrefix = "/// ";

            var inheritDocEdit = edits.FirstOrDefault(e => e.Operation == DocEditOperation.InsertInheritDoc);
            if (inheritDocEdit is not null)
            {
                var line = WriteTimeNormalizer.FormatInheritDocLine(inheritDocEdit.TargetName, indent, docPrefix, eol);
                changes.Add(new TextChange(new TextSpan(insertPos, 0), line));
                appliedEdits.Add(new AppliedEdit(
                    member.FilePath,
                    member.DocId,
                    "inheritdoc",
                    AppliedEditAction.InheritDoc,
                    inheritDocEdit.Category));
                return;
            }

            var adds = edits
                .Where(e => e.Operation == DocEditOperation.AddSection && e.Section is not null)
                .Select((e, idx) => (Edit: e, Order: idx))
                .OrderBy(x => GetCanonicalRank(x.Edit.Section!.Value))
                .ThenBy(x => GetParameterOrdinal(x.Edit.Section!.Value, x.Edit.TargetName, applicability))
                .ThenBy(x => x.Order)
                .ToList();

            if (adds.Count == 0)
            {
                return;
            }

            var sb = new StringBuilder();
            foreach (var (edit, _) in adds)
            {
                var section = edit.Section!.Value;
                sb.Append(WriteTimeNormalizer.FormatSectionLines(
                    section,
                    edit.TargetName,
                    edit.XmlContent ?? string.Empty,
                    indent,
                    docPrefix,
                    eol));

                appliedEdits.Add(new AppliedEdit(
                    member.FilePath,
                    member.DocId,
                    DocSectionMatrix.ToSelectorName(section),
                    AppliedEditAction.Added,
                    edit.Category));
            }

            changes.Add(new TextChange(new TextSpan(insertPos, 0), sb.ToString()));
            return;
        }

        // Case 2: Existing documentation block — inspect all top-level XML elements in document order.
        var isMultiLineBlock = docTrivia.ParentTrivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
        var existingPrefix = isMultiLineBlock ? "/// " : DetectDocPrefix(originalText, docTrivia);
        var existingElements = InspectTopLevelElements(originalText, docTrivia, member);

        foreach (var el in existingElements)
        {
            if (el.IsProtected)
            {
                protectedSpans.Add(el.LineSpan);
            }
        }

        var managedById = existingElements
            .Where(e => e.ElementId is not null)
            .ToDictionary(e => e.ElementId!, StringComparer.OrdinalIgnoreCase);

        var removedIndices = new HashSet<int>();
        var memberChanges = new List<TextChange>();
        var memberApplied = new List<AppliedEdit>();

        // 2a. Process removals and updates on existing elements (never touching protected elements!).
        foreach (var edit in edits)
        {
            if (edit.Operation is not (DocEditOperation.RemoveSection or DocEditOperation.UpdateSection))
            {
                continue;
            }

            ExistingElementInfo? targetEl = ResolveTargetElement(edit, existingElements, managedById);
            if (targetEl is null || targetEl.IsProtected)
            {
                continue;
            }

            if (edit.Operation == DocEditOperation.RemoveSection)
            {
                if (!removedIndices.Add(targetEl.Index))
                {
                    continue;
                }

                memberChanges.Add(new TextChange(targetEl.EditSpan, string.Empty));
                memberApplied.Add(new AppliedEdit(
                    member.FilePath,
                    member.DocId,
                    targetEl.Section is { } sec ? DocSectionMatrix.ToSelectorName(sec) : targetEl.TagName,
                    AppliedEditAction.Removed,
                    edit.Category));
            }
            else if (edit.Operation == DocEditOperation.UpdateSection)
            {
                if (removedIndices.Contains(targetEl.Index))
                {
                    continue;
                }

                var section = edit.Section ?? targetEl.Section;
                if (section is null)
                {
                    continue;
                }

                var formatted = isMultiLineBlock && !targetEl.IsIsolatedLines
                    ? BuildInlineSingleElement(section.Value, edit.TargetName ?? targetEl.TargetName, edit.XmlContent ?? string.Empty)
                    : WriteTimeNormalizer.FormatSectionLines(
                        section.Value,
                        edit.TargetName ?? targetEl.TargetName,
                        edit.XmlContent ?? string.Empty,
                        indent,
                        existingPrefix,
                        eol);

                memberChanges.Add(new TextChange(targetEl.EditSpan, formatted));
                memberApplied.Add(new AppliedEdit(
                    member.FilePath,
                    member.DocId,
                    DocSectionMatrix.ToSelectorName(section.Value),
                    AppliedEditAction.Updated,
                    edit.Category));
            }
        }

        // 2b. Process additions — insert each new sibling into its natural canonical slot without
        //     moving or reformatting untouched siblings.
        var addEdits = edits
            .Where(e => e.Operation == DocEditOperation.AddSection && e.Section is not null)
            .Select((e, idx) => (Edit: e, Order: idx))
            .OrderBy(x => GetCanonicalRank(x.Edit.Section!.Value))
            .ThenBy(x => GetParameterOrdinal(x.Edit.Section!.Value, x.Edit.TargetName, applicability))
            .ThenBy(x => x.Order)
            .ToList();

        var remainingElements = existingElements
            .Where(e => !removedIndices.Contains(e.Index))
            .ToList();

        // If every existing element was removed and nothing is being added, remove the entire doc trivia
        // block so no dangling empty `///` lines remain.
        if (existingElements.Count > 0 && remainingElements.Count == 0 && addEdits.Count == 0 && !isMultiLineBlock)
        {
            var firstDocLine = originalText.Lines.GetLineFromPosition(docTrivia.SpanStart);
            var lastDocLine = originalText.Lines.GetLineFromPosition(Math.Max(docTrivia.SpanStart, docTrivia.Span.End - 1));
            var fullDocSpan = TextSpan.FromBounds(firstDocLine.Start, lastDocLine.EndIncludingLineBreak);

            changes.Add(new TextChange(fullDocSpan, string.Empty));
            appliedEdits.AddRange(memberApplied);
            return;
        }

        var insertionsByPosition = new SortedDictionary<int, StringBuilder>();
        foreach (var (edit, _) in addEdits)
        {
            var section = edit.Section!.Value;
            var insertPos = ComputeCanonicalSlotPosition(
                section,
                edit.TargetName,
                applicability,
                remainingElements,
                originalText,
                docTrivia);

            if (!insertionsByPosition.TryGetValue(insertPos, out var sb))
            {
                sb = new StringBuilder();
                insertionsByPosition[insertPos] = sb;
            }

            sb.Append(WriteTimeNormalizer.FormatSectionLines(
                section,
                edit.TargetName,
                edit.XmlContent ?? string.Empty,
                indent,
                existingPrefix,
                eol));

            memberApplied.Add(new AppliedEdit(
                member.FilePath,
                member.DocId,
                DocSectionMatrix.ToSelectorName(section),
                AppliedEditAction.Added,
                edit.Category));
        }

        foreach (var (pos, sb) in insertionsByPosition)
        {
            memberChanges.Add(new TextChange(new TextSpan(pos, 0), sb.ToString()));
        }

        changes.AddRange(memberChanges);
        appliedEdits.AddRange(memberApplied);
    }

    private static ExistingElementInfo? ResolveTargetElement(
        ApprovedSpanEdit edit,
        List<ExistingElementInfo> existingElements,
        Dictionary<string, ExistingElementInfo> managedById)
    {
        if (!string.IsNullOrWhiteSpace(edit.TargetElementId) &&
            managedById.TryGetValue(edit.TargetElementId, out var byId))
        {
            return byId;
        }

        if (edit.ExplicitTargetSpan is { } explicitSpan)
        {
            var bySpan = existingElements.FirstOrDefault(e =>
                e.NodeSpan == explicitSpan || e.LineSpan == explicitSpan || e.LineSpan.Contains(explicitSpan));
            if (bySpan is not null)
            {
                return bySpan;
            }
        }

        if (edit.Section is { } sec && edit.Operation == DocEditOperation.RemoveSection)
        {
            return existingElements.FirstOrDefault(e =>
                !e.IsProtected &&
                e.Section == sec &&
                (edit.TargetName is null || string.Equals(e.TargetName, edit.TargetName, StringComparison.Ordinal)));
        }

        return null;
    }

    private static int ComputeCanonicalSlotPosition(
        DocSection newSection,
        string? newTargetName,
        MemberApplicability applicability,
        List<ExistingElementInfo> remainingElements,
        SourceText originalText,
        DocumentationCommentTriviaSyntax docTrivia)
    {
        var newRank = GetCanonicalRank(newSection);
        var newOrdinal = GetParameterOrdinal(newSection, newTargetName, applicability);

        foreach (var existing in remainingElements)
        {
            var existingRank = existing.Section is { } sec
                ? GetCanonicalRank(sec)
                : 100; // Custom/unknown tags sit after managed sections.

            if (existingRank > newRank)
            {
                return existing.LineSpan.Start;
            }

            if (existingRank == newRank && newSection is DocSection.Param or DocSection.TypeParam)
            {
                var existingOrdinal = GetParameterOrdinal(newSection, existing.TargetName, applicability);
                if (existingOrdinal > newOrdinal)
                {
                    return existing.LineSpan.Start;
                }
            }
        }

        if (remainingElements.Count > 0)
        {
            return remainingElements[^1].LineSpan.End;
        }

        var lastLine = originalText.Lines.GetLineFromPosition(Math.Max(docTrivia.SpanStart, docTrivia.Span.End - 1));
        return lastLine.EndIncludingLineBreak;
    }

    private static List<ExistingElementInfo> InspectTopLevelElements(
        SourceText originalText,
        DocumentationCommentTriviaSyntax docTrivia,
        TargetMember member)
    {
        var rawNodes = new List<(XmlNodeSyntax Node, string TagName, string? TargetName, int StartLine, int EndLine)>();

        foreach (var node in docTrivia.Content)
        {
            if (node is not (XmlElementSyntax or XmlEmptyElementSyntax))
            {
                continue;
            }

            var tagName = XmlDocSyntaxHelper.GetTopLevelElementName(node);
            if (string.IsNullOrEmpty(tagName))
            {
                continue;
            }

            var targetName = tagName.Equals("param", StringComparison.OrdinalIgnoreCase) ||
                             tagName.Equals("typeparam", StringComparison.OrdinalIgnoreCase)
                ? XmlDocSyntaxHelper.GetAttributeValue(node, "name")
                : tagName.Equals("exception", StringComparison.OrdinalIgnoreCase)
                    ? XmlDocSyntaxHelper.GetAttributeValue(node, "cref")
                    : null;

            var startLine = originalText.Lines.GetLineFromPosition(node.SpanStart).LineNumber;
            var endLine = originalText.Lines.GetLineFromPosition(Math.Max(node.SpanStart, node.Span.End - 1)).LineNumber;
            rawNodes.Add((node, tagName, targetName, startLine, endLine));
        }

        var managedBySpan = member.ManagedElements.ToDictionary(e => e.Span, e => e);
        var results = new List<ExistingElementInfo>(rawNodes.Count);

        for (var i = 0; i < rawNodes.Count; i++)
        {
            var (node, tagName, targetName, startLineIdx, endLineIdx) = rawNodes[i];

            var sharesLineWithPrev = i > 0 && rawNodes[i - 1].EndLine == startLineIdx;
            var sharesLineWithNext = i + 1 < rawNodes.Count && rawNodes[i + 1].StartLine == endLineIdx;
            var isIsolatedLines = !sharesLineWithPrev && !sharesLineWithNext;

            var startLine = originalText.Lines[startLineIdx];
            var endLine = originalText.Lines[endLineIdx];
            var lineSpan = TextSpan.FromBounds(startLine.Start, endLine.EndIncludingLineBreak);
            var editSpan = isIsolatedLines ? lineSpan : node.Span;

            var isStructuralDirective =
                tagName.Equals("include", StringComparison.OrdinalIgnoreCase) ||
                tagName.Equals("inheritdoc", StringComparison.OrdinalIgnoreCase);

            DocSection? section = null;
            bool isProtected;
            string? elementId = null;

            if (isStructuralDirective || !DocSectionMatrix.TryParseSelector(tagName, out var parsedSection))
            {
                // Structural directives (<include>, <inheritdoc>) and custom/unknown tags (<response>, etc.)
                // are ALWAYS protected untouched.
                isProtected = true;
            }
            else
            {
                section = parsedSection;
                var policy = member.EffectiveConfig.Sections[parsedSection].Value;
                if (policy == SectionPolicy.Ignore)
                {
                    isProtected = true;
                }
                else
                {
                    isProtected = false;
                    if (managedBySpan.TryGetValue(node.Span, out var managed))
                    {
                        elementId = managed.ElementId;
                    }
                }
            }

            results.Add(new ExistingElementInfo(
                Index: i,
                TagName: tagName,
                Section: section,
                TargetName: targetName,
                ElementId: elementId,
                NodeSpan: node.Span,
                LineSpan: lineSpan,
                EditSpan: editSpan,
                IsIsolatedLines: isIsolatedLines,
                IsProtected: isProtected));
        }

        return results;
    }

    private static IReadOnlyList<TextChange> CoalesceAndSortChanges(List<TextChange> rawChanges)
    {
        var sorted = rawChanges
            .OrderBy(c => c.Span.Start)
            .ThenBy(c => c.Span.Length)
            .ToList();

        var merged = new List<TextChange>(sorted.Count);
        foreach (var ch in sorted)
        {
            if (merged.Count == 0)
            {
                merged.Add(ch);
                continue;
            }

            var prev = merged[^1];

            // Coalesce adjacent changes (e.g. removal [A..B) + insertion [B..B), or two insertions at B).
            if (prev.Span.End == ch.Span.Start && (ch.Span.Length == 0 || prev.Span.Length == 0))
            {
                var combinedSpan = TextSpan.FromBounds(prev.Span.Start, ch.Span.End);
                merged[^1] = new TextChange(combinedSpan, (prev.NewText ?? string.Empty) + (ch.NewText ?? string.Empty));
                continue;
            }

            if (ch.Span.Start < prev.Span.End)
            {
                throw new InvalidOperationException(
                    $"Overlapping XML edit spans detected: {prev.Span} overlaps {ch.Span}.");
            }

            merged.Add(ch);
        }

        return merged;
    }

    private static string BuildInlineSingleElement(DocSection section, string? targetName, string rawContent)
    {
        var tag = DocSectionMatrix.ToSelectorName(section);
        var inner = WriteTimeNormalizer.SanitizeInnerXml(rawContent);
        var attr = string.IsNullOrWhiteSpace(targetName)
            ? string.Empty
            : section is DocSection.Exception or DocSection.SeeAlso
                ? $" cref=\"{targetName}\""
                : $" name=\"{targetName}\"";
        return $"<{tag}{attr}>{inner}</{tag}>";
    }

    private static int GetCanonicalRank(DocSection section) => section switch
    {
        DocSection.Summary => 0,
        DocSection.TypeParam => 1,
        DocSection.Param => 2,
        DocSection.Returns => 3,
        DocSection.Value => 3,
        DocSection.Exception => 4,
        DocSection.Remarks => 5,
        DocSection.Example => 6,
        DocSection.SeeAlso => 7,
        _ => 99
    };

    private static int GetParameterOrdinal(DocSection section, string? name, MemberApplicability applicability)
    {
        if (string.IsNullOrEmpty(name))
        {
            return int.MaxValue;
        }

        IReadOnlyList<string> list = section switch
        {
            DocSection.Param => applicability.ExpectedParams,
            DocSection.TypeParam => applicability.ExpectedTypeParams,
            _ => []
        };

        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    private static string DetectLineEnding(SourceText text)
    {
        if (text.Lines.Count > 1)
        {
            var first = text.Lines[0];
            var lineBreakLen = first.EndIncludingLineBreak - first.End;
            if (lineBreakLen == 2)
            {
                return "\r\n";
            }

            if (lineBreakLen == 1)
            {
                return "\n";
            }
        }

        var full = text.ToString();
        return full.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    private static string ExtractLeadingIndentation(string lineText)
    {
        var i = 0;
        while (i < lineText.Length && (lineText[i] == ' ' || lineText[i] == '\t'))
        {
            i++;
        }

        return lineText[..i];
    }

    private static string DetectDocPrefix(SourceText text, DocumentationCommentTriviaSyntax docTrivia)
    {
        var firstLine = text.Lines.GetLineFromPosition(docTrivia.SpanStart).ToString();
        var trimmed = firstLine.TrimStart(' ', '\t');
        if (trimmed.StartsWith("///", StringComparison.Ordinal))
        {
            return trimmed.Length > 3 && trimmed[3] == ' ' ? "/// " : "///";
        }

        return "/// ";
    }

    private sealed record ExistingElementInfo(
        int Index,
        string TagName,
        DocSection? Section,
        string? TargetName,
        string? ElementId,
        TextSpan NodeSpan,
        TextSpan LineSpan,
        TextSpan EditSpan,
        bool IsIsolatedLines,
        bool IsProtected);
}
