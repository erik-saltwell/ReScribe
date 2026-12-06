using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Spike16.MaintenanceLoop;

public static class RoslynDocEditor
{
    private static readonly CSharpParseOptions DiagnoseOptions =
        new(LanguageVersion.Preview, DocumentationMode.Diagnose);

    public static ExtractedDocPacket ExtractPacket(string source, string memberName, string[] ignoredSections)
    {
        var sourceText = SourceText.From(source);
        var tree = CSharpSyntaxTree.ParseText(sourceText, DiagnoseOptions);
        var root = tree.GetCompilationUnitRoot();

        var member = FindTargetMember(root, memberName)
            ?? throw new InvalidOperationException($"Could not locate member '{memberName}' in source.");

        var lineEnding = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var memberStartLine = sourceText.Lines.GetLineFromPosition(member.SpanStart);
        var memberLineText = memberStartLine.ToString();
        var indentation = memberLineText[..^memberLineText.TrimStart().Length];

        var docTrivia = member.GetLeadingTrivia()
            .FirstOrDefault(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
                                 t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia));

        var allElements = new List<XmlElementRecord>();
        int managedIdx = 0;
        int docBlockStart = memberStartLine.Start;
        int docBlockEnd = memberStartLine.Start;

        if (docTrivia.HasStructure && docTrivia.GetStructure() is DocumentationCommentTriviaSyntax docStruct)
        {
            var firstDocLine = sourceText.Lines.GetLineFromPosition(docTrivia.SpanStart);
            var lastDocLine = sourceText.Lines.GetLineFromPosition(Math.Max(docTrivia.SpanStart, docTrivia.Span.End - 1));
            docBlockStart = firstDocLine.Start;
            docBlockEnd = lastDocLine.EndIncludingLineBreak;

            foreach (var node in docStruct.Content)
            {
                string? tagName = null;
                string? nameAttr = null;

                if (node is XmlElementSyntax el)
                {
                    tagName = el.StartTag.Name.LocalName.Text;
                    nameAttr = GetNameAttribute(el.StartTag.Attributes);
                }
                else if (node is XmlEmptyElementSyntax empty)
                {
                    tagName = empty.Name.LocalName.Text;
                    nameAttr = GetNameAttribute(empty.Attributes);
                }
                else
                {
                    continue;
                }

                var startLine = sourceText.Lines.GetLineFromPosition(node.SpanStart);
                var endPos = Math.Max(node.SpanStart, node.Span.End - 1);
                var endLine = sourceText.Lines.GetLineFromPosition(endPos);

                int spanStart = startLine.Start;
                int spanEnd = endLine.EndIncludingLineBreak;
                int spanLength = spanEnd - spanStart;

                var rawLines = source.Substring(spanStart, spanLength);
                var cleanXml = StripTripleSlash(rawLines);
                bool isIgnored = ignoredSections.Contains(tagName, StringComparer.OrdinalIgnoreCase);

                string elementId = isIgnored ? "(IGNORED)" : $"E{managedIdx++}";
                allElements.Add(new XmlElementRecord(
                    ElementId: elementId,
                    TagName: tagName,
                    NameAttribute: nameAttr,
                    RawXml: cleanXml,
                    SpanStart: spanStart,
                    SpanLength: spanLength,
                    IsIgnored: isIgnored));
            }
        }

        var managed = allElements.Where(e => !e.IsIgnored).ToArray();
        var ignored = allElements.Where(e => e.IsIgnored).ToArray();

        var annotatedSb = new StringBuilder();
        foreach (var el in allElements)
        {
            if (el.IsIgnored)
            {
                annotatedSb.AppendLine($"[IGNORED — READ ONLY, NO EDIT AUTHORITY] {el.RawXml}");
            }
            else
            {
                annotatedSb.AppendLine($"[{el.ElementId}] {el.RawXml}");
            }
        }

        var sig = GetMemberSignature(member);
        var structuralFindings = ComputeDeterministicStructuralFindings(member, allElements);

