using ReScribe.Core.Models;

namespace ReScribe.Core.Config;

public sealed class ConfigResolver
{
    public const string DefaultCacheDirRelative = ".rescribe/cache";
    public const int DefaultConcurrency = 6;
    public const int DefaultMaxRetries = 3;
    public const int DefaultTimeoutSeconds = 60;

    private readonly TomlConfigDocument? _toml;
    private readonly EditorConfigResolver _editorConfigResolver;
    private readonly CliConfigOverrides _cli;
    private readonly SectionPolicy? _cliSectionAll;
    private readonly IReadOnlyDictionary<DocSection, SectionPolicy> _cliSectionExplicit;
    private readonly ResolvedValue<VisibilityLevel> _postTomlMinVisibility;
    private readonly IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> _postTomlSections;

    private ConfigResolver(
        ResolvedProjectConfig projectConfig,
        TomlConfigDocument? toml,
        EditorConfigResolver editorConfigResolver,
        CliConfigOverrides cli,
        SectionPolicy? cliSectionAll,
        IReadOnlyDictionary<DocSection, SectionPolicy> cliSectionExplicit,
        ResolvedValue<VisibilityLevel> postTomlMinVisibility,
        IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> postTomlSections)
    {
        ProjectConfig = projectConfig;
        _toml = toml;
        _editorConfigResolver = editorConfigResolver;
        _cli = cli;
        _cliSectionAll = cliSectionAll;
        _cliSectionExplicit = cliSectionExplicit;
        _postTomlMinVisibility = postTomlMinVisibility;
        _postTomlSections = postTomlSections;
    }

    public ResolvedProjectConfig ProjectConfig { get; }

