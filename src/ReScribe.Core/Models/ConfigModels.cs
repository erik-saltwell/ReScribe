using System.Collections.Frozen;

namespace ReScribe.Core.Models;

public enum ConfigLayer
{
    Default,
    Toml,
    EditorConfig,
    Cli
}

public sealed record ConfigOrigin(ConfigLayer Layer, string? FilePath = null, int? LineNumber = null)
{
    public static ConfigOrigin Default { get; } = new(ConfigLayer.Default);

    public static ConfigOrigin Cli { get; } = new(ConfigLayer.Cli);

    public string Format() => Layer switch
    {
        ConfigLayer.Default => "[default]",
        ConfigLayer.Cli => "[cli]",
        ConfigLayer.Toml or ConfigLayer.EditorConfig when FilePath is not null && LineNumber is not null
            => $"[{FilePath}:{LineNumber}]",
        ConfigLayer.Toml or ConfigLayer.EditorConfig when FilePath is not null
            => $"[{FilePath}]",
        _ => $"[{Layer.ToString().ToLowerInvariant()}]"
    };
}

public sealed record ResolvedValue<T>(T Value, ConfigOrigin Origin);

public enum VisibilityLevel
{
    Public,
    Internal,
    Private
}

public enum DocSection
{
    Summary,
    Param,
    Returns,
    TypeParam,
    Value,
    Exception,
    Remarks,
    Example,
    SeeAlso
}

public enum SectionPolicy
{
    Required,
    Optional,
    Remove,
    Ignore
}

public enum OutputFormat
{
    Concise,
    Full,
    Json
}

public enum ColorMode
{
    Auto,
    Always,
    Never
}

public enum LlmProviderKind
{
    OpenAi,
    Anthropic,
    Gemini,
    AzureOpenAi,
    OpenAiCompatible
}

public sealed record LlmConfig(
    LlmProviderKind? Provider = null,
    string? Model = null,
    Uri? Endpoint = null,
    string? ApiKeyEnv = null,
    int Concurrency = 6,
    int MaxRetries = 3,
    int TimeoutSeconds = 60);

public sealed record ResolvedFileConfig(
    string FilePath,
    ResolvedValue<VisibilityLevel> MinVisibility,
    IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> Sections);

public static class DocSectionMatrix
{
    public static IReadOnlyList<DocSection> AllSections { get; } =
    [
        DocSection.Summary,
        DocSection.Param,
        DocSection.Returns,
        DocSection.TypeParam,
        DocSection.Value,
        DocSection.Exception,
        DocSection.Remarks,
        DocSection.Example,
        DocSection.SeeAlso
    ];

    private static readonly FrozenDictionary<string, DocSection> SelectorMap =
        new Dictionary<string, DocSection>(StringComparer.OrdinalIgnoreCase)
        {
            ["summary"] = DocSection.Summary,
            ["param"] = DocSection.Param,
            ["returns"] = DocSection.Returns,
            ["typeparam"] = DocSection.TypeParam,
            ["value"] = DocSection.Value,
            ["exception"] = DocSection.Exception,
            ["remarks"] = DocSection.Remarks,
            ["example"] = DocSection.Example,
            ["seealso"] = DocSection.SeeAlso
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static SectionPolicy GetDefaultPolicy(DocSection section) => section switch
    {
        DocSection.Summary => SectionPolicy.Required,
        DocSection.Param => SectionPolicy.Required,
        DocSection.Returns => SectionPolicy.Required,
        DocSection.TypeParam => SectionPolicy.Required,
        DocSection.Value => SectionPolicy.Optional,
        DocSection.Exception => SectionPolicy.Ignore,
        DocSection.Remarks => SectionPolicy.Ignore,
        DocSection.Example => SectionPolicy.Ignore,
        DocSection.SeeAlso => SectionPolicy.Ignore,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Unknown documentation section.")
    };

    public static bool IsSemanticSupported(DocSection section) => section is
        DocSection.Summary or
        DocSection.Param or
        DocSection.Returns or
        DocSection.TypeParam or
        DocSection.Value;

    public static bool IsSupported(DocSection section, SectionPolicy policy) =>
        policy is SectionPolicy.Remove or SectionPolicy.Ignore || IsSemanticSupported(section);

    public static bool TryParseSelector(string? selector, out DocSection section)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            section = default;
            return false;
        }

        return SelectorMap.TryGetValue(selector, out section);
    }

    public static string ToSelectorName(DocSection section) => section switch
    {
        DocSection.Summary => "summary",
        DocSection.Param => "param",
        DocSection.Returns => "returns",
        DocSection.TypeParam => "typeparam",
        DocSection.Value => "value",
        DocSection.Exception => "exception",
        DocSection.Remarks => "remarks",
        DocSection.Example => "example",
        DocSection.SeeAlso => "seealso",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Unknown documentation section.")
    };
}
