using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Commands;

public static class InspectionRenderer
{
    public static void RenderFiles(
        TextWriter output,
        IReadOnlyList<string> selectedFiles,
        string workingDirectory)
    {
        foreach (var file in selectedFiles)
        {
            output.WriteLine(ConfigParsingHelpers.FormatDisplayPath(file, workingDirectory));
        }
    }

    public static void RenderSettings(
        TextWriter output,
        ResolvedProjectConfig project,
        IReadOnlyList<ResolvedFileConfig> fileConfigs,
        ResolvedFileConfig? baselineFallback,
        string workingDirectory)
    {
        output.WriteLine("Project settings:");

        var configFileDisplay = project.Isolated
            ? "(isolated)"
            : project.TomlConfigPath is not null
                ? ConfigParsingHelpers.FormatDisplayPath(project.TomlConfigPath, project.WorkspaceRoot)
                : "(none)";

        WriteKeyValue(output, "  config_file:", configFileDisplay, project.Isolated ? "[cli]" : null);
        WriteKeyValue(
            output,
            "  output_format:",
            ConfigParsingHelpers.FormatOutputFormat(project.OutputFormat.Value),
            project.OutputFormat.Origin.Format());
        WriteKeyValue(
            output,
            "  cache_dir:",
            ConfigParsingHelpers.FormatDisplayPath(project.CacheDir.Value, project.WorkspaceRoot),
            project.CacheDir.Origin.Format());

        output.WriteLine();
        output.WriteLine("LLM settings:");

        var providerText = project.Llm.Provider.Value is { } provider
            ? ConfigParsingHelpers.FormatProvider(provider)
            : "(not configured)";
        WriteKeyValue(output, "  provider:", providerText, project.Llm.Provider.Origin.Format());

        var modelText = string.IsNullOrWhiteSpace(project.Llm.Model.Value)
            ? "(not configured)"
            : project.Llm.Model.Value;
        WriteKeyValue(output, "  model:", modelText, project.Llm.Model.Origin.Format());

        if (project.Llm.Endpoint.Value is not null)
        {
            WriteKeyValue(output, "  endpoint:", project.Llm.Endpoint.Value.ToString(), project.Llm.Endpoint.Origin.Format());
        }

        // Never emit actual credential values; only show the source and presence status.
        string apiKeyText;
        string apiKeyOrigin;
        if (project.Llm.ApiKeySource == ApiKeySource.CredentialsFile)
        {
            apiKeyText = "stored credentials (set)";
            apiKeyOrigin = project.Llm.CredentialsFilePath is not null
                ? $"[{project.Llm.CredentialsFilePath}]"
                : "[credentials]";
        }
        else if (string.IsNullOrEmpty(project.Llm.ApiKeyEnv.Value))
        {
            apiKeyText = "(none)";
            apiKeyOrigin = project.Llm.ApiKeyEnv.Origin.Format();
        }
        else
        {
            apiKeyText = $"{project.Llm.ApiKeyEnv.Value} ({(project.Llm.ApiKeyPresent ? "set" : "not set")})";
            apiKeyOrigin = project.Llm.ApiKeyEnv.Origin.Format();
        }

        WriteKeyValue(output, "  api_key:", apiKeyText, apiKeyOrigin);

        WriteKeyValue(output, "  concurrency:", project.Llm.Concurrency.Value.ToString(), project.Llm.Concurrency.Origin.Format());
        WriteKeyValue(output, "  max_retries:", project.Llm.MaxRetries.Value.ToString(), project.Llm.MaxRetries.Origin.Format());
        WriteKeyValue(output, "  timeout_seconds:", project.Llm.TimeoutSeconds.Value.ToString(), project.Llm.TimeoutSeconds.Origin.Format());

        if (project.ExcludePatterns.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Exclusions:");
            foreach (var exclude in project.ExcludePatterns)
            {
                WriteKeyValue(output, "  exclude:", exclude.Value, exclude.Origin.Format());
            }
        }

        if (fileConfigs.Count > 0)
        {
            foreach (var fileConfig in fileConfigs)
            {
                output.WriteLine();
                var displayFile = ConfigParsingHelpers.FormatDisplayPath(fileConfig.FilePath, workingDirectory);
                output.WriteLine($"File: {displayFile}");
                output.WriteLine();
                RenderFileConfigBody(output, fileConfig);
            }
        }
        else if (baselineFallback is not null)
        {
            output.WriteLine();
            output.WriteLine("Baseline file settings (no C# files selected):");
            output.WriteLine();
            RenderFileConfigBody(output, baselineFallback);
        }
    }

    private static void RenderFileConfigBody(TextWriter output, ResolvedFileConfig fileConfig)
    {
        var visibilityText = ConfigParsingHelpers.FormatVisibility(fileConfig.MinVisibility.Value);
        output.WriteLine($"Minimum visibility: {visibilityText,-14}{fileConfig.MinVisibility.Origin.Format()}");
        output.WriteLine();
        output.WriteLine("Section policies:");

        foreach (var section in DocSectionMatrix.AllSections)
        {
            var resolved = fileConfig.Sections[section];
            var name = $"{DocSectionMatrix.ToSelectorName(section)}:";
            var policy = ConfigParsingHelpers.FormatSectionPolicy(resolved.Value);
            output.WriteLine($"  {name,-12}{policy,-20}{resolved.Origin.Format()}");
        }
    }

    private static void WriteKeyValue(TextWriter output, string label, string value, string? origin)
    {
        if (origin is null)
        {
            output.WriteLine($"{label,-20}{value}");
        }
        else
        {
            output.WriteLine($"{label,-20}{value,-26}{origin}");
        }
    }
}
