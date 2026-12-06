using System.CommandLine;
using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Commands;

public sealed record BoundAnalysisOptions(
    string CommandName,
    IReadOnlyList<string> Paths,
    string? ProjectPath,
    bool ShowFiles,
    bool ShowSettings,
    bool NoCache,
    bool Force,
    bool Quiet,
    int Verbosity,
    bool NoProgress,
    ColorMode Color,
    bool ExitZero,
    bool AllowUnsafe,
    CliConfigOverrides ConfigOverrides);

public sealed class AnalysisCommandOptions
{
    public Argument<string[]> Paths { get; } = new("paths")
    {
        Description = "Files, directories, projects, or solutions to process.",
        Arity = ArgumentArity.ZeroOrMore
    };

    public Option<string?> Project { get; } = new("--project")
    {
        Description = "Explicitly specify the project providing semantic analysis context.",
        HelpName = "PATH"
    };

    public Option<string[]> Exclude { get; } = new("--exclude")
    {
        Description = "Exclude matching files (.gitignore-style glob; repeatable).",
        HelpName = "GLOB",
        AllowMultipleArgumentsPerToken = false
    };

    public Option<bool> ForceExclude { get; } = new("--force-exclude")
    {
        Description = "Apply exclusions even to explicitly supplied file paths."
    };

    public Option<bool> ShowFiles { get; } = new("--show-files")
    {
        Description = "Display selected files without performing documentation analysis."
    };

    public Option<string?> MinVisibility { get; } = new("--min-visibility")
    {
        Description = "Minimum effective member visibility (public, internal, private).",
        HelpName = "LEVEL"
    };

