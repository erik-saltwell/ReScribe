using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace ReScribe.Core.Models;

public enum DiagnosticFamily
{
    Semantic,
    Policy,
    Structural,
    Inheritance,
    Operational
}

public sealed record DiagnosticDescriptor(
    string Id,
    DiagnosticFamily Family,
    string Title,
    int DefaultExitCode);

public static class DiagnosticCatalog
{
    public static DiagnosticDescriptor ContradictedClaim { get; } =
        new("RS1001", DiagnosticFamily.Semantic, "Contradicted behavioral claim", 1);

    public static DiagnosticDescriptor MissingRequiredSection { get; } =
        new("RS2001", DiagnosticFamily.Policy, "Missing required documentation section", 1);

    public static DiagnosticDescriptor ProhibitedSectionPresent { get; } =
        new("RS2002", DiagnosticFamily.Policy, "Prohibited documentation section present", 1);

    public static DiagnosticDescriptor ObsoleteOrInvalidTag { get; } =
        new("RS2003", DiagnosticFamily.Structural, "Obsolete or invalid managed documentation tag", 1);

    public static DiagnosticDescriptor MalformedXml { get; } =
        new("RS2004", DiagnosticFamily.Structural, "Malformed existing XML documentation block", 1);

    public static DiagnosticDescriptor AmbiguousInheritDoc { get; } =
        new("RS2005", DiagnosticFamily.Inheritance, "Ambiguous inheritdoc target", 1);

    public static DiagnosticDescriptor UnresolvedInheritDoc { get; } =
        new("RS2006", DiagnosticFamily.Inheritance, "Unresolved inheritdoc target", 1);

    public static DiagnosticDescriptor DuplicatePartialSummary { get; } =
        new("RS2007", DiagnosticFamily.Structural, "Duplicate summary across partial type declarations", 1);

    public static DiagnosticDescriptor ConfigurationError { get; } =
        new("RS9001", DiagnosticFamily.Operational, "Configuration or invocation error", 2);

    public static DiagnosticDescriptor WorkspaceLoadFailure { get; } =
        new("RS9002", DiagnosticFamily.Operational, "Workspace, restore, or project load failure", 2);

    public static DiagnosticDescriptor AnalysisOrProviderFailure { get; } =
        new("RS9003", DiagnosticFamily.Operational, "LLM analysis or provider failure", 2);

    public static DiagnosticDescriptor PostEditVerificationFailure { get; } =
        new("RS9004", DiagnosticFamily.Operational, "Post-edit verification gate failure", 2);

    public static IReadOnlyList<DiagnosticDescriptor> All { get; } =
    [
        ContradictedClaim,
        MissingRequiredSection,
        ProhibitedSectionPresent,
        ObsoleteOrInvalidTag,
        MalformedXml,
        AmbiguousInheritDoc,
        UnresolvedInheritDoc,
        DuplicatePartialSummary,
        ConfigurationError,
        WorkspaceLoadFailure,
        AnalysisOrProviderFailure,
        PostEditVerificationFailure
    ];

    private static readonly FrozenDictionary<string, DiagnosticDescriptor> ById =
        All.ToFrozenDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

    public static bool TryGetById(string id, [NotNullWhen(true)] out DiagnosticDescriptor? descriptor) =>
        ById.TryGetValue(id, out descriptor);

    public static bool IsOperational(string id) =>
        ById.TryGetValue(id, out var descriptor) && descriptor.Family == DiagnosticFamily.Operational;
}
