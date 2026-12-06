using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Models;

namespace ReScribe.Core.Roslyn;

public enum InheritDocStatus
{
    None,
    Resolved,
    Ambiguous,
    Unresolved
}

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

public sealed class InheritDocResolver
{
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
    /// Finds the implicit single inheritance target for an undocumented override or interface implementation
    /// (used by deterministic &lt;inheritdoc/&gt; eligibility checks as well as implicit &lt;inheritdoc/&gt; resolution).
    /// </summary>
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
