using ReScribe.Core.Editing;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;

namespace ReScribe.Core.Analysis;

/// <summary>
/// Represents the result of evaluating a proposed documentation edit against the guard policy, indicating whether the edit is permitted and why.
/// </summary>
/// <param name="ProposedEdit">The documentation edit that was evaluated.</param>
/// <param name="Allowed">
/// <see langword="true"/> if the proposed edit is permitted to be applied; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Category">The category assigned to the applied edit.</param>
/// <param name="Reason">A text explanation of the guard decision.</param>
public sealed record GuardedEditOutcome(
    ProposedDocEdit ProposedEdit,
    bool Allowed,
    AppliedEditCategory Category,
    string Reason);

/// <summary>
/// Represents the outcome of evaluating proposed span edits against edit guard rules, carrying the approved edits, the findings raised during evaluation, and the per-edit guard decisions.
/// </summary>
/// <param name="ApprovedEdits">The span edits that passed evaluation.</param>
/// <param name="Findings">The findings raised during evaluation.</param>
/// <param name="Decisions">The guard decision recorded for each evaluated edit.</param>
public sealed record EditGuardEvaluation(
    IReadOnlyList<ApprovedSpanEdit> ApprovedEdits,
    IReadOnlyList<FindingItem> Findings,
    IReadOnlyList<GuardedEditOutcome> Decisions);

