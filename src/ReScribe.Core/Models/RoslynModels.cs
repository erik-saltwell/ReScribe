using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ReScribe.Core.Models;

public sealed record ManagedDocElement(
    string ElementId,
    DocSection Section,
    string? TargetName,
    TextSpan Span,
    string RawXml,
    string ContentHash);

public enum StructuralFindingKind
{
    MissingRequiredSection,
    ProhibitedSectionPresent,
    ObsoleteTag,
    MalformedXml,
    AmbiguousInheritDoc,
    UnresolvedInheritDoc,
    DuplicatePartialSummary
}

public sealed record StructuralFinding(
    string DiagnosticId,
    StructuralFindingKind Kind,
    DocSection? Section,
    string? TargetName,
    string? ElementId,
    string Message,
    LinePositionSpan Location);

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
