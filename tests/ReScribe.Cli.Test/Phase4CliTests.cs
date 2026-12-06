using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ReScribe.Cli.Test;

public sealed class Phase4CliTests
{
    [Fact]
    public async Task Update_DeterministicCleanup_AppliesSafeEdits_IsIdempotent_AndPassesSubsequentCheck()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p4-cli-{Guid.NewGuid():N}");
        var passThroughLlm = new NoOpCleanChatClient();
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />\n");
            File.WriteAllText(Path.Combine(root, "rescribe.toml"), """
                [sections]
                exception = "remove"
                remarks = "ignore"
                """);

            var csproj = Path.Combine(root, "App.csproj");
            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                </Project>
                """);

            var csPath = Path.Combine(root, "Worker.cs");
            File.WriteAllText(csPath, """
                namespace App;

                /// <summary>Worker contract.</summary>
                public interface IWorker
                {
                    /// <summary>Executes work.</summary>
                    void Execute();
                }

                /// <summary>Default worker.</summary>
                public sealed class Worker : IWorker
                {
                    public void Execute() { }

                    /// <summary>Stops the worker.</summary>
                    /// <returns>Obsolete void returns.</returns>
                    /// <exception cref="System.Exception">Forbidden exception tag.</exception>
                    /// <remarks>  Custom preserved remark.  </remarks>
                    /// <response code="204">Custom preserved tag.</response>
                    public void Stop() { }
                }
                """);

            RunRestore(csproj);

            // 1. Run `rescribe update --output-format json` (0 LLM calls).
            using var stdout1 = new StringWriter();
            using var stderr1 = new StringWriter();
            var exit1 = await CliApp.RunAsync(
                ["update", "--output-format", "json"],
                stdout1,
                stderr1,
                workingDirectory: root,
                chatClientOverride: passThroughLlm);

            Assert.Equal(0, exit1);
            using (var doc = JsonDocument.Parse(stdout1.ToString()))
            {
                Assert.True(doc.RootElement.GetProperty("complete").GetBoolean());
                Assert.Equal(3, doc.RootElement.GetProperty("summary").GetProperty("applied_safe").GetInt32());
                Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("findings_total").GetInt32());
            }

            var updatedText = await File.ReadAllTextAsync(csPath);
            Assert.Contains("/// <inheritdoc/>", updatedText);
            Assert.DoesNotContain("<returns>", updatedText);
            Assert.DoesNotContain("<exception", updatedText);
            Assert.Contains("/// <remarks>  Custom preserved remark.  </remarks>", updatedText);
            Assert.Contains("/// <response code=\"204\">Custom preserved tag.</response>", updatedText);

            // 2. Subsequent `rescribe check` exits 0 with 0 findings!
            using var stdoutCheck = new StringWriter();
            using var stderrCheck = new StringWriter();
            var checkExit = await CliApp.RunAsync(["check"], stdoutCheck, stderrCheck, workingDirectory: root, chatClientOverride: passThroughLlm);
            Assert.Equal(0, checkExit);
            Assert.Contains("Found 0 findings", stdoutCheck.ToString());

            // 3. Second `rescribe update` applies 0 edits and leaves file byte-identical (idempotence!).
            using var stdout2 = new StringWriter();
            using var stderr2 = new StringWriter();
            var exit2 = await CliApp.RunAsync(
                ["update", "--output-format", "json"],
                stdout2,
                stderr2,
                workingDirectory: root,
                chatClientOverride: passThroughLlm);

            Assert.Equal(0, exit2);
            using (var doc2 = JsonDocument.Parse(stdout2.ToString()))
            {
                Assert.Equal(0, doc2.RootElement.GetProperty("summary").GetProperty("applied_safe").GetInt32());
            }

            Assert.Equal(updatedText, await File.ReadAllTextAsync(csPath));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            }
        }
    }

    private sealed class NoOpCleanChatClient : IChatClient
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
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(60_000));
        _ = o.GetAwaiter().GetResult();
        _ = e.GetAwaiter().GetResult();
        Assert.Equal(0, p.ExitCode);
    }
}