        return new ExtractedDocPacket(
            MemberName: memberName,
            MemberSignature: sig,
            FullContextCode: source,
            AnnotatedExistingDoc: annotatedSb.ToString().TrimEnd(),
            StructuralFindings: structuralFindings,
            AllElements: [.. allElements],
            ManagedElements: managed,
            IgnoredElements: ignored,
            DocBlockStart: docBlockStart,
            DocBlockLength: docBlockEnd - docBlockStart,
            Indentation: indentation,
            LineEnding: lineEnding);
    }

    private static string[] ComputeDeterministicStructuralFindings(MemberDeclarationSyntax member, List<XmlElementRecord> elements)
    {
        var findings = new List<string>();

        // Declared parameter names from Roslyn syntax
        var declaredParams = member switch
        {
            BaseMethodDeclarationSyntax m => m.ParameterList.Parameters.Select(p => p.Identifier.Text).ToArray(),
            IndexerDeclarationSyntax idx => idx.ParameterList.Parameters.Select(p => p.Identifier.Text).ToArray(),
            _ => []
        };

        var documentedParams = elements
            .Where(e => string.Equals(e.TagName, "param", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.NameAttribute))
            .ToArray();

        var docParamNames = documentedParams.Select(e => e.NameAttribute!).ToHashSet(StringComparer.Ordinal);
        var declParamSet = declaredParams.ToHashSet(StringComparer.Ordinal);

        var orphaned = documentedParams.Where(e => !declParamSet.Contains(e.NameAttribute!)).ToArray();
        var missing = declaredParams.Where(p => !docParamNames.Contains(p)).ToArray();

        foreach (var o in orphaned)
            findings.Add($"ORPHANED <param name=\"{o.NameAttribute}\"> at {o.ElementId} (parameter does not exist in signature).");
        foreach (var m in missing)
            findings.Add($"MISSING required <param name=\"{m}\"> (parameter is declared in signature but undocumented).");

        if (orphaned.Length > 0 && missing.Length > 0)
            findings.Add("POSSIBLE PARAMETER RENAME: check whether behavioral constraints on orphaned <param> still apply to the missing parameter and carry them forward safely.");

        return [.. findings];
    }

    public static GuardedEditDecision[] EvaluateDeterministicGuard(
        ExtractedDocPacket packet,
        PrimaryAnalysisResponse analysis,
        string[] ignoredSections)
    {
        var contradictedElementIds = analysis.Claims
            .Where(c => string.Equals(c.Verdict, "Contradicted", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.SourceElementId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var managedById = packet.ManagedElements.ToDictionary(e => e.ElementId, StringComparer.OrdinalIgnoreCase);
        var decisions = new List<GuardedEditDecision>();

        foreach (var edit in analysis.ProposedEdits ?? [])
        {
            var op = edit.Operation?.Trim().ToLowerInvariant() ?? "";
            var cls = edit.Classification?.Trim().ToLowerInvariant() ?? "";
            var tag = edit.SectionTag?.Trim().ToLowerInvariant() ?? "";

            // Rule 1: Never touch ignored sections
            if (ignoredSections.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                decisions.Add(new GuardedEditDecision(edit, false, $"Blocked: section <{tag}> is under ignore policy."));
                continue;
            }

            // Rule 2: Never apply contract_change unattended
            if (cls == "contract_change")
            {
                decisions.Add(new GuardedEditDecision(edit, false, "Withheld: classified as contract_change (requires human review / --allow-unsafe)."));
                continue;
            }

            // Rule 3: Validate target element ID for non-add operations
            if (op != "add_section")
            {
                if (string.IsNullOrWhiteSpace(edit.TargetElementId) || !managedById.ContainsKey(edit.TargetElementId))
                {
                    decisions.Add(new GuardedEditDecision(edit, false, $"Blocked: unknown or non-managed target_element_id '{edit.TargetElementId}'."));
                    continue;
                }

                // Rule 4: Never modify or remove an element that contains a Contradicted claim
                if (contradictedElementIds.Contains(edit.TargetElementId))
                {
                    decisions.Add(new GuardedEditDecision(edit, false, $"Withheld: target element {edit.TargetElementId} contains a Contradicted claim."));
                    continue;
                }
            }

            // Rule 5: Replacing or removing an existing managed element is only safe for structural cleanup
            if (op is "replace_section" or "remove_section" && cls != "safe_structural")
            {
                decisions.Add(new GuardedEditDecision(edit, false, $"Withheld: {op} on {edit.TargetElementId} is not safe_structural (preserves existing claims)."));
                continue;
            }

            if (op is "add_section" or "append_to_section" or "remove_section" or "replace_section")
            {
                decisions.Add(new GuardedEditDecision(edit, true, $"Allowed ({cls}): {op} <{tag}>."));
            }
            else
            {
                decisions.Add(new GuardedEditDecision(edit, false, $"Blocked: unrecognized operation '{edit.Operation}'."));
            }
        }

        return [.. decisions];
    }

    public static (string UpdatedSource, PostEditGateResult Gate) ApplyAllowedEditsAndVerify(
        string originalSource,
        ExtractedDocPacket packet,
        GuardedEditDecision[] decisions)
    {
        var allowed = decisions.Where(d => d.Allowed).Select(d => d.Edit).ToArray();
        if (allowed.Length == 0)
        {
            return (originalSource, new PostEditGateResult(true, true, true, true, []));
        }

        var sourceText = SourceText.From(originalSource);
        var managedById = packet.ManagedElements.ToDictionary(e => e.ElementId, StringComparer.OrdinalIgnoreCase);
        var changes = new List<TextChange>();
        var ownedSpans = new List<TextSpan>();

        // 1. Collect removals, replacements, and appends on existing managed elements
        foreach (var edit in allowed.Where(e => e.Operation != "add_section"))
        {
            var el = managedById[edit.TargetElementId!];
            var span = new TextSpan(el.SpanStart, el.SpanLength);

            if (edit.Operation == "remove_section")
            {
                changes.Add(new TextChange(span, string.Empty));
                ownedSpans.Add(span);
            }
            else if (edit.Operation == "replace_section")
            {
                var formatted = FormatXmlElement(edit.SectionTag, edit.SectionNameAttr, edit.XmlContent ?? "", packet.Indentation, packet.LineEnding);
                changes.Add(new TextChange(span, formatted));
                ownedSpans.Add(span);
            }
            else if (edit.Operation == "append_to_section")
            {
                var closingTag = $"</{el.TagName}>";
                var origSlice = originalSource.Substring(el.SpanStart, el.SpanLength);
                var closeIdx = origSlice.LastIndexOf(closingTag, StringComparison.OrdinalIgnoreCase);
                if (closeIdx >= 0)
                {
                    var appended = origSlice[..closeIdx].TrimEnd() + " " + SanitizeInnerXml(edit.XmlContent ?? "") + origSlice[closeIdx..];
                    changes.Add(new TextChange(span, appended));
                    ownedSpans.Add(span);
                }
            }
        }

        // 2. Collect additions, inserted at natural position before any ignored section (or end of managed elements)
        var adds = allowed.Where(e => e.Operation == "add_section").ToArray();
        if (adds.Length > 0)
        {
            int insertPos = ComputeInsertPosition(packet);
            var insertSb = new StringBuilder();
            foreach (var edit in adds)
            {
                insertSb.Append(FormatXmlElement(edit.SectionTag, edit.SectionNameAttr, edit.XmlContent ?? "", packet.Indentation, packet.LineEnding));
            }
            var insertSpan = new TextSpan(insertPos, 0);
            changes.Add(new TextChange(insertSpan, insertSb.ToString()));
            ownedSpans.Add(insertSpan);
        }

        // Ensure changes are sorted and non-overlapping (coalesce same-position insertions if any)
        var orderedChanges = changes
            .OrderBy(c => c.Span.Start)
            .ThenBy(c => c.Span.Length)
            .ToList();

        var updatedSourceText = sourceText.WithChanges(orderedChanges);
        var updatedSource = updatedSourceText.ToString();

        var gate = RunPostEditGate(originalSource, updatedSource, packet, orderedChanges);
        return (updatedSource, gate);
    }

    private static int ComputeInsertPosition(ExtractedDocPacket packet)
    {
        // Insert immediately after the last managed element (which sits before any trailing ignored <remarks>),
        // or at the start of the doc block if no managed elements exist.
        if (packet.ManagedElements.Length > 0)
        {
            var lastManaged = packet.ManagedElements[^1];
            return lastManaged.SpanStart + lastManaged.SpanLength;
        }
        return packet.DocBlockStart;
    }

    private static PostEditGateResult RunPostEditGate(
        string originalSource,
        string updatedSource,
        ExtractedDocPacket packet,
        List<TextChange> appliedChanges)
    {
        var errors = new List<string>();

        // Invariant 1: Byte-identical outside owned spans (and every ignored element preserved verbatim)
        bool untouchedByteIdentical = true;
        int origCursor = 0;
        int updCursor = 0;
        foreach (var ch in appliedChanges.OrderBy(c => c.Span.Start))
        {
            int unchangedLen = ch.Span.Start - origCursor;
            if (unchangedLen > 0)
            {
                var origChunk = originalSource.AsSpan(origCursor, unchangedLen);
                var updChunk = updatedSource.AsSpan(updCursor, unchangedLen);
                if (!origChunk.SequenceEqual(updChunk))
                {
                    untouchedByteIdentical = false;
                    errors.Add($"Untouched span mismatch before offset {ch.Span.Start}.");
                }
            }
            origCursor = ch.Span.End;
            updCursor += unchangedLen + (ch.NewText?.Length ?? 0);
        }
        if (origCursor < originalSource.Length)
        {
            var origTail = originalSource.AsSpan(origCursor);
            var updTail = updatedSource.AsSpan(updCursor);
            if (!origTail.SequenceEqual(updTail))
            {
                untouchedByteIdentical = false;
                errors.Add("Untouched trailing span mismatch.");
            }
        }
        foreach (var ignored in packet.IgnoredElements)
        {
            var ignoredExact = originalSource.Substring(ignored.SpanStart, ignored.SpanLength);
            if (!updatedSource.Contains(ignoredExact, StringComparison.Ordinal))
            {
                untouchedByteIdentical = false;
                errors.Add($"Ignored section <{ignored.TagName}> was not preserved byte-identically.");
            }
        }

        // Invariant 2: Identical executable C# tokens & directives
        var origTree = CSharpSyntaxTree.ParseText(originalSource, DiagnoseOptions);
        var updTree = CSharpSyntaxTree.ParseText(updatedSource, DiagnoseOptions);

        var origTokens = origTree.GetRoot().DescendantTokens(descendIntoTrivia: false)
            .Select(t => (t.Kind(), t.Text)).ToArray();
        var updTokens = updTree.GetRoot().DescendantTokens(descendIntoTrivia: false)
            .Select(t => (t.Kind(), t.Text)).ToArray();

        bool tokensIdentical = origTokens.SequenceEqual(updTokens);
        if (!tokensIdentical)
            errors.Add("Executable C# token stream changed after documentation edit.");

        // Invariant 3: Zero new syntax or XML diagnostics
        var origDiagSet = origTree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            .Select(d => $"{d.Id}:{d.GetMessage()}")
            .ToHashSet();

        var updDiags = updTree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            .ToArray();

        bool zeroNewDiags = true;
        foreach (var d in updDiags)
        {
            var key = $"{d.Id}:{d.GetMessage()}";
            if (!origDiagSet.Contains(key))
            {
                zeroNewDiags = false;
                errors.Add($"New Roslyn diagnostic: {d.Id} - {d.GetMessage()}");
            }
        }

        return new PostEditGateResult(
            Passed: untouchedByteIdentical && tokensIdentical && zeroNewDiags,
            UntouchedSpansByteIdentical: untouchedByteIdentical,
            ExecutableTokensIdentical: tokensIdentical,
            ZeroNewDiagnostics: zeroNewDiags,
            Errors: [.. errors]);
    }

    private static string FormatXmlElement(string tag, string? nameAttr, string innerXml, string indent, string eol)
    {
        var cleaned = SanitizeInnerXml(innerXml);
        // If the model already wrapped the content in the outer tag, strip the outer wrapper cleanly
        var trimmed = cleaned.Trim();
        string openTag;
        if (string.IsNullOrWhiteSpace(nameAttr))
        {
            openTag = $"<{tag}>";
        }
        else if (string.Equals(tag, "exception", StringComparison.OrdinalIgnoreCase))
        {
            openTag = $"<exception cref=\"{EscapeAttr(nameAttr)}\">";
        }
        else
        {
            openTag = $"<{tag} name=\"{EscapeAttr(nameAttr)}\">";
        }
        var closeTag = $"</{tag}>";

        if (trimmed.StartsWith($"<{tag}", StringComparison.OrdinalIgnoreCase) &&
            trimmed.EndsWith(closeTag, StringComparison.OrdinalIgnoreCase))
        {
            var lines = trimmed.Replace("\r\n", "\n").Split('\n');
            var sbWrap = new StringBuilder();
            foreach (var line in lines)
                sbWrap.Append(indent).Append("/// ").Append(line.Trim()).Append(eol);
            return sbWrap.ToString();
        }

        if (!trimmed.Contains('\n') && trimmed.Length <= 110)
        {
            return $"{indent}/// {openTag}{trimmed}{closeTag}{eol}";
        }

        var sb = new StringBuilder();
        sb.Append(indent).Append("/// ").Append(openTag).Append(eol);
        foreach (var line in trimmed.Replace("\r\n", "\n").Split('\n'))
            sb.Append(indent).Append("/// ").Append(line.Trim()).Append(eol);
        sb.Append(indent).Append("/// ").Append(closeTag).Append(eol);
        return sb.ToString();
    }

    private static string SanitizeInnerXml(string raw)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n')
            .Select(l =>
            {
                var t = l.TrimStart();
                if (t.StartsWith("///", StringComparison.Ordinal))
                    t = t[3..].TrimStart();
                return t.TrimEnd();
            });
        return string.Join("\n", lines).Trim();
    }

    private static string StripTripleSlash(string raw)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l =>
            {
                var t = l.TrimStart();
                if (t.StartsWith("///", StringComparison.Ordinal))
                {
                    t = t[3..];
                    if (t.StartsWith(' ')) t = t[1..];
                }
                return t.TrimEnd();
            });
        return string.Join(" ", lines).Trim();
    }

    private static string EscapeAttr(string s) =>
        s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string? GetNameAttribute(SyntaxList<XmlAttributeSyntax> attrs)
    {
        foreach (var attr in attrs)
        {
            if (attr is XmlNameAttributeSyntax nameAttr)
                return nameAttr.Identifier.Identifier.Text;
            if (attr is XmlCrefAttributeSyntax crefAttr)
                return crefAttr.Cref.ToString();
            if (attr is XmlTextAttributeSyntax textAttr &&
                textAttr.Name.LocalName.Text is "name" or "cref")
                return string.Concat(textAttr.TextTokens.Select(t => t.Text));
        }
        return null;
    }

    private static MemberDeclarationSyntax? FindTargetMember(CompilationUnitSyntax root, string memberName)
    {
        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            switch (member)
            {
                case MethodDeclarationSyntax m:
                    if (m.Identifier.Text == memberName)
                        return m;
                    if (m.ExplicitInterfaceSpecifier is not null &&
                        $"{m.ExplicitInterfaceSpecifier.Name}.{m.Identifier.Text}" == memberName)
                        return m;
                    break;
                case PropertyDeclarationSyntax p when p.Identifier.Text == memberName:
                    return p;
                case IndexerDeclarationSyntax idx when memberName.StartsWith("this[", StringComparison.Ordinal):
                    return idx;
                case ConstructorDeclarationSyntax c when c.Identifier.Text == memberName:
                    return c;
            }
        }
        return null;
    }

    private static string GetMemberSignature(MemberDeclarationSyntax member)
    {
        var text = member.WithoutTrivia().ToString();
        var braceIdx = text.IndexOf('{');
        var arrowIdx = text.IndexOf("=>", StringComparison.Ordinal);
        int cut = text.Length;
        if (braceIdx >= 0) cut = Math.Min(cut, braceIdx);
        if (arrowIdx >= 0) cut = Math.Min(cut, arrowIdx);
        return text[..cut].Trim();
    }
}
