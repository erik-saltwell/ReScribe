using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Editing;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;

namespace ReScribe.Core.Pipeline;

/// <summary>
/// Represents the outcome of a deterministic planning pass, containing the approved span edits, the structural findings resolved by those edits, and whether all findings were handled without model involvement.
/// </summary>
/// <param name="Edits">The approved span edits to apply, in the order supplied.</param>
/// <param name="ResolvedFindings">
/// The structural findings addressed deterministically by <paramref name="Edits"/>.
/// </param>
/// <param name="FullyHandledDeterministically">
/// <see langword="true"/> if no findings remain for non-deterministic handling; otherwise <see langword="false"/>.
/// </param>
public sealed record DeterministicPlanResult(
    IReadOnlyList<ApprovedSpanEdit> Edits,
    IReadOnlySet<StructuralFinding> ResolvedFindings,
    bool FullyHandledDeterministically);

/// <summary>
/// Plans deterministic, non-LLM documentation edits for a <see cref="TargetMember"/> by removing prohibited or obsolete XML doc sections and inserting an <c>&lt;inheritdoc/&gt;</c> tag when a single documented inheritance target applies. Returns a <see cref="DeterministicPlanResult"/> containing the approved edits, the resolved structural findings, and whether the member needs no further semantic processing. Throws <see cref="ArgumentNullException"/> if <paramref name="member"/> or <paramref name="compilation"/> is <see langword="null"/>.
/// </summary>
public sealed class DeterministicEditPlanner
{
    /// <summary>
    /// Computes the deterministic documentation edits for <paramref name="member"/> that need no model involvement, including removing sections configured with the remove policy and obsolete structural tags, and inserting an <c>inheritdoc</c> element when a single documented inheritance target applies. Throws <see cref="ArgumentNullException"/> if <paramref name="member"/> or <paramref name="compilation"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="member">
    /// The target member whose documentation is planned. A member with malformed XML documentation yields no edits and is reported as fully handled.
    /// </param>
    /// <param name="compilation">
    /// The compilation used to resolve inheritance targets for undocumented overrides and interface implementations.
    /// </param>
    /// <returns>
    /// The planned approved span edits, the structural findings they resolve, and whether the member is fully handled without non-deterministic processing.
    /// </returns>
    public DeterministicPlanResult Plan(TargetMember member, Compilation compilation)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(compilation);

        if (member.HasMalformedXml)
        {
            return new DeterministicPlanResult([], new HashSet<StructuralFinding>(), FullyHandledDeterministically: true);
        }

        var edits = new List<ApprovedSpanEdit>();
        var resolved = new HashSet<StructuralFinding>();
        var docTrivia = XmlDocSyntaxHelper.GetDocumentationCommentTrivia(member.DeclarationNode);

        // 1. Prohibited (`remove`) sections -> deterministic deletion (0 LLM calls).
        if (docTrivia is not null)
        {
            foreach (var node in docTrivia.Content)
            {
                if (node is not (XmlElementSyntax or XmlEmptyElementSyntax))
                {
                    continue;
                }

                var tagName = XmlDocSyntaxHelper.GetTopLevelElementName(node);
                if (string.IsNullOrEmpty(tagName) ||
                    tagName.Equals("include", StringComparison.OrdinalIgnoreCase) ||
                    tagName.Equals("inheritdoc", StringComparison.OrdinalIgnoreCase) ||
                    !DocSectionMatrix.TryParseSelector(tagName, out var section))
                {
                    continue;
                }

                if (member.EffectiveConfig.Sections[section].Value == SectionPolicy.Remove)
                {
                    var targetName = section is DocSection.Param or DocSection.TypeParam
                        ? XmlDocSyntaxHelper.GetAttributeValue(node, "name")
                        : null;

                    edits.Add(new ApprovedSpanEdit(
                        MemberDocId: member.DocId,
                        Operation: DocEditOperation.RemoveSection,
                        Section: section,
                        TargetName: targetName,
                        ExplicitTargetSpan: node.Span,
                        Category: AppliedEditCategory.Safe,
                        Reason: $"Section '<{DocSectionMatrix.ToSelectorName(section)}>' is configured with 'remove' policy."));
                }
            }

            foreach (var f in member.StructuralFindings)
            {
                if (f.Kind == StructuralFindingKind.ProhibitedSectionPresent)
                {
                    resolved.Add(f);
                }
            }
        }

