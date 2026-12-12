using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Models;

namespace ReScribe.Core.Roslyn;

/// <summary>
/// Identifies the outcome of resolving an inherited XML documentation reference for a member: <see cref="None"/> when no inheritance was requested, <see cref="Resolved"/> when a single base contract was found, <see cref="Ambiguous"/> when multiple candidates matched, and <see cref="Unresolved"/> when no usable base contract was found.
/// </summary>
public enum InheritDocStatus
{
    /// <summary>Indicates that no inherited documentation status applies to the member.</summary>
    None,
    /// <summary>
    /// Indicates that an <c>inheritdoc</c> reference was found and successfully resolved to an inherited base member's documentation.
    /// </summary>
    Resolved,
    /// <summary>
    /// Indicates that multiple inherited documentation sources matched the member, so no single inherited contract could be unambiguously selected.
    /// </summary>
    Ambiguous,
    /// <summary>
    /// Indicates that an <c>inheritdoc</c> reference could not be resolved to a base member's documentation.
    /// </summary>
    Unresolved
}

/// <summary>
/// Represents the outcome of resolving an <c>inheritdoc</c> reference, including the resolved target symbol, inherited documentation content, and any parameter name remappings. <see cref='None'/> provides a resolution with status <see cref='InheritDocStatus.None'/>.
/// </summary>
/// <param name="Status">The outcome of the <c>inheritdoc</c> resolution attempt.</param>
/// <param name="TargetSymbol">
/// The symbol whose documentation was inherited, or <see langword='null'/> if no target was resolved.
/// </param>
/// <param name="CandidateTargets">The symbols considered as inheritance sources during resolution.</param>
/// <param name="FailureReason">
/// The reason resolution failed, or <see langword='null'/> if no failure occurred.
/// </param>
/// <param name="TargetIsExternalWithoutXml">
/// <see langword='true'/> if the target is defined outside the compilation and has no XML documentation available; otherwise, <see langword='false'/>.
/// </param>
/// <param name="TargetHasInclude">
/// <see langword='true'/> if the target's documentation uses an include reference; otherwise, <see langword='false'/>.
/// </param>
/// <param name="InheritedRawXml">
/// The raw XML documentation inherited from the target, or <see langword='null'/> if none was inherited.
/// </param>
/// <param name="InheritedSections">The documentation section kinds inherited from the target.</param>
/// <param name="RemappedParams">
/// Maps parameter names in the inherited documentation to the replacement names used for the inheriting member.
/// </param>
/// <param name="RemappedTypeParams">
/// Maps type parameter names in the inherited documentation to the replacement names used for the inheriting member.
/// </param>
public sealed record InheritDocResolution(
    InheritDocStatus Status,
    ISymbol? TargetSymbol,
    IReadOnlyList<ISymbol> CandidateTargets,
    string? FailureReason,
    bool TargetIsExternalWithoutXml,
    bool TargetHasInclude,
    string? InheritedRawXml,
    IReadOnlySet<DocSection> InheritedSections,
    IReadOnlyDictionary<string, string> RemappedParams,
    IReadOnlyDictionary<string, string> RemappedTypeParams)
{
    /// <summary>
    /// Gets a resolution with status <see cref="InheritDocStatus.None"/>, no target symbol, no candidate targets, no failure reason, no inherited XML or sections, and no parameter or type parameter remappings.
    /// </summary>
    public static InheritDocResolution None { get; } = new(
        InheritDocStatus.None,
        TargetSymbol: null,
        CandidateTargets: [],
        FailureReason: null,
        TargetIsExternalWithoutXml: false,
        TargetHasInclude: false,
        InheritedRawXml: null,
        InheritedSections: new HashSet<DocSection>(),
        RemappedParams: new Dictionary<string, string>(StringComparer.Ordinal),
        RemappedTypeParams: new Dictionary<string, string>(StringComparer.Ordinal));
}

