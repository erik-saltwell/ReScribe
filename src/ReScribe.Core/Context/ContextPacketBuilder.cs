using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Context;

/// <summary>
/// Immutable options that control the depth and token budget used when building a context packet. <see cref="Default"/> uses the defaults defined by <c>TokenBudgetEstimator</c>.
/// </summary>
/// <param name="MaxDepth">Maximum depth of context to include in the packet.</param>
/// <param name="SoftTokenTarget">Preferred token budget for the packet.</param>
/// <param name="HardTokenCap">Upper token limit that the packet is not intended to exceed.</param>
public sealed record ContextPacketOptions(
    int MaxDepth = TokenBudgetEstimator.DefaultMaxDepth,
    int SoftTokenTarget = TokenBudgetEstimator.DefaultSoftTokenTarget,
    int HardTokenCap = TokenBudgetEstimator.DefaultHardTokenCap)
{
    /// <summary>
    /// Gets a shared instance of <see cref="ContextPacketOptions"/> constructed with the default maximum depth, soft token target, and hard token cap.
    /// </summary>
    public static ContextPacketOptions Default { get; } = new();
}

/// <summary>
/// Builds a prompt-ready context packet for a target member by assembling its declaration, containing type header, referenced fields and properties, inherited contract, and bounded callee expansions. Callee expansion is limited by the token budget in the supplied options, and omitted callees are reported in the payload and dependency entries.
/// </summary>
public sealed class ContextPacketBuilder
{
    private static readonly ConditionalWeakTable<Compilation, CompilationContextCache> CompilationCaches = new();

    private sealed class CompilationContextCache
    {
        public HashSet<SyntaxTree> SyntaxTrees { get; }
        public ConcurrentDictionary<SyntaxTree, bool> IsTreeGenerated { get; } = new();
        public ConcurrentDictionary<SyntaxTree, SemanticModel> SemanticModels { get; } = new();
        public ConcurrentDictionary<ISymbol, Lazy<(bool HasDoc, string RawXml, string CanonicalXml)>> SymbolDocs { get; } =
            new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<IAssemblySymbol, object> ExternalDocLocks { get; } =
            new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<ISymbol, Lazy<ExpandedCallee?>> CalleeExpansions { get; } =
            new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<INamedTypeSymbol, (string HeaderText, string HeaderDepEntry)> ContainingTypeHeaders { get; } =
            new(SymbolEqualityComparer.Default);
        public ConcurrentDictionary<SyntaxNode, IReadOnlyList<ISymbol>> DirectCalleesByNode { get; } = new();

        public CompilationContextCache(Compilation compilation)
        {
            SyntaxTrees = new HashSet<SyntaxTree>(compilation.SyntaxTrees);
        }
    }

    private static CompilationContextCache GetCache(Compilation compilation) =>
        CompilationCaches.GetValue(compilation, static c => new CompilationContextCache(c));