        // 2. Non-ambiguous obsolete structural tags (RS2003).
        var hasMissingParam = member.StructuralFindings.Any(f =>
            f.Kind == StructuralFindingKind.MissingRequiredSection && f.Section == DocSection.Param);
        var hasMissingTypeParam = member.StructuralFindings.Any(f =>
            f.Kind == StructuralFindingKind.MissingRequiredSection && f.Section == DocSection.TypeParam);

        foreach (var f in member.StructuralFindings)
        {
            if (f.Kind != StructuralFindingKind.ObsoleteTag || f.ElementId is null)
            {
                continue;
            }

            // Do not blindly remove duplicates (might carry claims) or potentially renamed params/typeparams.
            if (f.Message.StartsWith("Duplicate ", StringComparison.Ordinal))
            {
                continue;
            }

            if (f.Section == DocSection.Param && hasMissingParam)
            {
                continue;
            }

            if (f.Section == DocSection.TypeParam && hasMissingTypeParam)
            {
                continue;
            }

            edits.Add(new ApprovedSpanEdit(
                MemberDocId: member.DocId,
                Operation: DocEditOperation.RemoveSection,
                Section: f.Section,
                TargetName: f.TargetName,
                TargetElementId: f.ElementId,
                Category: AppliedEditCategory.Safe,
                Reason: f.Message));
            resolved.Add(f);
        }

        // 3. Unambiguous `<inheritdoc/>` insertion for undocumented overrides/interface implementations.
        var insertedInheritDoc = false;
        if (docTrivia is null &&
            member.EffectiveConfig.Sections[DocSection.Summary].Value == SectionPolicy.Required &&
            CanInsertDeterministicInheritDoc(member, compilation))
        {
            edits.Add(new ApprovedSpanEdit(
                MemberDocId: member.DocId,
                Operation: DocEditOperation.InsertInheritDoc,
                Section: null,
                Category: AppliedEditCategory.Safe,
                Reason: "Single resolvable documented inheritance target with no material contract change."));

            insertedInheritDoc = true;
            foreach (var f in member.StructuralFindings)
            {
                if (f.Kind == StructuralFindingKind.MissingRequiredSection)
                {
                    resolved.Add(f);
                }
            }
        }

        // Member needs no semantic analysis if it had <include>, just got <inheritdoc/>, or has zero
        // managed elements and zero remaining missing-section findings.
        var hasRemainingMissing = member.StructuralFindings.Any(f =>
            f.Kind == StructuralFindingKind.MissingRequiredSection && !resolved.Contains(f));
        var hasRemainingManaged = member.ManagedElements.Any(el =>
            edits.All(e => !string.Equals(e.TargetElementId, el.ElementId, StringComparison.OrdinalIgnoreCase)));

        var fullyHandled = member.HasIncludeDirective ||
                           insertedInheritDoc ||
                           (!hasRemainingMissing && !hasRemainingManaged);

        return new DeterministicPlanResult(edits, resolved, fullyHandled);
    }

    private static bool CanInsertDeterministicInheritDoc(TargetMember member, Compilation compilation)
    {
        // Only for overrides, explicit/implicit interface implementations (not top-level standalone types).
        if (member.Symbol is not (IMethodSymbol or IPropertySymbol or IEventSymbol))
        {
            return false;
        }

        if (member.Symbol is IMethodSymbol { MethodKind: MethodKind.Constructor })
        {
            return false;
        }

        var (status, target, _, _) = InheritDocResolver.FindImplicitTargets(member.Symbol);
        if (status != InheritDocStatus.Resolved || target is null)
        {
            return false;
        }

        // Target must actually be documented (in-source doc comment or external metadata).
        if (target.OriginalDefinition.Locations.Any(l => l.IsInSource))
        {
            var targetDecl = PartialOwnerResolver.GetCanonicalDeclarationNode(target.OriginalDefinition, compilation);
            if (targetDecl is null || !XmlDocSyntaxHelper.HasDocumentationComment(targetDecl))
            {
                return false;
            }
        }

        return IsTrivialNonAlteringBody(member.DeclarationNode);
    }

    private static bool IsTrivialNonAlteringBody(SyntaxNode declarationNode)
    {
        // Conservative check: no throw statements/expressions and no extra conditional branching
        // that could signal a materially altered contract.
        var hasThrowOrBranch = declarationNode.DescendantNodes().Any(n => n is
            ThrowStatementSyntax or
            ThrowExpressionSyntax or
            IfStatementSyntax or
            SwitchStatementSyntax or
            SwitchExpressionSyntax);

        return !hasThrowOrBranch;
    }
}