/// <summary>
/// Resolves the documentation source for <c>&lt;inheritdoc/&gt;</c> elements by locating the target symbol via an explicit <c>cref</c>, a same-named base or interface member, or the implicit targets of the member, and building the inherited XML sections. Resolution follows transitive <c>&lt;inheritdoc/&gt;</c> chains and reports ambiguous or unresolved targets as status values rather than throwing, except that <see cref="Resolve"/> throws <see cref="ArgumentNullException"/> if any of its arguments is <see langword="null"/>.
/// </summary>
public sealed class InheritDocResolver
{
    /// <summary>
    /// Resolves the <c>&lt;inheritdoc/&gt;</c> element for <paramref name="memberSymbol"/> by determining its target from an explicit cref, a cref-less implicit target, or the transitive inheritance chain. Returns an unresolved result rather than throwing when the target cannot be determined or a circular chain is detected. Throws <see cref="ArgumentNullException"/> if any argument is <see langword="null"/>.
    /// </summary>
    /// <param name="memberSymbol">
    /// The member whose documentation is inheriting content; used as the basis for implicit target lookup.
    /// </param>
    /// <param name="inheritDocElement">
    /// The <c>&lt;inheritdoc/&gt;</c> syntax node to interpret, including any <c>cref</c> attribute.
    /// </param>
    /// <param name="semanticModel">
    /// The semantic model used to bind explicit <c>cref</c> references in <paramref name="inheritDocElement"/>.
    /// </param>
    /// <param name="compilation">
    /// The compilation used to resolve symbols and source declarations for the inherited target.
    /// </param>
    /// <returns>
    /// An <see cref="InheritDocResolution"/> whose status indicates whether the target was resolved, ambiguous, or unresolved, along with the target symbol and inherited content when resolved.
    /// </returns>
    public InheritDocResolution Resolve(
        ISymbol memberSymbol,
        XmlNodeSyntax inheritDocElement,
        SemanticModel semanticModel,
        Compilation compilation)
    {
        ArgumentNullException.ThrowIfNull(memberSymbol);
        ArgumentNullException.ThrowIfNull(inheritDocElement);
        ArgumentNullException.ThrowIfNull(semanticModel);
        ArgumentNullException.ThrowIfNull(compilation);

        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { memberSymbol };
        return ResolveInternal(memberSymbol, inheritDocElement, semanticModel, compilation, visited);
    }