    public Option<string[]> Require { get; } = new("--require")
    {
        Description = "Require and maintain documentation for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    public Option<string[]> Optional { get; } = new("--optional")
    {
        Description = "Maintain existing documentation for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    public Option<string[]> Remove { get; } = new("--remove")
    {
        Description = "Prohibit and remove documentation for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    public Option<string[]> Ignore { get; } = new("--ignore")
    {
        Description = "Leave documentation unmanaged for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    public Option<string?> Config { get; } = new("--config")
    {
        Description = "Use a specific TOML configuration file.",
        HelpName = "PATH"
    };

    public Option<bool> Isolated { get; } = new("--isolated")
    {
        Description = "Ignore automatically discovered configuration files."
    };

    public Option<bool> ShowSettings { get; } = new("--show-settings")
    {
        Description = "Display effective configuration without performing documentation analysis."
    };

    public Option<string?> Provider { get; } = new("--provider")
    {
        Description = "Override configured LLM provider (openai, anthropic, gemini, azure-openai, openai-compatible).",
        HelpName = "NAME"
    };

    public Option<string?> Model { get; } = new("--model")
    {
        Description = "Override configured LLM model identifier.",
        HelpName = "NAME"
    };

    public Option<bool> NoCache { get; } = new("--no-cache")
    {
        Description = "Neither read nor write persistent cached analysis results."
    };

    public Option<bool> Force { get; } = new("--force")
    {
        Description = "Force fresh analysis, updating cached results."
    };

    public Option<string?> CacheDir { get; } = new("--cache-dir")
    {
        Description = "Override the local cache directory.",
        HelpName = "PATH"
    };

    public Option<string?> OutputFormat { get; } = new("--output-format")
    {
        Description = "Output format (concise, full, json).",
        HelpName = "FORMAT"
    };

    public Option<bool> Quiet { get; } = new("-q", "--quiet")
    {
        Description = "Suppress informational output."
    };

    public Option<bool[]> Verbose { get; } = new("-v", "--verbose")
    {
        Description = "Increase verbosity (repeatable).",
        Arity = ArgumentArity.Zero
    };

    public Option<bool> NoProgress { get; } = new("--no-progress")
    {
        Description = "Disable progress indicators."
    };

    public Option<string?> Color { get; } = new("--color")
    {
        Description = "Control colored output (auto, always, never).",
        HelpName = "MODE"
    };

    public Option<bool> ExitZero { get; } = new("--exit-zero")
    {
        Description = "Do not fail on documentation findings (operational failures still exit 2)."
    };

    public Option<bool>? AllowUnsafe { get; }

    public AnalysisCommandOptions(bool includeUpdateOnlyOptions)
    {
        if (includeUpdateOnlyOptions)
        {
            AllowUnsafe = new Option<bool>("--allow-unsafe")
            {
                Description = "Also apply contract changes ReScribe judges appropriate."
            };
        }
    }

    public void AddTo(Command command)
    {
        command.Arguments.Add(Paths);

        command.Options.Add(Project);
        command.Options.Add(Exclude);
        command.Options.Add(ForceExclude);
        command.Options.Add(ShowFiles);

        command.Options.Add(MinVisibility);
        command.Options.Add(Require);
        command.Options.Add(Optional);
        command.Options.Add(Remove);
        command.Options.Add(Ignore);

        command.Options.Add(Config);
        command.Options.Add(Isolated);
        command.Options.Add(ShowSettings);
        command.Options.Add(Provider);
        command.Options.Add(Model);

        command.Options.Add(NoCache);
        command.Options.Add(Force);
        command.Options.Add(CacheDir);

        command.Options.Add(OutputFormat);
        command.Options.Add(Quiet);
        command.Options.Add(Verbose);
        command.Options.Add(NoProgress);
        command.Options.Add(Color);
        command.Options.Add(ExitZero);

        if (AllowUnsafe is not null)
        {
            command.Options.Add(AllowUnsafe);
        }
    }

    public BoundAnalysisOptions Bind(string commandName, ParseResult parseResult)
    {
        VisibilityLevel? minVisibility = null;
        var rawMinVis = parseResult.GetValue(MinVisibility);
        if (rawMinVis is not null)
        {
            if (!ConfigParsingHelpers.TryParseVisibility(rawMinVis, out var parsedVis))
            {
                throw new ConfigurationException(
                    $"Invalid value '{rawMinVis}' for '--min-visibility'. Expected one of: public, internal, private.");
            }

            minVisibility = parsedVis;
        }

        LlmProviderKind? provider = null;
        var rawProvider = parseResult.GetValue(Provider);
        if (rawProvider is not null)
        {
            if (!ConfigParsingHelpers.TryParseProvider(rawProvider, out var parsedProvider))
            {
                throw new ConfigurationException(
                    $"Invalid value '{rawProvider}' for '--provider'. Expected one of: openai, anthropic, gemini, azure-openai, openai-compatible.");
            }

            provider = parsedProvider;
        }

        var rawModel = parseResult.GetValue(Model);
        if (rawModel is not null && string.IsNullOrWhiteSpace(rawModel))
        {
            throw new ConfigurationException("Option '--model' must be a non-empty string.");
        }

        OutputFormat? outputFormat = null;
        var rawOutputFormat = parseResult.GetValue(OutputFormat);
        if (rawOutputFormat is not null)
        {
            if (!ConfigParsingHelpers.TryParseOutputFormat(rawOutputFormat, out var parsedFormat))
            {
                throw new ConfigurationException(
                    $"Invalid value '{rawOutputFormat}' for '--output-format'. Expected one of: concise, full, json.");
            }

            outputFormat = parsedFormat;
        }

        var color = ColorMode.Auto;
        var rawColor = parseResult.GetValue(Color);
        if (rawColor is not null)
        {
            if (!ConfigParsingHelpers.TryParseColorMode(rawColor, out var parsedColor))
            {
                throw new ConfigurationException(
                    $"Invalid value '{rawColor}' for '--color'. Expected one of: auto, always, never.");
            }

            color = parsedColor;
        }

        var overrides = new CliConfigOverrides(
            ConfigPath: parseResult.GetValue(Config),
            Isolated: parseResult.GetValue(Isolated),
            MinVisibility: minVisibility,
            RequireSelectors: parseResult.GetValue(Require),
            OptionalSelectors: parseResult.GetValue(Optional),
            RemoveSelectors: parseResult.GetValue(Remove),
            IgnoreSelectors: parseResult.GetValue(Ignore),
            ExcludePatterns: parseResult.GetValue(Exclude),
            ForceExclude: parseResult.GetValue(ForceExclude),
            Provider: provider,
            Model: rawModel,
            OutputFormat: outputFormat,
            CacheDir: parseResult.GetValue(CacheDir));

        var verbosity = parseResult.GetResult(Verbose)?.IdentifierTokenCount ?? 0;

        return new BoundAnalysisOptions(
            CommandName: commandName,
            Paths: parseResult.GetValue(Paths) ?? [],
            ProjectPath: parseResult.GetValue(Project),
            ShowFiles: parseResult.GetValue(ShowFiles),
            ShowSettings: parseResult.GetValue(ShowSettings),
            NoCache: parseResult.GetValue(NoCache),
            Force: parseResult.GetValue(Force),
            Quiet: parseResult.GetValue(Quiet),
            Verbosity: verbosity,
            NoProgress: parseResult.GetValue(NoProgress),
            Color: color,
            ExitZero: parseResult.GetValue(ExitZero),
            AllowUnsafe: AllowUnsafe is not null && parseResult.GetValue(AllowUnsafe),
            ConfigOverrides: overrides);
    }
}
