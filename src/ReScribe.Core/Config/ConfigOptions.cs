using ReScribe.Core.Models;

namespace ReScribe.Core.Config;

public interface IEnvironmentReader
{
    string? GetEnvironmentVariable(string name);
}

public sealed class SystemEnvironmentReader : IEnvironmentReader
{
    public static SystemEnvironmentReader Instance { get; } = new();

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);
}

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
    public static CliConfigOverrides Empty { get; } = new();
}

public sealed record TomlLlmSection(
    ResolvedValue<LlmProviderKind>? Provider = null,
    ResolvedValue<string>? Model = null,
    ResolvedValue<Uri>? Endpoint = null,
    ResolvedValue<string>? ApiKeyEnv = null,
    ResolvedValue<int>? Concurrency = null,
    ResolvedValue<int>? MaxRetries = null,
    ResolvedValue<int>? TimeoutSeconds = null)
{
    public static TomlLlmSection Empty { get; } = new();
}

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
    public LlmConfig ToLlmConfig() => new(
        Provider.Value,
        Model.Value,
        Endpoint.Value,
        ApiKeyEnv.Value,
        Concurrency.Value,
        MaxRetries.Value,
        TimeoutSeconds.Value);
}

public sealed record ResolvedProjectConfig(
    string WorkspaceRoot,
    string? TomlConfigPath,
    bool Isolated,
    ResolvedValue<OutputFormat> OutputFormat,
    ResolvedValue<string> CacheDir,
    ResolvedLlmConfig Llm,
    IReadOnlyList<ResolvedValue<string>> ExcludePatterns,
    bool ForceExclude);

public static class ConfigParsingHelpers
{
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

    public static string FormatVisibility(VisibilityLevel level) => level switch
    {
        VisibilityLevel.Public => "public",
        VisibilityLevel.Internal => "internal",
        VisibilityLevel.Private => "private",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null)
    };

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

    public static string FormatSectionPolicy(SectionPolicy policy) => policy switch
    {
        SectionPolicy.Required => "required",
        SectionPolicy.Optional => "optional",
        SectionPolicy.Remove => "remove",
        SectionPolicy.Ignore => "ignore",
        _ => throw new ArgumentOutOfRangeException(nameof(policy), policy, null)
    };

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

    public static string FormatOutputFormat(OutputFormat format) => format switch
    {
        OutputFormat.Concise => "concise",
        OutputFormat.Full => "full",
        OutputFormat.Json => "json",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null)
    };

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

    public static string FormatProvider(LlmProviderKind provider) => provider switch
    {
        LlmProviderKind.OpenAi => "openai",
        LlmProviderKind.Anthropic => "anthropic",
        LlmProviderKind.Gemini => "gemini",
        LlmProviderKind.AzureOpenAi => "azure-openai",
        LlmProviderKind.OpenAiCompatible => "openai-compatible",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null)
    };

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