    private static readonly SymbolDisplayFormat SignatureDisplayFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters
            | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeContainingType
            | SymbolDisplayMemberOptions.IncludeModifiers
            | SymbolDisplayMemberOptions.IncludeAccessibility
            | SymbolDisplayMemberOptions.IncludeExplicitInterface
            | SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType
            | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeDefaultValue
            | SymbolDisplayParameterOptions.IncludeParamsRefOut
            | SymbolDisplayParameterOptions.IncludeExtensionThis,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    /// Builds a <see cref="ContextPacket"/> for <paramref name="target"/> containing its declaration, containing-type context, inherited contract when applicable, and referenced callee dependencies, using <paramref name="semanticModel"/> and <paramref name="compilation"/> for symbol resolution. Throws <see cref="ArgumentNullException"/> if <paramref name="target"/>, <paramref name="semanticModel"/>, or <paramref name="compilation"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="target">
    /// The target member whose declaration, managed XML elements, and structural findings are included in the packet.
    /// </param>
    /// <param name="semanticModel">
    /// The semantic model used to resolve symbols referenced by the target member and its callees.
    /// </param>
    /// <param name="compilation">
    /// The compilation used to resolve inherited documentation and to supply per-compilation caches for callee expansion.
    /// </param>
    /// <param name="expiredAffirmationReason">
    /// An optional reason appended as an expired affirmation hint when it is not empty or white space; it is trimmed before inclusion.
    /// </param>
    /// <param name="options">
    /// The token budget and traversal limits applied to callee expansion, or <see langword="null"/> to use the default options.
    /// </param>
    /// <param name="cancellationToken">
    /// A token that cancels callee traversal; cancellation is observed during expansion and throws <see cref="System.OperationCanceledException"/>.
    /// </param>
    /// <returns>
    /// A <see cref="ContextPacket"/> containing the prompt payload, canonical target code and existing XML, sorted dependency entries, and whether callee expansion was truncated for the token budget.
    /// </returns>
    public ContextPacket Build(
        TargetMember target,
        SemanticModel semanticModel,
        Compilation compilation,
        string? expiredAffirmationReason = null,
        ContextPacketOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(semanticModel);
        ArgumentNullException.ThrowIfNull(compilation);

        var opts = options ?? ContextPacketOptions.Default;
        var cache = GetCache(compilation);
        var parseOptions = (CSharpParseOptions)target.DeclarationNode.SyntaxTree.Options;

        var canonicalTargetCode = CodeCanonicalizer.ComputeHash(
            target.DeclarationNode,
            parseOptions,
            includeOrdinaryComments: false);
        var canonicalExistingXml = XmlDocCanonicalizer.CanonicalizeDeclaration(target.DeclarationNode);

        var dependencyEntries = new List<string>();
        var payload = new StringBuilder(2048);

        // 1. Target member block (NEVER truncated).
        payload.AppendLine("=== TARGET MEMBER ===");
        payload.Append("DocId: ").AppendLine(target.DocId);
        payload.AppendLine("Code:");
        payload.AppendLine(FormatDeclarationWithoutLeadingDoc(target.DeclarationNode));

        payload.AppendLine();
        payload.AppendLine("Managed Existing XML Elements:");
        var hasInheritDocDirective = HasInheritDocDirective(target.DeclarationNode);
        if (hasInheritDocDirective)
        {
            payload.AppendLine("  [directive] <inheritdoc/> (already satisfies unspecified inherited sections; do NOT add <param>/<typeparam>/<returns> unless Roslyn Deterministic Structural Findings reports MissingRequiredSection)");
        }

        if (target.ManagedElements.Count == 0 && !hasInheritDocDirective)
        {
            payload.AppendLine("  (none)");
        }
        else
        {
            foreach (var el in target.ManagedElements)
            {
                var targetAttr = el.TargetName is not null ? $" name=\"{el.TargetName}\"" : string.Empty;
                payload.Append($"  [{el.ElementId}] <{DocSectionMatrix.ToSelectorName(el.Section)}{targetAttr}>: ")
                    .AppendLine(NormalizeBlockText(el.RawXml));
            }
        }

        if (target.StructuralFindings.Count > 0)
        {
            payload.AppendLine();
            payload.AppendLine("Roslyn Deterministic Structural Findings:");
            foreach (var sf in target.StructuralFindings)
            {
                var elemTag = sf.ElementId is not null ? $" ({sf.ElementId})" : string.Empty;
                payload.Append($"  - {sf.DiagnosticId} [{sf.Kind}]{elemTag}: ").AppendLine(sf.Message);
            }
        }

        // 2. Containing type header + referenced fields/properties only.
        if (target.Symbol.ContainingType is { } containingType)
        {
            var (headerText, headerDepEntry, usedFieldEntries) = BuildContainingTypeSection(
                target.DeclarationNode,
                semanticModel,
                containingType,
                compilation,
                cache,
                cancellationToken);

            payload.AppendLine();
            payload.AppendLine("=== CONTAINING TYPE ===");
            payload.AppendLine(headerText);
            dependencyEntries.Add(headerDepEntry);

            foreach (var (text, depEntry) in usedFieldEntries)
            {
                payload.AppendLine(text);
                dependencyEntries.Add(depEntry);
            }
        }

        // 3. Inherited contract block (override or interface implementation).
        var inheritedSection = BuildInheritedContractSection(target.Symbol, compilation, cache);
        if (inheritedSection is not null)
        {
            payload.AppendLine();
            payload.AppendLine("=== INHERITED CONTRACT ===");
            payload.AppendLine(inheritedSection.Value.PromptText);
            dependencyEntries.Add(inheritedSection.Value.CanonicalDepEntry);
        }

        // 4. Expired affirmation hint (if applicable).
        if (!string.IsNullOrWhiteSpace(expiredAffirmationReason))
        {
            payload.AppendLine();
            payload.AppendLine("=== EXPIRED AFFIRMATION HINT ===");
            payload.AppendLine(expiredAffirmationReason.Trim());
        }

        // 5. BFS callee expansion (max depth = 3, DocId tie-break, 4K soft / 6K hard cap).
        var currentTokens = TokenBudgetEstimator.EstimateTokens(payload.ToString());
        var wasTruncated = false;

        var visited = new HashSet<string>(StringComparer.Ordinal) { target.DocId };
        var queue = new Queue<(ISymbol Symbol, int Depth)>();

        // Seed depth-1 callees from the target member's syntax tree in deterministic DocId order.
        foreach (var callee in CollectDirectCallees(target.DeclarationNode, semanticModel, target.Symbol, cancellationToken))
        {
            var key = GetStableSymbolKey(callee);
            if (visited.Add(key))
            {
                queue.Enqueue((callee, 1));
            }
        }

        var calleeBlocks = new List<string>();
        var omittedDocIds = new List<string>();

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (callee, depth) = queue.Dequeue();
            var calleeKey = GetStableSymbolKey(callee);

            var expanded = ClassifyAndFormatCalleeCached(callee, compilation, cache);
            if (expanded is null)
            {
                continue;
            }

            var blockTokens = TokenBudgetEstimator.EstimateTokens(expanded.PromptBlock);
            var exceedsSoft = currentTokens + blockTokens > opts.SoftTokenTarget;
            var exceedsHard = currentTokens + blockTokens > opts.HardTokenCap;

            if (exceedsSoft || exceedsHard)
            {
                wasTruncated = true;
                omittedDocIds.Add(calleeKey);
                dependencyEntries.Add($"OMITTED:{calleeKey}");
                continue;
            }

            calleeBlocks.Add(expanded.PromptBlock);
            dependencyEntries.Add(expanded.CanonicalDepEntry);
            currentTokens += blockTokens;

            if (expanded.ShouldRecurse && depth < opts.MaxDepth && expanded.SourceNode is not null)
            {
                var calleeTree = expanded.SourceNode.SyntaxTree;
                if (cache.SyntaxTrees.Contains(calleeTree))
                {
                    var calleeModel = cache.SemanticModels.GetOrAdd(calleeTree, t => compilation.GetSemanticModel(t));
                    var nextCallees = cache.DirectCalleesByNode.GetOrAdd(
                        expanded.SourceNode,
                        node => CollectDirectCallees(node, calleeModel, callee, cancellationToken));
                    foreach (var nextCallee in nextCallees)
                    {
                        var nextKey = GetStableSymbolKey(nextCallee);
                        if (visited.Add(nextKey))
                        {
                            queue.Enqueue((nextCallee, depth + 1));
                        }
                    }
                }
            }
        }

