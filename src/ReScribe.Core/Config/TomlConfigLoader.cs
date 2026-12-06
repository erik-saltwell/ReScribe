using ReScribe.Core.Models;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace ReScribe.Core.Config;

public sealed class TomlConfigLoader
{
    public const string DefaultFileName = "rescribe.toml";

    public string? DiscoverConfigFile(string startDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        var current = new DirectoryInfo(Path.GetFullPath(startDirectory));
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, DefaultFileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }

    public TomlConfigDocument? Load(string startDirectory, string? explicitConfigPath, bool isolated, string? workspaceRoot = null)
    {
        if (isolated && !string.IsNullOrWhiteSpace(explicitConfigPath))
        {
            throw new ConfigurationException("Cannot combine '--config' with '--isolated'.");
        }

        if (isolated)
        {
            return null;
        }

        string? configPath;
        if (!string.IsNullOrWhiteSpace(explicitConfigPath))
        {
            configPath = Path.IsPathRooted(explicitConfigPath)
                ? Path.GetFullPath(explicitConfigPath)
                : Path.GetFullPath(explicitConfigPath, startDirectory);

            if (!File.Exists(configPath))
            {
                throw new ConfigurationException($"Configuration file not found: '{configPath}'.", configPath);
            }
        }
        else
        {
            configPath = DiscoverConfigFile(startDirectory);
            if (configPath is null)
            {
                return null;
            }
        }

        var content = File.ReadAllText(configPath);
        var displayPath = ConfigParsingHelpers.FormatDisplayPath(configPath, workspaceRoot ?? Path.GetDirectoryName(configPath));
        return Parse(content, configPath, displayPath);
    }

    public TomlConfigDocument Parse(string tomlContent, string filePath, string? displayPath = null)
    {
        ArgumentNullException.ThrowIfNull(tomlContent);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var effectiveDisplayPath = displayPath ?? Path.GetFileName(filePath);
        var doc = SyntaxParser.Parse(tomlContent, filePath, validate: true);

        if (doc.HasErrors)
        {
            var firstError = doc.Diagnostics.FirstOrDefault(d => d.Kind == DiagnosticMessageKind.Error)
                ?? doc.Diagnostics[0];
            var line = firstError.Span.Start.Line + 1;
            throw new ConfigurationException(
                $"Invalid TOML syntax: {firstError.Message}",
                effectiveDisplayPath,
                line);
        }

        var state = new ParseAccumulator(effectiveDisplayPath);

        foreach (var kv in doc.KeyValues)
        {
            ProcessEntry(state, prefix: [], kv);
        }

        foreach (var table in doc.Tables)
        {
            if (table is TableArraySyntax)
            {
                var tableName = FormatKey(table.Name);
                throw new ConfigurationException(
                    $"Unknown table array '[[{tableName}]]' in '{DefaultFileName}'.",
                    effectiveDisplayPath,
                    GetLine(table));
            }

            if (table.Name is null)
            {
                continue;
            }

            var tableParts = ExtractKeyParts(table.Name);
            ValidateTableHeader(tableParts, effectiveDisplayPath, GetLine(table));

            foreach (var kv in table.Items)
            {
                ProcessEntry(state, tableParts, kv);
            }
        }

        return state.Build(Path.GetFullPath(filePath));
    }

    private static void ValidateTableHeader(IReadOnlyList<string> tableParts, string displayPath, int line)
    {
        if (tableParts.Count == 1 && tableParts[0] is "llm" or "sections")
        {
            return;
        }

        throw new ConfigurationException(
            $"Unknown table '[{string.Join('.', tableParts)}]' in '{DefaultFileName}'. Allowed tables are [llm] and [sections].",
            displayPath,
            line);
    }

