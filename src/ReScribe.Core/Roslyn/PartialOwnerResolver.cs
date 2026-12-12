using Microsoft.CodeAnalysis;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Roslyn;

/// <summary>
/// Identifies the role a partial type declaration plays within a multi-part type: <see cref="Canonical"/> for the declaration selected as the representative, <see cref="NonCanonicalPart"/> for other parts, and <see cref="DuplicatePartialSummary"/> for a part whose summary duplicates the canonical one.
/// </summary>
public enum PartialDeclarationRole
{
    /// <summary>
    /// Identifies the partial declaration that carries the primary or authoritative definition of a partial type or member.
    /// </summary>
    Canonical,
    /// <summary>
    /// Identifies a partial declaration of a type that is not the canonical part selected for documentation generation.
    /// </summary>
    NonCanonicalPart,
    /// <summary>
    /// Identifies a partial declaration whose <c>summary</c> documentation duplicates a summary already provided by another partial declaration of the same symbol.
    /// </summary>
    DuplicatePartialSummary
}

/// <summary>
/// Represents the ownership decision for a partial type declaration, identifying its role, the canonical declaration selected for summary generation, and optional detail describing duplicate declarations.
/// </summary>
/// <param name="Role">The <see cref="PartialDeclarationRole"/> assigned to the declaration.</param>
/// <param name="CanonicalDeclaration">
/// The declaration node designated as canonical for the partial type, or <see langword="null"/> when no canonical declaration is selected.
/// </param>
/// <param name="DuplicateSummaryDetail">
/// Optional text describing duplicate summary documentation across partial declarations, or <see langword="null"/> when none is provided.
/// </param>
public sealed record PartialOwnershipDecision(
    PartialDeclarationRole Role,
    SyntaxNode? CanonicalDeclaration,
    string? DuplicateSummaryDetail = null);

/// <summary>
/// Determines which partial declaration of a symbol should own its XML documentation. <see cref="Evaluate(ISymbol, Microsoft.CodeAnalysis.SyntaxNode, Microsoft.CodeAnalysis.Compilation)"/> classifies a given declaration as canonical, non-canonical, or a duplicate summary, and <see cref="GetCanonicalDeclarationNode(ISymbol, Microsoft.CodeAnalysis.Compilation)"/> returns the canonical declaration node for a symbol, excluding auto-generated syntax trees from writable candidates.
/// </summary>
public static class PartialOwnerResolver
{
    /// <summary>
    /// Determines whether <paramref name="declarationNode"/> is the canonical declaration or a non-canonical part for <paramref name="symbol"/>, covering partial methods, properties, events, and partial named types. Throws <see cref="ArgumentNullException"/> if any argument is <see langword="null"/>.
    /// </summary>
    /// <param name="symbol">
    /// The symbol whose declaration ownership is evaluated. Partial members and partial named types receive pair- or multi-part resolution.
    /// </param>
    /// <param name="declarationNode">The syntax node of the declaration being evaluated.</param>
    /// <param name="compilation">
    /// The compilation used to determine which partial parts are writable and which are generated.
    /// </param>
    /// <returns>
    /// A <see cref="PartialOwnershipDecision"/> containing the role of <paramref name="declarationNode"/> and the node designated as canonical for the symbol.
    /// </returns>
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

    /// <summary>
    /// Returns the source declaration node that should carry the XML documentation for <paramref name="symbol"/>. For partial methods, properties, and events, it prefers the documented half, then a writable non-generated half. For partial types with multiple declarations, it prefers the first documented writable declaration ordered by file path and position.
    /// </summary>
    /// <param name="symbol">The symbol whose canonical declaration node is requested.</param>
    /// <param name="compilation">
    /// The compilation used to determine whether each declaration's syntax tree is auto-generated.
    /// </param>
    /// <returns>
    /// The canonical declaration <see cref="Microsoft.CodeAnalysis.SyntaxNode"/>, or <see langword="null"/> if no source declaration is available.
    /// </returns>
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
