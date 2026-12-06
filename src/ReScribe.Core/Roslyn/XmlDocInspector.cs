using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Models;

namespace ReScribe.Core.Roslyn;

public sealed record XmlDocInspectionResult(
    IReadOnlyList<ManagedDocElement> ManagedElements,
    IReadOnlyList<StructuralFinding> StructuralFindings,
    bool HasMalformedXml,
    bool HasIncludeDirective,
    InheritDocResolution InheritDoc);

public sealed class XmlDocInspector
{
    private readonly InheritDocResolver _inheritDocResolver;

    public XmlDocInspector(InheritDocResolver? inheritDocResolver = null)
    {
        _inheritDocResolver = inheritDocResolver ?? new InheritDocResolver();
    }

    public XmlDocInspectionResult Inspect(
        ISymbol symbol,
        SyntaxNode declarationNode,
        SemanticModel semanticModel,
        Compilation compilation,
        ResolvedFileConfig effectiveConfig,
        IReadOnlyList<Diagnostic> treeDiagnostics)
    {
        var applicability = ApplicabilityAnalyzer.Analyze(symbol, declarationNode);
        var docTrivia = XmlDocSyntaxHelper.GetDocumentationCommentTrivia(declarationNode);
        var memberLocation = declarationNode.GetLocation().GetLineSpan().Span;

        var managedElements = new List<ManagedDocElement>();
        var findings = new List<StructuralFinding>();

        if (docTrivia is null)
        {
            CheckMissingRequiredSections(
                symbol,
                applicability,
                effectiveConfig,
                presentSections: new HashSet<DocSection>(),
                presentParams: new HashSet<string>(StringComparer.Ordinal),
                presentTypeParams: new HashSet<string>(StringComparer.Ordinal),
                inheritDoc: InheritDocResolution.None,
                memberLocation,
                findings);

            return new XmlDocInspectionResult(
                managedElements,
                findings,
                HasMalformedXml: false,
                HasIncludeDirective: false,
                InheritDoc: InheritDocResolution.None);
        }

        // 1. Check for malformed XML (RS2004): Roslyn CS1570 on doc trivia span OR strict XmlReader parse failure.
        var malformedDetail = DetectMalformedXml(docTrivia, treeDiagnostics);
        if (malformedDetail is not null)
        {
            var docLoc = docTrivia.GetLocation().GetLineSpan().Span;
            findings.Add(new StructuralFinding(
                DiagnosticCatalog.MalformedXml.Id,
                StructuralFindingKind.MalformedXml,
                Section: null,
                TargetName: null,
                ElementId: null,
                Message: $"Malformed XML documentation comment on '{symbol.Name}': {malformedDetail}",
                Location: docLoc));

            return new XmlDocInspectionResult(
                ManagedElements: [],
                StructuralFindings: findings,
                HasMalformedXml: true,
                HasIncludeDirective: false,
                InheritDoc: InheritDocResolution.None);
        }

        // 2. Walk top-level XML elements in document order.
        var hasInclude = false;
        XmlNodeSyntax? inheritDocNode = null;
        var nextElementIndex = 0;

        var presentSections = new HashSet<DocSection>();
        var presentParams = new HashSet<string>(StringComparer.Ordinal);
        var presentTypeParams = new HashSet<string>(StringComparer.Ordinal);

        var expectedParamSet = new HashSet<string>(applicability.ExpectedParams, StringComparer.Ordinal);
        var expectedTypeParamSet = new HashSet<string>(applicability.ExpectedTypeParams, StringComparer.Ordinal);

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

            // Structural directives: never configurable or removable via section policies.
            if (tagName.Equals("include", StringComparison.OrdinalIgnoreCase))
            {
                hasInclude = true;
                continue;
            }

            if (tagName.Equals("inheritdoc", StringComparison.OrdinalIgnoreCase))
            {
                inheritDocNode ??= node;
                continue;
            }

            // Unknown/custom top-level tags (<response>, <permission>, <note>, etc.) are preserved untouched.
            if (!DocSectionMatrix.TryParseSelector(tagName, out var section))
            {
                continue;
            }

            var policy = effectiveConfig.Sections[section].Value;
            var nodeLocation = node.GetLocation().GetLineSpan().Span;

            if (policy == SectionPolicy.Ignore)
            {
                // Unmanaged: never assigned an editable ElementId, never checked or modified.
                continue;
            }

            if (policy == SectionPolicy.Remove)
            {
                findings.Add(new StructuralFinding(
                    DiagnosticCatalog.ProhibitedSectionPresent.Id,
                    StructuralFindingKind.ProhibitedSectionPresent,
                    Section: section,
                    TargetName: section is DocSection.Param or DocSection.TypeParam
                        ? XmlDocSyntaxHelper.GetAttributeValue(node, "name")
                        : null,
                    ElementId: null,
                    Message: $"Prohibited documentation section '<{DocSectionMatrix.ToSelectorName(section)}>' is present on '{symbol.Name}'.",
                    Location: nodeLocation));
                continue;
            }

            // Managed section (Required or Optional): assign sequential ElementId E0, E1, ...
            var targetName = section is DocSection.Param or DocSection.TypeParam
                ? XmlDocSyntaxHelper.GetAttributeValue(node, "name")
                : null;

            var rawXml = node.ToFullString();
            var elementId = $"E{nextElementIndex++}";
            var contentHash = ComputeSha256Hex(rawXml);

            managedElements.Add(new ManagedDocElement(
                elementId,
                section,
                targetName,
                node.Span,
                rawXml,
                contentHash));

            presentSections.Add(section);

            // Check deterministic obsolete / invalid managed tags (RS2003).
            switch (section)
            {
                case DocSection.Param:
                    if (string.IsNullOrWhiteSpace(targetName))
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.Param,
                            TargetName: null,
                            ElementId: elementId,
                            Message: $"<param> tag on '{symbol.Name}' is missing a 'name' attribute.",
                            Location: nodeLocation));
                    }
                    else if (!expectedParamSet.Contains(targetName))
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.Param,
                            TargetName: targetName,
                            ElementId: elementId,
                            Message: $"Obsolete <param name=\"{targetName}\"> tag: '{symbol.Name}' has no parameter named '{targetName}'.",
                            Location: nodeLocation));
                    }
                    else if (!presentParams.Add(targetName))
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.Param,
                            TargetName: targetName,
                            ElementId: elementId,
                            Message: $"Duplicate <param name=\"{targetName}\"> tag on '{symbol.Name}'.",
                            Location: nodeLocation));
                    }
                    break;

                case DocSection.TypeParam:
                    if (string.IsNullOrWhiteSpace(targetName))
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.TypeParam,
                            TargetName: null,
                            ElementId: elementId,
                            Message: $"<typeparam> tag on '{symbol.Name}' is missing a 'name' attribute.",
                            Location: nodeLocation));
                    }
                    else if (!expectedTypeParamSet.Contains(targetName))
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.TypeParam,
                            TargetName: targetName,
                            ElementId: elementId,
                            Message: $"Obsolete <typeparam name=\"{targetName}\"> tag: '{symbol.Name}' has no type parameter named '{targetName}'.",
                            Location: nodeLocation));
                    }
                    else if (!presentTypeParams.Add(targetName))
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.TypeParam,
                            TargetName: targetName,
                            ElementId: elementId,
                            Message: $"Duplicate <typeparam name=\"{targetName}\"> tag on '{symbol.Name}'.",
                            Location: nodeLocation));
                    }
                    break;

                case DocSection.Returns:
                    if (!applicability.ReturnsAllowed)
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.Returns,
                            TargetName: null,
                            ElementId: elementId,
                            Message: $"Invalid <returns> tag on '{symbol.Name}', which does not return a value.",
                            Location: nodeLocation));
                    }
                    break;

                case DocSection.Value:
                    if (!applicability.ValueApplicable)
                    {
                        findings.Add(new StructuralFinding(
                            DiagnosticCatalog.ObsoleteOrInvalidTag.Id,
                            StructuralFindingKind.ObsoleteTag,
                            DocSection.Value,
                            TargetName: null,
                            ElementId: elementId,
                            Message: $"Invalid <value> tag on '{symbol.Name}'; <value> only applies to properties and indexers.",
                            Location: nodeLocation));
                    }
                    break;
            }
        }

        // 3. Resolve <inheritdoc/> if present.
        var inheritDoc = InheritDocResolution.None;
        if (inheritDocNode is not null)
        {
            inheritDoc = _inheritDocResolver.Resolve(symbol, inheritDocNode, semanticModel, compilation);
            var inheritLoc = inheritDocNode.GetLocation().GetLineSpan().Span;

            if (inheritDoc.Status == InheritDocStatus.Ambiguous)
            {
                findings.Add(new StructuralFinding(
                    DiagnosticCatalog.AmbiguousInheritDoc.Id,
                    StructuralFindingKind.AmbiguousInheritDoc,
                    Section: null,
                    TargetName: null,
                    ElementId: null,
                    Message: inheritDoc.FailureReason ?? $"Ambiguous <inheritdoc/> on '{symbol.Name}'.",
                    Location: inheritLoc));
            }
            else if (inheritDoc.Status == InheritDocStatus.Unresolved)
            {
                findings.Add(new StructuralFinding(
                    DiagnosticCatalog.UnresolvedInheritDoc.Id,
                    StructuralFindingKind.UnresolvedInheritDoc,
                    Section: null,
                    TargetName: null,
                    ElementId: null,
                    Message: inheritDoc.FailureReason ?? $"Unresolved <inheritdoc/> on '{symbol.Name}'.",
                    Location: inheritLoc));
            }
        }

        // 4. Check missing required sections (RS2001), unless exempted by <include>, external-without-xml,
        //    or an already-reported <inheritdoc/> failure.
        var exemptFromMissingChecks =
            hasInclude ||
            inheritDoc.TargetIsExternalWithoutXml ||
            inheritDoc.TargetHasInclude ||
            inheritDoc.Status is InheritDocStatus.Ambiguous or InheritDocStatus.Unresolved;

        if (!exemptFromMissingChecks)
        {
            CheckMissingRequiredSections(
                symbol,
                applicability,
                effectiveConfig,
                presentSections,
                presentParams,
                presentTypeParams,
                inheritDoc,
                memberLocation,
                findings);
        }

        return new XmlDocInspectionResult(
            managedElements,
            findings,
            HasMalformedXml: false,
            HasIncludeDirective: hasInclude,
            InheritDoc: inheritDoc);
    }

    private static string? DetectMalformedXml(
        DocumentationCommentTriviaSyntax docTrivia,
        IReadOnlyList<Diagnostic> treeDiagnostics)
    {
        var triviaSpan = docTrivia.FullSpan;
        foreach (var diag in treeDiagnostics)
        {
            if (diag.Id == "CS1570" && diag.Location.SourceSpan.IntersectsWith(triviaSpan))
            {
                return diag.GetMessage();
            }
        }

        var innerXml = XmlDocSyntaxHelper.ExtractRawInnerXml(docTrivia);
        if (!XmlDocSyntaxHelper.TryParseXmlFragment(innerXml, out _, out var xmlError))
        {
            return xmlError ?? "Invalid XML structure.";
        }

        return null;
    }

    private static void CheckMissingRequiredSections(
        ISymbol symbol,
        MemberApplicability applicability,
        ResolvedFileConfig effectiveConfig,
        HashSet<DocSection> presentSections,
        HashSet<string> presentParams,
        HashSet<string> presentTypeParams,
        InheritDocResolution inheritDoc,
        Microsoft.CodeAnalysis.Text.LinePositionSpan memberLocation,
        List<StructuralFinding> findings)
    {
        if (applicability.SummaryApplicable &&
            effectiveConfig.Sections[DocSection.Summary].Value == SectionPolicy.Required &&
            !presentSections.Contains(DocSection.Summary) &&
            !inheritDoc.InheritedSections.Contains(DocSection.Summary))
        {
            findings.Add(new StructuralFinding(
                DiagnosticCatalog.MissingRequiredSection.Id,
                StructuralFindingKind.MissingRequiredSection,
                DocSection.Summary,
                TargetName: null,
                ElementId: null,
                Message: $"Missing <summary> description for '{symbol.Name}'.",
                Location: memberLocation));
        }

        if (effectiveConfig.Sections[DocSection.TypeParam].Value == SectionPolicy.Required)
        {
            foreach (var tp in applicability.ExpectedTypeParams)
            {
                if (!presentTypeParams.Contains(tp) && !inheritDoc.RemappedTypeParams.ContainsKey(tp))
                {
                    findings.Add(new StructuralFinding(
                        DiagnosticCatalog.MissingRequiredSection.Id,
                        StructuralFindingKind.MissingRequiredSection,
                        DocSection.TypeParam,
                        TargetName: tp,
                        ElementId: null,
                        Message: $"Missing type parameter description for '{tp}' on '{symbol.Name}'.",
                        Location: memberLocation));
                }
            }
        }

        if (effectiveConfig.Sections[DocSection.Param].Value == SectionPolicy.Required)
        {
            foreach (var paramName in applicability.ExpectedParams)
            {
                if (!presentParams.Contains(paramName) && !inheritDoc.RemappedParams.ContainsKey(paramName))
                {
                    findings.Add(new StructuralFinding(
                        DiagnosticCatalog.MissingRequiredSection.Id,
                        StructuralFindingKind.MissingRequiredSection,
                        DocSection.Param,
                        TargetName: paramName,
                        ElementId: null,
                        Message: $"Missing parameter description for '{paramName}' on '{symbol.Name}'.",
                        Location: memberLocation));
                }
            }
        }

        if (applicability.ReturnsRequiredWhenPolicyRequired &&
            effectiveConfig.Sections[DocSection.Returns].Value == SectionPolicy.Required &&
            !presentSections.Contains(DocSection.Returns) &&
            !inheritDoc.InheritedSections.Contains(DocSection.Returns))
        {
            findings.Add(new StructuralFinding(
                DiagnosticCatalog.MissingRequiredSection.Id,
                StructuralFindingKind.MissingRequiredSection,
                DocSection.Returns,
                TargetName: null,
                ElementId: null,
                Message: $"Missing <returns> description for '{symbol.Name}'.",
                Location: memberLocation));
        }

        if (applicability.ValueApplicable &&
            effectiveConfig.Sections[DocSection.Value].Value == SectionPolicy.Required &&
            !presentSections.Contains(DocSection.Value) &&
            !inheritDoc.InheritedSections.Contains(DocSection.Value))
        {
            findings.Add(new StructuralFinding(
                DiagnosticCatalog.MissingRequiredSection.Id,
                StructuralFindingKind.MissingRequiredSection,
                DocSection.Value,
                TargetName: null,
                ElementId: null,
                Message: $"Missing <value> description for '{symbol.Name}'.",
                Location: memberLocation));
        }
    }

    private static string ComputeSha256Hex(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(bytes);
    }
}