    private static void ProcessEntry(ParseAccumulator state, IReadOnlyList<string> prefix, KeyValueSyntax kv)
    {
        if (kv.Key is null || kv.Value is null)
        {
            return;
        }

        var parts = new List<string>(prefix.Count + 2);
        parts.AddRange(prefix);
        parts.AddRange(ExtractKeyParts(kv.Key));
        var line = GetLine(kv);

        if (kv.Value is InlineTableSyntax inlineTable)
        {
            if (parts.Count == 1 && parts[0] is "llm" or "sections")
            {
                foreach (var item in inlineTable.Items)
                {
                    if (item.KeyValue is not null)
                    {
                        ProcessEntry(state, parts, item.KeyValue);
                    }
                }

                return;
            }

            throw new ConfigurationException(
                $"Unknown table or key '{string.Join('.', parts)}' in '{DefaultFileName}'.",
                state.DisplayPath,
                line);
        }

        var origin = new ConfigOrigin(ConfigLayer.Toml, state.DisplayPath, line);

        if (parts.Count == 1)
        {
            ProcessTopLevelKey(state, parts[0], kv.Value, origin, line);
            return;
        }

        if (parts.Count == 2 && parts[0] == "llm")
        {
            ProcessLlmKey(state, parts[1], kv.Value, origin, line);
            return;
        }

        if (parts.Count == 2 && parts[0] == "sections")
        {
            ProcessSectionKey(state, parts[1], kv.Value, origin, line);
            return;
        }

        throw new ConfigurationException(
            $"Unknown configuration key '{string.Join('.', parts)}' in '{DefaultFileName}'.",
            state.DisplayPath,
            line);
    }