    /// <summary>
    /// Resolves the member that an implicit inheritdoc on <paramref name="symbol"/> inherits documentation from, based on its kind. Constructors match a base constructor by parameter types. Methods, properties, and events use the overridden member, then their explicit interface implementations. Named types use their base type, then their direct interfaces. Other symbol kinds, and symbols with no match, are unresolved. Multiple matches yield an ambiguous result.
    /// </summary>
    /// <param name="symbol">The member symbol to resolve an implicit documentation source for.</param>
    /// <returns>
    /// A tuple whose <c>Status</c> is <c>Resolved</c> with a single <c>Target</c>, <c>Ambiguous</c> with all matching <c>Candidates</c> and a formatted <c>Reason</c>, or <c>Unresolved</c> with a <see langword="null"/> <c>Target</c>, an empty <c>Candidates</c> list, and a <c>Reason</c> describing the failure.
    /// </returns>
    public static (InheritDocStatus Status, ISymbol? Target, IReadOnlyList<ISymbol> Candidates, string? Reason)
        FindImplicitTargets(ISymbol symbol)
    {
        switch (symbol)
        {
            case IMethodSymbol method:
            {
                if (method.MethodKind is MethodKind.Constructor)
                {
                    var baseCtor = FindMatchingBaseConstructor(method);
                    return baseCtor is not null
                        ? (InheritDocStatus.Resolved, baseCtor, [baseCtor], null)
                        : (InheritDocStatus.Unresolved, null, [], $"No matching base constructor found for '{method.ContainingType.Name}'.");
                }

                if (method.OverriddenMethod is not null)
                {
                    return (InheritDocStatus.Resolved, method.OverriddenMethod, [method.OverriddenMethod], null);
                }

                if (method.ExplicitInterfaceImplementations.Length == 1)
                {
                    var impl = method.ExplicitInterfaceImplementations[0];
                    return (InheritDocStatus.Resolved, impl, [impl], null);
                }

                if (method.ExplicitInterfaceImplementations.Length > 1)
                {
                    var cands = method.ExplicitInterfaceImplementations.Cast<ISymbol>().ToList();
                    return (InheritDocStatus.Ambiguous, null, cands, FormatAmbiguityMessage(symbol, cands));
                }

                return ResolveInterfaceImplementations(symbol);
            }

            case IPropertySymbol prop:
            {
                if (prop.OverriddenProperty is not null)
                {
                    return (InheritDocStatus.Resolved, prop.OverriddenProperty, [prop.OverriddenProperty], null);
                }

                if (prop.ExplicitInterfaceImplementations.Length == 1)
                {
                    var impl = prop.ExplicitInterfaceImplementations[0];
                    return (InheritDocStatus.Resolved, impl, [impl], null);
                }

                if (prop.ExplicitInterfaceImplementations.Length > 1)
                {
                    var cands = prop.ExplicitInterfaceImplementations.Cast<ISymbol>().ToList();
                    return (InheritDocStatus.Ambiguous, null, cands, FormatAmbiguityMessage(symbol, cands));
                }

                return ResolveInterfaceImplementations(symbol);
            }

            case IEventSymbol ev:
            {
                if (ev.OverriddenEvent is not null)
                {
                    return (InheritDocStatus.Resolved, ev.OverriddenEvent, [ev.OverriddenEvent], null);
                }

                if (ev.ExplicitInterfaceImplementations.Length == 1)
                {
                    var impl = ev.ExplicitInterfaceImplementations[0];
                    return (InheritDocStatus.Resolved, impl, [impl], null);
                }

                if (ev.ExplicitInterfaceImplementations.Length > 1)
                {
                    var cands = ev.ExplicitInterfaceImplementations.Cast<ISymbol>().ToList();
                    return (InheritDocStatus.Ambiguous, null, cands, FormatAmbiguityMessage(symbol, cands));
                }

                return ResolveInterfaceImplementations(symbol);
            }

            case INamedTypeSymbol namedType:
            {
                if (namedType.BaseType is { } baseType &&
                    baseType.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType or SpecialType.System_Enum))
                {
                    return (InheritDocStatus.Resolved, baseType, [baseType], null);
                }

                var directInterfaces = namedType.Interfaces;
                if (directInterfaces.Length == 1)
                {
                    return (InheritDocStatus.Resolved, directInterfaces[0], [directInterfaces[0]], null);
                }

                if (directInterfaces.Length > 1)
                {
                    var cands = directInterfaces.Cast<ISymbol>().ToList();
                    return (InheritDocStatus.Ambiguous, null, cands, FormatAmbiguityMessage(symbol, cands));
                }

                return (InheritDocStatus.Unresolved, null, [], $"Type '{namedType.Name}' has no base type or interface to inherit documentation from.");
            }

            default:
                return (InheritDocStatus.Unresolved, null, [], $"Member '{symbol.Name}' cannot implicitly inherit documentation without an explicit 'cref'.");
        }
    }

    private InheritDocResolution ResolveInternal(
        ISymbol memberSymbol,
        XmlNodeSyntax inheritDocElement,
        SemanticModel semanticModel,
        Compilation compilation,
        HashSet<ISymbol> visited)
    {
        ISymbol target;
        var crefAttr = XmlDocSyntaxHelper.GetCrefAttribute(inheritDocElement);

        if (crefAttr is not null)
        {
            var resolved = ResolveExplicitCref(crefAttr, semanticModel, compilation);
            if (resolved is null)
            {
                return Unresolved($"Unresolved <inheritdoc cref=\"{crefAttr.Cref}\"/> on '{memberSymbol.Name}'.");
            }

            target = resolved;
        }
        else
        {
            var rawCrefText = XmlDocSyntaxHelper.GetAttributeValue(inheritDocElement, "cref");
            if (rawCrefText is not null)
            {
                var docIdSym = DocumentationCommentId.GetFirstSymbolForDeclarationId(rawCrefText, compilation);
                if (docIdSym is null)
                {
                    return Unresolved($"Unresolved <inheritdoc cref=\"{rawCrefText}\"/> on '{memberSymbol.Name}'.");
                }

                target = docIdSym;
            }
            else
            {
                var (status, implicitTarget, candidates, reason) = FindImplicitTargets(memberSymbol);
                if (status == InheritDocStatus.Ambiguous)
                {
                    return new InheritDocResolution(
                        InheritDocStatus.Ambiguous,
                        TargetSymbol: null,
                        CandidateTargets: candidates,
                        FailureReason: reason,
                        TargetIsExternalWithoutXml: false,
                        TargetHasInclude: false,
                        InheritedRawXml: null,
                        InheritedSections: new HashSet<DocSection>(),
                        RemappedParams: new Dictionary<string, string>(StringComparer.Ordinal),
                        RemappedTypeParams: new Dictionary<string, string>(StringComparer.Ordinal));
                }

                if (status != InheritDocStatus.Resolved || implicitTarget is null)
                {
                    return Unresolved(reason ?? $"Unresolved <inheritdoc/> on '{memberSymbol.Name}'.");
                }

                target = implicitTarget;
            }
        }

        // Normalize constructed generic target members to original definition when needed for source lookup.
        var lookupTarget = target.OriginalDefinition;
        if (!visited.Add(lookupTarget))
        {
            return Unresolved($"Circular <inheritdoc/> chain detected involving '{target.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'.");
        }

        // In-source target: inspect its canonical declaration and follow transitive <inheritdoc/>.
        if (lookupTarget.Locations.Any(l => l.IsInSource))
        {
            var targetDecl = PartialOwnerResolver.GetCanonicalDeclarationNode(lookupTarget, compilation);
            if (targetDecl is null)
            {
                return Unresolved($"Inherited documentation target '{lookupTarget.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' has no documentation.");
            }

            var targetDocTrivia = XmlDocSyntaxHelper.GetDocumentationCommentTrivia(targetDecl);
            if (targetDocTrivia is null)
            {
                return Unresolved($"Inherited documentation target '{lookupTarget.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' has no documentation.");
            }

            if (XmlDocSyntaxHelper.HasTopLevelTag(targetDocTrivia, "include"))
            {
                return new InheritDocResolution(
                    InheritDocStatus.Resolved,
                    TargetSymbol: target,
                    CandidateTargets: [target],
                    FailureReason: null,
                    TargetIsExternalWithoutXml: false,
                    TargetHasInclude: true,
                    InheritedRawXml: XmlDocSyntaxHelper.ExtractRawInnerXml(targetDocTrivia),
                    InheritedSections: new HashSet<DocSection>(),
                    RemappedParams: new Dictionary<string, string>(StringComparer.Ordinal),
                    RemappedTypeParams: new Dictionary<string, string>(StringComparer.Ordinal));
            }

            var targetInheritNode = targetDocTrivia.Content
                .FirstOrDefault(n => string.Equals(XmlDocSyntaxHelper.GetTopLevelElementName(n), "inheritdoc", StringComparison.OrdinalIgnoreCase));

            var targetRawXml = XmlDocSyntaxHelper.ExtractRawInnerXml(targetDocTrivia);
            if (!XmlDocSyntaxHelper.TryParseXmlFragment(targetRawXml, out var targetXmlRoot, out _))
            {
                return Unresolved($"Inherited documentation target '{lookupTarget.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' has malformed XML documentation.");
            }

            InheritDocResolution? transitive = null;
            if (targetInheritNode is not null && compilation.SyntaxTrees.Contains(targetDecl.SyntaxTree))
            {
                var targetModel = compilation.GetSemanticModel(targetDecl.SyntaxTree);
                transitive = ResolveInternal(lookupTarget, targetInheritNode, targetModel, compilation, visited);
                if (transitive.Status != InheritDocStatus.Resolved)
                {
                    return transitive;
                }
            }

            return BuildResolvedFromXml(memberSymbol, target, targetXmlRoot!, targetRawXml, transitive);
        }

        // External metadata target (BCL / NuGet): side-by-side XML may or may not exist locally.
        var externalXml = target.GetDocumentationCommentXml(expandIncludes: true);
        if (string.IsNullOrWhiteSpace(externalXml))
        {
            // Valid per §5.4: external metadata target without locally installed XML doc does not fail CI.
            return new InheritDocResolution(
                InheritDocStatus.Resolved,
                TargetSymbol: target,
                CandidateTargets: [target],
                FailureReason: null,
                TargetIsExternalWithoutXml: true,
                TargetHasInclude: false,
                InheritedRawXml: null,
                InheritedSections: new HashSet<DocSection>(),
                RemappedParams: new Dictionary<string, string>(StringComparer.Ordinal),
                RemappedTypeParams: new Dictionary<string, string>(StringComparer.Ordinal));
        }

        if (!XmlDocSyntaxHelper.TryParseMemberXml(externalXml, out var externalRoot) || externalRoot is null)
        {
            return new InheritDocResolution(
                InheritDocStatus.Resolved,
                TargetSymbol: target,
                CandidateTargets: [target],
                FailureReason: null,
                TargetIsExternalWithoutXml: true,
                TargetHasInclude: false,
                InheritedRawXml: null,
                InheritedSections: new HashSet<DocSection>(),
                RemappedParams: new Dictionary<string, string>(StringComparer.Ordinal),
                RemappedTypeParams: new Dictionary<string, string>(StringComparer.Ordinal));
        }

        return BuildResolvedFromXml(memberSymbol, target, externalRoot, externalXml, transitive: null);
    }

    private static InheritDocResolution BuildResolvedFromXml(
        ISymbol currentSymbol,
        ISymbol targetSymbol,
        XElement targetXmlRoot,
        string rawXml,
        InheritDocResolution? transitive)
    {
        var inheritedSections = transitive is not null
            ? new HashSet<DocSection>(transitive.InheritedSections)
            : new HashSet<DocSection>();

        var rawParams = new Dictionary<string, string>(StringComparer.Ordinal);
        var rawTypeParams = new Dictionary<string, string>(StringComparer.Ordinal);

        if (transitive is not null)
        {
            foreach (var kv in transitive.RemappedParams)
            {
                rawParams[kv.Key] = kv.Value;
            }

            foreach (var kv in transitive.RemappedTypeParams)
            {
                rawTypeParams[kv.Key] = kv.Value;
            }
        }

        foreach (var elem in targetXmlRoot.Elements())
        {
            var localName = elem.Name.LocalName;
            if (!DocSectionMatrix.TryParseSelector(localName, out var section))
            {
                continue;
            }

            inheritedSections.Add(section);
            if (section == DocSection.Param)
            {
                var pName = elem.Attribute("name")?.Value;
                if (!string.IsNullOrWhiteSpace(pName))
                {
                    rawParams[pName] = elem.ToString(SaveOptions.DisableFormatting);
                }
            }
            else if (section == DocSection.TypeParam)
            {
                var tpName = elem.Attribute("name")?.Value;
                if (!string.IsNullOrWhiteSpace(tpName))
                {
                    rawTypeParams[tpName] = elem.ToString(SaveOptions.DisableFormatting);
                }
            }
        }

        // Remap <param> and <typeparam> by 0-based ordinal from targetSymbol -> currentSymbol.
        var remappedParams = RemapByOrdinal(
            GetParameterNames(targetSymbol),
            GetParameterNames(currentSymbol),
            rawParams);

        var remappedTypeParams = RemapByOrdinal(
            GetTypeParameterNames(targetSymbol),
            GetTypeParameterNames(currentSymbol),
            rawTypeParams);

        return new InheritDocResolution(
            InheritDocStatus.Resolved,
            TargetSymbol: targetSymbol,
            CandidateTargets: [targetSymbol],
            FailureReason: null,
            TargetIsExternalWithoutXml: transitive?.TargetIsExternalWithoutXml ?? false,
            TargetHasInclude: transitive?.TargetHasInclude ?? false,
            InheritedRawXml: rawXml,
            InheritedSections: inheritedSections,
            RemappedParams: remappedParams,
            RemappedTypeParams: remappedTypeParams);
    }

    private static Dictionary<string, string> RemapByOrdinal(
        IReadOnlyList<string> targetNames,
        IReadOnlyList<string> currentNames,
        IReadOnlyDictionary<string, string> sourceMap)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var count = Math.Min(targetNames.Count, currentNames.Count);

        for (var i = 0; i < count; i++)
        {
            if (sourceMap.TryGetValue(targetNames[i], out var xml))
            {
                result[currentNames[i]] = xml;
            }
        }

        // Also preserve direct name matches if target/current parameter lists differ in length (e.g., explicit cref).
        foreach (var name in currentNames)
        {
            if (!result.ContainsKey(name) && sourceMap.TryGetValue(name, out var xml))
            {
                result[name] = xml;
            }
        }

        return result;
    }

    private static IReadOnlyList<string> GetParameterNames(ISymbol symbol) => symbol switch
    {
        IMethodSymbol m => m.Parameters.Select(p => p.Name).ToList(),
        IPropertySymbol p => p.Parameters.Select(x => x.Name).ToList(),
        INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } inv } => inv.Parameters.Select(p => p.Name).ToList(),
        INamedTypeSymbol t => ApplicabilityAnalyzer.Analyze(t).ExpectedParams,
        _ => []
    };

    private static IReadOnlyList<string> GetTypeParameterNames(ISymbol symbol) => symbol switch
    {
        IMethodSymbol m => m.TypeParameters.Select(tp => tp.Name).ToList(),
        INamedTypeSymbol t => t.TypeParameters.Select(tp => tp.Name).ToList(),
        _ => []
    };

    private static ISymbol? ResolveExplicitCref(
        XmlCrefAttributeSyntax crefAttr,
        SemanticModel semanticModel,
        Compilation compilation)
    {
        var info = semanticModel.GetSymbolInfo(crefAttr.Cref);
        if (info.Symbol is not null)
        {
            return info.Symbol;
        }

        if (info.CandidateSymbols.Length == 1)
        {
            return info.CandidateSymbols[0];
        }

        var raw = crefAttr.Cref.ToString().Trim();
        return DocumentationCommentId.GetFirstSymbolForDeclarationId(raw, compilation);
    }

    private static (InheritDocStatus Status, ISymbol? Target, IReadOnlyList<ISymbol> Candidates, string? Reason)
        ResolveInterfaceImplementations(ISymbol symbol)
    {
        var containingType = symbol.ContainingType;
        if (containingType is null)
        {
            return (InheritDocStatus.Unresolved, null, [], $"Member '{symbol.Name}' has no containing type for implicit <inheritdoc/>.");
        }

        var targets = new List<ISymbol>();
        foreach (var iface in containingType.AllInterfaces)
        {
            foreach (var ifaceMember in iface.GetMembers(symbol.Name))
            {
                var impl = containingType.FindImplementationForInterfaceMember(ifaceMember);
                if (SymbolEqualityComparer.Default.Equals(impl, symbol))
                {
                    targets.Add(ifaceMember);
                }
            }
        }

        // Deduplicate interface members in diamond inheritance hierarchies.
        var distinct = targets.Distinct<ISymbol>(SymbolEqualityComparer.Default).ToList();

        if (distinct.Count == 1)
        {
            return (InheritDocStatus.Resolved, distinct[0], distinct, null);
        }

        if (distinct.Count > 1)
        {
            return (InheritDocStatus.Ambiguous, null, distinct, FormatAmbiguityMessage(symbol, distinct));
        }

        return (InheritDocStatus.Unresolved, null, [], $"Member '{symbol.Name}' does not override a base member or implement an interface member.");
    }

    private static IMethodSymbol? FindMatchingBaseConstructor(IMethodSymbol ctor)
    {
        var baseType = ctor.ContainingType?.BaseType;
        if (baseType is null || baseType.SpecialType == SpecialType.System_Object)
        {
            return null;
        }

        foreach (var candidate in baseType.InstanceConstructors)
        {
            if (candidate.Parameters.Length != ctor.Parameters.Length)
            {
                continue;
            }

            var match = true;
            for (var i = 0; i < candidate.Parameters.Length; i++)
            {
                if (!SymbolEqualityComparer.Default.Equals(candidate.Parameters[i].Type, ctor.Parameters[i].Type))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return candidate;
            }
        }

        return null;
    }

    private static string FormatAmbiguityMessage(ISymbol symbol, IReadOnlyList<ISymbol> candidates)
    {
        var formatted = candidates
            .Select(c => c.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))
            .OrderBy(s => s, StringComparer.Ordinal);
        return $"Ambiguous <inheritdoc/> on '{symbol.Name}'; matches multiple targets: {string.Join(", ", formatted)}. Add an explicit 'cref' attribute or local documentation.";
    }

    private static InheritDocResolution Unresolved(string reason) => new(
        InheritDocStatus.Unresolved,
        TargetSymbol: null,
        CandidateTargets: [],
        FailureReason: reason,
        TargetIsExternalWithoutXml: false,
        TargetHasInclude: false,
        InheritedRawXml: null,
        InheritedSections: new HashSet<DocSection>(),
        RemappedParams: new Dictionary<string, string>(StringComparer.Ordinal),
        RemappedTypeParams: new Dictionary<string, string>(StringComparer.Ordinal));
}
