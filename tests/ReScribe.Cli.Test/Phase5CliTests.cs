using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ReScribe.Cli.Test;

public sealed class Phase5CliTests
{
    private sealed class ContradictionM06FakeClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var userText = messages.Last().Text ?? string.Empty;

            if (userText.Contains("M:App.Billing.Apply", StringComparison.Ordinal))
            {
                // M06-style mistagged contract edit on E0 (Contradicted claim).
                const string json = """
                    {
                      "claims": [
                        {
                          "element_id": "E0",
                          "claim_text": "Throws ArgumentOutOfRangeException when discount is negative.",
                          "judgment": "Contradicted",
                          "observed_behavior": "Negative discounts are clamped to zero instead of throwing.",
                          "evidence": "Line uses Math.Max(0, discount).",
                          "recommendation": "likely_defect"
                        }
                      ],
                      "proposed_edits": [
                        {
                          "action": "update_section",
                          "target_element_id": "E0",
                          "tag": "summary",
                          "name": null,
                          "content": "Applies discount, clamping negative values to zero.",
                          "classification": "safe_structural",
                          "reason": "Update summary to match code."
                        }
                      ]
                    }
                    """;
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)) { FinishReason = ChatFinishReason.Stop });
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "{\"claims\":[],\"proposed_edits\":[]}"))
            {
                FinishReason = ChatFinishReason.Stop
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task EndToEnd_MissingProviderExits2_CheckReportsRS1001_UpdateBlocksM06_AndAllowUnsafeApplies()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p5-cli-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />\n");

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

            var csPath = Path.Combine(root, "Billing.cs");
            const string originalSource = """
                using System;
                namespace App;

                /// <summary>Billing operations.</summary>
                public static class Billing
                {
                    /// <summary>Throws ArgumentOutOfRangeException when discount is negative.</summary>
                    /// <param name="discount">Discount amount.</param>
                    /// <returns>Effective discount.</returns>
                    public static int Apply(int discount) => Math.Max(0, discount);
                }
                """;
            File.WriteAllText(csPath, originalSource);

            RunRestore(csproj);

            // 1. No provider configured -> check fails fast with RS9001 and exit 2!
            using (var so = new StringWriter())
            using (var se = new StringWriter())
            {
                var exit = await CliApp.RunAsync(["check"], so, se, workingDirectory: root);
                Assert.Equal(2, exit);
                Assert.Contains("RS9001", se.ToString());
            }

            var fakeClient = new ContradictionM06FakeClient();

            // 2. `check --output-format json` reports RS1001 with f-<8hex> finding_id and exits 1!
            using (var so = new StringWriter())
            using (var se = new StringWriter())
            {
                var exit = await CliApp.RunAsync(
                    ["check", "--output-format", "json"],
                    so,
                    se,
                    workingDirectory: root,
                    chatClientOverride: fakeClient);
                Assert.Equal(1, exit);

                using var doc = JsonDocument.Parse(so.ToString());
                var finding = doc.RootElement.GetProperty("findings")[0];
                Assert.Equal("RS1001", finding.GetProperty("diagnostic_id").GetString());
                Assert.StartsWith("f-", finding.GetProperty("finding_id").GetString());
                Assert.Equal("likely_defect", finding.GetProperty("recommendation").GetString());
            }

            // 3. Default `update`: DeterministicEditGuard BLOCKS M06 mistagged edit, preserves file, exits 1!
            using (var so = new StringWriter())
            using (var se = new StringWriter())
            {
                var exit = await CliApp.RunAsync(
                    ["update", "--output-format", "json"],
                    so,
                    se,
                    workingDirectory: root,
                    chatClientOverride: fakeClient);
                Assert.Equal(1, exit);
                Assert.Equal(originalSource, await File.ReadAllTextAsync(csPath));

                using var doc = JsonDocument.Parse(so.ToString());
                Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("applied_safe").GetInt32());
                Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("review_required").GetInt32());
            }

            // 4. `update --allow-unsafe`: applies contract edit as category="unsafe" and exits 0!
            using (var so = new StringWriter())
            using (var se = new StringWriter())
            {
                var exit = await CliApp.RunAsync(
                    ["update", "--allow-unsafe", "--output-format", "json"],
                    so,
                    se,
                    workingDirectory: root,
                    chatClientOverride: fakeClient);
                Assert.Equal(0, exit);

                using var doc = JsonDocument.Parse(so.ToString());
                Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("applied_unsafe").GetInt32());
                Assert.Equal("unsafe", doc.RootElement.GetProperty("applied")[0].GetProperty("category").GetString());
                Assert.Contains("clamping negative values to zero", await File.ReadAllTextAsync(csPath));
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            }
        }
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
