using Microsoft.CodeAnalysis;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Roslyn;

public enum PartialDeclarationRole
{
    Canonical,
    NonCanonicalPart,
    DuplicatePartialSummary
}

public sealed record PartialOwnershipDecision(
    PartialDeclarationRole Role,
    SyntaxNode? CanonicalDeclaration,
    string? DuplicateSummaryDetail = null);

public static class PartialOwnerResolver
{
    /// <summary>
    /// Determines whether <paramref name="declarationNode"/> is the canonical documentation owner for
    /// <paramref name="symbol"/> per V1 partial rules:
    /// - Partial members (methods, properties, events, constructors): follow C# compiler precedence
    ///   (implementing declaration wins if both are documented; else whichever half is documented;
    ///   if neither is documented, defining half wins if writable, otherwise implementing half).
    /// - Partial types: exactly one writable part may carry &lt;summary&gt;; duplicates emit RS2007.
    ///   When zero writable parts are documented, the deterministically first writable part owns RS2001.
    /// </summary>
    public static PartialOwnershipDecision Evaluate(
        ISymbol symbol,
        SyntaxNode declarationNode,
        Compilation compilation)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentNullException.ThrowIfNull(declarationNode);
        ArgumentNullException.ThrowIfNull(compilation);

        if (TryGetPartialMemberPair(symbol, out var definitionPart, out var implementationPart))
        {
            return EvaluatePartialMember(declarationNode, definitionPart, implementationPart, compilation);
        }

        if (symbol is INamedTypeSymbol namedType && namedType.DeclaringSyntaxReferences.Length > 1)
        {
            return EvaluatePartialType(namedType, declarationNode, compilation);
        }

