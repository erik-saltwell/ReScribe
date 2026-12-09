using System.CommandLine;
using Microsoft.Extensions.AI;
using ReScribe.Cli.Commands;
using ReScribe.Cli.Rendering;
using ReScribe.Cli.Skills;
using ReScribe.Core.Affirmations;
using ReScribe.Core.Analysis;
using ReScribe.Core.Caching;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Config;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;
using ReScribe.Core.Workspace;

namespace ReScribe.Cli;

public static class CliApp
{
    public static RootCommand BuildRootCommand(
        string? workingDirectory = null,
        IEnvironmentReader? environmentReader = null,
        IChatClient? chatClientOverride = null,
        string? userHomeOverride = null,
        bool? isInteractiveStdout = null,
        bool? isInteractiveStderr = null,
        TextReader? stdinOverride = null)
    {
        var effectiveWorkingDir = Path.GetFullPath(workingDirectory ?? Directory.GetCurrentDirectory());
        var effectiveEnv = environmentReader ?? SystemEnvironmentReader.Instance;
        var interactiveOut = isInteractiveStdout ?? !Console.IsOutputRedirected;
        var interactiveErr = isInteractiveStderr ?? !Console.IsErrorRedirected;
        ICredentialsStore credentialsStore = !string.IsNullOrWhiteSpace(userHomeOverride)
            ? FileCredentialsStore.CreateDefault(userHomeOverride, effectiveEnv)
            : ReferenceEquals(effectiveEnv, SystemEnvironmentReader.Instance)
                ? FileCredentialsStore.CreateDefault(env: effectiveEnv)
                : EmptyCredentialsStore.Instance;

        var root = new RootCommand("LLM-assisted C# XML documentation maintenance CLI.");

        root.Subcommands.Add(CreateAnalysisCommand(
            "check",
            "Check documentation for issues.",
            includeUpdateOnlyOptions: false,
            effectiveWorkingDir,
            effectiveEnv,
            credentialsStore,
            chatClientOverride,
            userHomeOverride,
            interactiveOut,
            interactiveErr));

        root.Subcommands.Add(CreateAnalysisCommand(
            "update",
            "Apply safe corrections; report changes needing review.",
            includeUpdateOnlyOptions: true,
            effectiveWorkingDir,
            effectiveEnv,
            credentialsStore,
            chatClientOverride,
            userHomeOverride,
            interactiveOut,
            interactiveErr));

        root.Subcommands.Add(CreateAcceptCommand(effectiveWorkingDir, effectiveEnv));
        root.Subcommands.Add(CreateAuthCommand(effectiveEnv, credentialsStore, stdinOverride));
        root.Subcommands.Add(CreateCleanCommand(effectiveWorkingDir, effectiveEnv));
        root.Subcommands.Add(CreateStatsCommand(effectiveWorkingDir, effectiveEnv, interactiveOut));
        root.Subcommands.Add(CreateInstallSkillCommand(effectiveWorkingDir, userHomeOverride));

        return root;
    }

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken cancellationToken = default,
        string? workingDirectory = null,
        IEnvironmentReader? environmentReader = null,
        IChatClient? chatClientOverride = null,
        string? userHomeOverride = null,
        bool? isInteractiveStdout = null,
        bool? isInteractiveStderr = null,
        TextReader? stdinOverride = null)
    {
        var outWriter = stdout ?? Console.Out;
        var errWriter = stderr ?? Console.Error;

        var root = BuildRootCommand(
            workingDirectory,
            environmentReader,
            chatClientOverride,
            userHomeOverride,
            isInteractiveStdout,
            isInteractiveStderr,
            stdinOverride);

        var parseResult = root.Parse(args);

        if (parseResult.Errors.Count > 0)
        {
            foreach (var error in parseResult.Errors)
            {
                errWriter.WriteLine($"{DiagnosticCatalog.ConfigurationError.Id}: {error.Message}");
            }

            return 2;
        }

        var config = new InvocationConfiguration
        {
            Output = outWriter,
            Error = errWriter
        };

        return await parseResult.InvokeAsync(config, cancellationToken);
    }

    private static Command CreateAnalysisCommand(
        string name,
        string description,
        bool includeUpdateOnlyOptions,
        string workingDirectory,
        IEnvironmentReader environmentReader,
        ICredentialsStore credentialsStore,
        IChatClient? chatClientOverride,
        string? userHomeOverride,
        bool interactiveOut,
        bool interactiveErr)
    {
        var command = new Command(name, description);
        var options = new AnalysisCommandOptions(includeUpdateOnlyOptions);
        options.AddTo(command);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;
            var rawOutputFormat = parseResult.GetValue(options.OutputFormat);
            var jsonRequested = string.Equals(rawOutputFormat, "json", StringComparison.OrdinalIgnoreCase);

            IChatClient? ownedChatClient = null;
            try
            {
                var bound = options.Bind(name, parseResult);
                var discoveryInputs = bound.Paths.Count == 0 && !string.IsNullOrWhiteSpace(bound.ProjectPath)
                    ? [bound.ProjectPath]
                    : bound.Paths;

                var discoveryStartDir = ResolveDiscoveryStartDirectory(workingDirectory, discoveryInputs);
                var resolver = ConfigResolver.Create(
                    workingDirectory,
                    bound.ConfigOverrides,
                    environmentReader,
                    discoveryStartDir,
                    credentialsStore);

                var outputFormat = resolver.ProjectConfig.OutputFormat.Value;
                if (outputFormat == OutputFormat.Json)
                {
                    jsonRequested = true;
                }

                var color = ColorFormatter.Create(
                    outputFormat == OutputFormat.Json ? ColorMode.Never : bound.Color,
                    interactiveOut,
                    environmentReader);

                var progress = new StderrProgressReporter(
                    stderr,
                    interactiveErr,
                    bound.NoProgress,
                    bound.Quiet,
                    bound.Verbosity);

                var fileDiscovery = new FileDiscoveryService();
                var files = fileDiscovery.DiscoverFiles(workingDirectory, discoveryInputs, resolver.ProjectConfig);

                if (bound.ShowSettings)
                {
                    var fileConfigs = new List<ResolvedFileConfig>(files.Count);
                    foreach (var file in files)
                    {
                        fileConfigs.Add(resolver.ResolveForFile(file));
                    }

                    var baselineFallback = fileConfigs.Count == 0 ? resolver.ResolveBaseline() : null;
                    InspectionRenderer.RenderSettings(
                        stdout,
                        resolver.ProjectConfig,
                        fileConfigs,
                        baselineFallback,
                        workingDirectory);
                    return 0;
                }

                if (bound.ShowFiles)
                {
                    resolver.ResolveBaseline();
                    InspectionRenderer.RenderFiles(stdout, files, workingDirectory);
                    return 0;
                }

                // Validate configuration for all selected files before opening MSBuild.
                foreach (var file in files)
                {
                    resolver.ResolveForFile(file);
                }

                if (files.Count == 0)
                {
                    resolver.ResolveBaseline();
                }

                progress.ReportStage("Loading C# workspace with Roslyn...");
                var loader = new MsBuildWorkspaceLoader();
                using var loadedWorkspace = await loader.LoadAsync(
                    workingDirectory,
                    bound.Paths,
                    files,
                    bound.ProjectPath,
                    cancellationToken).ConfigureAwait(false);
                progress.Finish();

                if (bound.Verbosity > 0)
                {
                    foreach (var info in loadedWorkspace.InfoLogs)
                    {
                        stderr.WriteLine(info);
                    }
                }

                if (!bound.Quiet)
                {
                    foreach (var warning in loadedWorkspace.Warnings)
                    {
                        stderr.WriteLine($"warning: {warning}");
                    }
                }

                var cacheMode = bound.NoCache
                    ? CacheAccessMode.Disabled
                    : bound.Force
                        ? CacheAccessMode.ForceRefresh
                        : CacheAccessMode.ReadWrite;

                await using var cacheStore = await SqliteCacheStore.OpenAsync(
                    resolver.ProjectConfig.CacheDir.Value,
                    cacheMode,
                    cancellationToken).ConfigureAwait(false);

                var affirmationsAnchorDir = ResolveAffirmationsAnchorDirectory(
                    resolver.ProjectConfig,
                    loadedWorkspace,
                    workingDirectory);
                var affirmationsPath = AffirmationsStore.ResolveFilePath(affirmationsAnchorDir, workingDirectory);
                var affirmationsStore = AffirmationsStore.Load(affirmationsPath);

                var llmCfg = resolver.ProjectConfig.Llm;
                var clientFactory = new ChatClientFactory(environmentReader, credentialsStore: credentialsStore);
                var clientLock = new object();

                IChatClient ResolveChatClient()
                {
                    if (chatClientOverride is not null)
                    {
                        return chatClientOverride;
                    }

                    lock (clientLock)
                    {
                        ownedChatClient ??= clientFactory.Create(resolver);
                        return ownedChatClient;
                    }
                }

                if (name == "update")
                {
                    var invocationOpts = new StructuredInvocationOptions(
                        ModelId: llmCfg.Model.Value,
                        MaxTransientRetries: llmCfg.MaxRetries.Value,
                        RequestTimeout: TimeSpan.FromSeconds(llmCfg.TimeoutSeconds.Value));

                    var llmConcurrency = Math.Max(1, llmCfg.Concurrency.Value);
                    using var llmGate = new SemaphoreSlim(llmConcurrency, llmConcurrency);

                    var lazyAnalyzer = new LazyMemberSemanticAnalyzer(() =>
                        new MemberAnalyzer(
                            ResolveChatClient(),
                            cacheStore,
                            invocationOpts,
                            isCheckOnly: false,
                            affirmationsStore: affirmationsStore,
                            llmConcurrencyGate: llmGate));

                    var cacheInputs = new CacheKeyInputs(
                        PromptCatalog.CurrentPromptVersion,
                        ResponseSchemas.CurrentSchemaVersion,
                        HashBuilder.CurrentExtractorVersion,
                        ChatClientFactory.BuildModelIdentity(llmCfg));

                    // Prune dead affirmations only when updating a full workspace/project cleanly (never on narrow single-file runs).
                    var isFullWorkspaceUpdate = IsFullWorkspaceScope(bound.Paths, workingDirectory) &&
                                                loadedWorkspace.Warnings.Count == 0;

                    var updateRunner = new UpdateRunner();
                    var updateResult = await updateRunner.RunAsync(
                        loadedWorkspace,
                        resolver,
                        semanticAnalyzer: lazyAnalyzer,
                        cacheStore: cacheStore,
                        options: new UpdateRunOptions(
                            AllowUnsafe: bound.AllowUnsafe,
                            WriteToDisk: true,
                            Concurrency: llmCfg.Concurrency.Value,
                            CacheInputs: cacheInputs,
                            Affirmations: affirmationsStore,
                            PruneDeadAffirmations: isFullWorkspaceUpdate,
                            Progress: progress),
                        cancellationToken: cancellationToken).ConfigureAwait(false);

                    await cacheStore.RecordUsageRunAsync(
                        new UsageRunRecord(
                            Command: "update",
                            FilesChecked: updateResult.Report.Summary.FilesChecked,
                            MembersAnalyzed: updateResult.Report.Summary.MembersAnalyzed,
                            CacheHits: updateResult.Report.Summary.CacheHits,
                            ReviewItems: updateResult.Report.Summary.ReviewRequired,
                            Completed: updateResult.Report.Complete),
                        CancellationToken.None).ConfigureAwait(false);

                    ReportRenderer.Render(stdout, updateResult.Report, outputFormat, workingDirectory, bound.Quiet, color);
                    var exitCode = updateResult.Report.ComputeExitCode(bound.ExitZero);

                    // One-line interactive stderr hint when update exits 1 with review items and no skill is installed.
                    if (exitCode == 1 &&
                        interactiveErr &&
                        !bound.Quiet &&
                        updateResult.Report.Summary.ReviewRequired > 0 &&
                        !SkillInstaller.IsAnySkillInstalled(resolver.ProjectConfig.WorkspaceRoot, userHomeOverride))
                    {
                        stderr.WriteLine("Hint: Run 'rescribe install-skill' to install the rescribe-review skill for interactive agent-assisted review.");
                    }

                    return exitCode;
                }

                var checkRunner = new CheckRunner();
                var report = await checkRunner.RunAsync(
                    loadedWorkspace,
                    resolver,
                    chatClientFactory: ResolveChatClient,
                    cacheStore: cacheStore,
                    affirmationsStore: affirmationsStore,
                    progress: progress,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                ReportRenderer.Render(stdout, report, outputFormat, workingDirectory, bound.Quiet, color);
                return report.ComputeExitCode(bound.ExitZero);
            }
            catch (OperationCanceledException)
            {
                var cancelError = new OperationalError(
                    DiagnosticCatalog.AnalysisOrProviderFailure.Id,
                    File: null,
                    Member: null,
                    Message: "Operation cancelled.");

                if (jsonRequested)
                {
                    ReportRenderer.RenderOperationalErrorJson(stdout, name, cancelError);
                }
                else
                {
                    stderr.WriteLine($"{cancelError.DiagnosticId}: {cancelError.Message}");
                }

                return 2;
            }
            catch (ConfigurationException ex)
            {
                if (jsonRequested)
                {
                    ReportRenderer.RenderOperationalErrorJson(stdout, name, ex.ToOperationalError());
                }
                else
                {
                    stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                }

                return 2;
            }
            catch (WorkspaceLoadException ex)
            {
                if (jsonRequested)
                {
                    ReportRenderer.RenderOperationalErrorJson(stdout, name, ex.ToOperationalError());
                }
                else
                {
                    stderr.WriteLine($"{ex.DiagnosticId}: {ex.Message}");
                }

                return 2;
            }
            finally
            {
                ownedChatClient?.Dispose();
            }
        });

        return command;
    }

    private static Command CreateAcceptCommand(string workingDirectory, IEnvironmentReader environmentReader)
    {
        var command = new Command("accept", "Record that a finding is incorrect.");
        var findingIdsArg = new Argument<string[]>("finding-ids")
        {
            Description = "One or more finding IDs (e.g., f-9a3c1e4b) to affirm.",
            Arity = ArgumentArity.OneOrMore
        };
        var reasonOpt = new Option<string?>("--reason")
        {
            Description = "Optional explanation recorded in .rescribe/affirmations.toml.",
            HelpName = "TEXT"
        };
        var configOpt = new Option<string?>("--config") { HelpName = "PATH", Description = "Use a specific TOML configuration file." };
        var isolatedOpt = new Option<bool>("--isolated") { Description = "Ignore automatically discovered configuration files." };
        var cacheDirOpt = new Option<string?>("--cache-dir") { HelpName = "PATH", Description = "Override the local cache directory." };
        var quietOpt = new Option<bool>("-q", "--quiet") { Description = "Suppress informational output." };

        command.Arguments.Add(findingIdsArg);
        command.Options.Add(reasonOpt);
        command.Options.Add(configOpt);
        command.Options.Add(isolatedOpt);
        command.Options.Add(cacheDirOpt);
        command.Options.Add(quietOpt);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                var ids = parseResult.GetValue(findingIdsArg) ?? [];
                var reason = parseResult.GetValue(reasonOpt);
                var quiet = parseResult.GetValue(quietOpt);
                var overrides = new CliConfigOverrides(
                    ConfigPath: parseResult.GetValue(configOpt),
                    Isolated: parseResult.GetValue(isolatedOpt),
                    CacheDir: parseResult.GetValue(cacheDirOpt));

                var resolver = ConfigResolver.Create(workingDirectory, overrides, environmentReader);
                var anchorDir = ResolveAffirmationsAnchorDirectory(resolver.ProjectConfig, loadedWorkspace: null, workingDirectory);
                var affirmationsPath = AffirmationsStore.ResolveFilePath(anchorDir, workingDirectory);

                var runner = new AcceptRunner();
                var result = await runner.RunAsync(
                    ids,
                    reason,
                    resolver.ProjectConfig.CacheDir.Value,
                    affirmationsPath,
                    cancellationToken).ConfigureAwait(false);

                if (!quiet)
                {
                    var displayPath = ConfigParsingHelpers.FormatDisplayPath(result.AffirmationsFilePath, workingDirectory);
                    foreach (var item in result.Accepted)
                    {
                        stdout.WriteLine($"Accepted [{item.FindingId}] for {item.Member}: {item.Claim}");
                    }

                    stdout.WriteLine($"Recorded {result.Accepted.Count} affirmation(s) in {displayPath}.");
                }

                return 0;
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return 2;
            }
        });

        return command;
    }

    private static Command CreateAuthCommand(
        IEnvironmentReader environmentReader,
        ICredentialsStore credentialsStore,
        TextReader? stdinOverride)
    {
        var auth = new Command("auth", "Manage ReScribe-isolated user API credentials.");

        // rescribe auth set <provider>
        var setCmd = new Command("set", "Store an API key for a provider in ReScribe's user credentials file.");
        var setProviderArg = new Argument<string>("provider")
        {
            Description = "Provider name (openai, anthropic, gemini, azure-openai, openai-compatible)."
        };
        setCmd.Arguments.Add(setProviderArg);
        setCmd.SetAction((parseResult, _) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                var rawProv = parseResult.GetValue(setProviderArg) ?? string.Empty;
                if (!ConfigParsingHelpers.TryParseProvider(rawProv, out var provider))
                {
                    throw new ConfigurationException(
                        $"Unsupported provider '{rawProv}'. Valid providers: openai, anthropic, gemini, azure-openai, openai-compatible.");
                }

                var provName = ConfigParsingHelpers.FormatProvider(provider);
                string? secret;
                if (stdinOverride is not null)
                {
                    secret = stdinOverride.ReadLine();
                }
                else if (Console.IsInputRedirected)
                {
                    secret = Console.In.ReadLine();
                }
                else
                {
                    stderr.Write($"Enter API key for {provName}: ");
                    stderr.Flush();
                    secret = ReadSecretFromConsole();
                    stderr.WriteLine();
                }

                if (string.IsNullOrWhiteSpace(secret))
                {
                    throw new ConfigurationException($"No API key provided for '{provName}'.");
                }

                credentialsStore.SetApiKey(provider, secret);
                stdout.WriteLine($"Saved {provName} API key in {credentialsStore.FilePath}.");
                return Task.FromResult(0);
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return Task.FromResult(2);
            }
        });

        // rescribe auth status
        var statusCmd = new Command("status", "Display credential status for each provider without revealing keys.");
        statusCmd.SetAction((parseResult, _) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                stdout.WriteLine($"Credentials file: {credentialsStore.FilePath}");
                LlmProviderKind[] allProviders =
                [
                    LlmProviderKind.OpenAi,
                    LlmProviderKind.Anthropic,
                    LlmProviderKind.Gemini,
                    LlmProviderKind.AzureOpenAi,
                    LlmProviderKind.OpenAiCompatible
                ];

                foreach (var provider in allProviders)
                {
                    var name = ConfigParsingHelpers.FormatProvider(provider);
                    var defaultEnv = ConfigParsingHelpers.GetDefaultApiKeyEnv(provider);
                    var hasEnv = !string.IsNullOrEmpty(defaultEnv) &&
                                 !string.IsNullOrWhiteSpace(environmentReader.GetEnvironmentVariable(defaultEnv));
                    var hasStored = credentialsStore.HasApiKey(provider);

                    var status = (hasEnv, hasStored) switch
                    {
                        (true, true) => $"set [env:{defaultEnv}] (overrides stored credentials)",
                        (true, false) => $"set [env:{defaultEnv}]",
                        (false, true) => "set [credentials]",
                        (false, false) => "not set"
                    };

                    stdout.WriteLine($"  {name,-20}{status}");
                }

                return Task.FromResult(0);
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return Task.FromResult(2);
            }
        });

        // rescribe auth clear [<provider>] [--all]
        var clearCmd = new Command("clear", "Remove stored API key(s) from ReScribe's user credentials file.");
        var clearProviderArg = new Argument<string?>("provider")
        {
            Description = "Provider name to remove.",
            Arity = ArgumentArity.ZeroOrOne
        };
        var clearAllOpt = new Option<bool>("--all")
        {
            Description = "Remove all stored ReScribe API keys."
        };
        clearCmd.Arguments.Add(clearProviderArg);
        clearCmd.Options.Add(clearAllOpt);
        clearCmd.SetAction((parseResult, _) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                var rawProv = parseResult.GetValue(clearProviderArg);
                var clearAll = parseResult.GetValue(clearAllOpt);

                if (clearAll && !string.IsNullOrWhiteSpace(rawProv))
                {
                    throw new ConfigurationException("Specify either a provider name or '--all', not both.");
                }

                if (!clearAll && string.IsNullOrWhiteSpace(rawProv))
                {
                    throw new ConfigurationException("Specify a provider name or '--all'. Usage: rescribe auth clear <provider> | --all");
                }

                if (clearAll)
                {
                    var removed = credentialsStore.ClearAll();
                    stdout.WriteLine(removed > 0
                        ? $"Removed {removed} stored credential(s)."
                        : "No stored credentials found.");
                    return Task.FromResult(0);
                }

                if (!ConfigParsingHelpers.TryParseProvider(rawProv!, out var provider))
                {
                    throw new ConfigurationException(
                        $"Unsupported provider '{rawProv}'. Valid providers: openai, anthropic, gemini, azure-openai, openai-compatible.");
                }

                var provName = ConfigParsingHelpers.FormatProvider(provider);
                var existed = credentialsStore.ClearApiKey(provider);
                stdout.WriteLine(existed
                    ? $"Removed stored {provName} API key."
                    : $"No stored API key found for {provName}.");
                return Task.FromResult(0);
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return Task.FromResult(2);
            }
        });

        auth.Subcommands.Add(setCmd);
        auth.Subcommands.Add(statusCmd);
        auth.Subcommands.Add(clearCmd);
        return auth;
    }

    private static string ReadSecretFromConsole()
    {
        var chars = new List<char>(64);
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (chars.Count > 0)
                {
                    chars.RemoveAt(chars.Count - 1);
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                chars.Add(key.KeyChar);
            }
        }

        return new string(chars.ToArray());
    }

    private static Command CreateCleanCommand(string workingDirectory, IEnvironmentReader environmentReader)
    {
        var command = new Command("clean", "Clear cached analysis results.");
        var allOpt = new Option<bool>("--all") { Description = "Also reset local usage and supervision statistics." };
        var configOpt = new Option<string?>("--config") { HelpName = "PATH", Description = "Use a specific TOML configuration file." };
        var isolatedOpt = new Option<bool>("--isolated") { Description = "Ignore automatically discovered configuration files." };
        var cacheDirOpt = new Option<string?>("--cache-dir") { HelpName = "PATH", Description = "Override the local cache directory." };
        var quietOpt = new Option<bool>("-q", "--quiet") { Description = "Suppress informational output." };

        command.Options.Add(allOpt);
        command.Options.Add(configOpt);
        command.Options.Add(isolatedOpt);
        command.Options.Add(cacheDirOpt);
        command.Options.Add(quietOpt);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                var includeStats = parseResult.GetValue(allOpt);
                var quiet = parseResult.GetValue(quietOpt);
                var overrides = new CliConfigOverrides(
                    ConfigPath: parseResult.GetValue(configOpt),
                    Isolated: parseResult.GetValue(isolatedOpt),
                    CacheDir: parseResult.GetValue(cacheDirOpt));

                var resolver = ConfigResolver.Create(workingDirectory, overrides, environmentReader);
                var runner = new CleanRunner();
                var result = await runner.RunAsync(
                    resolver.ProjectConfig.CacheDir.Value,
                    includeStats,
                    cancellationToken).ConfigureAwait(false);

                if (!quiet)
                {
                    var displayDir = ConfigParsingHelpers.FormatDisplayPath(result.CacheDirectory, workingDirectory);
                    if (!result.CacheExisted)
                    {
                        stdout.WriteLine($"No cache found at {displayDir}.");
                    }
                    else if (result.IncludedStats)
                    {
                        stdout.WriteLine($"Cleared cache and local usage statistics at {displayDir}.");
                    }
                    else
                    {
                        stdout.WriteLine($"Cleared cached analysis entries at {displayDir} (local usage statistics preserved).");
                    }
                }

                return 0;
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return 2;
            }
        });

        return command;
    }

    private static Command CreateStatsCommand(
        string workingDirectory,
        IEnvironmentReader environmentReader,
        bool interactiveOut)
    {
        var command = new Command("stats", "Display local supervision and cache usage statistics.");
        var formatOpt = new Option<string?>("--output-format") { HelpName = "FORMAT", Description = "Output format (concise, full, json)." };
        var configOpt = new Option<string?>("--config") { HelpName = "PATH", Description = "Use a specific TOML configuration file." };
        var isolatedOpt = new Option<bool>("--isolated") { Description = "Ignore automatically discovered configuration files." };
        var cacheDirOpt = new Option<string?>("--cache-dir") { HelpName = "PATH", Description = "Override the local cache directory." };
        var colorOpt = new Option<string?>("--color") { HelpName = "MODE", Description = "Control colored output (auto, always, never)." };

        command.Options.Add(formatOpt);
        command.Options.Add(configOpt);
        command.Options.Add(isolatedOpt);
        command.Options.Add(cacheDirOpt);
        command.Options.Add(colorOpt);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                OutputFormat? fmtOverride = null;
                var rawFmt = parseResult.GetValue(formatOpt);
                if (!string.IsNullOrWhiteSpace(rawFmt))
                {
                    if (!ConfigParsingHelpers.TryParseOutputFormat(rawFmt, out var parsedFmt))
                    {
                        throw new ConfigurationException(
                            $"Invalid value '{rawFmt}' for '--output-format'. Expected one of: concise, full, json.");
                    }

                    fmtOverride = parsedFmt;
                }

                var colorMode = ColorMode.Auto;
                var rawColor = parseResult.GetValue(colorOpt);
                if (!string.IsNullOrWhiteSpace(rawColor))
                {
                    if (!ConfigParsingHelpers.TryParseColorMode(rawColor, out colorMode))
                    {
                        throw new ConfigurationException(
                            $"Invalid value '{rawColor}' for '--color'. Expected one of: auto, always, never.");
                    }
                }

                var overrides = new CliConfigOverrides(
                    ConfigPath: parseResult.GetValue(configOpt),
                    Isolated: parseResult.GetValue(isolatedOpt),
                    OutputFormat: fmtOverride,
                    CacheDir: parseResult.GetValue(cacheDirOpt));

                var resolver = ConfigResolver.Create(workingDirectory, overrides, environmentReader);
                var outputFormat = resolver.ProjectConfig.OutputFormat.Value;
                var color = ColorFormatter.Create(
                    outputFormat == OutputFormat.Json ? ColorMode.Never : colorMode,
                    interactiveOut,
                    environmentReader);

                var runner = new StatsRunner();
                var result = await runner.RunAsync(resolver.ProjectConfig.CacheDir.Value, cancellationToken)
                    .ConfigureAwait(false);

                ReportRenderer.RenderStats(stdout, result, outputFormat, workingDirectory, color);
                return 0;
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return 2;
            }
        });

        return command;
    }

    private static Command CreateInstallSkillCommand(string workingDirectory, string? userHomeOverride)
    {
        var command = new Command("install-skill", "Install or update the rescribe-review agent skill.");
        var projectOpt = new Option<bool>("--project") { Description = "Install into .agents/skills/rescribe-review/ in the current workspace." };
        var pathOpt = new Option<string?>("--path") { HelpName = "DIR", Description = "Install into a custom agent skills directory." };
        var quietOpt = new Option<bool>("-q", "--quiet") { Description = "Suppress informational output." };

        command.Options.Add(projectOpt);
        command.Options.Add(pathOpt);
        command.Options.Add(quietOpt);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var stdout = parseResult.InvocationConfiguration.Output;
            var stderr = parseResult.InvocationConfiguration.Error;

            try
            {
                var projectScope = parseResult.GetValue(projectOpt);
                var customPath = parseResult.GetValue(pathOpt);
                var quiet = parseResult.GetValue(quietOpt);

                var result = await SkillInstaller.InstallAsync(
                    workingDirectory,
                    projectScope,
                    customPath,
                    userHomeOverride,
                    cancellationToken).ConfigureAwait(false);

                if (!quiet)
                {
                    var verb = result.OverwroteExisting ? "Updated" : "Installed";
                    stdout.WriteLine($"{verb} rescribe-review skill (v{result.Version}) at {result.TargetFilePath}");
                }

                return 0;
            }
            catch (ConfigurationException ex)
            {
                stderr.WriteLine($"{ex.DiagnosticId}: {ex.FormatMessage()}");
                return 2;
            }
        });

        return command;
    }

    private static string ResolveAffirmationsAnchorDirectory(
        ResolvedProjectConfig projectConfig,
        LoadedWorkspace? loadedWorkspace,
        string workingDirectory)
    {
        if (!string.IsNullOrWhiteSpace(projectConfig.TomlConfigPath))
        {
            var dir = Path.GetDirectoryName(projectConfig.TomlConfigPath);
            if (!string.IsNullOrEmpty(dir))
            {
                return dir;
            }
        }

        if (loadedWorkspace?.Solution.FilePath is { } slnPath)
        {
            var slnDir = Path.GetDirectoryName(slnPath);
            if (!string.IsNullOrEmpty(slnDir))
            {
                return slnDir;
            }
        }

        return !string.IsNullOrWhiteSpace(projectConfig.WorkspaceRoot)
            ? projectConfig.WorkspaceRoot
            : workingDirectory;
    }

    private static bool IsFullWorkspaceScope(IReadOnlyList<string> paths, string workingDirectory)
    {
        if (paths.Count == 0)
        {
            return true;
        }

        foreach (var raw in paths)
        {
            var full = Path.IsPathRooted(raw)
                ? Path.GetFullPath(raw)
                : Path.GetFullPath(raw, workingDirectory);

            if (File.Exists(full) && full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveDiscoveryStartDirectory(string workingDirectory, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return workingDirectory;
        }

        var first = paths[0];
        if (string.IsNullOrWhiteSpace(first))
        {
            return workingDirectory;
        }

        var fullFirst = Path.IsPathRooted(first)
            ? Path.GetFullPath(first)
            : Path.GetFullPath(first, workingDirectory);

        if (Directory.Exists(fullFirst))
        {
            return fullFirst;
        }

        var parent = Path.GetDirectoryName(fullFirst);
        return !string.IsNullOrEmpty(parent) && Directory.Exists(parent)
            ? parent
            : workingDirectory;
    }

    private sealed class LazyMemberSemanticAnalyzer(Func<IMemberSemanticAnalyzer> factory) : IMemberSemanticAnalyzer
    {
        private readonly object _lock = new();
        private IMemberSemanticAnalyzer? _inner;

        public Task<MemberSemanticResult> AnalyzeAsync(
            TargetMember member,
            ContextPacket packet,
            MemberHashes hashes,
            bool allowUnsafe,
            CancellationToken cancellationToken = default)
        {
            IMemberSemanticAnalyzer analyzer;
            lock (_lock)
            {
                _inner ??= factory();
                analyzer = _inner;
            }

            return analyzer.AnalyzeAsync(member, packet, hashes, allowUnsafe, cancellationToken);
        }
    }
}
