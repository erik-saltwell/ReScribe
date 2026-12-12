using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Models;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Canonicalization;

public sealed class HashBuilderCacheKeyTests
{
    private static string Key(params StructuralFinding[] findings) =>
        HashBuilder.ComputeLlmCacheKey(
            "sha256:aaaa",
            "<summary>Doc.</summary>",
            RoslynTestHelper.DefaultConfig(),
            findings,
            new CacheKeyInputs("p1", "s1", "e1", "model"));

    private static StructuralFinding Finding(string? target, string? element, string message) =>
        new(
            "RS2001",
            StructuralFindingKind.MissingRequiredSection,
            DocSection.Summary,
            target,
            element,
            message,
            default(LinePositionSpan));

    [Fact]
    public void ComputeLlmCacheKey_FindingFieldsContainingDelimiters_DoNotCollide()
    {
        // Both would flatten to "RS2001|0|Summary|a|b|c|d" under a pipe-delimited join.
        var first = Key(Finding(target: "a|b", element: "c", message: "d"));
        var second = Key(Finding(target: "a", element: "b|c", message: "d"));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void ComputeLlmCacheKey_IdenticalFindings_ProduceIdenticalKeys()
    {
        Assert.Equal(
            Key(Finding("a", "E1", "m")),
            Key(Finding("a", "E1", "m")));
    }
}
