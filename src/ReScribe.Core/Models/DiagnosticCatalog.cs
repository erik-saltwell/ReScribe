using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace ReScribe.Core.Models;

/// <summary>
/// Identifies the category of a ReScribe diagnostic finding: <c>Semantic</c> for meaning or content issues, <c>Policy</c> for documentation policy violations, <c>Structural</c> for XML structure problems, <c>Inheritance</c> for inheritdoc and override-related issues, and <c>Operational</c> for tool execution failures.
/// </summary>
public enum DiagnosticFamily
{
    /// <summary>
    /// Identifies diagnostics that report semantic-level findings, such as mismatches between documentation and the member's declared signature or behavior.
    /// </summary>
    Semantic,
    /// <summary>
    /// Identifies the policy category that a diagnostic family belongs to, used to group related diagnostics for filtering and reporting.
    /// </summary>
    Policy,
    /// <summary>
    /// Identifies diagnostics that report structural problems in the XML documentation, such as missing or malformed required sections for a member.
    /// </summary>
    Structural,
    /// <summary>Diagnostic family for findings about type inheritance and base-member contract conformance.</summary>
    Inheritance,
    /// <summary>
    /// Identifies diagnostics in the operational category, which report run-time or environment-related problems rather than defects in the documented member's structure.
    /// </summary>
    Operational
}

/// <summary>
/// Describes a diagnostic rule by its identifier, <see cref="DiagnosticFamily"/>, title, and default process exit code.
/// </summary>
/// <param name="Id">The unique identifier of the diagnostic.</param>
/// <param name="Family">The <see cref="DiagnosticFamily"/> that the diagnostic belongs to.</param>
/// <param name="Title">The short human-readable title of the diagnostic.</param>
/// <param name="DefaultExitCode">The process exit code associated with the diagnostic by default.</param>
public sealed record DiagnosticDescriptor(
    string Id,
    DiagnosticFamily Family,
    string Title,
    int DefaultExitCode);

/// <summary>
/// Provides the catalog of named diagnostic descriptors emitted by ReScribe, including their identifiers, families, and titles, and enumerates them through <see cref="All"/>. Use <see cref="TryGetById(string, out DiagnosticDescriptor)"/> to resolve a diagnostic by identifier case-insensitively and <see cref="IsOperational(string)"/> to test whether an identifier belongs to the operational family.
/// </summary>
public static class DiagnosticCatalog
{
    /// <summary>
    /// Diagnostic descriptor for rule <c>RS1001</c>, the contradicted behavioral claim rule, in the <see cref="DiagnosticFamily"/>.Semantic family with default exit code <c>1</c>.
    /// </summary>
    public static DiagnosticDescriptor ContradictedClaim { get; } =
        new("RS1001", DiagnosticFamily.Semantic, "Contradicted behavioral claim", 1);

    /// <summary>
    /// Diagnostic descriptor for the <c>RS2001</c> rule, reporting a missing required documentation section in the <c>Policy</c> family with a default exit code of <c>1</c>.
    /// </summary>
    public static DiagnosticDescriptor MissingRequiredSection { get; } =
        new("RS2001", DiagnosticFamily.Policy, "Missing required documentation section", 1);

    /// <summary>
    /// Describes the RS2002 diagnostic rule reported when a documentation section that is prohibited by policy is present in a member's XML documentation.
    /// </summary>
    public static DiagnosticDescriptor ProhibitedSectionPresent { get; } =
        new("RS2002", DiagnosticFamily.Policy, "Prohibited documentation section present", 1);

    /// <summary>
    /// Diagnostic descriptor for rule <c>RS2003</c>, reporting use of an obsolete or invalid managed documentation tag, in the <see cref="DiagnosticFamily.Structural"/> family with a default exit code of <c>1</c>.
    /// </summary>
    public static DiagnosticDescriptor ObsoleteOrInvalidTag { get; } =
        new("RS2003", DiagnosticFamily.Structural, "Obsolete or invalid managed documentation tag", 1);

    /// <summary>
    /// Diagnostic descriptor for rule <c>RS2004</c>, reporting that an existing XML documentation block is malformed. Its default exit code is <c>1</c>.
    /// </summary>
    public static DiagnosticDescriptor MalformedXml { get; } =
        new("RS2004", DiagnosticFamily.Structural, "Malformed existing XML documentation block", 1);