    public static ConfigResolver Create(
        string workingDirectory,
        CliConfigOverrides? cliOverrides = null,
        IEnvironmentReader? environmentReader = null,
        string? discoveryStartDirectory = null,
        ICredentialsStore? credentialsStore = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        var cli = cliOverrides ?? CliConfigOverrides.Empty;
        var env = environmentReader ?? SystemEnvironmentReader.Instance;
        var creds = credentialsStore ??
                    (ReferenceEquals(env, SystemEnvironmentReader.Instance)
                        ? FileCredentialsStore.CreateDefault(env: env)
                        : EmptyCredentialsStore.Instance);
        var fullWorkingDir = Path.GetFullPath(workingDirectory);
        var startDir = string.IsNullOrWhiteSpace(discoveryStartDirectory)
            ? fullWorkingDir
            : Path.GetFullPath(discoveryStartDirectory);

        // 1. Validate CLI section options and exclude patterns first so CLI errors fail immediately.
        var (cliSectionAll, cliSectionExplicit) = ParseCliSectionPolicies(cli);

        var cliExcludes = new List<ResolvedValue<string>>();
        if (cli.ExcludePatterns is not null)
        {
            foreach (var pattern in cli.ExcludePatterns)
            {
                TomlConfigLoader.ValidateExcludePattern(pattern, filePath: null, line: null);
                cliExcludes.Add(new ResolvedValue<string>(pattern, ConfigOrigin.Cli));
            }
        }

        // 2. Discover and parse rescribe.toml (unless --isolated).
        var tomlLoader = new TomlConfigLoader();
        var toml = tomlLoader.Load(startDir, cli.ConfigPath, cli.Isolated, workspaceRoot: null);

        var workspaceRoot = toml is not null && string.IsNullOrWhiteSpace(cli.ConfigPath)
            ? Path.GetDirectoryName(toml.FilePath) ?? fullWorkingDir
            : fullWorkingDir;

        // Re-anchor TOML display path against workspaceRoot when --config was explicit.
        if (toml is not null && !string.IsNullOrWhiteSpace(cli.ConfigPath))
        {
            var anchoredDisplay = ConfigParsingHelpers.FormatDisplayPath(toml.FilePath, workspaceRoot);
            if (!string.Equals(anchoredDisplay, toml.DisplayPath, StringComparison.Ordinal))
            {
                var content = File.ReadAllText(toml.FilePath);
                toml = tomlLoader.Parse(content, toml.FilePath, anchoredDisplay);
            }
        }

        // 3. Resolve workspace/project-wide settings.
        var outputFormat = cli.OutputFormat is not null
            ? new ResolvedValue<OutputFormat>(cli.OutputFormat.Value, ConfigOrigin.Cli)
            : toml?.OutputFormat ?? new ResolvedValue<OutputFormat>(OutputFormat.Concise, ConfigOrigin.Default);

        var cacheDir = ResolveCacheDir(cli.CacheDir, toml, fullWorkingDir, workspaceRoot);
        var llm = ResolveLlmConfig(cli, toml, env, creds);

        var excludes = new List<ResolvedValue<string>>();
        if (toml is not null)
        {
            excludes.AddRange(toml.Exclude);
        }

        excludes.AddRange(cliExcludes);

        var projectConfig = new ResolvedProjectConfig(
            WorkspaceRoot: workspaceRoot,
            TomlConfigPath: toml?.FilePath,
            Isolated: cli.Isolated,
            OutputFormat: outputFormat,
            CacheDir: cacheDir,
            Llm: llm,
            ExcludePatterns: excludes,
            ForceExclude: cli.ForceExclude);

        // 4. Compute post-TOML baseline for min_visibility and the 9 section policies.
        var postTomlMinVis = toml?.MinVisibility
            ?? new ResolvedValue<VisibilityLevel>(VisibilityLevel.Internal, ConfigOrigin.Default);

        var postTomlSections = new Dictionary<DocSection, ResolvedValue<SectionPolicy>>(DocSectionMatrix.AllSections.Count);
        foreach (var section in DocSectionMatrix.AllSections)
        {
            postTomlSections[section] = new ResolvedValue<SectionPolicy>(
                DocSectionMatrix.GetDefaultPolicy(section),
                ConfigOrigin.Default);
        }

        if (toml is not null)
        {
            if (toml.SectionAll is not null)
            {
                foreach (var section in DocSectionMatrix.AllSections)
                {
                    postTomlSections[section] = toml.SectionAll;
                }
            }

            foreach (var (section, value) in toml.Sections)
            {
                postTomlSections[section] = value;
            }
        }

        return new ConfigResolver(
            projectConfig,
            toml,
            new EditorConfigResolver(),
            cli,
            cliSectionAll,
            cliSectionExplicit,
            postTomlMinVis,
            postTomlSections);
    }

    public ResolvedFileConfig ResolveForFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullFilePath = Path.GetFullPath(filePath);
        var minVisibility = _postTomlMinVisibility;
        Dictionary<DocSection, ResolvedValue<SectionPolicy>> sections;

        if (!_cli.Isolated)
        {
            (minVisibility, sections) = _editorConfigResolver.ApplyForFile(
                fullFilePath,
                ProjectConfig.WorkspaceRoot,
                _postTomlMinVisibility,
                _postTomlSections);
        }
        else
        {
            sections = new Dictionary<DocSection, ResolvedValue<SectionPolicy>>(_postTomlSections);
        }

        ApplyCliLayer(ref minVisibility, sections);
        ValidateEffectiveSectionMatrix(sections, fullFilePath);