    private static void ProcessTopLevelKey(
        ParseAccumulator state,
        string key,
        ValueSyntax value,
        ConfigOrigin origin,
        int line)
    {
        switch (key)
        {
            case "min_visibility":
            {
                var raw = ExpectString(value, key, state.DisplayPath, line);
                if (!ConfigParsingHelpers.TryParseVisibility(raw, out var visibility))
                {
                    throw new ConfigurationException(
                        $"Invalid value '{raw}' for 'min_visibility'. Expected one of: public, internal, private.",
                        state.DisplayPath,
                        line);
                }

                state.MinVisibility = new ResolvedValue<VisibilityLevel>(visibility, origin);
                return;
            }

            case "exclude":
            {
                if (value is not ArraySyntax array)
                {
                    throw new ConfigurationException(
                        "Key 'exclude' must be an array of glob strings.",
                        state.DisplayPath,
                        line);
                }

                foreach (var item in array.Items)
                {
                    var itemLine = item.Value is not null ? GetLine(item.Value) : line;
                    var pattern = ExpectString(item.Value, "exclude", state.DisplayPath, itemLine);
                    ValidateExcludePattern(pattern, state.DisplayPath, itemLine);
                    var itemOrigin = new ConfigOrigin(ConfigLayer.Toml, state.DisplayPath, itemLine);
                    state.Exclude.Add(new ResolvedValue<string>(pattern, itemOrigin));
                }

                return;
            }

            case "output_format":
            {
                var raw = ExpectString(value, key, state.DisplayPath, line);
                if (!ConfigParsingHelpers.TryParseOutputFormat(raw, out var format))
                {
                    throw new ConfigurationException(
                        $"Invalid value '{raw}' for 'output_format'. Expected one of: concise, full, json.",
                        state.DisplayPath,
                        line);
                }

                state.OutputFormat = new ResolvedValue<OutputFormat>(format, origin);
                return;
            }

            case "cache_dir":
            {
                var raw = ExpectString(value, key, state.DisplayPath, line);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    throw new ConfigurationException(
                        "Key 'cache_dir' must be a non-empty path.",
                        state.DisplayPath,
                        line);
                }

                state.CacheDir = new ResolvedValue<string>(raw, origin);
                return;
            }

            default:
                throw new ConfigurationException(
                    $"Unknown configuration key '{key}' in '{DefaultFileName}'.",
                    state.DisplayPath,
                    line);
        }
    }

    private static void ProcessLlmKey(
        ParseAccumulator state,
        string key,
        ValueSyntax value,
        ConfigOrigin origin,
        int line)
    {
        switch (key)
        {
            case "provider":
            {
                var raw = ExpectString(value, "llm.provider", state.DisplayPath, line);
                if (!ConfigParsingHelpers.TryParseProvider(raw, out var provider))
                {
                    throw new ConfigurationException(
                        $"Invalid value '{raw}' for 'llm.provider'. Expected one of: openai, anthropic, gemini, azure-openai, openai-compatible.",
                        state.DisplayPath,
                        line);
                }

                state.Provider = new ResolvedValue<LlmProviderKind>(provider, origin);
                return;
            }

            case "model":
            {
                var raw = ExpectString(value, "llm.model", state.DisplayPath, line);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    throw new ConfigurationException(
                        "Key 'llm.model' must be a non-empty string.",
                        state.DisplayPath,
                        line);
                }

                state.Model = new ResolvedValue<string>(raw, origin);
                return;
            }

            case "endpoint":
            {
                var raw = ExpectString(value, "llm.endpoint", state.DisplayPath, line);
                if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new ConfigurationException(
                        $"Invalid value '{raw}' for 'llm.endpoint'. Expected an absolute http:// or https:// URI.",
                        state.DisplayPath,
                        line);
                }

                state.Endpoint = new ResolvedValue<Uri>(uri, origin);
                return;
            }

            case "api_key_env":
            {
                var raw = ExpectString(value, "llm.api_key_env", state.DisplayPath, line);
                if (string.IsNullOrWhiteSpace(raw) || raw.Any(char.IsWhiteSpace) || raw.Contains('='))
                {
                    throw new ConfigurationException(
                        $"Invalid value '{raw}' for 'llm.api_key_env'. Specify an environment variable name only (never a raw API key).",
                        state.DisplayPath,
                        line);
                }

                state.ApiKeyEnv = new ResolvedValue<string>(raw, origin);
                return;
            }

            case "concurrency":
            {
                var number = ExpectIntInRange(value, "llm.concurrency", 1, 32, state.DisplayPath, line);
                state.Concurrency = new ResolvedValue<int>(number, origin);
                return;
            }

            case "max_retries":
            {
                var number = ExpectIntInRange(value, "llm.max_retries", 0, 10, state.DisplayPath, line);
                state.MaxRetries = new ResolvedValue<int>(number, origin);
                return;
            }

            case "timeout_seconds":
            {
                var number = ExpectIntInRange(value, "llm.timeout_seconds", 5, 600, state.DisplayPath, line);
                state.TimeoutSeconds = new ResolvedValue<int>(number, origin);
                return;
            }

            default:
                throw new ConfigurationException(
                    $"Unknown configuration key 'llm.{key}' in '{DefaultFileName}'.",
                    state.DisplayPath,
                    line);
        }
    }

    private static void ProcessSectionKey(
        ParseAccumulator state,
        string key,
        ValueSyntax value,
        ConfigOrigin origin,
        int line)
    {
        var raw = ExpectString(value, $"sections.{key}", state.DisplayPath, line);
        if (!ConfigParsingHelpers.TryParseSectionPolicy(raw, out var policy))
        {
            throw new ConfigurationException(
                $"Invalid section policy '{raw}' for 'sections.{key}'. Expected one of: required, optional, remove, ignore.",
                state.DisplayPath,
                line);
        }

        if (key == "all")
        {
            state.SectionAll = new ResolvedValue<SectionPolicy>(policy, origin);
            return;
        }

        // TOML keys are case-sensitive in V1 schema: must match canonical lowercase selector name.
        if (!DocSectionMatrix.TryParseSelector(key, out var section) ||
            !string.Equals(key, DocSectionMatrix.ToSelectorName(section), StringComparison.Ordinal))
        {
            throw new ConfigurationException(
                $"Unknown section selector '{key}' in '[sections]'. Valid selectors are: all, {string.Join(", ", DocSectionMatrix.AllSections.Select(DocSectionMatrix.ToSelectorName))}.",
                state.DisplayPath,
                line);
        }

        state.Sections[section] = new ResolvedValue<SectionPolicy>(policy, origin);
    }

    internal static void ValidateExcludePattern(string pattern, string? filePath, int? line)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            throw new ConfigurationException("Exclusion pattern must not be empty.", filePath, line);
        }

        if (pattern.TrimStart().StartsWith('!'))
        {
            throw new ConfigurationException(
                $"Negated exclusion pattern '{pattern}' ('!') is not supported in V1 exclude lists.",
                filePath,
                line);
        }
    }

    private static string ExpectString(ValueSyntax? value, string keyName, string displayPath, int line)
    {
        if (value is StringValueSyntax str && str.Value is not null)
        {
            return str.Value;
        }

        throw new ConfigurationException(
            $"Key '{keyName}' must be a string.",
            displayPath,
            line);
    }

    private static int ExpectIntInRange(
        ValueSyntax? value,
        string keyName,
        int min,
        int max,
        string displayPath,
        int line)
    {
        if (value is not IntegerValueSyntax intVal)
        {
            throw new ConfigurationException(
                $"Key '{keyName}' must be an integer between {min} and {max}.",
                displayPath,
                line);
        }

        if (intVal.Value < min || intVal.Value > max)
        {
            throw new ConfigurationException(
                $"Value {intVal.Value} for '{keyName}' is out of range ({min}..{max}).",
                displayPath,
                line);
        }

        return (int)intVal.Value;
    }

    private static List<string> ExtractKeyParts(KeySyntax key)
    {
        var parts = new List<string>();
        if (key.Key is not null)
        {
            parts.Add(ExtractBareOrStringKey(key.Key));
        }

        foreach (var dotItem in key.DotKeys)
        {
            if (dotItem.Key is not null)
            {
                parts.Add(ExtractBareOrStringKey(dotItem.Key));
            }
        }

        return parts;
    }

    private static string ExtractBareOrStringKey(BareKeyOrStringValueSyntax node) => node switch
    {
        BareKeySyntax bare => bare.Key?.Text ?? string.Empty,
        StringValueSyntax str => str.Value ?? string.Empty,
        _ => node.ToString().Trim()
    };

    private static string FormatKey(KeySyntax? key) =>
        key is null ? string.Empty : string.Join('.', ExtractKeyParts(key));

    private static int GetLine(SyntaxNodeBase node) => node.Span.Start.Line + 1;

    private sealed class ParseAccumulator(string displayPath)
    {
        public string DisplayPath { get; } = displayPath;
        public ResolvedValue<VisibilityLevel>? MinVisibility { get; set; }
        public List<ResolvedValue<string>> Exclude { get; } = [];
        public ResolvedValue<OutputFormat>? OutputFormat { get; set; }
        public ResolvedValue<string>? CacheDir { get; set; }
        public ResolvedValue<LlmProviderKind>? Provider { get; set; }
        public ResolvedValue<string>? Model { get; set; }
        public ResolvedValue<Uri>? Endpoint { get; set; }
        public ResolvedValue<string>? ApiKeyEnv { get; set; }
        public ResolvedValue<int>? Concurrency { get; set; }
        public ResolvedValue<int>? MaxRetries { get; set; }
        public ResolvedValue<int>? TimeoutSeconds { get; set; }
        public ResolvedValue<SectionPolicy>? SectionAll { get; set; }
        public Dictionary<DocSection, ResolvedValue<SectionPolicy>> Sections { get; } = [];

        public TomlConfigDocument Build(string fullPath) => new(
            FilePath: fullPath,
            DisplayPath: DisplayPath,
            MinVisibility: MinVisibility,
            Exclude: Exclude,
            OutputFormat: OutputFormat,
            CacheDir: CacheDir,
            Llm: new TomlLlmSection(Provider, Model, Endpoint, ApiKeyEnv, Concurrency, MaxRetries, TimeoutSeconds),
            SectionAll: SectionAll,
            Sections: Sections);
    }
}
