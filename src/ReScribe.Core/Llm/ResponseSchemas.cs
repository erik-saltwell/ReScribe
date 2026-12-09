using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

public sealed record GeneratedDocSection(
    [property: JsonPropertyName("tag")] string Tag,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("content")] string Content);

public sealed record GenerateDocResponse(
    [property: JsonPropertyName("sections")] IReadOnlyList<GeneratedDocSection> Sections,
    [property: JsonPropertyName("use_inheritdoc")] bool UseInheritDoc);

public sealed record AnalyzedClaim(
    [property: JsonPropertyName("element_id")] string ElementId,
    [property: JsonPropertyName("claim_text")] string ClaimText,
    [property: JsonPropertyName("judgment")] string Judgment,
    [property: JsonPropertyName("observed_behavior")] string? ObservedBehavior,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("recommendation")] string? Recommendation);

public sealed record ProposedDocEdit(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("target_element_id")] string? TargetElementId,
    [property: JsonPropertyName("tag")] string Tag,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("content")] string? Content,
    [property: JsonPropertyName("classification")] string Classification,
    [property: JsonPropertyName("reason")] string Reason);

public sealed record AnalyzeDocResponse(
    [property: JsonPropertyName("claims")] IReadOnlyList<AnalyzedClaim> Claims,
    [property: JsonPropertyName("proposed_edits")] IReadOnlyList<ProposedDocEdit> ProposedEdits);

/// <summary>
/// Portable, flat, lowest-common-denominator JSON schemas (<c>additionalProperties: false</c>,
/// shallow nesting, no recursion/<c>oneOf</c>/<c>not</c>) for OpenAI, Anthropic, Gemini,
/// Azure OpenAI, and local OpenAI-compatible servers (Functional Spec §8.2).
/// </summary>
public static class ResponseSchemas
{
    public const string CurrentSchemaVersion = "schema-v2";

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

    public static JsonElement GenerateDocSchemaElement { get; } = ParseElement(GenerateDocSchemaJson);

    public static JsonElement AnalyzeDocSchemaElement { get; } = ParseElement(AnalyzeDocSchemaJson);

    public static ChatResponseFormatJson GenerateDocResponseFormat { get; } =
        ChatResponseFormat.ForJsonSchema(
            GenerateDocSchemaElement,
            schemaName: "rescribe_generate_doc",
            schemaDescription: "Generated C# XML documentation sections for an undocumented member.");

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
