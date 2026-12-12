using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ReScribe.Core.Models;

/// <summary>
/// Represents an existing managed XML documentation element, including its identifier, owning <see cref="DocSection"/>, source <see cref="TextSpan"/>, raw XML text, and content hash.
/// </summary>
/// <param name="ElementId">Identifier of the managed XML documentation element.</param>
/// <param name="Section">The <see cref="DocSection"/> that the element belongs to.</param>
/// <param name="TargetName">
/// Name of the documented target associated with the element, or <see langword="null"/> when none applies.
/// </param>
/// <param name="Span">The <see cref="TextSpan"/> locating the element in its source text.</param>
/// <param name="RawXml">The original XML text of the element.</param>
/// <param name="ContentHash">Hash value identifying the element's content.</param>
public sealed record ManagedDocElement(
    string ElementId,
    DocSection Section,
    string? TargetName,
    TextSpan Span,
    string RawXml,
    string ContentHash);

/// <summary>
/// Identifies the category of a structural validation issue found in generated or existing XML documentation, such as a missing required section, a prohibited section, malformed XML, or an ambiguous or unresolved <c>inheritdoc</c> reference.
/// </summary>
public enum StructuralFindingKind
{
    /// <summary>Indicates that a required XML documentation section is absent from the documented member.</summary>
    MissingRequiredSection,
    /// <summary>
    /// Indicates that a documentation section is present on a member for which the applicable policy prohibits it.
    /// </summary>
    ProhibitedSectionPresent,
    /// <summary>
    /// Identifies a structural finding indicating that the documented member carries an obsolete tag or uses an obsolete XML documentation element that should be removed or replaced.
    /// </summary>
    ObsoleteTag,
    /// <summary>
    /// Identifies a structural finding where the generated XML documentation for a member is not well-formed XML.
    /// </summary>
    MalformedXml,
    /// <summary>
    /// Indicates that a member's <c>inheritdoc</c> reference is ambiguous because it cannot be resolved to a single base member contract.
    /// </summary>
    AmbiguousInheritDoc,
    /// <summary>
    /// Identifies a structural finding where an <c>inheritdoc</c> reference cannot be resolved to an inherited base member contract.
    /// </summary>
    UnresolvedInheritDoc,
    /// <summary>
    /// Identifies a structural finding reported when more than one partial declaration of the same member carries a <c>&lt;summary&gt;</c> element.
    /// </summary>
    DuplicatePartialSummary
}

/// <summary>
/// Represents a structural documentation issue detected for a member, identified by its diagnostic ID and classified by <paramref name="Kind"/>.
/// </summary>
/// <param name="DiagnosticId">Identifier of the diagnostic rule that produced the finding.</param>
/// <param name="Kind">Category of structural issue the finding reports.</param>
/// <param name="Section">
/// Documentation section the finding applies to, or <see langword="null"/> when the finding is not tied to a specific section.
/// </param>
/// <param name="TargetName">
/// Name of the member or element the finding concerns, or <see langword="null"/> when no name applies.
/// </param>
/// <param name="ElementId">
/// Identifier of the XML documentation element the finding concerns, or <see langword="null"/> when no element applies.
/// </param>
/// <param name="Message">Human-readable description of the finding.</param>
/// <param name="Location">Source position span where the finding was detected.</param>
public sealed record StructuralFinding(
    string DiagnosticId,
    StructuralFindingKind Kind,
    DocSection? Section,
    string? TargetName,
    string? ElementId,
    string Message,
    LinePositionSpan Location);

/// <summary>
/// Represents a documentation target member resolved from source, including its Roslyn identity, declaration syntax, source location, effective configuration, and the managed documentation and structural analysis state used to generate its XML documentation.
/// </summary>
/// <param name="DocId">The Roslyn documentation comment identifier of the target member.</param>
/// <param name="FilePath">The path of the source file that declares the target member.</param>
/// <param name="DocumentId">
/// The Roslyn document identifier of the source file that declares the target member.
/// </param>
/// <param name="DeclarationNode">The syntax node that declares the target member.</param>
/// <param name="Symbol">The semantic symbol of the target member.</param>
/// <param name="Location">
/// The line and character span of the target member's declaration within its source file.
/// </param>
/// <param name="EffectiveConfig">The resolved file-level configuration applied to the target member.</param>
/// <param name="ManagedElements">The existing XML documentation elements managed for the target member.</param>
/// <param name="StructuralFindings">
/// The deterministic structural findings reported for the target member's documentation.
/// </param>
/// <param name="HasMalformedXml">
/// Indicates whether the target member's existing XML documentation is malformed.
/// </param>
/// <param name="HasIncludeDirective">
/// Indicates whether the target member's existing XML documentation contains an include directive.
/// </param>
public sealed record TargetMember(
    string DocId,
    string FilePath,
    DocumentId DocumentId,
    SyntaxNode DeclarationNode,
    ISymbol Symbol,
    LinePositionSpan Location,
    ResolvedFileConfig EffectiveConfig,
    IReadOnlyList<ManagedDocElement> ManagedElements,
    IReadOnlyList<StructuralFinding> StructuralFindings,
    bool HasMalformedXml,
    bool HasIncludeDirective);
