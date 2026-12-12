using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Config;
using ReScribe.Core.Models;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Roslyn;

/// <summary>
/// Collects documentation targets for the declarations in workspace documents, applying generated-code exclusion, partial-declaration role filtering, and the minimum visibility from each document's resolved configuration. Each collected target carries its XML documentation inspection results.
/// </summary>
public sealed class MemberCollector
{
    private readonly XmlDocInspector _xmlDocInspector;

    /// <summary>
    /// Creates a collector that inspects member XML documentation using <paramref name="xmlDocInspector"/>, or a default <see cref="XmlDocInspector"/> when it is <see langword="null"/>.
    /// </summary>
    /// <param name="xmlDocInspector">
    /// The inspector used to examine XML documentation, or <see langword="null"/> to use a default <see cref="XmlDocInspector"/> instance.
    /// </param>
    public MemberCollector(XmlDocInspector? xmlDocInspector = null)
    {
        _xmlDocInspector = xmlDocInspector ?? new XmlDocInspector();
    }

    /// <summary>
    /// Collects documentation targets for the eligible member declarations across all target documents in <paramref name="workspace"/>, resolving each file's configuration through <paramref name="configResolver"/> and preserving document and member discovery order. Throws <see cref="ArgumentNullException"/> if <paramref name="workspace"/> or <paramref name="configResolver"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="workspace">
    /// The loaded workspace whose target documents are inspected. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="configResolver">
    /// The resolver used to obtain the effective configuration for each target document's file path. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="cancellationToken">
    /// The token observed while collecting targets from each document; cancellation is propagated as an <see cref="System.OperationCanceledException"/>.
    /// </param>
    /// <returns>
    /// The documentation targets for the eligible members of all target documents, in document order, or an empty list if the workspace contains no target documents.
    /// </returns>
    public IReadOnlyList<TargetMember> CollectFromWorkspace(
        LoadedWorkspace workspace,
        ConfigResolver configResolver,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(configResolver);

        var docs = workspace.TargetDocuments;
        if (docs.Count == 0)
        {
            return [];
        }

        if (docs.Count == 1)
        {
            var td = docs[0];
            var fileConfig = configResolver.ResolveForFile(td.FilePath);
            return CollectFromDocument(
                td.Document.Id,
                td.FilePath,
                td.SyntaxTree,
                td.SemanticModel,
                td.Compilation,
                fileConfig,
                cancellationToken);
        }

        // Pre-resolve file configs on the calling thread, then inspect documents in parallel
        // into indexed slots to preserve exact deterministic document/member order.
        var fileConfigs = new ResolvedFileConfig[docs.Count];
        for (var i = 0; i < docs.Count; i++)
        {
            fileConfigs[i] = configResolver.ResolveForFile(docs[i].FilePath);
        }

        var perDocResults = new IReadOnlyList<TargetMember>[docs.Count];
        Parallel.For(
            0,
            docs.Count,
            new ParallelOptions { CancellationToken = cancellationToken },
            i =>
            {
                var targetDoc = docs[i];
                perDocResults[i] = CollectFromDocument(
                    targetDoc.Document.Id,
                    targetDoc.FilePath,
                    targetDoc.SyntaxTree,
                    targetDoc.SemanticModel,
                    targetDoc.Compilation,
                    fileConfigs[i],
                    cancellationToken);
            });

        var totalCount = 0;
        for (var i = 0; i < perDocResults.Length; i++)
        {
            totalCount += perDocResults[i].Count;
        }

        var results = new List<TargetMember>(totalCount);
        for (var i = 0; i < perDocResults.Length; i++)
        {
            results.AddRange(perDocResults[i]);
        }

        return results;
    }

