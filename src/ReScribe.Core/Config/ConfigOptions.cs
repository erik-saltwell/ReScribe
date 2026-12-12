using ReScribe.Core.Models;

namespace ReScribe.Core.Config;

/// <summary>
/// Abstracts reading of process environment variables so callers can substitute a test double. <see cref="GetEnvironmentVariable"/> returns the value of the named variable, or <see langword="null"/> when it is not set.
/// </summary>
public interface IEnvironmentReader
{
    /// <summary>
    /// Reads the value of the environment variable with the specified name from the current process environment.
    /// </summary>
    /// <param name="name">The name of the environment variable to read.</param>
    /// <returns>
    /// The value of the environment variable, or <see langword="null"/> if the variable is not defined.
    /// </returns>
    string? GetEnvironmentVariable(string name);
}

/// <summary>
/// Reads process environment variables through <see cref="System.Environment.GetEnvironmentVariable(string)"/>, returning <see langword="null"/> for variables that are not set. Use <see cref="Instance"/> for the shared default instance.
/// </summary>
public sealed class SystemEnvironmentReader : IEnvironmentReader
{
    /// <summary>
    /// Provides a shared default <see cref="SystemEnvironmentReader"/> instance that reads environment variables from the current process.
    /// </summary>
    public static SystemEnvironmentReader Instance { get; } = new();

    /// <summary>
    /// Returns the value of the process environment variable named <paramref name="name"/>, or <see langword="null"/> if it is not defined.
    /// </summary>
    /// <param name="name">The name of the environment variable to read.</param>
    /// <returns>
    /// The value of the environment variable, or <see langword="null"/> if the variable is not found.
    /// </returns>
    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);
}

/// <summary>
/// Represents optional command-line overrides for configuration values, where <see langword="null"/> or <see langword="false"/> values indicate that no override is applied. The default instance is available as <see cref="Empty"/>.
/// </summary>
/// <param name="ConfigPath">
/// Path to a configuration file to use, or <see langword="null"/> for no override.
/// </param>
/// <param name="Isolated">
/// Whether isolated mode is requested; <see langword="false"/> applies no override.
/// </param>
/// <param name="MinVisibility">
/// Minimum visibility level override, or <see langword="null"/> for no override.
/// </param>
/// <param name="RequireSelectors">Selectors to require, or <see langword="null"/> for no override.</param>
/// <param name="OptionalSelectors">
/// Selectors to treat as optional, or <see langword="null"/> for no override.
/// </param>
/// <param name="RemoveSelectors">Selectors to remove, or <see langword="null"/> for no override.</param>
/// <param name="IgnoreSelectors">Selectors to ignore, or <see langword="null"/> for no override.</param>
/// <param name="ExcludePatterns">
/// Patterns for paths to exclude, or <see langword="null"/> for no override.
/// </param>
/// <param name="ForceExclude">Whether exclusion is forced; <see langword="false"/> applies no override.</param>
/// <param name="Provider">LLM provider kind override, or <see langword="null"/> for no override.</param>
/// <param name="Model">Model name override, or <see langword="null"/> for no override.</param>
/// <param name="OutputFormat">Output format override, or <see langword="null"/> for no override.</param>
/// <param name="CacheDir">Cache directory override, or <see langword="null"/> for no override.</param>
public sealed record CliConfigOverrides(
    string? ConfigPath = null,
    bool Isolated = false,
    VisibilityLevel? MinVisibility = null,
    IReadOnlyList<string>? RequireSelectors = null,
    IReadOnlyList<string>? OptionalSelectors = null,
    IReadOnlyList<string>? RemoveSelectors = null,
    IReadOnlyList<string>? IgnoreSelectors = null,
    IReadOnlyList<string>? ExcludePatterns = null,
    bool ForceExclude = false,
    LlmProviderKind? Provider = null,
    string? Model = null,
    OutputFormat? OutputFormat = null,
    string? CacheDir = null)
{
    /// <summary>
    /// A shared instance of <see cref="CliConfigOverrides"/> created with all parameters at their defaults, so that no command-line override is applied.
    /// </summary>
    public static CliConfigOverrides Empty { get; } = new();
}

