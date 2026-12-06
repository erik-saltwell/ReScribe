using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ReScribe.Cli.Test;

public sealed class Phase2CliTests
{
    [Fact]
    public async Task Check_MultiProjectSlnx_ReportsDeterministicRS2xxxWithZeroLlmCalls()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p2-cli-{Guid.NewGuid():N}");
        var passThroughLlm = new AllSupportedChatClient();
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />\n");
            File.WriteAllText(Path.Combine(root, "rescribe.toml"), """
                [sections]
                exception = "remove"
                """);

            var libDir = Path.Combine(root, "Lib");
            var appDir = Path.Combine(root, "App");
            Directory.CreateDirectory(libDir);
            Directory.CreateDirectory(appDir);

            File.WriteAllText(Path.Combine(libDir, "Lib.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(libDir, "MathLib.cs"), """
                namespace Lib;

                /// <summary>Math helpers.</summary>
                public static class MathLib
                {
                    /// <summary>Doubles a number.</summary>
                    /// <param name="x">Input value.</param>
                    /// <returns>Doubled value.</returns>
                    public static int Double(int x) => x * 2;
                }
                """);

            File.WriteAllText(Path.Combine(appDir, "App.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Lib\Lib.csproj" />
                  </ItemGroup>
                </Project>
                """);

            File.WriteAllText(Path.Combine(appDir, "Runner.cs"), """
                using Lib;
                namespace App;

                /// <summary>Application runner.</summary>
                public sealed class Runner
                {
                    /// <summary>Executes computation.</summary>
                    /// <param name="stale">Stale param.</param>
                    /// <exception cref="System.InvalidOperationException">Forbidden.</exception>
                    public int Run(int value) => MathLib.Double(value);
                }
                """);

            var slnxPath = Path.Combine(root, "Demo.slnx");
            File.WriteAllText(slnxPath, """
                <Solution>
                  <Project Path="Lib/Lib.csproj" />
                  <Project Path="App/App.csproj" />
                </Solution>
                """);

            RunRestore(slnxPath);

            // 1. Concise check across full .slnx -> exit 1 with RS2001, RS2002, RS2003
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var exitCode = await CliApp.RunAsync(
                ["check", "--output-format", "json", "-v"],
                stdout,
                stderr,
                workingDirectory: root,
                chatClientOverride: passThroughLlm);

            Assert.Equal(1, exitCode);
            Assert.Contains("Demo.slnx", stderr.ToString());

            using var doc = JsonDocument.Parse(stdout.ToString());
            var jsonRoot = doc.RootElement;
            Assert.Equal(1, jsonRoot.GetProperty("schema_version").GetInt32());
            Assert.True(jsonRoot.GetProperty("complete").GetBoolean());
            Assert.Equal(2, jsonRoot.GetProperty("summary").GetProperty("files_checked").GetInt32());

            var diagIds = jsonRoot.GetProperty("findings")
                .EnumerateArray()
                .Select(f => f.GetProperty("diagnostic_id").GetString())
                .ToList();

            Assert.Contains("RS2001", diagIds); // missing param 'value' and missing returns on Run
            Assert.Contains("RS2002", diagIds); // prohibited <exception>
            Assert.Contains("RS2003", diagIds); // obsolete <param name="stale">

            // 2. Clean file only (Lib/MathLib.cs) via Strategy B+ -> exit 0!
            using var stdoutClean = new StringWriter();
            using var stderrClean = new StringWriter();
            var cleanExit = await CliApp.RunAsync(
                ["check", "Lib/MathLib.cs", "-v"],
                stdoutClean,
                stderrClean,
                workingDirectory: root,
                chatClientOverride: passThroughLlm);

            Assert.Equal(0, cleanExit);
            Assert.Contains("Strategy B+", stderrClean.ToString());
            Assert.Contains("Found 0 findings", stdoutClean.ToString());

            // 3. --exit-zero turns findings exit 1 into exit 0
            using var stdoutZero = new StringWriter();
            using var stderrZero = new StringWriter();
            var zeroExit = await CliApp.RunAsync(
                ["check", "--exit-zero"],
                stdoutZero,
                stderrZero,
                workingDirectory: root,
                chatClientOverride: passThroughLlm);
            Assert.Equal(0, zeroExit);

            // 4. Delete restore assets -> RS9002 exit 2 EVEN with --exit-zero!
            Directory.Delete(Path.Combine(appDir, "obj"), recursive: true);
            using var stdoutErr = new StringWriter();
            using var stderrErr = new StringWriter();
            var errExit = await CliApp.RunAsync(
                ["check", "App/Runner.cs", "--exit-zero"],
                stdoutErr,
                stderrErr,
                workingDirectory: root);
            Assert.Equal(2, errExit);
            Assert.Contains("RS9002", stderrErr.ToString());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            }
        }
    }

    private sealed class AllSupportedChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "{\"claims\":[],\"proposed_edits\":[]}")));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static void RunRestore(string targetPath)
    {
        var psi = new ProcessStartInfo("dotnet", $"restore \"{targetPath}\" --nologo -v quiet --disable-build-servers -nr:false")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var p = Process.Start(psi)!;
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderrTask = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(60_000), $"dotnet restore timed out for {targetPath}");
        _ = stdoutTask.GetAwaiter().GetResult();
        _ = stderrTask.GetAwaiter().GetResult();
        Assert.Equal(0, p.ExitCode);
    }
}
