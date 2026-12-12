using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

/// <summary>
/// Represents a single XML documentation section generated for a C# member, identified by its section tag and optional target name, with the section's text content.
/// </summary>
/// <param name="Tag">
/// The XML documentation tag name of the section, such as <c>summary</c> or <c>param</c>.
/// </param>
/// <param name="Name">
/// The name of the parameter or type parameter the section documents, or <see langword="null"/> when the section has no target name.
/// </param>
/// <param name="Content">The text body of the section.</param>
public sealed record GeneratedDocSection(
    [property: JsonPropertyName("tag")] string Tag,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("content")] string Content);

/// <summary>
/// Represents the result of a documentation generation request, containing the generated XML documentation sections and whether the member should use an inheritdoc tag instead.
/// </summary>
/// <param name="Sections">The generated documentation sections for the target member.</param>
/// <param name="UseInheritDoc">
/// <see langword="true"/> if the target member should be documented with an inheritdoc tag instead of the generated sections; otherwise, <see langword="false"/>.
/// </param>
public sealed record GenerateDocResponse(
    [property: JsonPropertyName("sections")] IReadOnlyList<GeneratedDocSection> Sections,
    [property: JsonPropertyName("use_inheritdoc")] bool UseInheritDoc);

/// <summary>
/// Represents a single analyzed claim produced by the LLM, identifying the claim under review and its judgment, observed behavior, supporting evidence, and recommended action.
/// </summary>
/// <param name="ElementId">
/// The identifier of the code element the claim applies to, serialized as <c>element_id</c>.
/// </param>
/// <param name="ClaimText">The text of the claim being evaluated, serialized as <c>claim_text</c>.</param>
/// <param name="Judgment">The verdict assigned to the claim, serialized as <c>judgment</c>.</param>
/// <param name="ObservedBehavior">
/// The behavior observed in the code that the claim was compared against, or <see langword="null"/> when none is reported; serialized as <c>observed_behavior</c>.
/// </param>
/// <param name="Evidence">The supporting evidence cited for the judgment, serialized as <c>evidence</c>.</param>
/// <param name="Recommendation">
/// The suggested corrective action, or <see langword="null"/> when none is reported; serialized as <c>recommendation</c>.
/// </param>
public sealed record AnalyzedClaim(
    [property: JsonPropertyName("element_id")] string ElementId,
    [property: JsonPropertyName("claim_text")] string ClaimText,
    [property: JsonPropertyName("judgment")] string Judgment,
    [property: JsonPropertyName("observed_behavior")] string? ObservedBehavior,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("recommendation")] string? Recommendation);

/// <summary>
/// Represents a documentation edit proposed by an LLM, identifying the action, target element, XML tag, optional name and content, classification, and rationale.
/// </summary>
/// <param name="Action">The edit action to perform, as reported by the model.</param>
/// <param name="TargetElementId">
/// The identifier of the existing element to edit, or <see langword="null"/> when no existing element is targeted.
/// </param>
/// <param name="Tag">The XML documentation tag to be written or modified.</param>
/// <param name="Name">The name attribute for the tag, or <see langword="null"/> when none applies.</param>
/// <param name="Content">
/// The proposed inner content for the tag, or <see langword="null"/> when none is provided.
/// </param>
/// <param name="Classification">The classification assigned to the proposed edit.</param>
/// <param name="Reason">The justification for the proposed edit.</param>
public sealed record ProposedDocEdit(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("target_element_id")] string? TargetElementId,
    [property: JsonPropertyName("tag")] string Tag,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("content")] string? Content,
    [property: JsonPropertyName("classification")] string Classification,
    [property: JsonPropertyName("reason")] string Reason);

/// <summary>
/// Represents the LLM response to a documentation analysis request, containing the analyzed claims and the proposed documentation edits.
/// </summary>
/// <param name="Claims">
/// The claims extracted from the analyzed documentation, deserialized from the <c>claims</c> JSON property.
/// </param>
/// <param name="ProposedEdits">
/// The documentation edits proposed for the analyzed member, deserialized from the <c>proposed_edits</c> JSON property.
/// </param>
public sealed record AnalyzeDocResponse(
    [property: JsonPropertyName("claims")] IReadOnlyList<AnalyzedClaim> Claims,
    [property: JsonPropertyName("proposed_edits")] IReadOnlyList<ProposedDocEdit> ProposedEdits);