/// <summary>
/// Represents optional LLM configuration settings from a TOML config file, where each setting is a resolved value or <c>null</c> when not specified. <see cref="Empty"/> has all settings unset.
/// </summary>
/// <param name="Provider">The resolved LLM provider kind, or <c>null</c> if not set.</param>
/// <param name="Model">The resolved model name, or <c>null</c> if not set.</param>
/// <param name="Endpoint">The resolved endpoint URI, or <c>null</c> if not set.</param>
/// <param name="ApiKeyEnv">
/// The resolved name of the environment variable holding the API key, or <c>null</c> if not set.
/// </param>
/// <param name="Concurrency">The resolved concurrency level, or <c>null</c> if not set.</param>
/// <param name="MaxRetries">The resolved retry count, or <c>null</c> if not set.</param>
/// <param name="TimeoutSeconds">The resolved timeout in seconds, or <c>null</c> if not set.</param>
public sealed record TomlLlmSection(
    ResolvedValue<LlmProviderKind>? Provider = null,
    ResolvedValue<string>? Model = null,
    ResolvedValue<Uri>? Endpoint = null,
    ResolvedValue<string>? ApiKeyEnv = null,
    ResolvedValue<int>? Concurrency = null,
    ResolvedValue<int>? MaxRetries = null,
    ResolvedValue<int>? TimeoutSeconds = null)
{
    /// <summary>A shared instance of <see cref="TomlLlmSection"/> with all settings unset (<c>null</c>).</summary>
    public static TomlLlmSection Empty { get; } = new();
}

/// <summary>
/// Represents the parsed contents of a TOML configuration file, holding resolved settings for visibility, exclusions, output format, cache directory, LLM options, and per-section policies.
/// </summary>
/// <param name="FilePath">Path of the TOML file from which the configuration was read.</param>
/// <param name="DisplayPath">Path of the configuration file as shown to users.</param>
/// <param name="MinVisibility">
/// Resolved minimum visibility level setting, or <see langword="null"/> when the file does not set it.
/// </param>
/// <param name="Exclude">Resolved exclusion entries from the configuration.</param>
/// <param name="OutputFormat">
/// Resolved output format setting, or <see langword="null"/> when the file does not set it.
/// </param>
/// <param name="CacheDir">
/// Resolved cache directory setting, or <see langword="null"/> when the file does not set it.
/// </param>
/// <param name="Llm">LLM configuration section parsed from the file.</param>
/// <param name="SectionAll">
/// Resolved policy applied to all sections, or <see langword="null"/> when the file does not set it.
/// </param>
/// <param name="Sections">Resolved policies keyed by documentation section.</param>
public sealed record TomlConfigDocument(
    string FilePath,
    string DisplayPath,
    ResolvedValue<VisibilityLevel>? MinVisibility,
    IReadOnlyList<ResolvedValue<string>> Exclude,
    ResolvedValue<OutputFormat>? OutputFormat,
    ResolvedValue<string>? CacheDir,
    TomlLlmSection Llm,
    ResolvedValue<SectionPolicy>? SectionAll,
    IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> Sections);

/// <summary>
/// Represents the resolved LLM configuration, pairing each setting with its resolved value and provenance, and exposes the plain values via <see cref="ToLlmConfig"/>. Credential presence and source are reported separately from the API key value itself.
/// </summary>
/// <param name="Provider">The resolved LLM provider kind, or <see langword="null"/> if unresolved.</param>
/// <param name="Model">The resolved model name, or <see langword="null"/> if unresolved.</param>
/// <param name="Endpoint">The resolved endpoint URI, or <see langword="null"/> if unresolved.</param>
/// <param name="ApiKeyEnv">
/// The resolved name of the environment variable holding the API key, or <see langword="null"/> if unresolved.
/// </param>
/// <param name="ApiKeyPresent">
/// <see langword="true"/> if an API key was found for the configuration; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Concurrency">The resolved maximum concurrency setting.</param>
/// <param name="MaxRetries">The resolved maximum retry count setting.</param>
/// <param name="TimeoutSeconds">The resolved request timeout, in seconds.</param>
/// <param name="ApiKeySource">
/// The source from which the API key was obtained. Defaults to <c>ApiKeySource.None</c>.
/// </param>
/// <param name="CredentialsFilePath">
/// The path of the credentials file consulted for the API key, or <see langword="null"/> if none was used.
/// </param>
public sealed record ResolvedLlmConfig(
    ResolvedValue<LlmProviderKind?> Provider,
    ResolvedValue<string?> Model,
    ResolvedValue<Uri?> Endpoint,
    ResolvedValue<string?> ApiKeyEnv,
    bool ApiKeyPresent,
    ResolvedValue<int> Concurrency,
    ResolvedValue<int> MaxRetries,
    ResolvedValue<int> TimeoutSeconds,
    ApiKeySource ApiKeySource = ApiKeySource.None,
    string? CredentialsFilePath = null)
{
    /// <summary>
    /// Creates an <see cref="ReScribe.Core.Models.LlmConfig"/> from the <see cref="Provider"/>, <see cref="Model"/>, <see cref="Endpoint"/>, <see cref="ApiKeyEnv"/>, <see cref="Concurrency"/>, <see cref="MaxRetries"/>, and <see cref="TimeoutSeconds"/> resolved values of this instance.
    /// </summary>
    /// <returns>
    /// A new <see cref="ReScribe.Core.Models.LlmConfig"/> holding the value of each resolved setting, with unresolved settings carried as <see langword="null"/> or their stored values.
    /// </returns>
    public LlmConfig ToLlmConfig() => new(
        Provider.Value,
        Model.Value,
        Endpoint.Value,
        ApiKeyEnv.Value,
        Concurrency.Value,
        MaxRetries.Value,
        TimeoutSeconds.Value);
}

