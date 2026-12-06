using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Editing;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;

namespace ReScribe.Core.Pipeline;

public sealed record DeterministicPlanResult(
    IReadOnlyList<ApprovedSpanEdit> Edits,
    IReadOnlySet<StructuralFinding> ResolvedFindings,
    bool FullyHandledDeterministically);

/// <summary>
/// Schedules deterministic, zero-LLM-call safe edits for `update` (Functional Spec §2.2):
/// 1. Prohibited (`remove`) sections (`RS2002`) -> deterministic removal.
/// 2. Unambiguous obsolete structural tags (`RS2003`: `&lt;returns&gt;` on void/property, `&lt;value&gt;` on non-property,
///    orphaned `&lt;param&gt;`/`&lt;typeparam&gt;` when no rename ambiguity exists) -> deterministic removal.
/// 3. Unambiguous `&lt;inheritdoc/&gt;` insertion on undocumented overrides/interface implementations with 1
///    documented/external target and trivial non-branching/non-throwing body.
/// </summary>
public sealed class DeterministicEditPlanner
{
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
