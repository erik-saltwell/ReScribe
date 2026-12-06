using System.Text.Json;
using ReScribe.Core.Config;

namespace ReScribe.Cli.Test;

public sealed class Phase1CliTests
{
    private sealed class TempDir : IDisposable
    {
        public string Path { get; }

        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rescribe-cli-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public void WriteFile(string relativePath, string content)
        {
            var full = System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
            }
        }
    }

    private sealed class StubEnv(IDictionary<string, string> values) : IEnvironmentReader
    {
        public string? GetEnvironmentVariable(string name) =>
            values.TryGetValue(name, out var v) ? v : null;
    }

    [Fact]
    public async Task ShowSettings_PrintsExactProvenanceAndRedactsSecrets()
    {
        using var dir = new TempDir();
        dir.WriteFile("rescribe.toml", """
            [llm]
            provider = "openai"
            model = "gpt-5.4-mini"

            [sections]
            exception = "remove"
            """);
        dir.WriteFile(".editorconfig", """
            root = true

            [*.cs]
            rescribe_section_typeparam = optional
            """);
        dir.WriteFile("src/Metric.cs", "public class Metric {}");

        const string secretValue = "sk-live-secret-do-not-leak-99999";
        var env = new StubEnv(new Dictionary<string, string> { ["OPENAI_API_KEY"] = secretValue });

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await CliApp.RunAsync(
            ["check", "src/Metric.cs", "--ignore", "returns", "--show-settings"],
            stdout,
            stderr,
            workingDirectory: dir.Path,
            environmentReader: env);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());

        var output = stdout.ToString();
        Assert.Contains("File: src/Metric.cs", output);
        Assert.Contains("Minimum visibility: internal", output);
        Assert.Contains("[default]", output);
        Assert.Contains("[rescribe.toml:6]", output);
        Assert.Contains("[.editorconfig:4]", output);
        Assert.Contains("[cli]", output);
        Assert.Contains("OPENAI_API_KEY (set)", output);
        Assert.DoesNotContain(secretValue, output);
    }

    [Fact]
    public async Task ShowFiles_AppliesExclusionsAndForceExclude()
    {
        using var dir = new TempDir();
        dir.WriteFile("rescribe.toml", """
            exclude = ["Migrations/"]
            """);
        dir.WriteFile("src/Alpha.cs", "public class Alpha {}");
        dir.WriteFile("src/Migrations/Init.cs", "public class Init {}");
        dir.WriteFile("src/SkipMe.cs", "public class SkipMe {}");

        using var stdout1 = new StringWriter();
        using var stderr1 = new StringWriter();
        var exit1 = await CliApp.RunAsync(
            ["check", "--exclude", "src/SkipMe.cs", "--show-files"],
            stdout1,
            stderr1,
            workingDirectory: dir.Path);

        Assert.Equal(0, exit1);
        Assert.Equal("src/Alpha.cs", stdout1.ToString().Trim());

        using var stdout2 = new StringWriter();
        using var stderr2 = new StringWriter();
        var exit2 = await CliApp.RunAsync(
            ["update", "src/Migrations/Init.cs", "--force-exclude", "--show-files"],
            stdout2,
            stderr2,
            workingDirectory: dir.Path);

        Assert.Equal(0, exit2);
        Assert.Equal(string.Empty, stdout2.ToString().Trim());
    }

    [Theory]
    [InlineData("check --require summary --ignore summary --show-settings")]
    [InlineData("check --require all --show-settings")]
    [InlineData("check --remove exceptions --show-settings")]
    [InlineData("check --exclude !keep.cs --show-files")]
    [InlineData("check --allow-unsafe --show-files")]
    public async Task InvalidCliConfiguration_ExitsWithCode2AndRS9001(string commandLine)
    {
        var args = commandLine.Split(' ');
        using var dir = new TempDir();
        dir.WriteFile("Foo.cs", "public class Foo {}");

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await CliApp.RunAsync(args, stdout, stderr, workingDirectory: dir.Path);

        Assert.Equal(2, exitCode);
        Assert.Contains("RS9001", stderr.ToString());
    }

    [Fact]
    public async Task InvalidConfigWithJsonOutput_EmitsValidSchemaVersion1JsonAndExits2()
    {
        using var dir = new TempDir();
        dir.WriteFile("rescribe.toml", "unknown_option = 42");
        dir.WriteFile("Foo.cs", "public class Foo {}");

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await CliApp.RunAsync(
            ["check", "--output-format", "json"],
            stdout,
            stderr,
            workingDirectory: dir.Path);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());

        using var doc = JsonDocument.Parse(stdout.ToString());
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schema_version").GetInt32());
        Assert.Equal("check", root.GetProperty("command").GetString());
        Assert.False(root.GetProperty("complete").GetBoolean());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("errors_total").GetInt32());
        Assert.Equal("RS9001", root.GetProperty("errors")[0].GetProperty("diagnostic_id").GetString());
    }
}