    /// <summary>
    /// Collects documentation targets for the eligible member declarations in <paramref name="syntaxTree"/>, excluding compiler-generated, non-canonical partial, and below-minimum-visibility declarations. Returns an empty result for auto-generated trees, and duplicate partial summaries are reported as structural findings on their target. Throws <see cref="System.OperationCanceledException"/> if <paramref name="cancellationToken"/> is canceled during enumeration.
    /// </summary>
    /// <param name="documentId">The Roslyn document identifier recorded on each returned target.</param>
    /// <param name="filePath">The source file path recorded on each returned target.</param>
    /// <param name="syntaxTree">The syntax tree whose declarations are enumerated.</param>
    /// <param name="semanticModel">
    /// The semantic model used to resolve declared symbols and generated-code status within the tree.
    /// </param>
    /// <param name="compilation">
    /// The compilation used to evaluate partial declaration roles and inspect existing XML documentation.
    /// </param>
    /// <param name="effectiveConfig">
    /// The resolved configuration applied to each returned target; members below its minimum visibility are excluded.
    /// </param>
    /// <param name="cancellationToken">
    /// The token observed while retrieving the tree root and enumerating declarations.
    /// </param>
    /// <returns>
    /// The targets for the eligible member declarations in the syntax tree, or an empty list if the tree is auto-generated.
    /// </returns>
    public IReadOnlyList<TargetMember> CollectFromDocument(
        DocumentId documentId,
        string filePath,
        SyntaxTree syntaxTree,
        SemanticModel semanticModel,
        Compilation compilation,
        ResolvedFileConfig effectiveConfig,
        CancellationToken cancellationToken = default)
    {
        if (GeneratedCodeDetector.IsAutoGeneratedTree(syntaxTree, semanticModel))
        {
            return [];
        }

        var root = syntaxTree.GetRoot(cancellationToken);
        // CS1570 (malformed XML) is emitted directly on the SyntaxTree under DocumentationMode.Diagnose;
        // avoid calling compilation.GetDiagnostics() per document (which re-diagnoses the whole project).
        var treeDiagnostics = syntaxTree.GetDiagnostics(cancellationToken)
            .Where(d => d.Id == "CS1570")
            .ToList();

        var targets = new List<TargetMember>();

        foreach (var candidate in EnumerateDeclarationNodes(root))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var symbol = semanticModel.GetDeclaredSymbol(candidate, cancellationToken);
            if (symbol is null || symbol.IsImplicitlyDeclared)
            {
                continue;
            }

            if (GeneratedCodeDetector.IsGeneratedMemberInTree(symbol, syntaxTree))
            {
                continue;
            }

            // Skip static constructors (cannot be invoked by callers and conventionally undocumented unless desired?
            // Wait: static constructors are always private in C# metadata anyway, so only visible at --min-visibility private;
            // still skip compiler-synthesized ones via IsImplicitlyDeclared above).
            if (!VisibilityCalculator.MeetsMinimumVisibility(symbol, effectiveConfig.MinVisibility.Value))
            {
                continue;
            }

            var partialDecision = PartialOwnerResolver.Evaluate(symbol, candidate, compilation);
            var docId = symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString();
            var location = candidate.GetLocation().GetLineSpan().Span;

            if (partialDecision.Role == PartialDeclarationRole.NonCanonicalPart)
            {
                continue;
            }

            if (partialDecision.Role == PartialDeclarationRole.DuplicatePartialSummary)
            {
                var dupFinding = new StructuralFinding(
                    DiagnosticCatalog.DuplicatePartialSummary.Id,
                    StructuralFindingKind.DuplicatePartialSummary,
                    DocSection.Summary,
                    TargetName: null,
                    ElementId: null,
                    Message: partialDecision.DuplicateSummaryDetail ?? $"Duplicate <summary> on partial type '{symbol.Name}'.",
                    Location: location);

                targets.Add(new TargetMember(
                    DocId: docId,
                    FilePath: filePath,
                    DocumentId: documentId,
                    DeclarationNode: candidate,
                    Symbol: symbol,
                    Location: location,
                    EffectiveConfig: effectiveConfig,
                    ManagedElements: [],
                    StructuralFindings: [dupFinding],
                    HasMalformedXml: false,
                    HasIncludeDirective: false));
                continue;
            }

            var inspection = _xmlDocInspector.Inspect(
                symbol,
                candidate,
                semanticModel,
                compilation,
                effectiveConfig,
                treeDiagnostics);

            targets.Add(new TargetMember(
                DocId: docId,
                FilePath: filePath,
                DocumentId: documentId,
                DeclarationNode: candidate,
                Symbol: symbol,
                Location: location,
                EffectiveConfig: effectiveConfig,
                ManagedElements: inspection.ManagedElements,
                StructuralFindings: inspection.StructuralFindings,
                HasMalformedXml: inspection.HasMalformedXml,
                HasIncludeDirective: inspection.HasIncludeDirective));
        }

        return targets;
    }

    private static IEnumerable<SyntaxNode> EnumerateDeclarationNodes(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case BaseTypeDeclarationSyntax:
                case DelegateDeclarationSyntax:
                case MethodDeclarationSyntax:
                case ConstructorDeclarationSyntax:
                case DestructorDeclarationSyntax:
                case OperatorDeclarationSyntax:
                case ConversionOperatorDeclarationSyntax:
                case PropertyDeclarationSyntax:
                case IndexerDeclarationSyntax:
                case EventDeclarationSyntax:
                case EnumMemberDeclarationSyntax:
                    yield return node;
                    break;

                case FieldDeclarationSyntax fieldDecl:
                    foreach (var variable in fieldDecl.Declaration.Variables)
                    {
                        yield return variable;
                    }
                    break;

                case EventFieldDeclarationSyntax eventFieldDecl:
                    foreach (var variable in eventFieldDecl.Declaration.Variables)
                    {
                        yield return variable;
                    }
                    break;
            }
        }
    }
}
