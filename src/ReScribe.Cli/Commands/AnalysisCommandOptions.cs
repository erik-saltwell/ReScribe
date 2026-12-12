using System.CommandLine;
using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Commands;

/// <summary>
/// Carries the resolved command-line option values for an analysis command invocation, including target paths, output and progress flags, color mode, and configuration overrides.
/// </summary>
/// <param name="CommandName">The name of the analysis command being invoked.</param>
/// <param name="Paths">The read-only list of target paths to analyze.</param>
/// <param name="Staged">
/// <see langword="true"/> to restrict analysis to staged changes; otherwise, <see langword="false"/>.
/// </param>
/// <param name="ProjectPath">The project path to use, or <see langword="null"/> if none was specified.</param>
/// <param name="ShowFiles">
/// <see langword="true"/> to include the analyzed file list in output; otherwise, <see langword="false"/>.
/// </param>
/// <param name="ShowSettings">
/// <see langword="true"/> to include the effective settings in output; otherwise, <see langword="false"/>.
/// </param>
/// <param name="NoCache">
/// <see langword="true"/> to disable result caching for the invocation; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Force">
/// <see langword="true"/> to force the operation to proceed; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Quiet">
/// <see langword="true"/> to suppress non-essential output; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Verbosity">The requested output verbosity level.</param>
/// <param name="NoProgress">
/// <see langword="true"/> to suppress progress reporting; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Color">The <see cref="ColorMode"/> to apply to console output.</param>
/// <param name="ExitZero">
/// <see langword="true"/> to exit with a zero status regardless of analysis findings; otherwise, <see langword="false"/>.
/// </param>
/// <param name="AllowUnsafe">
/// <see langword="true"/> to permit operations flagged as unsafe; otherwise, <see langword="false"/>.
/// </param>
/// <param name="ConfigOverrides">
/// The <see cref="CliConfigOverrides"/> applied on top of the resolved configuration.
/// </param>
public sealed record BoundAnalysisOptions(
    string CommandName,
    IReadOnlyList<string> Paths,
    bool Staged,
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

/// <summary>
/// Defines the command-line arguments and options for the analysis command, provides <see cref="AddTo(Command)"/> to register them on a command, and <see cref="Bind(string, ParseResult)"/> to convert parsed values into a <see cref="BoundAnalysisOptions"/>. Invalid values for visibility, provider, model, output format, or color throw <see cref="ConfigurationException"/>, and <see cref="Bind(string, ParseResult)"/> throws the same exception when <c>--staged</c> is combined with explicit paths.
/// </summary>
public sealed class AnalysisCommandOptions
{
    /// <summary>
    /// Command-line argument that collects zero or more file, directory, project, or solution paths to process, named <c>paths</c>.
    /// </summary>
    public Argument<string[]> Paths { get; } = new("paths")
    {
        Description = "Files, directories, projects, or solutions to process.",
        Arity = ArgumentArity.ZeroOrMore
    };

    /// <summary>
    /// Option that enables processing only staged C# files in the current Git repository when specified on the command line as <c>--staged</c>.
    /// </summary>
    public Option<bool> Staged { get; } = new("--staged")
    {
        Description = "Process only staged C# files in the current Git repository."
    };

    /// <summary>
    /// Defines the <c>--project</c> option, which specifies the project that provides semantic analysis context. The value is displayed as <c>PATH</c> in usage help.
    /// </summary>
    public Option<string?> Project { get; } = new("--project")
    {
        Description = "Explicitly specify the project providing semantic analysis context.",
        HelpName = "PATH"
    };

    /// <summary>
    /// Gets the command-line option <c>--exclude</c> that accepts a <c>.gitignore</c>-style glob pattern to exclude matching files; the option can be repeated, with each occurrence supplying a single glob value.
    /// </summary>
    public Option<string[]> Exclude { get; } = new("--exclude")
    {
        Description = "Exclude matching files (.gitignore-style glob; repeatable).",
        HelpName = "GLOB",
        AllowMultipleArgumentsPerToken = false
    };

    /// <summary>
    /// Gets the command-line option <c>--force-exclude</c> that, when specified, applies configured exclusions even to file paths supplied explicitly on the command line.
    /// </summary>
    public Option<bool> ForceExclude { get; } = new("--force-exclude")
    {
        Description = "Apply exclusions even to explicitly supplied file paths."
    };

    /// <summary>
    /// Option that enables the <c>--show-files</c> flag, which displays the files selected for analysis without performing documentation analysis.
    /// </summary>
    public Option<bool> ShowFiles { get; } = new("--show-files")
    {
        Description = "Display selected files without performing documentation analysis."
    };

    /// <summary>
    /// Option definition for <c>--min-visibility</c> that restricts analysis to members whose effective visibility is at or above the specified level (<c>public</c>, <c>internal</c>, or <c>private</c>).
    /// </summary>
    public Option<string?> MinVisibility { get; } = new("--min-visibility")
    {
        Description = "Minimum effective member visibility (public, internal, private).",
        HelpName = "LEVEL"
    };

    /// <summary>
    /// Gets the option definition for <c>--require</c>, which specifies one or more documentation section names to require and maintain, shown in help as <c>&lt;SECTION&gt;</c>. Each token accepts a single argument, so multiple sections require repeated <c>--require</c> options.
    /// </summary>
    public Option<string[]> Require { get; } = new("--require")
    {
        Description = "Require and maintain documentation for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    /// <summary>
    /// Defines the <c>--optional</c> command-line option, which selects the section(s) whose existing documentation is maintained. Accepts one value per <c>--optional</c> token and displays <c>SECTION</c> as its help placeholder.
    /// </summary>
    public Option<string[]> Optional { get; } = new("--optional")
    {
        Description = "Maintain existing documentation for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    /// <summary>
    /// Defines the <c>--remove</c> command-line option, which accepts the section name(s) whose documentation should be prohibited and removed. Each occurrence of the option takes a single <c>SECTION</c> argument value.
    /// </summary>
    /// <value>
    /// The <see cref="System.CommandLine.Option{T}"/> for the <c>--remove</c> option, with a string array value type and single-argument-per-token parsing.
    /// </value>
    public Option<string[]> Remove { get; } = new("--remove")
    {
        Description = "Prohibit and remove documentation for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    /// <summary>
    /// Option definition for <c>--ignore</c> that accepts a single <c>SECTION</c> value per token, which leaves documentation unmanaged for the specified section(s) when provided.
    /// </summary>
    public Option<string[]> Ignore { get; } = new("--ignore")
    {
        Description = "Leave documentation unmanaged for the given section(s).",
        HelpName = "SECTION",
        AllowMultipleArgumentsPerToken = false
    };

    /// <summary>
    /// Option that specifies a path to a TOML configuration file for the analysis command, named <c>--config</c> on the command line and displayed with the placeholder <c>PATH</c> in usage help.
    /// </summary>
    public Option<string?> Config { get; } = new("--config")
    {
        Description = "Use a specific TOML configuration file.",
        HelpName = "PATH"
    };

    /// <summary>
    /// Option <c>--isolated</c> that, when specified, causes the command to ignore automatically discovered configuration files.
    /// </summary>
    public Option<bool> Isolated { get; } = new("--isolated")
    {
        Description = "Ignore automatically discovered configuration files."
    };

    /// <summary>
    /// Gets the option <c>--show-settings</c> that, when specified, displays the effective configuration without performing documentation analysis.
    /// </summary>
    public Option<bool> ShowSettings { get; } = new("--show-settings")
    {
        Description = "Display effective configuration without performing documentation analysis."
    };

    /// <summary>
    /// Option definition for <c>--provider</c> that overrides the configured LLM provider for the analysis command. Accepts a provider name such as <c>openai</c>, <c>anthropic</c>, <c>gemini</c>, <c>azure-openai</c>, or <c>openai-compatible</c>, and is shown in help with the placeholder <c>NAME</c>.
    /// </summary>
    public Option<string?> Provider { get; } = new("--provider")
    {
        Description = "Override configured LLM provider (openai, anthropic, gemini, azure-openai, openai-compatible).",
        HelpName = "NAME"
    };

    /// <summary>
    /// Option that overrides the configured LLM model identifier for the analysis command, named <c>--model</c> on the command line and displayed as <c>NAME</c> in help output.
    /// </summary>
    public Option<string?> Model { get; } = new("--model")
    {
        Description = "Override configured LLM model identifier.",
        HelpName = "NAME"
    };

    /// <summary>
    /// Gets the <c>--no-cache</c> option, which when specified on the command line causes analysis to neither read nor write persistent cached analysis results.
    /// </summary>
    public Option<bool> NoCache { get; } = new("--no-cache")
    {
        Description = "Neither read nor write persistent cached analysis results."
    };

    /// <summary>
    /// Option that enables fresh analysis, bypassing cached results and updating them, exposed on the command line as <c>--force</c>.
    /// </summary>
    public Option<bool> Force { get; } = new("--force")
    {
        Description = "Force fresh analysis, updating cached results."
    };

    /// <summary>
    /// Option definition for <c>--cache-dir</c> that overrides the local cache directory used by analysis commands. Its help placeholder is <c>PATH</c>, and it accepts an optional string value that defaults to <see langword="null"/> when omitted.
    /// </summary>
    public Option<string?> CacheDir { get; } = new("--cache-dir")
    {
        Description = "Override the local cache directory.",
        HelpName = "PATH"
    };

    /// <summary>
    /// Option definition for <c>--output-format</c> that selects the analysis output format (concise, full, or json), with a help placeholder named FORMAT. It is declared as a free-form string; the value is validated when the options are resolved, and an unrecognized value is rejected.
    /// </summary>
    public Option<string?> OutputFormat { get; } = new("--output-format")
    {
        Description = "Output format (concise, full, json).",
        HelpName = "FORMAT"
    };

    /// <summary>
    /// Gets the option that suppresses informational output when specified on the command line as <c>-q</c> or <c>--quiet</c>.
    /// </summary>
    public Option<bool> Quiet { get; } = new("-q", "--quiet")
    {
        Description = "Suppress informational output."
    };

    /// <summary>
    /// Defines the repeatable <c>-v</c> / <c>--verbose</c> command-line option, which takes no values and is bound as a <see cref="System.CommandLine.Option{T}"/> of <c>bool[]</c> whose element count reflects how many times the flag was supplied.
    /// </summary>
    public Option<bool[]> Verbose { get; } = new("-v", "--verbose")
    {
        Description = "Increase verbosity (repeatable).",
        Arity = ArgumentArity.Zero
    };

    /// <summary>
    /// Option that enables or disables progress indicators via the <c>--no-progress</c> command-line flag. Its help description is "Disable progress indicators."
    /// </summary>
    public Option<bool> NoProgress { get; } = new("--no-progress")
    {
        Description = "Disable progress indicators."
    };

    /// <summary>
    /// Defines the <c>--color</c> option, which controls colored output using the modes <c>auto</c>, <c>always</c>, or <c>never</c>. The option takes a value displayed as <c>MODE</c> in usage help.
    /// </summary>
    public Option<string?> Color { get; } = new("--color")
    {
        Description = "Control colored output (auto, always, never).",
        HelpName = "MODE"
    };

    /// <summary>
    /// Gets the <c>--exit-zero</c> option, which when specified prevents documentation findings from causing a non-zero exit code; operational failures still exit with code <c>2</c>.
    /// </summary>
    public Option<bool> ExitZero { get; } = new("--exit-zero")
    {
        Description = "Do not fail on documentation findings (operational failures still exit 2)."
    };

    /// <summary>
    /// Gets the command-line option that allows the analysis to proceed when unsafe conditions are detected, or <see langword="null"/> if the option is not configured.
    /// </summary>
    public Option<bool>? AllowUnsafe { get; }

    /// <summary>
    /// Creates an analysis command options instance that, when <paramref name="includeUpdateOnlyOptions"/> is <see langword="true"/>, configures <see cref="AllowUnsafe"/> as a <c>--allow-unsafe</c> option; otherwise <see cref="AllowUnsafe"/> remains <see langword="null"/>.
    /// </summary>
    /// <param name="includeUpdateOnlyOptions">
    /// <see langword="true"/> to create the <c>--allow-unsafe</c> option; <see langword="false"/> to leave it unconfigured.
    /// </param>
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

    /// <summary>
    /// Adds the analysis argument and all analysis option definitions exposed by this instance to <paramref name="command"/>, including <see cref="AllowUnsafe"/> only when it is configured.
    /// </summary>
    /// <param name="command">
    /// The command to which the <c>paths</c> argument and option definitions are added. Its <c>Arguments</c> and <c>Options</c> collections are mutated in place.
    /// </param>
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
        command.Options.Add(Staged);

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

    /// <summary>
    /// Converts the parsed values of the analysis command-line options into a <see cref="BoundAnalysisOptions"/>. Throws <see cref="ConfigurationException"/> if <c>--min-visibility</c>, <c>--provider</c>, <c>--output-format</c>, or <c>--color</c> has an unrecognized value, if <c>--model</c> is empty or whitespace, or if <c>--staged</c> is combined with explicit paths.
    /// </summary>
    /// <param name="commandName">
    /// The name of the analysis command, carried through to <see cref="BoundAnalysisOptions.CommandName"/>.
    /// </param>
    /// <param name="parseResult">
    /// The parsed command-line result from which option and argument values are read.
    /// </param>
    /// <returns>
    /// A <see cref="BoundAnalysisOptions"/> containing the resolved option values, with color defaulting to <see cref="ColorMode.Auto"/> when <c>--color</c> is not supplied.
    /// </returns>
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
        var paths = parseResult.GetValue(Paths) ?? [];
        var staged = parseResult.GetValue(Staged);
        if (staged && paths.Length > 0)
        {
            throw new ConfigurationException("Option '--staged' cannot be combined with explicit path arguments.");
        }

        return new BoundAnalysisOptions(
            CommandName: commandName,
            Paths: paths,
            Staged: staged,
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