        if (calleeBlocks.Count > 0 || omittedDocIds.Count > 0)
        {
            payload.AppendLine();
            payload.AppendLine("=== REFERENCED DEPENDENCIES ===");
            foreach (var block in calleeBlocks)
            {
                payload.AppendLine(block);
                payload.AppendLine();
            }

            foreach (var omitted in omittedDocIds)
            {
                payload.Append("[omitted for context budget: ").Append(omitted).AppendLine("]");
            }
        }

        dependencyEntries.Sort(StringComparer.Ordinal);

        return new ContextPacket(
            MemberDocId: target.DocId,
            CanonicalTargetCode: canonicalTargetCode,
            CanonicalExistingXml: canonicalExistingXml,
            PromptPayload: payload.ToString(),
            SortedDependencyEntries: dependencyEntries,
            WasTruncatedForBudget: wasTruncated);
    }

    private static (string HeaderText, string HeaderDepEntry, List<(string Text, string DepEntry)> UsedFields)
        BuildContainingTypeSection(
            SyntaxNode memberNode,
            SemanticModel semanticModel,
            INamedTypeSymbol containingType,
            Compilation compilation,
            CompilationContextCache cache,
            CancellationToken cancellationToken)
    {
        var (typeHeader, headerDepEntry) = cache.ContainingTypeHeaders.GetOrAdd(
            containingType,
            static t =>
            {
                var hdr = FormatContainingTypeHeader(t);
                var docId = t.GetDocumentationCommentId() ?? t.ToDisplayString();
                return (hdr, $"TYPE_HEADER:{docId}:{hdr}");
            });

        // Find ONLY fields and properties of containingType referenced within memberNode.
        var usedMembers = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
        foreach (var node in memberNode.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node is not (IdentifierNameSyntax or MemberAccessExpressionSyntax))
            {
                continue;
            }

            var sym = semanticModel.GetSymbolInfo(node, cancellationToken).Symbol;
            if (sym is not (IFieldSymbol or IPropertySymbol))
            {
                continue;
            }

            if (!SymbolEqualityComparer.Default.Equals(sym.ContainingType, containingType))
            {
                continue;
            }

            // Do not list the target member itself if it's a field/property.
            if (memberNode.Span.Contains(sym.DeclaringSyntaxReferences.FirstOrDefault()?.Span ?? default) &&
                sym.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree == memberNode.SyntaxTree)
            {
                continue;
            }

            var key = GetStableSymbolKey(sym);
            usedMembers.TryAdd(key, sym);
        }

        var usedEntries = new List<(string Text, string DepEntry)>();
        var uninitializedFields = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var key in usedMembers.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var sym = usedMembers[key];
            var declText = FormatReferencedTypeMember(sym, compilation);
            var depHash = FormatReferencedTypeMemberCanonical(sym, compilation);
            usedEntries.Add(($"  {declText}", $"TYPE_MEMBER:{key}:{depHash}"));

            if (sym is IFieldSymbol { IsConst: false } fieldSym && !HasInlineInitializer(fieldSym, compilation))
            {
                uninitializedFields.Add(fieldSym);
            }
        }

        // If the target member references uninitialized fields (e.g. initialized with a comparer or invariant in a constructor),
        // include same-type constructors that assign those fields so the analyzer can see field initialization semantics.
        if (uninitializedFields.Count > 0 && memberNode is not ConstructorDeclarationSyntax)
        {
            foreach (var ctor in containingType.InstanceConstructors
                         .Concat(containingType.StaticConstructors)
                         .Where(c => !c.IsImplicitlyDeclared && c.Locations.Any(l => l.IsInSource))
                         .OrderBy(GetStableSymbolKey, StringComparer.Ordinal))
            {
                var ctorNode = ctor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken);
                if (ctorNode is not ConstructorDeclarationSyntax ctorDecl ||
                    !cache.SyntaxTrees.Contains(ctorDecl.SyntaxTree))
                {
                    continue;
                }

                var ctorModel = cache.SemanticModels.GetOrAdd(ctorDecl.SyntaxTree, t => compilation.GetSemanticModel(t));
                if (!ConstructorAssignsAnyField(ctorDecl, ctorModel, uninitializedFields, cancellationToken))
                {
                    continue;
                }

                var ctorKey = GetStableSymbolKey(ctor);
                var ctorText = NormalizeBlockText(FormatDeclarationWithoutLeadingDoc(ctorDecl));
                var ctorParseOpts = (CSharpParseOptions)ctorDecl.SyntaxTree.Options;
                var ctorHash = CodeCanonicalizer.ComputeHash(ctorDecl, ctorParseOpts, includeOrdinaryComments: false);
                usedEntries.Add(($"  [initializing constructor] {ctorText}", $"TYPE_CTOR:{ctorKey}:{ctorHash}"));
            }
        }

        return (typeHeader, headerDepEntry, usedEntries);
    }

    private static bool HasInheritDocDirective(SyntaxNode declarationNode)
    {
        var docTrivia = XmlDocSyntaxHelper.GetDocumentationCommentTrivia(declarationNode);
        if (docTrivia is null)
        {
            return false;
        }

        foreach (var node in docTrivia.Content)
        {
            if (node is XmlElementSyntax or XmlEmptyElementSyntax)
            {
                var tagName = XmlDocSyntaxHelper.GetTopLevelElementName(node);
                if (string.Equals(tagName, "inheritdoc", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasInlineInitializer(IFieldSymbol field, Compilation compilation)
    {
        var decl = PartialOwnerResolver.GetCanonicalDeclarationNode(field, compilation);
        return decl is VariableDeclaratorSyntax { Initializer: not null };
    }

    private static bool ConstructorAssignsAnyField(
        ConstructorDeclarationSyntax ctorDecl,
        SemanticModel semanticModel,
        HashSet<ISymbol> targetFields,
        CancellationToken cancellationToken)
    {
        foreach (var assign in ctorDecl.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            var lhsSym = semanticModel.GetSymbolInfo(assign.Left, cancellationToken).Symbol;
            if (lhsSym is not null && targetFields.Contains(lhsSym))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatContainingTypeHeader(INamedTypeSymbol type)
    {
        var sb = new StringBuilder();
        var decl = type.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() as TypeDeclarationSyntax;
        if (decl is not null)
        {
            foreach (var attrList in decl.AttributeLists)
            {
                sb.AppendLine(attrList.ToString());
            }
        }

        sb.Append(type.ToDisplayString(SignatureDisplayFormat));
        if (type.BaseType is { } bt &&
            bt.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum))
        {
            sb.Append(" : ").Append(bt.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            if (type.Interfaces.Length > 0)
            {
                sb.Append(", ").Append(string.Join(", ", type.Interfaces.Select(i => i.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))));
            }
        }
        else if (type.Interfaces.Length > 0)
        {
            sb.Append(" : ").Append(string.Join(", ", type.Interfaces.Select(i => i.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))));
        }

        return sb.ToString();
    }

    private static string FormatReferencedTypeMember(ISymbol sym, Compilation compilation)
    {
        var declNode = PartialOwnerResolver.GetCanonicalDeclarationNode(sym, compilation);
        if (declNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax fieldDecl } })
        {
            return NormalizeBlockText(FormatDeclarationWithoutLeadingDoc(fieldDecl));
        }

        if (declNode is PropertyDeclarationSyntax propDecl && IsAutoProperty(propDecl))
        {
            return NormalizeBlockText(FormatDeclarationWithoutLeadingDoc(propDecl));
        }

        return sym.ToDisplayString(SignatureDisplayFormat);
    }

    private static string FormatReferencedTypeMemberCanonical(ISymbol sym, Compilation compilation)
    {
        var declNode = PartialOwnerResolver.GetCanonicalDeclarationNode(sym, compilation);
        if (declNode is not null && declNode.SyntaxTree.Options is CSharpParseOptions parseOpts)
        {
            if (declNode is VariableDeclaratorSyntax or FieldDeclarationSyntax ||
                (declNode is PropertyDeclarationSyntax propDecl && IsAutoProperty(propDecl)))
            {
                return CodeCanonicalizer.ComputeHash(declNode, parseOpts, includeOrdinaryComments: false);
            }
        }

        return sym.ToDisplayString(SignatureDisplayFormat);
    }

    private static (string PromptText, string CanonicalDepEntry)? BuildInheritedContractSection(
        ISymbol memberSymbol,
        Compilation compilation,
        CompilationContextCache cache)
    {
        var (status, target, _, _) = InheritDocResolver.FindImplicitTargets(memberSymbol);
        if (status != InheritDocStatus.Resolved || target is null)
        {
            return null;
        }

        var targetDocId = GetStableSymbolKey(target);
        var (hasDoc, rawXml, canonicalXml) = GetSymbolDocumentationCached(target, compilation, cache);
        if (!hasDoc)
        {
            return null;
        }

        var prompt = $"Inherited from {target.ToDisplayString(SignatureDisplayFormat)}:\n{rawXml}";
        var depEntry = $"INHERITED:{targetDocId}:{canonicalXml}";
        return (prompt, depEntry);
    }

    private static IReadOnlyList<ISymbol> CollectDirectCallees(
        SyntaxNode bodyRoot,
        SemanticModel semanticModel,
        ISymbol currentOwner,
        CancellationToken cancellationToken)
    {
        // For type declarations, don't expand all member bodies inside the type.
        if (bodyRoot is BaseTypeDeclarationSyntax)
        {
            return [];
        }

        var found = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
        var ownerKey = GetStableSymbolKey(currentOwner);

        foreach (var node in bodyRoot.DescendantNodes())
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (node)
            {
                case InvocationExpressionSyntax invocation:
                {
                    // Check if invoking a delegate parameter / field / local / property / event.
                    var receiverSym = semanticModel.GetSymbolInfo(invocation.Expression, cancellationToken).Symbol;
                    if (IsOpaqueDelegateTarget(receiverSym))
                    {
                        AddCandidate(receiverSym!, found, ownerKey);
                        break;
                    }

                    var invSym = semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol;
                    if (invSym is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke })
                    {
                        // Delegate invocation via expression (e.g. _callback?.Invoke() or handler(x))
                        if (invocation.Expression is MemberAccessExpressionSyntax ma)
                        {
                            var exprSym = semanticModel.GetSymbolInfo(ma.Expression, cancellationToken).Symbol;
                            if (IsOpaqueDelegateTarget(exprSym))
                            {
                                AddCandidate(exprSym!, found, ownerKey);
                                break;
                            }
                        }

                        if (receiverSym is not null)
                        {
                            AddCandidate(receiverSym, found, ownerKey);
                        }
                    }
                    else if (invSym is not null)
                    {
                        AddCandidate(invSym, found, ownerKey);
                    }

                    break;
                }

                case ObjectCreationExpressionSyntax objCreate:
                {
                    var ctor = semanticModel.GetSymbolInfo(objCreate, cancellationToken).Symbol;
                    if (ctor is not null)
                    {
                        AddCandidate(ctor, found, ownerKey);
                    }
                    break;
                }

                case ImplicitObjectCreationExpressionSyntax implicitCreate:
                {
                    var ctor = semanticModel.GetSymbolInfo(implicitCreate, cancellationToken).Symbol;
                    if (ctor is not null)
                    {
                        AddCandidate(ctor, found, ownerKey);
                    }
                    break;
                }

                case ElementAccessExpressionSyntax elemAccess:
                {
                    var indexer = semanticModel.GetSymbolInfo(elemAccess, cancellationToken).Symbol;
                    if (indexer is IPropertySymbol { IsIndexer: true })
                    {
                        AddCandidate(indexer, found, ownerKey);
                    }
                    break;
                }

                case MemberAccessExpressionSyntax memberAccess:
                {
                    var sym = semanticModel.GetSymbolInfo(memberAccess, cancellationToken).Symbol;
                    if (sym is IPropertySymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ReducedExtension })
                    {
                        AddCandidate(sym, found, ownerKey);
                    }
                    break;
                }

                case IdentifierNameSyntax identifier:
                {
                    // Skip RHS identifier of MemberAccessExpression (a.B), already handled by MemberAccessExpressionSyntax.
                    if (identifier.Parent is MemberAccessExpressionSyntax ma && ReferenceEquals(ma.Name, identifier))
                    {
                        break;
                    }

                    // Captures method groups (e.g. Select(Normalize)), same-class property reads, and unqualified calls.
                    var sym = semanticModel.GetSymbolInfo(identifier, cancellationToken).Symbol;
                    if (sym is IPropertySymbol or IMethodSymbol { MethodKind: MethodKind.Ordinary })
                    {
                        AddCandidate(sym, found, ownerKey);
                    }
                    break;
                }
            }
        }

        return found
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Value)
            .ToList();
    }

    private static void AddCandidate(ISymbol symbol, Dictionary<string, ISymbol> found, string ownerKey)
    {
        if (symbol.IsImplicitlyDeclared && symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor })
        {
            return;
        }

        // Normalize reduced extension methods & constructed generic methods back to exact overload definition.
        var normalized = symbol is IMethodSymbol { ReducedFrom: { } reducedFrom }
            ? reducedFrom.OriginalDefinition
            : symbol.OriginalDefinition;

        // Skip local functions (already inside the target/caller body!) and local variables unless opaque delegate.
        if (normalized is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
        {
            return;
        }

        // Skip System.Object trivial members.
        if (normalized.ContainingType?.SpecialType == SpecialType.System_Object)
        {
            return;
        }

        var key = GetStableSymbolKey(normalized);
        if (string.Equals(key, ownerKey, StringComparison.Ordinal))
        {
            return;
        }

        found.TryAdd(key, normalized);
    }

    private static bool IsOpaqueDelegateTarget(ISymbol? symbol)
    {
        if (symbol is null)
        {
            return false;
        }

        return symbol switch
        {
            IEventSymbol => true,
            IParameterSymbol p => p.Type.TypeKind == TypeKind.Delegate,
            IFieldSymbol f => f.Type.TypeKind == TypeKind.Delegate,
            ILocalSymbol l => l.Type.TypeKind == TypeKind.Delegate,
            IPropertySymbol prop => prop.Type.TypeKind == TypeKind.Delegate,
            _ => false
        };
    }

    private static ExpandedCallee? ClassifyAndFormatCalleeCached(
        ISymbol callee,
        Compilation compilation,
        CompilationContextCache cache) =>
        cache.CalleeExpansions.GetOrAdd(
            callee,
            s => new Lazy<ExpandedCallee?>(() => ClassifyAndFormatCallee(s, compilation, cache), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static ExpandedCallee? ClassifyAndFormatCallee(
        ISymbol callee,
        Compilation compilation,
        CompilationContextCache cache)
    {
        var docId = GetStableSymbolKey(callee);
        var signature = callee.ToDisplayString(SignatureDisplayFormat);

        // 1. Opaque delegate parameter / field / event / property.
        if (IsOpaqueDelegateTarget(callee))
        {
            var prompt = $"[opaque delegate] {signature}";
            return new ExpandedCallee(prompt, $"OPAQUE_DELEGATE:{docId}:{signature}", ShouldRecurse: false, SourceNode: null);
        }

        // 2. External metadata (not in source) -> declaration + available XML doc only.
        // Skip noisy undocumented core BCL signatures (System.* / Microsoft.*) so attention stays on
        // same-repo helpers, documented contracts, and opaque third-party dependencies.
        if (!callee.Locations.Any(l => l.IsInSource))
        {
            var (hasExtDoc, extRawXml, extCanonXml) = GetSymbolDocumentationCached(callee, compilation, cache);
            if (!hasExtDoc && IsCoreBclNamespace(callee.ContainingNamespace))
            {
                return null;
            }

            var prompt = hasExtDoc
                ? $"[external documented] {signature}\n{extRawXml}"
                : $"[external] {signature}";
            var depEntry = hasExtDoc
                ? $"EXT_DOC:{docId}:{signature}:{extCanonXml}"
                : $"EXT:{docId}:{signature}";
            return new ExpandedCallee(prompt, depEntry, ShouldRecurse: false, SourceNode: null);
        }

        // 3. In-solution interface or abstract declaration -> declaration + doc only (opaque dispatch).
        if (callee.IsAbstract || callee.ContainingType?.TypeKind == TypeKind.Interface)
        {
            var (hasDoc, rawXml, canonXml) = GetSymbolDocumentationCached(callee, compilation, cache);
            var prompt = hasDoc
                ? $"[interface/abstract documented] {signature}\n{rawXml}"
                : $"[interface/abstract] {signature}";
            var depEntry = $"ABSTRACT:{docId}:{signature}:{canonXml}";
            return new ExpandedCallee(prompt, depEntry, ShouldRecurse: false, SourceNode: null);
        }

        // 4. Source-generated callee (*.g.cs / [GeneratedCode]) -> declaration + attributes + doc ONLY (never generated body!).
        if (IsSourceGeneratedCallee(callee, compilation, cache, out var readableDeclForGen))
        {
            var (hasGenDoc, genRawXml, genCanonXml) = GetSymbolDocumentationCached(callee, compilation, cache);
            var header = readableDeclForGen is not null
                ? FormatSignatureAndAttributesOnly(readableDeclForGen, signature)
                : signature;
            var prompt = hasGenDoc
                ? $"[source-generated] {header}\n{genRawXml}"
                : $"[source-generated] {header}";
            var depEntry = $"GENERATED:{docId}:{header}:{genCanonXml}";
            return new ExpandedCallee(prompt, depEntry, ShouldRecurse: false, SourceNode: null);
        }

        // 5. Property rules: auto-property -> declaration + initializer only; computed property -> documented or expanded body.
        var canonicalDecl = PartialOwnerResolver.GetCanonicalDeclarationNode(callee, compilation);
        var implDecl = GetImplementationDeclarationNode(callee, compilation) ?? canonicalDecl;

        if (callee is IPropertySymbol && implDecl is PropertyDeclarationSyntax propSyntax && IsAutoProperty(propSyntax))
        {
            var (hasPropDoc, propRawXml, propCanonXml) = GetSymbolDocumentationCached(callee, compilation, cache);
            var declText = NormalizeBlockText(FormatDeclarationWithoutLeadingDoc(propSyntax));
            var parseOpts = (CSharpParseOptions)propSyntax.SyntaxTree.Options;
            var codeHash = CodeCanonicalizer.ComputeHash(propSyntax, parseOpts, includeOrdinaryComments: false);
            var prompt = hasPropDoc
                ? $"[auto-property] {declText}\n{propRawXml}"
                : $"[auto-property] {declText}";
            var depEntry = $"AUTO_PROP:{docId}:{codeHash}:{propCanonXml}";
            return new ExpandedCallee(prompt, depEntry, ShouldRecurse: false, SourceNode: null);
        }

        // 6. Documented in-solution member -> signature + XML doc ONLY (NEVER body, NEVER recurse -> early cutoff!).
        var (isDocumented, docRawXml, docCanonicalXml) = GetSymbolDocumentationCached(callee, compilation, cache);
        if (isDocumented)
        {
            var prompt = $"[documented callee] {signature}\n{docRawXml}";
            // Early-cutoff key: depends ONLY on signature + canonical XML doc, NOT internal body!
            var depEntry = $"DOC_CALLEE:{docId}:{signature}:{docCanonicalXml}";
            return new ExpandedCallee(prompt, depEntry, ShouldRecurse: false, SourceNode: null);
        }

        // 7. Undocumented in-solution member (method, constructor, computed property, etc.) -> full body + recurse!
        if (implDecl is not null)
        {
            var parseOpts = (CSharpParseOptions)implDecl.SyntaxTree.Options;
            var bodyHash = CodeCanonicalizer.ComputeHash(implDecl, parseOpts, includeOrdinaryComments: false);
            var bodyText = FormatDeclarationWithoutLeadingDoc(implDecl);
            var prompt = $"[undocumented callee] {signature}\n{bodyText}";
            var depEntry = $"BODY_CALLEE:{docId}:{bodyHash}";
            return new ExpandedCallee(prompt, depEntry, ShouldRecurse: true, SourceNode: implDecl);
        }

        return new ExpandedCallee($"[callee] {signature}", $"CALLEE:{docId}:{signature}", ShouldRecurse: false, SourceNode: null);
    }

    private static bool IsCoreBclNamespace(INamespaceSymbol? ns)
    {
        if (ns is null || ns.IsGlobalNamespace)
        {
            return false;
        }

        var full = ns.ToDisplayString();
        return full == "System" ||
               full.StartsWith("System.", StringComparison.Ordinal) ||
               full == "Microsoft" ||
               full.StartsWith("Microsoft.", StringComparison.Ordinal);
    }

    private static bool IsSourceGeneratedCallee(
        ISymbol callee,
        Compilation compilation,
        CompilationContextCache cache,
        out SyntaxNode? nonGeneratedDefiningDecl)
    {
        nonGeneratedDefiningDecl = null;

        // Check partial members where defining half is hand-written (e.g. [GeneratedRegex])
        // and implementing half is in a source-generated .g.cs tree!
        if (callee is IMethodSymbol { PartialImplementationPart: { } implPart } method)
        {
            var implSyntax = implPart.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (implSyntax is not null && IsTreeGenerated(implSyntax.SyntaxTree, compilation, cache))
            {
                nonGeneratedDefiningDecl = (method.PartialDefinitionPart ?? method)
                    .DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
                return true;
            }
        }

        if (callee is IPropertySymbol { PartialImplementationPart: { } propImpl } prop)
        {
            var implSyntax = propImpl.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (implSyntax is not null && IsTreeGenerated(implSyntax.SyntaxTree, compilation, cache))
            {
                nonGeneratedDefiningDecl = (prop.PartialDefinitionPart ?? prop)
                    .DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
                return true;
            }
        }

        // Check if every declaring syntax reference is in an auto-generated tree or marked [GeneratedCode] in its tree.
        var refs = callee.DeclaringSyntaxReferences;
        if (refs.Length == 0)
        {
            return false;
        }

        var allGenerated = true;
        foreach (var sr in refs)
        {
            var node = sr.GetSyntax();
            var isGen = IsTreeGenerated(node.SyntaxTree, compilation, cache) ||
                        GeneratedCodeDetector.IsGeneratedMemberInTree(callee, node.SyntaxTree);
            if (!isGen)
            {
                allGenerated = false;
                nonGeneratedDefiningDecl ??= node;
            }
        }

        return allGenerated;
    }

    private static bool IsTreeGenerated(SyntaxTree tree, Compilation compilation, CompilationContextCache cache) =>
        cache.IsTreeGenerated.GetOrAdd(tree, t =>
        {
            if (!cache.SyntaxTrees.Contains(t))
            {
                return GeneratedCodeDetector.IsAutoGeneratedTree(t, semanticModel: null);
            }

            var model = cache.SemanticModels.GetOrAdd(t, st => compilation.GetSemanticModel(st));
            return GeneratedCodeDetector.IsAutoGeneratedTree(t, model);
        });

    private static SyntaxNode? GetImplementationDeclarationNode(ISymbol symbol, Compilation compilation)
    {
        if (symbol is IMethodSymbol { PartialImplementationPart: { } mImpl })
        {
            return mImpl.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        }

        if (symbol is IPropertySymbol { PartialImplementationPart: { } pImpl })
        {
            return pImpl.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        }

        if (symbol is IEventSymbol { PartialImplementationPart: { } eImpl })
        {
            return eImpl.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        }

        return PartialOwnerResolver.GetCanonicalDeclarationNode(symbol, compilation);
    }

    private static bool IsAutoProperty(PropertyDeclarationSyntax prop)
    {
        if (prop.ExpressionBody is not null)
        {
            return false;
        }

        if (prop.AccessorList is null)
        {
            return true;
        }

        return prop.AccessorList.Accessors.All(a => a.Body is null && a.ExpressionBody is null);
    }

    private static (bool HasDoc, string RawXml, string CanonicalXml) GetSymbolDocumentationCached(
        ISymbol symbol,
        Compilation compilation,
        CompilationContextCache cache) =>
        cache.SymbolDocs.GetOrAdd(
            symbol,
            s => new Lazy<(bool, string, string)>(
                () => GetSymbolDocumentation(s, compilation, cache),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static (bool HasDoc, string RawXml, string CanonicalXml) GetSymbolDocumentation(
        ISymbol symbol,
        Compilation compilation,
        CompilationContextCache cache)
    {
        if (symbol.Locations.Any(l => l.IsInSource))
        {
            var decl = PartialOwnerResolver.GetCanonicalDeclarationNode(symbol, compilation);
            if (decl is not null)
            {
                var (hasDoc, rawXml) = XmlDocCanonicalizer.ExtractLeadingDocXml(decl);
                if (hasDoc && !string.IsNullOrWhiteSpace(rawXml))
                {
                    var canon = XmlDocCanonicalizer.CanonicalizeRawXml(rawXml);
                    return (true, rawXml.Trim(), canon);
                }
            }
        }

        // Serialize initial external XML doc loading per metadata assembly so parallel workers
        // never thundering-herd Roslyn's XmlDocumentationProvider on multi-megabyte BCL .xml files.
        string? xml;
        if (!symbol.Locations.Any(l => l.IsInSource) && symbol.ContainingAssembly is { } asm)
        {
            var asmLock = cache.ExternalDocLocks.GetOrAdd(asm, static _ => new object());
            lock (asmLock)
            {
                xml = symbol.GetDocumentationCommentXml(expandIncludes: true);
            }
        }
        else
        {
            xml = symbol.GetDocumentationCommentXml(expandIncludes: true);
        }

        if (!string.IsNullOrWhiteSpace(xml))
        {
            var canon = XmlDocCanonicalizer.CanonicalizeRawXml(xml);
            return (true, xml.Trim(), canon);
        }

        return (false, string.Empty, "NONE");
    }

    private static string FormatSignatureAndAttributesOnly(SyntaxNode node, string fallbackSignature)
    {
        if (node is MemberDeclarationSyntax member)
        {
            var sb = new StringBuilder();
            foreach (var attrList in member.AttributeLists)
            {
                sb.AppendLine(attrList.ToString());
            }

            sb.Append(fallbackSignature);
            return sb.ToString();
        }

        return fallbackSignature;
    }

    private static string FormatDeclarationWithoutLeadingDoc(SyntaxNode declarationNode)
    {
        var host = declarationNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax fieldDecl } }
            ? fieldDecl
            : declarationNode;

        var stripped = DocCommentTriviaStripper.Instance.Visit(host);
        return stripped.ToFullString().Replace("\r\n", "\n").Trim();
    }

    private sealed class DocCommentTriviaStripper : CSharpSyntaxRewriter
    {
        public static DocCommentTriviaStripper Instance { get; } = new();

        private DocCommentTriviaStripper() : base(visitIntoStructuredTrivia: false) { }

        public override SyntaxToken VisitToken(SyntaxToken token)
        {
            var leading = token.LeadingTrivia;
            if (!leading.Any(CodeCanonicalizer.IsDocCommentTrivia))
            {
                return token;
            }

            var filtered = new List<SyntaxTrivia>(leading.Count);
            for (var i = 0; i < leading.Count; i++)
            {
                var t = leading[i];
                if (CodeCanonicalizer.IsDocCommentTrivia(t))
                {
                    if (filtered.Count > 0 && filtered[^1].IsKind(SyntaxKind.WhitespaceTrivia))
                    {
                        filtered.RemoveAt(filtered.Count - 1);
                    }

                    continue;
                }

                filtered.Add(t);
            }

            return token.WithLeadingTrivia(SyntaxFactory.TriviaList(filtered));
        }
    }

    private static string NormalizeBlockText(string text) =>
        text.Replace("\r\n", "\n").Trim();

    private static string GetStableSymbolKey(ISymbol symbol) =>
        symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString(SignatureDisplayFormat);

    private sealed record ExpandedCallee(
        string PromptBlock,
        string CanonicalDepEntry,
        bool ShouldRecurse,
        SyntaxNode? SourceNode);
}