/// <summary>
/// Immutable resolved project configuration produced from workspace discovery, TOML settings, and command-line overrides, holding the effective values used by a ReScribe run.
/// </summary>
/// <param name="WorkspaceRoot">Absolute path of the workspace root directory used for the run.</param>
/// <param name="TomlConfigPath">
/// Path of the TOML configuration file that contributed to this configuration, or <see langword="null"/> when no file was used.
/// </param>
/// <param name="Isolated">
/// <see langword="true"/> when the run is isolated from the workspace configuration; otherwise <see langword="false"/>.
/// </param>
/// <param name="OutputFormat">Resolved output format together with its provenance.</param>
/// <param name="CacheDir">Resolved cache directory together with its provenance.</param>
/// <param name="Llm">Resolved language model settings.</param>
/// <param name="ExcludePatterns">Resolved exclusion patterns, each carrying its provenance.</param>
/// <param name="ForceExclude">
/// <see langword="true"/> to apply exclusion patterns even to explicitly requested inputs; otherwise <see langword="false"/>.
/// </param>
public sealed record ResolvedProjectConfig(
    string WorkspaceRoot,
    string? TomlConfigPath,
    bool Isolated,
    ResolvedValue<OutputFormat> OutputFormat,
    ResolvedValue<string> CacheDir,
    ResolvedLlmConfig Llm,
    IReadOnlyList<ResolvedValue<string>> ExcludePatterns,
    bool ForceExclude);

/// <summary>
/// Provides static helpers that parse case-insensitive configuration keywords into their corresponding enum or provider values and format those values back to their canonical lowercase keyword strings. The <c>Try</c> parsers return <see langword="false"/> for unrecognized input, while the <c>Format</c> methods throw <see cref="ArgumentOutOfRangeException"/> for undefined enum values.
/// </summary>
public static class ConfigParsingHelpers
{
    /// <summary>
    /// Attempts to map <paramref name="value"/> to a <see cref="ReScribe.Core.Models.VisibilityLevel"/> by matching <c>public</c>, <c>internal</c>, or <c>private</c> using ordinal case-insensitive comparison, with no trimming applied. Returns <see langword="false"/> for any other text.
    /// </summary>
    /// <param name="value">The visibility name to parse. Matching ignores case but does not trim whitespace.</param>
    /// <param name="level">
    /// When this method returns, contains the matching visibility level, or the default value if no match is found.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> matches a supported visibility name; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseVisibility(string value, out VisibilityLevel level)
    {
        if (value.Equals("public", StringComparison.OrdinalIgnoreCase))
        {
            level = VisibilityLevel.Public;
            return true;
        }

        if (value.Equals("internal", StringComparison.OrdinalIgnoreCase))
        {
            level = VisibilityLevel.Internal;
            return true;
        }

        if (value.Equals("private", StringComparison.OrdinalIgnoreCase))
        {
            level = VisibilityLevel.Private;
            return true;
        }

        level = default;
        return false;
    }