        return new ResolvedFileConfig(fullFilePath, minVisibility, sections);
    }

    public ResolvedFileConfig ResolveBaseline()
    {
        var minVisibility = _postTomlMinVisibility;
        var sections = new Dictionary<DocSection, ResolvedValue<SectionPolicy>>(_postTomlSections);

        ApplyCliLayer(ref minVisibility, sections);
        ValidateEffectiveSectionMatrix(sections, filePath: null);

        return new ResolvedFileConfig(ProjectConfig.WorkspaceRoot, minVisibility, sections);
    }

    /// <summary>
    /// Validates that an LLM provider, model, and required API key environment variable are available
    /// before sending any code to an external endpoint.
    /// </summary>
    public void ValidateLlmReadyForAnalysis()
    {
        var llm = ProjectConfig.Llm;

        if (llm.Provider.Value is null)
        {
            throw new ConfigurationException(
                "No LLM provider configured. Configure '[llm].provider' in rescribe.toml or pass '--provider NAME'.");
        }

        if (string.IsNullOrWhiteSpace(llm.Model.Value))
        {
            throw new ConfigurationException(
                "No LLM model configured. Configure '[llm].model' in rescribe.toml or pass '--model NAME'.");
        }

        var provider = llm.Provider.Value.Value;
        if (provider is LlmProviderKind.AzureOpenAi or LlmProviderKind.OpenAiCompatible && llm.Endpoint.Value is null)
        {
            throw new ConfigurationException(
                $"Provider '{ConfigParsingHelpers.FormatProvider(provider)}' requires '[llm].endpoint' to be configured.");
        }

        // Standard cloud providers require their API key env var to be populated; openai-compatible only
        // requires it if api_key_env was explicitly configured.
        var requiresApiKey = provider != LlmProviderKind.OpenAiCompatible ||
                             llm.ApiKeyEnv.Origin.Layer != ConfigLayer.Default;

        if (requiresApiKey && !llm.ApiKeyPresent)
        {
            var provName = ConfigParsingHelpers.FormatProvider(provider);
            throw new ConfigurationException(
                $"No API key found for provider '{provName}'. Run 'rescribe auth set {provName}' or set environment variable '{llm.ApiKeyEnv.Value}'.");
        }
    }

    private void ApplyCliLayer(
        ref ResolvedValue<VisibilityLevel> minVisibility,
        Dictionary<DocSection, ResolvedValue<SectionPolicy>> sections)
    {
        if (_cli.MinVisibility is not null)
        {
            minVisibility = new ResolvedValue<VisibilityLevel>(_cli.MinVisibility.Value, ConfigOrigin.Cli);
        }

        if (_cliSectionAll is not null)
        {
            var allResolved = new ResolvedValue<SectionPolicy>(_cliSectionAll.Value, ConfigOrigin.Cli);
            foreach (var section in DocSectionMatrix.AllSections)
            {
                sections[section] = allResolved;
            }
        }

        foreach (var (section, policy) in _cliSectionExplicit)
        {
            sections[section] = new ResolvedValue<SectionPolicy>(policy, ConfigOrigin.Cli);
        }
    }

    private static void ValidateEffectiveSectionMatrix(
        IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> sections,
        string? filePath)
    {
        List<string>? unsupported = null;
        string? firstSourceFile = null;
        int? firstSourceLine = null;

        foreach (var section in DocSectionMatrix.AllSections)
        {
            var resolved = sections[section];
            if (!DocSectionMatrix.IsSupported(section, resolved.Value))
            {
                unsupported ??= [];
                firstSourceFile ??= resolved.Origin.FilePath;
                firstSourceLine ??= resolved.Origin.LineNumber;
                unsupported.Add(
                    $"{DocSectionMatrix.ToSelectorName(section)}={ConfigParsingHelpers.FormatSectionPolicy(resolved.Value)} {resolved.Origin.Format()}");
            }
        }

        if (unsupported is null)
        {
            return;
        }

        var scopeSuffix = filePath is not null ? $" for '{filePath}'" : string.Empty;
        throw new ConfigurationException(
            $"Unsupported V1 section policy combination{scopeSuffix}: {string.Join(", ", unsupported)}. " +
            "Sections 'exception', 'remarks', 'example', and 'seealso' only support 'remove' or 'ignore' in V1.",
            firstSourceFile,
            firstSourceLine);
    }

    private static (SectionPolicy? All, Dictionary<DocSection, SectionPolicy> Explicit) ParseCliSectionPolicies(
        CliConfigOverrides cli)
    {
        SectionPolicy? allPolicy = null;
        var explicitPolicies = new Dictionary<DocSection, SectionPolicy>();

        ApplyPolicyFlag(cli.RequireSelectors, SectionPolicy.Required, ref allPolicy, explicitPolicies);
        ApplyPolicyFlag(cli.OptionalSelectors, SectionPolicy.Optional, ref allPolicy, explicitPolicies);
        ApplyPolicyFlag(cli.RemoveSelectors, SectionPolicy.Remove, ref allPolicy, explicitPolicies);
        ApplyPolicyFlag(cli.IgnoreSelectors, SectionPolicy.Ignore, ref allPolicy, explicitPolicies);

        return (allPolicy, explicitPolicies);
    }

    private static void ApplyPolicyFlag(
        IReadOnlyList<string>? rawValues,
        SectionPolicy policy,
        ref SectionPolicy? allPolicy,
        Dictionary<DocSection, SectionPolicy> explicitPolicies)
    {
        if (rawValues is null)
        {
            return;
        }

        foreach (var entry in rawValues)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                throw new ConfigurationException(
                    $"Empty section selector passed to '--{ConfigParsingHelpers.FormatSectionPolicy(policy)}'.");
            }

            var tokens = entry.Split(',');
            foreach (var rawToken in tokens)
            {
                var token = rawToken.Trim();
                if (token.Length == 0)
                {
                    throw new ConfigurationException(
                        $"Empty section selector in '{entry}'.");
                }

                if (token.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    if (allPolicy is not null && allPolicy.Value != policy)
                    {
                        throw new ConfigurationException(
                            $"Conflicting CLI policies for 'all': '{ConfigParsingHelpers.FormatSectionPolicy(allPolicy.Value)}' and '{ConfigParsingHelpers.FormatSectionPolicy(policy)}'.");
                    }

                    allPolicy = policy;
                    continue;
                }

                if (!DocSectionMatrix.TryParseSelector(token, out var section))
                {
                    throw new ConfigurationException(
                        $"Unknown section selector '{token}'. Valid selectors are: all, {string.Join(", ", DocSectionMatrix.AllSections.Select(DocSectionMatrix.ToSelectorName))}.");
                }

                if (explicitPolicies.TryGetValue(section, out var existing) && existing != policy)
                {
                    throw new ConfigurationException(
                        $"Conflicting CLI policies for section '{DocSectionMatrix.ToSelectorName(section)}': '{ConfigParsingHelpers.FormatSectionPolicy(existing)}' and '{ConfigParsingHelpers.FormatSectionPolicy(policy)}'.");
                }

                explicitPolicies[section] = policy;
            }
        }
    }

    private static ResolvedValue<string> ResolveCacheDir(
        string? cliCacheDir,
        TomlConfigDocument? toml,
        string workingDirectory,
        string workspaceRoot)
    {
        if (!string.IsNullOrWhiteSpace(cliCacheDir))
        {
            var resolved = Path.IsPathRooted(cliCacheDir)
                ? Path.GetFullPath(cliCacheDir)
                : Path.GetFullPath(cliCacheDir, workingDirectory);
            return new ResolvedValue<string>(resolved, ConfigOrigin.Cli);
        }

        if (toml?.CacheDir is not null)
        {
            var tomlDir = Path.GetDirectoryName(toml.FilePath) ?? workspaceRoot;
            var raw = toml.CacheDir.Value;
            var resolved = Path.IsPathRooted(raw)
                ? Path.GetFullPath(raw)
                : Path.GetFullPath(raw, tomlDir);
            return new ResolvedValue<string>(resolved, toml.CacheDir.Origin);
        }

        var defaultPath = Path.GetFullPath(DefaultCacheDirRelative, workspaceRoot);
        return new ResolvedValue<string>(defaultPath, ConfigOrigin.Default);
    }

    private static ResolvedLlmConfig ResolveLlmConfig(
        CliConfigOverrides cli,
        TomlConfigDocument? toml,
        IEnvironmentReader env,
        ICredentialsStore creds)
    {
        var provider = cli.Provider is not null
            ? new ResolvedValue<LlmProviderKind?>(cli.Provider.Value, ConfigOrigin.Cli)
            : toml?.Llm.Provider is not null
                ? new ResolvedValue<LlmProviderKind?>(toml.Llm.Provider.Value, toml.Llm.Provider.Origin)
                : new ResolvedValue<LlmProviderKind?>(null, ConfigOrigin.Default);

        var model = !string.IsNullOrWhiteSpace(cli.Model)
            ? new ResolvedValue<string?>(cli.Model, ConfigOrigin.Cli)
            : toml?.Llm.Model is not null
                ? new ResolvedValue<string?>(toml.Llm.Model.Value, toml.Llm.Model.Origin)
                : new ResolvedValue<string?>(null, ConfigOrigin.Default);

        var endpoint = toml?.Llm.Endpoint is not null
            ? new ResolvedValue<Uri?>(toml.Llm.Endpoint.Value, toml.Llm.Endpoint.Origin)
            : new ResolvedValue<Uri?>(null, ConfigOrigin.Default);

        if (provider.Value is LlmProviderKind.AzureOpenAi or LlmProviderKind.OpenAiCompatible &&
            endpoint.Value is null)
        {
            throw new ConfigurationException(
                $"Provider '{ConfigParsingHelpers.FormatProvider(provider.Value.Value)}' requires '[llm].endpoint' to be configured.",
                provider.Origin.FilePath,
                provider.Origin.LineNumber);
        }

        ResolvedValue<string?> apiKeyEnv;
        if (toml?.Llm.ApiKeyEnv is not null)
        {
            apiKeyEnv = new ResolvedValue<string?>(toml.Llm.ApiKeyEnv.Value, toml.Llm.ApiKeyEnv.Origin);
        }
        else
        {
            var defaultVar = ConfigParsingHelpers.GetDefaultApiKeyEnv(provider.Value);
            apiKeyEnv = new ResolvedValue<string?>(defaultVar, ConfigOrigin.Default);
        }

        var hasEnvKey = !string.IsNullOrEmpty(apiKeyEnv.Value) &&
                        !string.IsNullOrWhiteSpace(env.GetEnvironmentVariable(apiKeyEnv.Value));
        var hasStoredKey = !hasEnvKey &&
                           provider.Value is { } provKind &&
                           creds.HasApiKey(provKind);

        var apiKeySource = hasEnvKey
            ? ApiKeySource.Environment
            : hasStoredKey
                ? ApiKeySource.CredentialsFile
                : ApiKeySource.None;

        var apiKeyPresent = apiKeySource != ApiKeySource.None;
        var credsPath = apiKeySource == ApiKeySource.CredentialsFile ? creds.FilePath : null;

        var concurrency = toml?.Llm.Concurrency ?? new ResolvedValue<int>(DefaultConcurrency, ConfigOrigin.Default);
        var maxRetries = toml?.Llm.MaxRetries ?? new ResolvedValue<int>(DefaultMaxRetries, ConfigOrigin.Default);
        var timeoutSeconds = toml?.Llm.TimeoutSeconds ?? new ResolvedValue<int>(DefaultTimeoutSeconds, ConfigOrigin.Default);

        return new ResolvedLlmConfig(
            Provider: provider,
            Model: model,
            Endpoint: endpoint,
            ApiKeyEnv: apiKeyEnv,
            ApiKeyPresent: apiKeyPresent,
            Concurrency: concurrency,
            MaxRetries: maxRetries,
            TimeoutSeconds: timeoutSeconds,
            ApiKeySource: apiKeySource,
            CredentialsFilePath: credsPath);
    }
}
