using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Core.Roslyn;

/// <summary>
/// Captures which XML documentation sections apply to a specific member, along with the expected parameter and type parameter names that documentation must cover.
/// </summary>
/// <param name="SummaryApplicable"><see langword="true"/> if the member requires a summary section.</param>
/// <param name="ExpectedParams">
/// Names of the parameters that documentation is expected to describe, in declaration order.
/// </param>
/// <param name="ExpectedTypeParams">
/// Names of the type parameters that documentation is expected to describe, in declaration order.
/// </param>
/// <param name="ReturnsRequiredWhenPolicyRequired">
/// <see langword="true"/> if a returns section is required when the documentation policy requires one.
/// </param>
/// <param name="ReturnsAllowed"><see langword="true"/> if a returns section is permitted for the member.</param>
/// <param name="ValueApplicable"><see langword="true"/> if a value section applies to the member.</param>
public sealed record MemberApplicability(
    bool SummaryApplicable,
    IReadOnlyList<string> ExpectedParams,
    IReadOnlyList<string> ExpectedTypeParams,
    bool ReturnsRequiredWhenPolicyRequired,
    bool ReturnsAllowed,
    bool ValueApplicable);

/// <summary>
/// Determines which XML documentation sections are applicable to a C# symbol, including expected parameter and type parameter names, whether <c>returns</c> and <c>value</c> sections are allowed or required, and whether a <c>summary</c> applies, based on the symbol's kind and signature.
/// </summary>
public static class ApplicabilityAnalyzer
{
    /// <summary>
    /// Determines which XML documentation sections apply to <paramref name="symbol"/> and the parameter and type parameter names its documentation must cover. Throws <see cref="ArgumentNullException"/> if <paramref name="symbol"/> is <see langword="null"/>. For delegates, expected parameters come from the invoke method and returns are allowed only for non-void invoke methods. For constructors and finalizers, returns and type parameters are not applicable. For properties, only indexer parameters are expected and a value section applies. Fields, events, and other symbols allow only a summary.
    /// </summary>
    /// <param name="symbol">The symbol to analyze. Must not be <see langword="null"/>.</param>
    /// <param name="declarationNode">
    /// Optional syntax node of the declaration. For named types, its primary constructor parameter list is used to resolve expected parameter names when present; otherwise the type's declaring syntax references are checked.
    /// </param>
    /// <returns>
    /// The <see cref="MemberApplicability"/> describing the applicable documentation sections for <paramref name="symbol"/>.
    /// </returns>
    public static MemberApplicability Analyze(ISymbol symbol, SyntaxNode? declarationNode = null)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        switch (symbol)
        {
            case INamedTypeSymbol namedType when namedType.TypeKind == TypeKind.Delegate:
            {
                var invoke = namedType.DelegateInvokeMethod;
                var expectedParams = invoke is not null
                    ? invoke.Parameters.Select(p => p.Name).ToList()
                    : (IReadOnlyList<string>)[];
                var expectedTypeParams = namedType.TypeParameters.Select(tp => tp.Name).ToList();
                var returnsAllowed = invoke is not null && !invoke.ReturnsVoid;
                var returnsRequired = returnsAllowed && !IsBareTaskOrValueTask(invoke!.ReturnType);

                return new MemberApplicability(
                    SummaryApplicable: true,
                    ExpectedParams: expectedParams,
                    ExpectedTypeParams: expectedTypeParams,
                    ReturnsRequiredWhenPolicyRequired: returnsRequired,
                    ReturnsAllowed: returnsAllowed,
                    ValueApplicable: false);
            }

            case INamedTypeSymbol namedType:
            {
                var expectedParams = ExtractPrimaryConstructorParams(namedType, declarationNode);
                var expectedTypeParams = namedType.TypeParameters.Select(tp => tp.Name).ToList();

                return new MemberApplicability(
                    SummaryApplicable: true,
                    ExpectedParams: expectedParams,
                    ExpectedTypeParams: expectedTypeParams,
                    ReturnsRequiredWhenPolicyRequired: false,
                    ReturnsAllowed: false,
                    ValueApplicable: false);
            }

            case IMethodSymbol method:
            {
                var isCtorOrFinalizer = method.MethodKind is
                    MethodKind.Constructor or
                    MethodKind.StaticConstructor or
                    MethodKind.Destructor;

                var expectedParams = method.Parameters.Select(p => p.Name).ToList();
                var expectedTypeParams = isCtorOrFinalizer
                    ? (IReadOnlyList<string>)[]
                    : method.TypeParameters.Select(tp => tp.Name).ToList();

                var returnsAllowed = !isCtorOrFinalizer && !method.ReturnsVoid;
                var returnsRequired = returnsAllowed && !IsBareTaskOrValueTask(method.ReturnType);

                return new MemberApplicability(
                    SummaryApplicable: true,
                    ExpectedParams: expectedParams,
                    ExpectedTypeParams: expectedTypeParams,
                    ReturnsRequiredWhenPolicyRequired: returnsRequired,
                    ReturnsAllowed: returnsAllowed,
                    ValueApplicable: false);
            }

            case IPropertySymbol property:
            {
                var expectedParams = property.IsIndexer
                    ? property.Parameters.Select(p => p.Name).ToList()
                    : (IReadOnlyList<string>)[];

                return new MemberApplicability(
                    SummaryApplicable: true,
                    ExpectedParams: expectedParams,
                    ExpectedTypeParams: [],
                    ReturnsRequiredWhenPolicyRequired: false,
                    ReturnsAllowed: false,
                    ValueApplicable: true);
            }

            case IFieldSymbol:
            case IEventSymbol:
            default:
                return new MemberApplicability(
                    SummaryApplicable: true,
                    ExpectedParams: [],
                    ExpectedTypeParams: [],
                    ReturnsRequiredWhenPolicyRequired: false,
                    ReturnsAllowed: false,
                    ValueApplicable: false);
        }
    }

    /// <summary>
    /// Determines whether <paramref name="returnType"/> is the non-generic <c>System.Threading.Tasks.Task</c> or <c>System.Threading.Tasks.ValueTask</c> type, returning <see langword="false"/> for <see langword="null"/>, generic, or any other type.
    /// </summary>
    /// <param name="returnType">The type symbol to test; may be <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="returnType"/> is exactly <c>Task</c> or <c>ValueTask</c> in the <c>System.Threading.Tasks</c> namespace and is not generic; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsBareTaskOrValueTask(ITypeSymbol? returnType)
    {
        if (returnType is not INamedTypeSymbol named || named.IsGenericType)
        {
            return false;
        }

        return named.Name is "Task" or "ValueTask" &&
               named.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks";
    }

    private static IReadOnlyList<string> ExtractPrimaryConstructorParams(
        INamedTypeSymbol namedType,
        SyntaxNode? declarationNode)
    {
        // Prefer the specific declaration's ParameterList if available.
        if (declarationNode is TypeDeclarationSyntax { ParameterList: { Parameters.Count: > 0 } paramList })
        {
            return paramList.Parameters.Select(p => p.Identifier.ValueText).ToList();
        }

        // For partial types where another declaration carries the primary constructor parameter list,
        // inspect the type's declaring syntax references.
        foreach (var syntaxRef in namedType.DeclaringSyntaxReferences)
        {
            if (syntaxRef.GetSyntax() is TypeDeclarationSyntax { ParameterList: { Parameters.Count: > 0 } otherList })
            {
                return otherList.Parameters.Select(p => p.Identifier.ValueText).ToList();
            }
        }

        return [];
    }
}