    /// <summary>
    /// Returns the lowercase display name for <paramref name="level"/> as <c>public</c>, <c>internal</c>, or <c>private</c>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="level"/> is not a defined <see cref="VisibilityLevel"/> value.
    /// </summary>
    /// <param name="level">The visibility level to format.</param>
    /// <returns>
    /// The lowercase keyword for <paramref name="level"/>: <c>public</c>, <c>internal</c>, or <c>private</c>.
    /// </returns>
    public static string FormatVisibility(VisibilityLevel level) => level switch
    {
        VisibilityLevel.Public => "public",
        VisibilityLevel.Internal => "internal",
        VisibilityLevel.Private => "private",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

    /// <summary>
    /// Attempts to map <paramref name="value"/> to a <see cref="ReScribe.Core.Models.SectionPolicy"/> by matching the case-insensitive names <c>required</c>, <c>optional</c>, <c>remove</c>, or <c>ignore</c>.
    /// </summary>
    /// <param name="value">
    /// The section policy name to parse. Matching ignores case and does not trim whitespace.
    /// </param>
    /// <param name="policy">
    /// When this method returns <see langword="true"/>, the matching <see cref="ReScribe.Core.Models.SectionPolicy"/> value; otherwise, the default value of <see cref="ReScribe.Core.Models.SectionPolicy"/>.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> matches a supported policy name; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseSectionPolicy(string value, out SectionPolicy policy)
    {
        if (value.Equals("required", StringComparison.OrdinalIgnoreCase))
        {
            policy = SectionPolicy.Required;
            return true;
        }

        if (value.Equals("optional", StringComparison.OrdinalIgnoreCase))
        {
            policy = SectionPolicy.Optional;
            return true;
        }

        if (value.Equals("remove", StringComparison.OrdinalIgnoreCase))
        {
            policy = SectionPolicy.Remove;
            return true;
        }

        if (value.Equals("ignore", StringComparison.OrdinalIgnoreCase))
        {
            policy = SectionPolicy.Ignore;
            return true;
        }

        policy = default;
        return false;
    }

    /// <summary>
    /// Returns the lowercase configuration token for <paramref name="policy"/>: <c>required</c>, <c>optional</c>, <c>remove</c>, or <c>ignore</c>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="policy"/> is not a defined <see cref="ReScribe.Core.Models.SectionPolicy"/> value.
    /// </summary>
    /// <param name="policy">The section policy to format.</param>
    /// <returns>The lowercase token that corresponds to <paramref name="policy"/>.</returns>
    public static string FormatSectionPolicy(SectionPolicy policy) => policy switch
    {
        SectionPolicy.Required => "required",
        SectionPolicy.Optional => "optional",
        SectionPolicy.Remove => "remove",
        SectionPolicy.Ignore => "ignore",
        _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, null)
    };

    /// <summary>
    /// Parses <paramref name="value"/> as an output format name, matching <c>concise</c>, <c>full</c>, and <c>json</c> case-insensitively, and reports whether a match was found.
    /// </summary>
    /// <param name="value">The format name to parse.</param>
    /// <param name="format">
    /// When this method returns, contains the matching <see cref="OutputFormat"/> value, or the default value if no match is found.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> matches a known format name; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseOutputFormat(string value, out OutputFormat format)
    {
        if (value.Equals("concise", StringComparison.OrdinalIgnoreCase))
        {
            format = OutputFormat.Concise;
            return true;
        }

        if (value.Equals("full", StringComparison.OrdinalIgnoreCase))
        {
            format = OutputFormat.Full;
            return true;
        }

        if (value.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            format = OutputFormat.Json;
            return true;
        }

        format = default;
        return false;
    }

    /// <summary>
    /// Returns the lowercase configuration token for <paramref name="format"/>: <c>concise</c>, <c>full</c>, or <c>json</c>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="format"/> is not a defined <see cref="OutputFormat"/> value.
    /// </summary>
    /// <param name="format">The output format to convert to its configuration token.</param>
    /// <returns>The lowercase token that identifies <paramref name="format"/> in configuration.</returns>
    public static string FormatOutputFormat(OutputFormat format) => format switch
    {
        OutputFormat.Concise => "concise",
        OutputFormat.Full => "full",
        OutputFormat.Json => "json",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };

    /// <summary>
    /// Parses <paramref name="value"/> case-insensitively as <c>auto</c>, <c>always</c>, or <c>never</c> and maps it to the corresponding <see cref="ReScribe.Core.Models.ColorMode"/> value. Returns <see langword="false"/> for any other text, without trimming whitespace.
    /// </summary>
    /// <param name="value">The text to parse. Must not be <see langword="null"/>.</param>
    /// <param name="mode">
    /// When this method returns, contains the matched <see cref="ReScribe.Core.Models.ColorMode"/> value, or the default value if parsing fails.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> matches a supported mode name; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseColorMode(string value, out ColorMode mode)
    {
        if (value.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            mode = ColorMode.Auto;
            return true;
        }

        if (value.Equals("always", StringComparison.OrdinalIgnoreCase))
        {
            mode = ColorMode.Always;
            return true;
        }

        if (value.Equals("never", StringComparison.OrdinalIgnoreCase))
        {
            mode = ColorMode.Never;
            return true;
        }

        mode = default;
        return false;
    }

