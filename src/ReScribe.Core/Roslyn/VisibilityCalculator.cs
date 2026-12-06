using Microsoft.CodeAnalysis;
using ReScribe.Core.Models;

namespace ReScribe.Core.Roslyn;

public static class VisibilityCalculator
{
    /// <summary>
    /// Computes the effective V1 visibility group (<see cref="VisibilityLevel"/>) for <paramref name="symbol"/>
    /// by walking the full containing-type chain and taking the most restrictive level.
    /// Explicit interface implementations inherit the effective visibility of the implemented interface
    /// rather than <c>private</c>.
    /// </summary>
    public static VisibilityLevel GetEffectiveVisibility(ISymbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        // Explicit interface implementations inherit the effective visibility of the implemented interface(s).
        var explicitInterface = TryGetImplementedInterfaceForExplicitImpl(symbol);
        if (explicitInterface is not null)
        {
            return GetEffectiveVisibility(explicitInterface);
        }

        var mostRestrictive = MapSingleSymbolVisibility(symbol);
        var current = symbol.ContainingType;

        while (current is not null)
        {
            var containerVis = MapSingleSymbolVisibility(current);
            if (containerVis > mostRestrictive)
            {
                mostRestrictive = containerVis;
            }

            if (mostRestrictive == VisibilityLevel.Private)
            {
                break;
            }

            current = current.ContainingType;
        }

        return mostRestrictive;
    }

    public static bool MeetsMinimumVisibility(ISymbol symbol, VisibilityLevel minVisibility) =>
        GetEffectiveVisibility(symbol) <= minVisibility;

    private static VisibilityLevel MapSingleSymbolVisibility(ISymbol symbol)
    {
        if (symbol is INamedTypeSymbol { IsFileLocal: true })
        {
            return VisibilityLevel.Private;
        }

        return symbol.DeclaredAccessibility switch
        {
            Accessibility.Public => VisibilityLevel.Public,
            Accessibility.Protected => VisibilityLevel.Public,
            Accessibility.ProtectedOrInternal => VisibilityLevel.Public,
            Accessibility.Internal => VisibilityLevel.Internal,
            Accessibility.ProtectedAndInternal => VisibilityLevel.Internal,
            Accessibility.Private => VisibilityLevel.Private,
            Accessibility.NotApplicable => VisibilityLevel.Private,
            _ => VisibilityLevel.Private
        };
    }

    private static INamedTypeSymbol? TryGetImplementedInterfaceForExplicitImpl(ISymbol symbol)
    {
        IEnumerable<ISymbol>? explicitImpls = symbol switch
        {
            IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } m => m.ExplicitInterfaceImplementations,
            IPropertySymbol { ExplicitInterfaceImplementations.Length: > 0 } p => p.ExplicitInterfaceImplementations,
            IEventSymbol { ExplicitInterfaceImplementations.Length: > 0 } e => e.ExplicitInterfaceImplementations,
            _ => null
        };

        if (explicitImpls is null)
        {
            return null;
        }

        // If a member explicitly implements multiple interface members, choose the most visible interface.
        INamedTypeSymbol? best = null;
        VisibilityLevel bestVis = VisibilityLevel.Private;

        foreach (var impl in explicitImpls)
        {
            if (impl.ContainingType is not { } iface)
            {
                continue;
            }

            var vis = GetEffectiveVisibility(iface);
            if (best is null || vis < bestVis)
            {
                best = iface;
                bestVis = vis;
            }
        }

        return best;
    }
}
