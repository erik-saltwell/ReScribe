using Microsoft.CodeAnalysis;
using ReScribe.Core.Models;

namespace ReScribe.Core.Roslyn;

/// <summary>
/// Provides static methods that compute the effective <see cref="VisibilityLevel"/> of an <see cref="Microsoft.CodeAnalysis.ISymbol"/> from its declared accessibility and that of its containing types, and check whether it meets a minimum visibility. Methods throw <see cref="ArgumentNullException"/> if the symbol is <see langword="null"/>.
/// </summary>
public static class VisibilityCalculator
{
    /// <summary>
    /// Returns the effective <see cref="ReScribe.Core.Models.VisibilityLevel"/> of <paramref name="symbol"/>, taking into account the declared accessibility of its containing types. Explicit interface implementations use the effective visibility of the implemented interface. File-local types are treated as private. Throws <see cref="ArgumentNullException"/> if <paramref name="symbol"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="symbol">The symbol whose effective visibility is calculated.</param>
    /// <returns>The effective visibility level of <paramref name="symbol"/>.</returns>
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

    /// <summary>
    /// Determines whether the effective visibility of <paramref name="symbol"/>, as computed by <see cref="GetEffectiveVisibility(Microsoft.CodeAnalysis.ISymbol)"/>, is less than or equal to <paramref name="minVisibility"/> in <see cref="ReScribe.Core.Models.VisibilityLevel"/> ordering. Propagates <see cref="ArgumentNullException"/> from <see cref="GetEffectiveVisibility(Microsoft.CodeAnalysis.ISymbol)"/> if <paramref name="symbol"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="symbol">The symbol whose effective visibility is evaluated.</param>
    /// <param name="minVisibility">
    /// The visibility level to compare the effective visibility of <paramref name="symbol"/> against.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the effective visibility of <paramref name="symbol"/> is less than or equal to <paramref name="minVisibility"/>; otherwise, <see langword="false"/>.
    /// </returns>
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
