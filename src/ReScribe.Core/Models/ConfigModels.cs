using System.Collections.Frozen;

namespace ReScribe.Core.Models;

/// <summary>
/// Identifies the source layer of a configuration value: built-in defaults, a TOML file, an EditorConfig file, or command-line arguments.
/// </summary>
public enum ConfigLayer
{
    /// <summary>
    /// Identifies the lowest-precedence configuration layer, which holds built-in default settings applied when no higher-precedence layer supplies a value.
    /// </summary>
    Default,
    /// <summary>Identifies the TOML configuration layer, which is loaded from a TOML file source.</summary>
    Toml,
    /// <summary>Identifies the configuration layer that supplies values from <c>.editorconfig</c> files.</summary>
    EditorConfig,
    /// <summary>
    /// Identifies configuration values supplied through command-line arguments, which take precedence over environment and file-based layers.
    /// </summary>
    Cli
}

/// <summary>
/// Represents the origin of a configuration value, identifying the <paramref name="Layer"/> that supplied it and optional source location details. <see cref="Format()"/> renders the origin as a bracketed label such as <c>[default]</c>, <c>[cli]</c>, <c>[path:line]</c>, or <c>[path]</c>.
/// </summary>
/// <param name="Layer">The configuration layer that supplied the value.</param>
/// <param name="FilePath">
/// The source file path for the value, included in the formatted output when <paramref name="Layer"/> is <c>Toml</c> or <c>EditorConfig</c>. Optional; <see langword="null"/> omits the path.
/// </param>
/// <param name="LineNumber">
/// The line number within <paramref name="FilePath"/>, included in the formatted output alongside the path when <paramref name="Layer"/> is <c>Toml</c> or <c>EditorConfig</c>. Optional; <see langword="null"/> omits the line.
/// </param>
public sealed record ConfigOrigin(ConfigLayer Layer, string? FilePath = null, int? LineNumber = null)
{
    /// <summary>
    /// Gets a shared origin that identifies the <c>Default</c> configuration layer with no file path or line number.
    /// </summary>
    public static ConfigOrigin Default { get; } = new(ConfigLayer.Default);

    /// <summary>
    /// Gets the origin for values supplied by the command-line layer, with no file path or line number.
    /// </summary>
    public static ConfigOrigin Cli { get; } = new(ConfigLayer.Cli);