    /// <summary>
    /// Attempts to map <paramref name="value"/> to a supported <see cref="ReScribe.Core.Models.LlmProviderKind"/> using a case-insensitive comparison against the names <c>openai</c>, <c>anthropic</c>, <c>gemini</c>, <c>azure-openai</c>, and <c>openai-compatible</c>. Returns <see langword="false"/> for any other value, including values with surrounding whitespace.
    /// </summary>
    /// <param name="value">
    /// The provider name to parse. Matching is ordinal and ignores case, and no trimming is applied.
    /// </param>
    /// <param name="provider">
    /// When this method returns, contains the matching provider kind if the name is recognized; otherwise, contains the default <see cref="ReScribe.Core.Models.LlmProviderKind"/> value.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="value"/> matches a supported provider name; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseProvider(string value, out LlmProviderKind provider)
    {
        if (value.Equals("openai", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProviderKind.OpenAi;
            return true;
        }

        if (value.Equals("anthropic", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProviderKind.Anthropic;
            return true;
        }

        if (value.Equals("gemini", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProviderKind.Gemini;
            return true;
        }

        if (value.Equals("azure-openai", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProviderKind.AzureOpenAi;
            return true;
        }

        if (value.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProviderKind.OpenAiCompatible;
            return true;
        }

        provider = default;
        return false;
    }

    /// <summary>
    /// Returns the canonical lowercase configuration identifier for <paramref name="provider"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="provider"/> is not a defined <see cref="LlmProviderKind"/> value.
    /// </summary>
    /// <param name="provider">The LLM provider kind to format.</param>
    /// <returns>
    /// The configuration identifier for <paramref name="provider"/>: <c>openai</c>, <c>anthropic</c>, <c>gemini</c>, <c>azure-openai</c>, or <c>openai-compatible</c>.
    /// </returns>
    public static string FormatProvider(LlmProviderKind provider) => provider switch
    {
        LlmProviderKind.OpenAi => "openai",
        LlmProviderKind.Anthropic => "anthropic",
        LlmProviderKind.Gemini => "gemini",
        LlmProviderKind.AzureOpenAi => "azure-openai",
        LlmProviderKind.OpenAiCompatible => "openai-compatible",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null)
    };

    /// <summary>
    /// Returns the environment variable name that holds the default API key for <paramref name="provider"/>, or <see langword="null"/> when <paramref name="provider"/> is <see langword="null"/> or does not use a default key variable. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="provider"/> has an unrecognized value.
    /// </summary>
    /// <param name="provider">The LLM provider to look up, or <see langword="null"/> for no provider.</param>
    /// <returns>
    /// The name of the default API key environment variable, or <see langword="null"/> if none applies.
    /// </returns>
    public static string? GetDefaultApiKeyEnv(LlmProviderKind? provider) => provider switch
    {
        LlmProviderKind.OpenAi => "OPENAI_API_KEY",
        LlmProviderKind.Anthropic => "ANTHROPIC_API_KEY",
        LlmProviderKind.Gemini => "GEMINI_API_KEY",
        LlmProviderKind.AzureOpenAi => "AZURE_OPENAI_API_KEY",
        LlmProviderKind.OpenAiCompatible => null,
        null => null,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null)
    };

    /// <summary>
    /// Returns <paramref name="fullPath"/> as an absolute path with forward slashes, expressed relative to <paramref name="workspaceRoot"/> when that root is provided and the path lies within it.
    /// </summary>
    /// <param name="fullPath">The path to format. It is resolved to an absolute path before formatting.</param>
    /// <param name="workspaceRoot">
    /// The optional root directory. When <see langword="null"/> or empty, or when <paramref name="fullPath"/> resolves outside this root (relative path starting with '..' or rooted), the absolute path is returned instead.
    /// </param>
    /// <returns>
    /// The root-relative path, or the absolute path when no relative form applies, using '/' as the separator.
    /// </returns>
    public static string FormatDisplayPath(string fullPath, string? workspaceRoot)
    {
        var normalizedFull = Path.GetFullPath(fullPath);
        if (!string.IsNullOrEmpty(workspaceRoot))
        {
            var normalizedRoot = Path.GetFullPath(workspaceRoot);
            var relative = Path.GetRelativePath(normalizedRoot, normalizedFull);
            if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            {
                return relative.Replace('\\', '/');
            }
        }

        return normalizedFull.Replace('\\', '/');
    }
}