/// <summary>
/// Provides the JSON schemas, response formats, and serializer options used to request structured generation and analysis responses from the language model. Exposes the current schema version identifier, the shared <see cref="System.Text.Json.JsonSerializerOptions"/> configuration, and the parsed schema elements and <see cref="ChatResponseFormatJson"/> instances for documentation generation and analysis requests.
/// </summary>
public static class ResponseSchemas
{
    /// <summary>
    /// Identifies the current version of the LLM response schema as <c>schema-v2</c>. Responses that declare a different schema version are not guaranteed to conform to the current contract.
    /// </summary>
    public const string CurrentSchemaVersion = "schema-v2";

    /// <summary>
    /// Shared <see cref="System.Text.Json.JsonSerializerOptions"/> configuration for response schema serialization that compares property names case-insensitively during deserialization, never ignores properties with default values, and writes compact (non-indented) JSON.
    /// </summary>
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    private const string GenerateDocSchemaJson = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["sections", "use_inheritdoc"],
          "properties": {
            "sections": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["tag", "name", "content"],
                "properties": {
                  "tag": {
                    "type": "string",
                    "enum": ["summary", "typeparam", "param", "returns", "value"]
                  },
                  "name": {
                    "type": ["string", "null"]
                  },
                  "content": {
                    "type": "string"
                  }
                }
              }
            },
            "use_inheritdoc": {
              "type": "boolean"
            }
          }
        }
        """;

    private const string AnalyzeDocSchemaJson = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["claims", "proposed_edits"],
          "properties": {
            "claims": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["element_id", "claim_text", "evidence", "judgment", "observed_behavior", "recommendation"],
                "properties": {
                  "element_id": { "type": "string" },
                  "claim_text": { "type": "string" },
                  "evidence": { "type": "string" },
                  "judgment": {
                    "type": "string",
                    "enum": ["Supported", "Contradicted", "Unverifiable"]
                  },
                  "observed_behavior": { "type": ["string", "null"] },
                  "recommendation": {
                    "anyOf": [
                      {
                        "type": "string",
                        "enum": ["likely_intentional_change", "likely_defect", "uncertain"]
                      },
                      {
                        "type": "null"
                      }
                    ]
                  }
                }
              }
            },
            "proposed_edits": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["action", "target_element_id", "tag", "name", "content", "classification", "reason"],
                "properties": {
                  "action": {
                    "type": "string",
                    "enum": ["add_section", "update_section", "remove_section"]
                  },
                  "target_element_id": { "type": ["string", "null"] },
                  "tag": {
                    "type": "string",
                    "enum": ["summary", "typeparam", "param", "returns", "value"]
                  },
                  "name": { "type": ["string", "null"] },
                  "content": { "type": ["string", "null"] },
                  "classification": {
                    "type": "string",
                    "enum": ["safe_additive", "safe_structural", "contract_change"]
                  },
                  "reason": { "type": "string" }
                }
              }
            }
          }
        }
        """;

    /// <summary>
    /// Gets a <see cref="System.Text.Json.JsonElement"/> representing the root of the built-in documentation response schema, parsed from the embedded JSON definition and cloned so it remains valid independently of the source document.
    /// </summary>
    public static JsonElement GenerateDocSchemaElement { get; } = ParseElement(GenerateDocSchemaJson);

    /// <summary>
    /// Gets the JSON schema describing the expected structure of an analyze-doc LLM response, parsed once from the embedded schema definition into a cloned, document-independent <see cref="System.Text.Json.JsonElement"/>.
    /// </summary>
    public static JsonElement AnalyzeDocSchemaElement { get; } = ParseElement(AnalyzeDocSchemaJson);

    /// <summary>
    /// Provides a <see cref="Microsoft.Extensions.AI.ChatResponseFormatJson"/> that requests structured output conforming to the built-in documentation generation schema, named <c>rescribe_generate_doc</c>.
    /// </summary>
    public static ChatResponseFormatJson GenerateDocResponseFormat { get; } =
        ChatResponseFormat.ForJsonSchema(
            GenerateDocSchemaElement,
            schemaName: "rescribe_generate_doc",
            schemaDescription: "Generated C# XML documentation sections for an undocumented member.");

    /// <summary>
    /// Gets the structured-output response format that constrains LLM analyze-doc responses to the <c>rescribe_analyze_doc</c> JSON schema, built from <see cref="AnalyzeDocSchemaElement"/>.
    /// </summary>
    public static ChatResponseFormatJson AnalyzeDocResponseFormat { get; } =
        ChatResponseFormat.ForJsonSchema(
            AnalyzeDocSchemaElement,
            schemaName: "rescribe_analyze_doc",
            schemaDescription: "Claim judgments and typed XML documentation maintenance edits.");

    private static JsonElement ParseElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