        return new PartialOwnershipDecision(PartialDeclarationRole.Canonical, declarationNode);
    }

    public static SyntaxNode? GetCanonicalDeclarationNode(ISymbol symbol, Compilation compilation)
    {
        if (TryGetPartialMemberPair(symbol, out var definitionPart, out var implementationPart))
        {
            return ResolveCanonicalPartialMemberNode(definitionPart, implementationPart, compilation);
        }

        if (symbol is INamedTypeSymbol namedType && namedType.DeclaringSyntaxReferences.Length > 1)
        {
            var writableNodes = GetOrderedWritableDeclarations(namedType, compilation);
            if (writableNodes.Count == 0)
            {
                return namedType.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            }

            var documented = writableNodes.FirstOrDefault(XmlDocSyntaxHelper.HasDocumentationComment);
            return documented ?? writableNodes[0];
        }

        return symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
    }

    private static PartialOwnershipDecision EvaluatePartialMember(
        SyntaxNode declarationNode,
        ISymbol? definitionPart,
        ISymbol? implementationPart,
        Compilation compilation)
    {
        var canonicalNode = ResolveCanonicalPartialMemberNode(definitionPart, implementationPart, compilation);
        if (canonicalNode is null)
        {
            return new PartialOwnershipDecision(PartialDeclarationRole.Canonical, declarationNode);
        }

        var isSame = AreSameSyntaxDeclaration(canonicalNode, declarationNode);
        return new PartialOwnershipDecision(
            isSame ? PartialDeclarationRole.Canonical : PartialDeclarationRole.NonCanonicalPart,
            canonicalNode);
    }

    private static SyntaxNode? ResolveCanonicalPartialMemberNode(
        ISymbol? definitionPart,
        ISymbol? implementationPart,
        Compilation compilation)
    {
        var defNode = definitionPart?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        var implNode = implementationPart?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();

        var defHasDoc = defNode is not null && XmlDocSyntaxHelper.HasDocumentationComment(defNode);
        var implHasDoc = implNode is not null && XmlDocSyntaxHelper.HasDocumentationComment(implNode);

        // C# compiler precedence: implementing declaration wins if both are documented.
        if (defHasDoc && implHasDoc)
        {
            return implNode;
        }

        if (implHasDoc)
        {
            return implNode;
        }

        if (defHasDoc)
        {
            return defNode;
        }

        // Neither half is documented: write to defining half if writable (non-generated),
        // else fall back to implementing half.
        if (defNode is not null && !IsGeneratedSyntaxTree(defNode.SyntaxTree, compilation))
        {
            return defNode;
        }

        if (implNode is not null && !IsGeneratedSyntaxTree(implNode.SyntaxTree, compilation))
        {
            return implNode;
        }

        return defNode ?? implNode;
    }

    private static PartialOwnershipDecision EvaluatePartialType(
        INamedTypeSymbol namedType,
        SyntaxNode declarationNode,
        Compilation compilation)
    {
        var writableNodes = GetOrderedWritableDeclarations(namedType, compilation);
        if (writableNodes.Count <= 1)
        {
            return new PartialOwnershipDecision(PartialDeclarationRole.Canonical, declarationNode);
        }

        var partsWithSummary = writableNodes
            .Where(HasSummaryOrDocTag)
            .ToList();

        if (partsWithSummary.Count >= 2)
        {
            var primary = partsWithSummary[0];
            if (AreSameSyntaxDeclaration(primary, declarationNode))
            {
                return new PartialOwnershipDecision(PartialDeclarationRole.Canonical, primary);
            }

            if (partsWithSummary.Any(p => AreSameSyntaxDeclaration(p, declarationNode)))
            {
                var primaryFile = Path.GetFileName(primary.SyntaxTree.FilePath);
                var primaryLine = primary.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                return new PartialOwnershipDecision(
                    PartialDeclarationRole.DuplicatePartialSummary,
                    primary,
                    $"Partial type '{namedType.Name}' already declares <summary> at {primaryFile}:{primaryLine}.");
            }

            return new PartialOwnershipDecision(PartialDeclarationRole.NonCanonicalPart, primary);
        }

        if (partsWithSummary.Count == 1)
        {
            var soleOwner = partsWithSummary[0];
            var isOwner = AreSameSyntaxDeclaration(soleOwner, declarationNode);
            return new PartialOwnershipDecision(
                isOwner ? PartialDeclarationRole.Canonical : PartialDeclarationRole.NonCanonicalPart,
                soleOwner);
        }

        // Check if any writable part has <inheritdoc> or <include>.
        var partsWithAnyDoc = writableNodes
            .Where(XmlDocSyntaxHelper.HasDocumentationComment)
            .ToList();

        var canonical = partsWithAnyDoc.Count > 0 ? partsWithAnyDoc[0] : writableNodes[0];
        var isCanonical = AreSameSyntaxDeclaration(canonical, declarationNode);
        return new PartialOwnershipDecision(
            isCanonical ? PartialDeclarationRole.Canonical : PartialDeclarationRole.NonCanonicalPart,
            canonical);
    }

    private static bool HasSummaryOrDocTag(SyntaxNode node)
    {
        var doc = XmlDocSyntaxHelper.GetDocumentationCommentTrivia(node);
        return doc is not null && XmlDocSyntaxHelper.HasTopLevelTag(doc, "summary");
    }

    private static List<SyntaxNode> GetOrderedWritableDeclarations(INamedTypeSymbol namedType, Compilation compilation)
    {
        var nodes = new List<SyntaxNode>();
        foreach (var syntaxRef in namedType.DeclaringSyntaxReferences)
        {
            var syntax = syntaxRef.GetSyntax();
            if (!IsGeneratedSyntaxTree(syntax.SyntaxTree, compilation))
            {
                nodes.Add(syntax);
            }
        }

        nodes.Sort((a, b) =>
        {
            var pathCmp = StringComparer.Ordinal.Compare(a.SyntaxTree.FilePath, b.SyntaxTree.FilePath);
            return pathCmp != 0 ? pathCmp : a.SpanStart.CompareTo(b.SpanStart);
        });

        return nodes;
    }

    private static bool TryGetPartialMemberPair(
        ISymbol symbol,
        out ISymbol? definitionPart,
        out ISymbol? implementationPart)
    {
        switch (symbol)
        {
            case IMethodSymbol m when m.PartialDefinitionPart is not null || m.PartialImplementationPart is not null || m.IsPartialDefinition:
                definitionPart = m.PartialDefinitionPart ?? m;
                implementationPart = m.PartialImplementationPart ?? (m.PartialDefinitionPart is not null ? m : null);
                return implementationPart is not null;

            case IPropertySymbol p when p.PartialDefinitionPart is not null || p.PartialImplementationPart is not null || p.IsPartialDefinition:
                definitionPart = p.PartialDefinitionPart ?? p;
                implementationPart = p.PartialImplementationPart ?? (p.PartialDefinitionPart is not null ? p : null);
                return implementationPart is not null;

            case IEventSymbol e when e.PartialDefinitionPart is not null || e.PartialImplementationPart is not null || e.IsPartialDefinition:
                definitionPart = e.PartialDefinitionPart ?? e;
                implementationPart = e.PartialImplementationPart ?? (e.PartialDefinitionPart is not null ? e : null);
                return implementationPart is not null;

            default:
                definitionPart = null;
                implementationPart = null;
                return false;
        }
    }

    private static bool IsGeneratedSyntaxTree(SyntaxTree tree, Compilation compilation)
    {
        if (!compilation.SyntaxTrees.Contains(tree))
        {
            return GeneratedCodeDetector.IsAutoGeneratedTree(tree, semanticModel: null);
        }

        var model = compilation.GetSemanticModel(tree);
        return GeneratedCodeDetector.IsAutoGeneratedTree(tree, model);
    }

    private static bool AreSameSyntaxDeclaration(SyntaxNode a, SyntaxNode b) =>
        a.SyntaxTree == b.SyntaxTree && a.Span == b.Span;
}