    /// <summary>
    /// Returns a bracketed label identifying where a configuration value originated: <c>[default]</c> or <c>[cli]</c> for those layers, <c>[filePath:lineNumber]</c> or <c>[filePath]</c> for TOML and EditorConfig origins depending on whether <see cref="LineNumber"/> is available, and the lowercased layer name otherwise.
    /// </summary>
    /// <returns>The bracketed origin label for this instance.</returns>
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

/// <summary>
/// Represents a resolved configuration value together with the <see cref="ConfigOrigin"/> that supplied it.
/// </summary>
/// <typeparam name="T">The type of the resolved configuration value.</typeparam>
/// <param name="Value">The resolved configuration value.</param>
/// <param name="Origin">The <see cref="ConfigOrigin"/> that supplied <paramref name="Value"/>.</param>
public sealed record ResolvedValue<T>(T Value, ConfigOrigin Origin);

/// <summary>
/// Specifies the accessibility level of a ReScribe model member as <c>Public</c>, <c>Internal</c>, or <c>Private</c>.
/// </summary>
public enum VisibilityLevel
{
    /// <summary>Indicates that the member is publicly visible to all callers.</summary>
    Public,
    /// <summary>Indicates that the member is accessible only within the containing assembly.</summary>
    Internal,
    /// <summary>
    /// Indicates that the member is visible only within its declaring type and is not exposed outside it.
    /// </summary>
    Private
}

/// <summary>
/// Identifies the kind of XML documentation section that ReScribe can generate or validate, such as <c>summary</c>, <c>param</c>, <c>returns</c>, <c>typeparam</c>, <c>value</c>, <c>exception</c>, <c>remarks</c>, <c>example</c>, or <c>seealso</c>.
/// </summary>
public enum DocSection
{
    /// <summary>
    /// Identifies the <c>summary</c> documentation section, which holds the summary description text of a member's XML documentation.
    /// </summary>
    Summary,
    /// <summary>
    /// Identifies a <c>param</c> XML documentation section in the generated output, corresponding to a named method or delegate parameter.
    /// </summary>
    Param,
    /// <summary>
    /// Identifies a <see cref="DocSection"/> entry as a <c>returns</c> section, which describes the value produced by a non-void method or delegate.
    /// </summary>
    Returns,
    /// <summary>
    /// Identifies a <c>typeparam</c> documentation section, used to describe a generic type parameter of the documented member.
    /// </summary>
    TypeParam,
    /// <summary>
    /// Identifies the kind of documentation section, such as a summary, parameter, type parameter, returns, or value entry, that this <see cref="DocSection"/> represents.
    /// </summary>
    Value,
    /// <summary>
    /// Identifies an <c>exception</c> documentation section, which describes an exception type that a member can throw.
    /// </summary>
    Exception,
    /// <summary>Identifies the <c>remarks</c> XML documentation section kind.</summary>
    Remarks,
    /// <summary>Identifies the example documentation section kind.</summary>
    Example,
    /// <summary>Identifies the section that lists related members or references for the documented member.</summary>
    SeeAlso
}

/// <summary>
/// Specifies how a documentation section kind is handled during generation or validation: <c>Required</c> sections must be present, <c>Optional</c> sections may be present, <c>Remove</c> sections are stripped from existing documentation, and <c>Ignore</c> sections are left unchanged.
/// </summary>
public enum SectionPolicy
{
    /// <summary>
    /// Indicates that the documentation section must be present for the member being documented, causing a missing section to be flagged as a finding.
    /// </summary>
    Required,
    /// <summary>Indicates that a section is permitted in the generated documentation but is not required.</summary>
    Optional,
    /// <summary>Specifies the policy value that removes an existing documentation section.</summary>
    Remove,
    /// <summary>
    /// Indicates that the section is excluded from documentation generation and is not required or validated.
    /// </summary>
    Ignore
}

/// <summary>
/// Specifies the output style used when rendering ReScribe results: <c>Concise</c> for minimal output, <c>Full</c> for complete output, or <c>Json</c> for machine-readable JSON.
/// </summary>
public enum OutputFormat
{
    /// <summary>
    /// Specifies that generated documentation should be emitted in a compact form with minimal descriptive prose.
    /// </summary>
    Concise,
    /// <summary>
    /// Indicates that the output includes the complete documentation, including all optional sections such as type parameters, parameters, returns, and value entries.
    /// </summary>
    Full,
    /// <summary>Selects JSON as the output format, producing machine-readable JSON documentation output.</summary>
    Json
}

/// <summary>
/// Specifies when colored output is emitted: <see cref="Auto"/> enables color only when supported by the output context, <see cref="Always"/> forces color output, and <see cref="Never"/> disables it.
/// </summary>
public enum ColorMode
{
    /// <summary>
    /// Selects color output determined automatically from the execution environment, such as whether the output stream is attached to a terminal.
    /// </summary>
    Auto,
    /// <summary>
    /// Specifies that colored console output is always emitted, regardless of whether the output is redirected or the console supports color.
    /// </summary>
    Always,
    /// <summary>Disables color output so that console text is written without ANSI color codes.</summary>
    Never
}

/// <summary>
/// Identifies the large language model provider backend that ReScribe uses to send generation requests: OpenAI, Anthropic, Google Gemini, Azure OpenAI, or an OpenAI-compatible endpoint.
/// </summary>
public enum LlmProviderKind
{
    /// <summary>
    /// Identifies the OpenAI provider as an <see cref="LlmProviderKind"/> value for selecting OpenAI-backed language model calls.
    /// </summary>
    OpenAi,
    /// <summary>Identifies the Anthropic provider as an <see cref="LlmProviderKind"/> option.</summary>
    Anthropic,
    /// <summary>
    /// Identifies the Google Gemini large language model provider as an <see cref="LlmProviderKind"/> value.
    /// </summary>
    Gemini,
    /// <summary>Identifies the Azure OpenAI Service as the LLM provider used for documentation generation.</summary>
    AzureOpenAi,
    /// <summary>Identifies an LLM provider that exposes an OpenAI-compatible chat API.</summary>
    OpenAiCompatible
}

/// <summary>
/// Represents configuration settings for an LLM provider, including the provider kind, model identifier, endpoint, API key environment variable name, and request concurrency, retry, and timeout limits.
/// </summary>
/// <param name="Provider">
/// The LLM provider kind, or <see langword="null"/> to use the default provider selection.
/// </param>
/// <param name="Model">The model identifier, or <see langword="null"/> if not specified.</param>
/// <param name="Endpoint">The provider endpoint URI, or <see langword="null"/> if not specified.</param>
/// <param name="ApiKeyEnv">
/// The name of the environment variable that holds the API key, or <see langword="null"/> if not specified.
/// </param>
/// <param name="Concurrency">The maximum number of concurrent LLM requests.</param>
/// <param name="MaxRetries">The maximum number of retry attempts for a failed LLM request.</param>
/// <param name="TimeoutSeconds">The request timeout, in seconds.</param>
public sealed record LlmConfig(
    LlmProviderKind? Provider = null,
    string? Model = null,
    Uri? Endpoint = null,
    string? ApiKeyEnv = null,
    int Concurrency = 6,
    int MaxRetries = 3,
    int TimeoutSeconds = 60);

/// <summary>
/// Represents the effective documentation configuration for a single source file, including its file path, minimum visibility level, and resolved policy for each <see cref="DocSection"/>.
/// </summary>
/// <param name="FilePath">The path of the source file to which this configuration applies.</param>
/// <param name="MinVisibility">
/// The resolved minimum visibility level that members must meet to require documentation in this file.
/// </param>
/// <param name="Sections">
/// The resolved policy for each documentation section, keyed by <see cref="DocSection"/>.
/// </param>
public sealed record ResolvedFileConfig(
    string FilePath,
    ResolvedValue<VisibilityLevel> MinVisibility,
    IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> Sections);

/// <summary>
/// Provides the catalog of <see cref="DocSection"/> values, their default <see cref="SectionPolicy"/> values, semantic support checks, and case-insensitive parsing and naming of XML documentation selectors. <see cref="GetDefaultPolicy"/> and <see cref="ToSelectorName"/> throw <see cref="ArgumentOutOfRangeException"/> for undefined section values.
/// </summary>
public static class DocSectionMatrix
{
    /// <summary>
    /// Gets the ordered list of all supported XML documentation section kinds, in the order they are defined in <see cref="DocSection"/>.
    /// </summary>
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