    /// <summary>
    /// Diagnostic descriptor for the <c>RS2005</c> rule, which reports an ambiguous inheritdoc target, in the <see cref="DiagnosticFamily.Inheritance"/> family with a default exit code of <c>1</c>.
    /// </summary>
    public static DiagnosticDescriptor AmbiguousInheritDoc { get; } =
        new("RS2005", DiagnosticFamily.Inheritance, "Ambiguous inheritdoc target", 1);

    /// <summary>
    /// Diagnostic descriptor for the <c>RS2006</c> rule, which reports an unresolved <c>inheritdoc</c> target and belongs to <see cref="ReScribe.Core.Models.DiagnosticFamily.Inheritance"/>.
    /// </summary>
    public static DiagnosticDescriptor UnresolvedInheritDoc { get; } =
        new("RS2006", DiagnosticFamily.Inheritance, "Unresolved inheritdoc target", 1);

    /// <summary>
    /// Diagnostic descriptor for the duplicate summary rule <c>RS2007</c>, which flags a <c>&lt;summary&gt;</c> repeated across partial type declarations. Its family is <see cref="DiagnosticFamily.Structural"/> and its default exit code is <c>1</c>.
    /// </summary>
    public static DiagnosticDescriptor DuplicatePartialSummary { get; } =
        new("RS2007", DiagnosticFamily.Structural, "Duplicate summary across partial type declarations", 1);

    /// <summary>
    /// Diagnostic descriptor for configuration or invocation errors, identified as <c>RS9001</c> with the <see cref="DiagnosticFamily"/> operational family and a default exit code of <c>2</c>.
    /// </summary>
    public static DiagnosticDescriptor ConfigurationError { get; } =
        new("RS9001", DiagnosticFamily.Operational, "Configuration or invocation error", 2);

    /// <summary>
    /// Diagnostic descriptor for workspace, restore, or project load failures, identified as <c>RS9002</c> with the <c>Operational</c> family and a default exit code of <c>2</c>.
    /// </summary>
    public static DiagnosticDescriptor WorkspaceLoadFailure { get; } =
        new("RS9002", DiagnosticFamily.Operational, "Workspace, restore, or project load failure", 2);

    /// <summary>
    /// Diagnostic descriptor for the operational failure rule <c>RS9003</c>, raised when LLM analysis or the underlying provider fails; it belongs to the <see cref="DiagnosticFamily.Operational"/> family and has a default exit code of <c>2</c>.
    /// </summary>
    public static DiagnosticDescriptor AnalysisOrProviderFailure { get; } =
        new("RS9003", DiagnosticFamily.Operational, "LLM analysis or provider failure", 2);

    /// <summary>
    /// Diagnostic descriptor for the post-edit verification gate failure, identified as <c>RS9004</c>, in the <see cref="DiagnosticFamily.Operational"/> family, with default exit code <c>2</c>.
    /// </summary>
    public static DiagnosticDescriptor PostEditVerificationFailure { get; } =
        new("RS9004", DiagnosticFamily.Operational, "Post-edit verification gate failure", 2);

    /// <summary>
    /// Gets the ordered catalog of all predefined <see cref="DiagnosticDescriptor"/> rules used by ReScribe, in the order they are declared in <see cref="DiagnosticCatalog"/>.
    /// </summary>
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

    /// <summary>
    /// Looks up a diagnostic descriptor by its identifier using case-insensitive ordinal matching, and returns <see langword="true"/> if a match is found.
    /// </summary>
    /// <param name="id">The diagnostic identifier to look up. Matching ignores case.</param>
    /// <param name="descriptor">
    /// When this method returns, contains the matching <see cref="DiagnosticDescriptor"/> if found; otherwise, <see langword="null"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if a diagnostic with the specified identifier exists in the catalog; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryGetById(string id, [NotNullWhen(true)] out DiagnosticDescriptor? descriptor) =>
        ById.TryGetValue(id, out descriptor);

    /// <summary>
    /// Returns <see langword="true"/> if the diagnostic identified by <paramref name="id"/> is in the catalog and belongs to <see cref="T:ReScribe.Core.Models.DiagnosticFamily"/> <c>Operational</c>; otherwise, <see langword="false"/>. Lookup is case-insensitive.
    /// </summary>
    /// <param name="id">
    /// The diagnostic identifier to look up, matched using ordinal, case-insensitive comparison.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if a catalog diagnostic with the specified identifier has the operational family; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsOperational(string id) =>
        ById.TryGetValue(id, out var descriptor) && descriptor.Family == DiagnosticFamily.Operational;
}