/// <summary>
/// Decides which proposed documentation edits for a member may be applied, withholding edits that are unsupported, unmanaged, no-op, contract changes, or that target contradicted elements unless <c>allowUnsafe</c> is <see langword="true"/>. Also produces RS1001 contradiction findings for Contradicted claims that are not resolved by an allowed edit.
/// </summary>
public sealed class DeterministicEditGuard
{
    /// <summary>
    /// Evaluates the proposed edits and Contradicted claims in <paramref name="analysis"/> against the guard rules for <paramref name="member"/>, producing approved span edits, RS1001 contradicted-claim findings, and per-edit decisions. Throws <see cref="ArgumentNullException"/> if <paramref name="member"/> or <paramref name="analysis"/> is <see langword="null"/>, or <see cref="InvalidOperationException"/> if a proposed edit has an action other than add_section, update_section, or remove_section and is allowed by the guard rules. When <paramref name="isCheckOnly"/> is <see langword="true"/>, no edits are evaluated or approved, and only findings are produced.
    /// </summary>
    /// <param name="member">
    /// The target member whose managed elements, effective section policies, and declaration location are used to evaluate edits.
    /// </param>
    /// <param name="analysis">The analysis response containing the proposed edits and claims to evaluate.</param>
    /// <param name="allowUnsafe">
    /// When <see langword="true"/>, permits edits classified as unsafe or targeting Contradicted elements to be approved; when <see langword="false"/>, those edits are withheld.
    /// </param>
    /// <param name="isCheckOnly">
    /// When <see langword="true"/>, skips edit evaluation and approval, so only findings for contradicted claims are produced.
    /// </param>
    /// <param name="existingRunFindingIds">
    /// Finding IDs already issued in the current run, used to ensure generated finding IDs are unique.
    /// </param>
    /// <returns>
    /// An <see cref="EditGuardEvaluation"/> containing the approved span edits, RS1001 findings for unresolved Contradicted claims, and the guard decision for each proposed edit. When <paramref name="isCheckOnly"/> is <see langword="true"/>, the approved edits and decisions are empty.
    /// </returns>
    public EditGuardEvaluation Evaluate(
        TargetMember member,
        AnalyzeDocResponse analysis,
        bool allowUnsafe,
        bool isCheckOnly = false,
        ISet<string>? existingRunFindingIds = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(analysis);

        var managedById = member.ManagedElements.ToDictionary(
            e => e.ElementId,
            StringComparer.OrdinalIgnoreCase);

        var contradictedElementIds = analysis.Claims
            .Where(c => string.Equals(c.Judgment, "Contradicted", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(c.ElementId))
            .Select(c => c.ElementId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var approvedEdits = new List<ApprovedSpanEdit>();
        var decisions = new List<GuardedEditOutcome>();
        var resolvedContradictedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!isCheckOnly)
        {
            foreach (var edit in analysis.ProposedEdits)
            {
                var decision = EvaluateSingleEdit(member, edit, managedById, contradictedElementIds, allowUnsafe);
                decisions.Add(decision);

                if (!decision.Allowed)
                {
                    continue;
                }

                DocSectionMatrix.TryParseSelector(edit.Tag, out var section);
                var op = edit.Action switch
                {
                    "add_section" => DocEditOperation.AddSection,
                    "update_section" => DocEditOperation.UpdateSection,
                    "remove_section" => DocEditOperation.RemoveSection,
                    _ => throw new InvalidOperationException($"Unsupported action '{edit.Action}'.")
                };

                approvedEdits.Add(new ApprovedSpanEdit(
                    MemberDocId: member.DocId,
                    Operation: op,
                    Section: section,
                    TargetName: edit.Name,
                    TargetElementId: edit.TargetElementId,
                    XmlContent: edit.Content,
                    Category: decision.Category,
                    Reason: edit.Reason));

                if (allowUnsafe &&
                    !string.IsNullOrWhiteSpace(edit.TargetElementId) &&
                    contradictedElementIds.Contains(edit.TargetElementId))
                {
                    resolvedContradictedIds.Add(edit.TargetElementId);
                }
            }
        }

        // Build RS1001 findings for every Contradicted claim not resolved via --allow-unsafe.
        var findings = new List<FindingItem>();
        foreach (var claim in analysis.Claims)
        {
            if (!string.Equals(claim.Judgment, "Contradicted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!isCheckOnly && allowUnsafe &&
                !string.IsNullOrWhiteSpace(claim.ElementId) &&
                resolvedContradictedIds.Contains(claim.ElementId))
            {
                continue;
            }

            ManagedDocElement? managedEl = null;
            if (!string.IsNullOrWhiteSpace(claim.ElementId))
            {
                managedById.TryGetValue(claim.ElementId, out managedEl);
            }
            var sectionName = managedEl is not null
                ? DocSectionMatrix.ToSelectorName(managedEl.Section)
                : null;

            var line = member.Location.Start.Line + 1;
            var col = member.Location.Start.Character + 1;
            if (managedEl is not null)
            {
                var lineSpan = member.DeclarationNode.SyntaxTree.GetLineSpan(managedEl.Span);
                line = lineSpan.StartLinePosition.Line + 1;
                col = lineSpan.StartLinePosition.Character + 1;
            }

            var findingId = FindingIdGenerator.GenerateId(member.DocId, claim.ClaimText, existingRunFindingIds);
            var rec = ParseRecommendation(claim.Recommendation);
            var sectionLabel = sectionName ?? "documentation";

            findings.Add(new FindingItem(
                DiagnosticId: DiagnosticCatalog.ContradictedClaim.Id,
                FindingId: findingId,
                Kind: FindingKind.ContractConflict,
                File: member.FilePath,
                Line: line,
                Column: col,
                Member: member.DocId,
                Section: sectionName,
                Message: $"Contradicted claim in {sectionLabel}: {claim.ClaimText}",
                Claim: claim.ClaimText,
                ObservedBehavior: claim.ObservedBehavior,
                Evidence: claim.Evidence,
                Recommendation: rec));
        }

        return new EditGuardEvaluation(approvedEdits, findings, decisions);
    }

    private static GuardedEditOutcome EvaluateSingleEdit(
        TargetMember member,
        ProposedDocEdit edit,
        Dictionary<string, ManagedDocElement> managedById,
        HashSet<string> contradictedElementIds,
        bool allowUnsafe)
    {
        // Rule 1: Must be a supported V1 semantic section and NOT under ignore policy.
        if (!DocSectionMatrix.TryParseSelector(edit.Tag, out var section) ||
            !DocSectionMatrix.IsSemanticSupported(section))
        {
            return new GuardedEditOutcome(
                edit,
                Allowed: false,
                AppliedEditCategory.Safe,
                $"Blocked: tag '{edit.Tag}' is not a semantically managed V1 section.");
        }

        var policy = member.EffectiveConfig.Sections[section].Value;
        if (policy == SectionPolicy.Ignore)
        {
            return new GuardedEditOutcome(
                edit,
                Allowed: false,
                AppliedEditCategory.Safe,
                $"Blocked: section '<{edit.Tag}>' is under 'ignore' policy.");
        }

        // Rule 2: Non-add edits MUST reference a valid managed element ID.
        if (edit.Action is "update_section" or "remove_section")
        {
            if (string.IsNullOrWhiteSpace(edit.TargetElementId) ||
                !managedById.TryGetValue(edit.TargetElementId, out var existingElement))
            {
                return new GuardedEditOutcome(
                    edit,
                    Allowed: false,
                    AppliedEditCategory.Safe,
                    $"Blocked: unknown or unmanaged target_element_id '{edit.TargetElementId}'.");
            }

            // Rule 2b: Reject canonical no-op update_section edits that do not change text (prevents spurious reformatting diffs).
            if (edit.Action == "update_section" &&
                IsCanonicalNoOpUpdate(existingElement.RawXml, edit.Content))
            {
                return new GuardedEditOutcome(
                    edit,
                    Allowed: false,
                    AppliedEditCategory.Safe,
                    $"Blocked: no-op update_section on '{edit.TargetElementId}' (content is unchanged).");
            }

            // Rule 3 (Spike 16 M06 load-bearing guard): Deterministically block ANY update/remove targeting
            // an element ID that holds a Contradicted claim in default mode — regardless of LLM classification!
            if (contradictedElementIds.Contains(edit.TargetElementId))
            {
                if (!allowUnsafe)
                {
                    return new GuardedEditOutcome(
                        edit,
                        Allowed: false,
                        AppliedEditCategory.Unsafe,
                        $"Withheld: element '{edit.TargetElementId}' holds a Contradicted claim (requires review or '--allow-unsafe').");
                }

                return new GuardedEditOutcome(
                    edit,
                    Allowed: true,
                    AppliedEditCategory.Unsafe,
                    $"Allowed (--allow-unsafe): contract edit on contradicted element '{edit.TargetElementId}'.");
            }
        }

        // Rule 3b (Spike 16 Haiku M02 load-bearing guard): When a member holds ANY Contradicted claim,
        // withhold `safe_additive` `add_section` edits in default mode so a model cannot copy a planted bug
        // into a newly added `<exception>` or behavioral section while the contradicted element is blocked.
        if (edit.Action == "add_section" &&
            contradictedElementIds.Count > 0 &&
            string.Equals(edit.Classification, "safe_additive", StringComparison.OrdinalIgnoreCase))
        {
            if (!allowUnsafe)
            {
                return new GuardedEditOutcome(
                    edit,
                    Allowed: false,
                    AppliedEditCategory.Unsafe,
                    $"Withheld: member holds a Contradicted claim; safe_additive add_section <{edit.Tag}> requires review or '--allow-unsafe'.");
            }

            return new GuardedEditOutcome(
                edit,
                Allowed: true,
                AppliedEditCategory.Unsafe,
                $"Allowed (--allow-unsafe): additive <{edit.Tag}> on contradicted member.");
        }

        // Rule 4: Contract changes require --allow-unsafe.
        if (string.Equals(edit.Classification, "contract_change", StringComparison.OrdinalIgnoreCase))
        {
            if (!allowUnsafe)
            {
                return new GuardedEditOutcome(
                    edit,
                    Allowed: false,
                    AppliedEditCategory.Unsafe,
                    "Withheld: classified as 'contract_change' (requires review or '--allow-unsafe').");
            }

            return new GuardedEditOutcome(
                edit,
                Allowed: true,
                AppliedEditCategory.Unsafe,
                "Allowed (--allow-unsafe): contract_change.");
        }

        // Rule 5: Safe additive / safe structural edits on non-contradicted elements.
        if (edit.Action is "add_section" or "update_section" or "remove_section")
        {
            return new GuardedEditOutcome(
                edit,
                Allowed: true,
                AppliedEditCategory.Safe,
                $"Allowed ({edit.Classification}): {edit.Action} <{edit.Tag}>.");
        }

        return new GuardedEditOutcome(
            edit,
            Allowed: false,
            AppliedEditCategory.Safe,
            $"Blocked: unrecognized edit action '{edit.Action}'.");
    }

    private static bool IsCanonicalNoOpUpdate(string existingRawXml, string? proposedInnerContent)
    {
        if (proposedInnerContent is null)
        {
            return false;
        }

        // Strip `///` prefixes from existing raw XML, extract inner XML between outer open/close tags, and normalize whitespace.
        var lines = existingRawXml.Replace("\r\n", "\n").Split('\n');
        var stripped = string.Join(" ", lines.Select(l =>
        {
            var t = l.TrimStart();
            if (t.StartsWith("///", StringComparison.Ordinal))
            {
                t = t[3..];
            }

            return t.Trim();
        }));

        var openEnd = stripped.IndexOf('>');
        var closeStart = stripped.LastIndexOf("</", StringComparison.Ordinal);
        if (openEnd < 0 || closeStart <= openEnd)
        {
            return false;
        }

        var existingInner = CollapseWhitespace(stripped[(openEnd + 1)..closeStart]);
        var proposedInner = CollapseWhitespace(proposedInnerContent);
        return string.Equals(existingInner, proposedInner, StringComparison.Ordinal);
    }

    private static string CollapseWhitespace(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }

    private static ReviewRecommendation ParseRecommendation(string? raw)
    {
        if (string.Equals(raw, "likely_defect", StringComparison.OrdinalIgnoreCase))
        {
            return ReviewRecommendation.LikelyDefect;
        }

        if (string.Equals(raw, "likely_intentional_change", StringComparison.OrdinalIgnoreCase))
        {
            return ReviewRecommendation.LikelyIntentionalChange;
        }

        return ReviewRecommendation.Uncertain;
    }
}