    /// <summary>
    /// Returns the <see cref="SectionPolicy"/> that applies by default to <paramref name="section"/> when no explicit policy overrides it. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="section"/> is not a defined <see cref="DocSection"/> value.
    /// </summary>
    /// <param name="section">The documentation section to look up.</param>
    /// <returns>The default <see cref="SectionPolicy"/> for <paramref name="section"/>.</returns>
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

    /// <summary>
    /// Determines whether <paramref name="section"/> is one of the XML documentation section kinds that ReScribe can produce semantically: <c>summary</c>, <c>param</c>, <c>returns</c>, <c>typeparam</c>, or <c>value</c>.
    /// </summary>
    /// <param name="section">The documentation section kind to test.</param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="section"/> is a supported semantic section kind; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsSemanticSupported(DocSection section) => section is
        DocSection.Summary or
        DocSection.Param or
        DocSection.Returns or
        DocSection.TypeParam or
        DocSection.Value;

    /// <summary>
    /// Determines whether <paramref name="section"/> can be emitted under <paramref name="policy"/>. Returns <see langword="true"/> when <paramref name="policy"/> is <see cref="SectionPolicy.Remove"/> or <see cref="SectionPolicy.Ignore"/>, otherwise returns whether <paramref name="section"/> is a semantically supported section kind.
    /// </summary>
    /// <param name="section">The documentation section kind to test.</param>
    /// <param name="policy">The section policy that determines whether unsupported kinds are accepted.</param>
    /// <returns>
    /// <see langword="true"/> if the section is supported under the given policy; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsSupported(DocSection section, SectionPolicy policy) =>
        policy is SectionPolicy.Remove or SectionPolicy.Ignore || IsSemanticSupported(section);

    /// <summary>
    /// Attempts to map a section selector name to its corresponding <see cref="DocSection"/> value using case-insensitive matching. Returns <see langword="false"/> for <see langword="null"/>, empty, or whitespace-only selectors.
    /// </summary>
    /// <param name="selector">
    /// The selector name to resolve, such as <c>summary</c>, <c>param</c>, or <c>seealso</c>. Compared without regard to case.
    /// </param>
    /// <param name="section">
    /// When this method returns, contains the matching <see cref="DocSection"/> value if the selector is recognized; otherwise, the default <see cref="DocSection"/> value.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="selector"/> matches a known section name; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseSelector(string? selector, out DocSection section)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            section = default;
            return false;
        }

        return SelectorMap.TryGetValue(selector, out section);
    }

    /// <summary>
    /// Returns the selector name used in XML documentation tags for <paramref name="section"/>, such as <c>summary</c>, <c>param</c>, or <c>seealso</c>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="section"/> is not a defined <see cref="DocSection"/> value.
    /// </summary>
    /// <param name="section">The documentation section to map to its tag name.</param>
    /// <returns>The lowercase XML tag name corresponding to <paramref name="section"/>.</returns>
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
