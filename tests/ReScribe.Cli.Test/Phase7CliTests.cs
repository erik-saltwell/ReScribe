using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using ReScribe.Cli;
using ReScribe.Core.Config;

namespace ReScribe.Cli.Test;

public sealed class Phase7CliTests
{
    private sealed class StubEnv(IDictionary<string, string>? vars = null) : IEnvironmentReader
    {
        private readonly Dictionary<string, string> _vars = vars is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(vars, StringComparer.Ordinal);

        public string? GetEnvironmentVariable(string name) =>
            _vars.TryGetValue(name, out var value) ? value : null;
    }

    private static string CreateRestoredProject(string root, string sourceFileName, string sourceContent, string? tomlContent = null)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />\n");
        File.WriteAllText(Path.Combine(root, "Demo.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(root, "rescribe.toml"), tomlContent ?? """
            [llm]
            provider = "openai"
            model = "gpt-5.4-mini"
            """);

        var srcPath = Path.Combine(root, sourceFileName);
        File.WriteAllText(srcPath, sourceContent);

        var psi = new ProcessStartInfo("dotnet", $"restore \"{Path.Combine(root, "Demo.csproj")}\" --nologo -v quiet --disable-build-servers -nr:false")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi)!;
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit(30_000);
        Assert.Equal(0, proc.ExitCode);
        _ = outTask.Result + errTask.Result;

        return srcPath;
    }

    [Fact]
    public async Task FullAffirmationLifecycle_Update_Accept_SuppressedCheck_CodeEditExpiryWithReason_AndDeadMemberPruning()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p7-aff-{Guid.NewGuid():N}");
        var fakeHome = Path.Combine(Path.GetTempPath(), $"rescribe-p7-home-{Guid.NewGuid():N}");
        Directory.CreateDirectory(fakeHome);

        try
        {
            var srcPath = CreateRestoredProject(root, "DiscountEngine.cs", """
                namespace Demo;

                /// <summary>Applies promotional discounts.</summary>
                public static class DiscountEngine
                {
                    /// <summary>Returns zero when the discount code is expired.</summary>
                    /// <param name="amount">The order subtotal.</param>
                    /// <returns>The discount amount.</returns>
                    public static decimal Apply(decimal amount) => amount * 0.1m;
                }
                """);

            var llm = new LifecycleChatClient();
            var env = new StubEnv(new Dictionary<string, string> { ["OPENAI_API_KEY"] = "sk-test" });

            // 1. Initial `update` surfaces RS1001 [f-...] with interactive stderr install-skill hint; affirmations.toml does NOT exist yet.
            var stdout1 = new StringWriter();
            var stderr1 = new StringWriter();
            var exit1 = await CliApp.RunAsync(
                ["update", "--output-format", "full"],
                stdout1, stderr1,
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm,
                userHomeOverride: fakeHome,
                isInteractiveStdout: false,
                isInteractiveStderr: true);

            Assert.Equal(1, exit1);
            Assert.Contains("RS1001", stdout1.ToString(), StringComparison.Ordinal);
            Assert.Contains("claim:", stdout1.ToString(), StringComparison.Ordinal);
            Assert.Contains("observed:", stdout1.ToString(), StringComparison.Ordinal);
            Assert.Contains("evidence:", stdout1.ToString(), StringComparison.Ordinal);
            Assert.Contains("recommendation:", stdout1.ToString(), StringComparison.Ordinal);
            Assert.Contains("rescribe install-skill", stderr1.ToString(), StringComparison.Ordinal);
            var affPath = Path.Combine(root, ".rescribe", "affirmations.toml");
            Assert.False(File.Exists(affPath));

            // Grab exact finding_id via JSON check.
            var jsonOut = new StringWriter();
            var jsonExit = await CliApp.RunAsync(
                ["check", "--output-format", "json"],
                jsonOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm);
            Assert.Equal(1, jsonExit);
            using var jsonDoc = JsonDocument.Parse(jsonOut.ToString());
            var findingId = jsonDoc.RootElement.GetProperty("findings")[0].GetProperty("finding_id").GetString()!;
            Assert.StartsWith("f-", findingId, StringComparison.Ordinal);

            // 2. Unknown finding ID fails with exit 2 and RS9001.
            var badErr = new StringWriter();
            var badExit = await CliApp.RunAsync(
                ["accept", "f-00000000"],
                new StringWriter(), badErr,
                workingDirectory: root,
                environmentReader: env);
            Assert.Equal(2, badExit);
            Assert.Contains("RS9001", badErr.ToString(), StringComparison.Ordinal);

            // 3. `accept <finding_id> --reason ...` creates `.rescribe/affirmations.toml`.
            var acceptOut = new StringWriter();
            var acceptExit = await CliApp.RunAsync(
                ["accept", findingId, "--reason", "Expired codes are filtered before Apply is called."],
                acceptOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: env);
            Assert.Equal(0, acceptExit);
            Assert.True(File.Exists(affPath));
            var affText = File.ReadAllText(affPath);
            Assert.Contains("schema_version = 1", affText, StringComparison.Ordinal);
            Assert.Contains("Expired codes are filtered before Apply is called.", affText, StringComparison.Ordinal);

            // 4. Subsequent `check` suppresses the affirmed RS1001 and exits 0!
            var checkOut = new StringWriter();
            var checkExit = await CliApp.RunAsync(
                ["check", "--output-format", "json"],
                checkOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm);
            Assert.Equal(0, checkExit);
            using var suppressedDoc = JsonDocument.Parse(checkOut.ToString());
            Assert.Equal(0, suppressedDoc.RootElement.GetProperty("summary").GetProperty("findings_total").GetInt32());

            // 5. Modify the member's code -> affirmation expires, next check re-analyzes and passes recorded `reason` to LLM!
            llm.ObservedUserPrompts.Clear();
            File.WriteAllText(srcPath, """
                namespace Demo;

                /// <summary>Applies promotional discounts.</summary>
                public static class DiscountEngine
                {
                    /// <summary>Returns zero when the discount code is expired.</summary>
                    /// <param name="amount">The order subtotal.</param>
                    /// <returns>The discount amount.</returns>
                    public static decimal Apply(decimal amount) => amount * 0.2m;
                }
                """);

            var expiredOut = new StringWriter();
            var expiredExit = await CliApp.RunAsync(
                ["check"],
                expiredOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm);
            Assert.Equal(1, expiredExit);
            Assert.Contains(llm.ObservedUserPrompts, p =>
                p.Contains("=== EXPIRED AFFIRMATION HINT ===", StringComparison.Ordinal) &&
                p.Contains("Expired codes are filtered before Apply is called.", StringComparison.Ordinal));

            // 6. Delete member Apply and run full `update` -> dead affirmation is pruned from `.rescribe/affirmations.toml`!
            File.WriteAllText(srcPath, """
                namespace Demo;

                /// <summary>Applies promotional discounts.</summary>
                public static class DiscountEngine
                {
                }
                """);

            var pruneExit = await CliApp.RunAsync(
                ["update"],
                new StringWriter(), new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm);
            Assert.Equal(0, pruneExit);
            var prunedText = File.ReadAllText(affPath);
            Assert.DoesNotContain("DiscountEngine.Apply", prunedText, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
            TryDelete(fakeHome);
        }
    }

    [Fact]
    public async Task StatsHandEditTracking_CleanPreservesStats_AndCleanAllWipesEverything()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p7-stats-{Guid.NewGuid():N}");
        try
        {
            var srcPath = CreateRestoredProject(root, "Greeter.cs", """
                namespace Demo;

                /// <summary>Greeting helpers.</summary>
                public static class Greeter
                {
                    public static string Hello(string name) => "Hi " + name;
                }
                """);

            var llm = new GenerationAndCleanChatClient();
            var env = new StubEnv(new Dictionary<string, string> { ["OPENAI_API_KEY"] = "sk-test" });

            // 1. Cold `update` generates missing doc for Hello and tracks it in SQLite.
            var updExit = await CliApp.RunAsync(
                ["update"],
                new StringWriter(), new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm);
            Assert.Equal(0, updExit);
            var afterGen = File.ReadAllText(srcPath);
            Assert.Contains("Builds a greeting message.", afterGen, StringComparison.Ordinal);

            // 2. Developer hand-edits the generated XML doc WITHOUT changing executable code!
            var handEdited = afterGen.Replace("Builds a greeting message.", "Formats a friendly greeting for the given user.", StringComparison.Ordinal);
            File.WriteAllText(srcPath, handEdited);

            var chkExit = await CliApp.RunAsync(
                ["check"],
                new StringWriter(), new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: llm);
            Assert.Equal(0, chkExit);

            // 3. `stats --output-format json` reports tracked generated doc + 1 manual edit without code change!
            var statsOut1 = new StringWriter();
            var statsExit1 = await CliApp.RunAsync(
                ["stats", "--output-format", "json"],
                statsOut1, new StringWriter(),
                workingDirectory: root,
                environmentReader: env);
            Assert.Equal(0, statsExit1);
            using (var doc1 = JsonDocument.Parse(statsOut1.ToString()))
            {
                Assert.True(doc1.RootElement.GetProperty("cache_exists").GetBoolean());
                Assert.True(doc1.RootElement.GetProperty("total_runs").GetInt64() >= 2);
                Assert.Equal(1, doc1.RootElement.GetProperty("generated_docs_tracked").GetInt64());
                Assert.Equal(1, doc1.RootElement.GetProperty("manually_edited_without_code_change").GetInt64());
            }

            // 4. `clean` (without --all) preserves local usage stats!
            var cleanOut = new StringWriter();
            var cleanExit = await CliApp.RunAsync(
                ["clean"],
                cleanOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: env);
            Assert.Equal(0, cleanExit);
            Assert.Contains("preserved", cleanOut.ToString(), StringComparison.OrdinalIgnoreCase);

            var statsOut2 = new StringWriter();
            await CliApp.RunAsync(
                ["stats", "--output-format", "json"],
                statsOut2, new StringWriter(),
                workingDirectory: root,
                environmentReader: env);
            using (var doc2 = JsonDocument.Parse(statsOut2.ToString()))
            {
                Assert.True(doc2.RootElement.GetProperty("total_runs").GetInt64() >= 2);
                Assert.Equal(1, doc2.RootElement.GetProperty("manually_edited_without_code_change").GetInt64());
            }

            // 5. `clean --all` wipes BOTH cache AND stats!
            var cleanAllExit = await CliApp.RunAsync(
                ["clean", "--all"],
                new StringWriter(), new StringWriter(),
                workingDirectory: root,
                environmentReader: env);
            Assert.Equal(0, cleanAllExit);

            var statsOut3 = new StringWriter();
            await CliApp.RunAsync(
                ["stats", "--output-format", "json"],
                statsOut3, new StringWriter(),
                workingDirectory: root,
                environmentReader: env);
            using (var doc3 = JsonDocument.Parse(statsOut3.ToString()))
            {
                Assert.Equal(0, doc3.RootElement.GetProperty("total_runs").GetInt64());
                Assert.Equal(0, doc3.RootElement.GetProperty("manually_edited_without_code_change").GetInt64());
            }
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task MidRunFailure_Cancellation_AndExitZeroPrecedence_EmitValidJsonAndNeverWritePartialFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p7-fail-{Guid.NewGuid():N}");
        try
        {
            var initialSrc = """
                namespace Demo;

                /// <summary>Math helpers.</summary>
                public static class MathOps
                {
                    /// <summary>Always returns positive numbers.</summary>
                    /// <param name="x">Input value.</param>
                    /// <returns>Result.</returns>
                    public static int Broken(int x) => -x;

                    public static int MissingDoc(int y) => y + 1;
                }
                """;

            var srcPath = CreateRestoredProject(root, "MathOps.cs", initialSrc);
            var env = new StubEnv(new Dictionary<string, string> { ["OPENAI_API_KEY"] = "sk-test" });

            // 1. Mixed finding + provider failure with `--exit-zero`: exit code MUST STILL BE 2 (`2 > 1 > 0`) and valid JSON `"complete": false`!
            var mixedOut = new StringWriter();
            var mixedExit = await CliApp.RunAsync(
                ["check", "--output-format", "json", "--exit-zero"],
                mixedOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: new AlwaysRefuseChatClient());
            Assert.Equal(2, mixedExit);

            using (var doc = JsonDocument.Parse(mixedOut.ToString()))
            {
                Assert.Equal(1, doc.RootElement.GetProperty("schema_version").GetInt32());
                Assert.False(doc.RootElement.GetProperty("complete").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("findings").GetArrayLength() >= 1); // RS2001 on MissingDoc
                Assert.True(doc.RootElement.GetProperty("errors").GetArrayLength() >= 1);   // RS9003 on Broken
            }

            // 2. Mid-run cancellation during `update --output-format json`: valid JSON `"complete": false`, `RS9003`, exit 2, disk unchanged!
            using var cts = new CancellationTokenSource();
            var cancellingClient = new CancelOnCallChatClient(cts);
            var cancelOut = new StringWriter();
            var cancelExit = await CliApp.RunAsync(
                ["update", "--output-format", "json"],
                cancelOut, new StringWriter(),
                cancellationToken: cts.Token,
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: cancellingClient);

            Assert.Equal(2, cancelExit);
            using (var cancelDoc = JsonDocument.Parse(cancelOut.ToString()))
            {
                Assert.Equal(1, cancelDoc.RootElement.GetProperty("schema_version").GetInt32());
                Assert.Equal("update", cancelDoc.RootElement.GetProperty("command").GetString());
                Assert.False(cancelDoc.RootElement.GetProperty("complete").GetBoolean());
                Assert.Contains(
                    cancelDoc.RootElement.GetProperty("errors").EnumerateArray(),
                    e => e.GetProperty("diagnostic_id").GetString() == "RS9003");
            }

            // Disk file must remain 100% untouched on cancellation!
            Assert.Equal(initialSrc, File.ReadAllText(srcPath));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task InstallSkill_SupportsDefaultProjectCustomPath_RejectsConflict_AndSilencesUpdateHint()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p7-skill-{Guid.NewGuid():N}");
        var fakeHome = Path.Combine(Path.GetTempPath(), $"rescribe-p7-skillhome-{Guid.NewGuid():N}");
        var customDir = Path.Combine(Path.GetTempPath(), $"rescribe-p7-skillcustom-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(fakeHome);

        try
        {
            // 1. Conflict error when both --project and --path are supplied
            var conflictErr = new StringWriter();
            var conflictExit = await CliApp.RunAsync(
                ["install-skill", "--project", "--path", customDir],
                new StringWriter(), conflictErr,
                workingDirectory: root,
                userHomeOverride: fakeHome);
            Assert.Equal(2, conflictExit);
            Assert.Contains("RS9001", conflictErr.ToString(), StringComparison.Ordinal);

            // 2. Default install -> ~/.agents/skills/rescribe-review/SKILL.md
            var defOut = new StringWriter();
            var defExit = await CliApp.RunAsync(
                ["install-skill"],
                defOut, new StringWriter(),
                workingDirectory: root,
                userHomeOverride: fakeHome);
            Assert.Equal(0, defExit);
            var defaultSkillPath = Path.Combine(fakeHome, ".agents", "skills", "rescribe-review", "SKILL.md");
            Assert.True(File.Exists(defaultSkillPath));
            var skillContent = File.ReadAllText(defaultSkillPath);
            Assert.Contains("name: rescribe-review", skillContent, StringComparison.Ordinal);
            Assert.Contains("rescribe_version:", skillContent, StringComparison.Ordinal);
            Assert.Contains("NEVER autonomously resolve", skillContent, StringComparison.Ordinal);
            Assert.Contains("simplify_comment", skillContent, StringComparison.Ordinal);
            Assert.DoesNotContain("{{RESCRIBE_VERSION}}", skillContent, StringComparison.Ordinal);

            // 3. Re-running updates/overwrites cleanly
            File.WriteAllText(defaultSkillPath, "old stale content");
            var updOut = new StringWriter();
            var updExit = await CliApp.RunAsync(
                ["install-skill"],
                updOut, new StringWriter(),
                workingDirectory: root,
                userHomeOverride: fakeHome);
            Assert.Equal(0, updExit);
            Assert.Contains("Updated", updOut.ToString(), StringComparison.Ordinal);
            Assert.Contains("name: rescribe-review", File.ReadAllText(defaultSkillPath), StringComparison.Ordinal);

            // 3b. When ~/.claude exists, bare `install-skill` auto-installs there too without creating absent agent dirs.
            Directory.CreateDirectory(Path.Combine(fakeHome, ".claude"));
            var claudeDetectOut = new StringWriter();
            var claudeDetectExit = await CliApp.RunAsync(
                ["install-skill"],
                claudeDetectOut, new StringWriter(),
                workingDirectory: root,
                userHomeOverride: fakeHome);
            Assert.Equal(0, claudeDetectExit);
            var claudeSkillPath = Path.Combine(fakeHome, ".claude", "skills", "rescribe-review", "SKILL.md");
            Assert.True(File.Exists(claudeSkillPath));
            Assert.False(Directory.Exists(Path.Combine(fakeHome, ".cursor")));
            Assert.Contains(claudeSkillPath, claudeDetectOut.ToString(), StringComparison.Ordinal);

            // 4. --project install -> <workspace>/.agents/skills/rescribe-review/SKILL.md
            var projExit = await CliApp.RunAsync(
                ["install-skill", "--project"],
                new StringWriter(), new StringWriter(),
                workingDirectory: root,
                userHomeOverride: fakeHome);
            Assert.Equal(0, projExit);
            Assert.True(File.Exists(Path.Combine(root, ".agents", "skills", "rescribe-review", "SKILL.md")));

            // 5. --path DIR install -> <DIR>/rescribe-review/SKILL.md
            var customExit = await CliApp.RunAsync(
                ["install-skill", "--path", customDir],
                new StringWriter(), new StringWriter(),
                workingDirectory: root,
                userHomeOverride: fakeHome);
            Assert.Equal(0, customExit);
            Assert.True(File.Exists(Path.Combine(customDir, "rescribe-review", "SKILL.md")));

            // 6. Now that skill is installed, interactive `update` exiting 1 does NOT print the install-skill hint!
            CreateRestoredProject(root, "DiscountEngine.cs", """
                namespace Demo;

                /// <summary>Applies discounts.</summary>
                public static class DiscountEngine
                {
                    /// <summary>Returns zero when expired.</summary>
                    /// <param name="amount">Subtotal.</param>
                    /// <returns>Discount.</returns>
                    public static decimal Apply(decimal amount) => amount * 0.1m;
                }
                """);

            var env = new StubEnv(new Dictionary<string, string> { ["OPENAI_API_KEY"] = "sk-test" });
            var stderrAfterInstall = new StringWriter();
            var updateExit = await CliApp.RunAsync(
                ["update"],
                new StringWriter(), stderrAfterInstall,
                workingDirectory: root,
                environmentReader: env,
                chatClientOverride: new LifecycleChatClient(),
                userHomeOverride: fakeHome,
                isInteractiveStdout: false,
                isInteractiveStderr: true);
            Assert.Equal(1, updateExit);
            Assert.DoesNotContain("install-skill", stderrAfterInstall.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
            TryDelete(fakeHome);
            TryDelete(customDir);
        }
    }

    [Fact]
    public async Task AuthCommand_SetStatusClear_AndShowSettingsRedactsStoredSecret()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rescribe-p7-auth-{Guid.NewGuid():N}");
        var fakeHome = Path.Combine(Path.GetTempPath(), $"rescribe-p7-authhome-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(fakeHome);

        try
        {
            const string secret = "sk-ant-super-secret-value-99999";
            var emptyEnv = new StubEnv();

            // 1. `rescribe auth set anthropic` via stdin stores key cleanly without printing it
            var setOut = new StringWriter();
            var setExit = await CliApp.RunAsync(
                ["auth", "set", "anthropic"],
                setOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: emptyEnv,
                userHomeOverride: fakeHome,
                stdinOverride: new StringReader(secret + "\n"));
            Assert.Equal(0, setExit);
            Assert.Contains("Saved anthropic API key", setOut.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(secret, setOut.ToString(), StringComparison.Ordinal);

            // 2. `rescribe auth status` reports `set [credentials]` and never leaks key
            var statusOut = new StringWriter();
            var statusExit = await CliApp.RunAsync(
                ["auth", "status"],
                statusOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: emptyEnv,
                userHomeOverride: fakeHome);
            Assert.Equal(0, statusExit);
            Assert.Contains("anthropic", statusOut.ToString(), StringComparison.Ordinal);
            Assert.Contains("set [credentials]", statusOut.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(secret, statusOut.ToString(), StringComparison.Ordinal);

            // 3. `--show-settings` shows stored credentials (set) and never leaks secret
            File.WriteAllText(Path.Combine(root, "rescribe.toml"), """
                [llm]
                provider = "anthropic"
                model = "claude-haiku-4-5"
                """);
            File.WriteAllText(Path.Combine(root, "Sample.cs"), "public class Sample {}");

            var settingsOut = new StringWriter();
            var settingsExit = await CliApp.RunAsync(
                ["check", "Sample.cs", "--show-settings"],
                settingsOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: emptyEnv,
                userHomeOverride: fakeHome);
            Assert.Equal(0, settingsExit);
            Assert.Contains("stored credentials (set)", settingsOut.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(secret, settingsOut.ToString(), StringComparison.Ordinal);

            // 4. `rescribe auth clear anthropic` removes stored key
            var clearOut = new StringWriter();
            var clearExit = await CliApp.RunAsync(
                ["auth", "clear", "anthropic"],
                clearOut, new StringWriter(),
                workingDirectory: root,
                environmentReader: emptyEnv,
                userHomeOverride: fakeHome);
            Assert.Equal(0, clearExit);
            Assert.Contains("Removed stored anthropic API key", clearOut.ToString(), StringComparison.Ordinal);

            // 5. Conflict error if both provider and --all are passed
            var badErr = new StringWriter();
            var badExit = await CliApp.RunAsync(
                ["auth", "clear", "anthropic", "--all"],
                new StringWriter(), badErr,
                workingDirectory: root,
                environmentReader: emptyEnv,
                userHomeOverride: fakeHome);
            Assert.Equal(2, badExit);
            Assert.Contains("RS9001", badErr.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
            TryDelete(fakeHome);
        }
    }

    private static void TryDelete(string path)
    {
        if (Directory.Exists(path))
        {
            try { Directory.Delete(path, recursive: true); } catch (IOException) { }
        }
    }

    private sealed class LifecycleChatClient : IChatClient
    {
        public ConcurrentBag<string> ObservedUserPrompts { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var userText = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            ObservedUserPrompts.Add(userText);

            var isApply = userText.Contains("DiscountEngine.Apply", StringComparison.Ordinal);
            var json = isApply
                ? """
                  {
                    "claims": [
                      {
                        "element_id": "E0",
                        "claim_text": "Returns zero when the discount code is expired.",
                        "evidence": "Method unconditionally returns amount * 0.1m without checking expiration.",
                        "judgment": "Contradicted",
                        "observed_behavior": "Always returns a percentage of amount regardless of expiration.",
                        "recommendation": "likely_defect"
                      }
                    ],
                    "proposed_edits": []
                  }
                  """
                : """
                  {
                    "claims": [],
                    "proposed_edits": []
                  }
                  """;

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                FinishReason = ChatFinishReason.Stop
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task Update_SeedsPostEditAnalysisCache_AndVerifyBypassesReadAndUpdatesCache()
    {
        var root = CreateTempDirectory();
        try
        {
            CreateRestoredProject(root, "Greeter.cs", """
                namespace Demo;

                /// <summary>Formats greetings.</summary>
                public static class Greeter
                {
                    public static string Format(string name) => $"Hi, {name}";
                }
                """);

            var client = new CountingGenerateAndVerifyChatClient();

            // 1. `update` generates missing docs for Format (1 generate call) and seeds clean analysis cache.
            var updOut = new StringWriter();
            var updExit = await CliApp.RunAsync(
                ["update", "--output-format", "json"],
                updOut, new StringWriter(),
                workingDirectory: root,
                chatClientOverride: client);
            Assert.Equal(0, updExit);
            Assert.Equal(1, client.GenerateCalls);
            var analyzeCallsAfterUpdate = client.AnalyzeCalls;

            // 2. Immediate `check` must hit the seeded cache with ZERO additional LLM calls!
            var chk1Out = new StringWriter();
            var chk1Exit = await CliApp.RunAsync(
                ["check", "--output-format", "json"],
                chk1Out, new StringWriter(),
                workingDirectory: root,
                chatClientOverride: client);
            Assert.Equal(0, chk1Exit);
            Assert.Equal(analyzeCallsAfterUpdate, client.AnalyzeCalls);

            // 3. `verify` bypasses cache reads, runs fresh ANALYZE_EXISTING_DOC, finds a contradiction, and caches it.
            client.ReturnContradictionOnAnalyze = true;
            var verOut = new StringWriter();
            var verExit = await CliApp.RunAsync(
                ["verify", "--output-format", "json"],
                verOut, new StringWriter(),
                workingDirectory: root,
                chatClientOverride: client);
            Assert.Equal(1, verExit);
            Assert.True(client.AnalyzeCalls > analyzeCallsAfterUpdate);
            var analyzeCallsAfterVerify = client.AnalyzeCalls;

            // 4. Subsequent `check` reads the fresh finding from cache with ZERO additional LLM calls!
            var chk2Out = new StringWriter();
            var chk2Exit = await CliApp.RunAsync(
                ["check", "--output-format", "json"],
                chk2Out, new StringWriter(),
                workingDirectory: root,
                chatClientOverride: client);
            Assert.Equal(1, chk2Exit);
            Assert.Equal(analyzeCallsAfterVerify, client.AnalyzeCalls);
            Assert.Contains("RS1001", chk2Out.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task StagedOption_FiltersToStagedFiles_AndRejectsExplicitPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            RunGit(root, "init");
            RunGit(root, "config", "user.email", "test@example.com");
            RunGit(root, "config", "user.name", "Test User");

            File.WriteAllText(Path.Combine(root, "Staged.cs"), "namespace Demo; public class Staged {}");
            File.WriteAllText(Path.Combine(root, "Unstaged.cs"), "namespace Demo; public class Unstaged {}");

            // 1. Conflicting --staged + explicit path -> exit 2 (RS9001).
            var conflictErr = new StringWriter();
            var conflictExit = await CliApp.RunAsync(
                ["check", "--staged", "Staged.cs"],
                new StringWriter(), conflictErr,
                workingDirectory: root);
            Assert.Equal(2, conflictExit);
            Assert.Contains("RS9001", conflictErr.ToString(), StringComparison.Ordinal);

            // 2. Nothing staged yet -> clean empty JSON report (exit 0).
            var emptyOut = new StringWriter();
            var emptyExit = await CliApp.RunAsync(
                ["check", "--staged", "--output-format", "json"],
                emptyOut, new StringWriter(),
                workingDirectory: root);
            Assert.Equal(0, emptyExit);
            using (var doc = JsonDocument.Parse(emptyOut.ToString()))
            {
                Assert.True(doc.RootElement.GetProperty("complete").GetBoolean());
                Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("files_checked").GetInt32());
            }

            // 3. Stage only Staged.cs -> --staged --show-files lists only Staged.cs.
            RunGit(root, "add", "Staged.cs");
            var showOut = new StringWriter();
            var showExit = await CliApp.RunAsync(
                ["verify", "--staged", "--show-files"],
                showOut, new StringWriter(),
                workingDirectory: root);
            Assert.Equal(0, showExit);
            Assert.Contains("Staged.cs", showOut.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("Unstaged.cs", showOut.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "rescribe-p7-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void RunGit(string workingDirectory, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = System.Diagnostics.Process.Start(psi)!;
        proc.WaitForExit();
        Assert.Equal(0, proc.ExitCode);
    }

    private sealed class CountingGenerateAndVerifyChatClient : IChatClient
    {
        public int GenerateCalls { get; private set; }
        public int AnalyzeCalls { get; private set; }
        public bool ReturnContradictionOnAnalyze { get; set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var schemaName = (options?.ResponseFormat as ChatResponseFormatJson)?.SchemaName ?? string.Empty;
            string json;
            if (schemaName == "rescribe_generate_doc")
            {
                GenerateCalls++;
                json = """
                    {
                      "use_inheritdoc": false,
                      "sections": [
                        { "tag": "summary", "name": null, "content": "Formats a greeting for the supplied name." },
                        { "tag": "param", "name": "name", "content": "The name to greet." },
                        { "tag": "returns", "name": null, "content": "The formatted greeting string." }
                      ]
                    }
                    """;
            }
            else
            {
                AnalyzeCalls++;
                var userPrompt = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
                var isFormat = userPrompt.Contains("M:Demo.Greeter.Format", StringComparison.Ordinal);
                json = ReturnContradictionOnAnalyze && isFormat
                    ? """
                      {
                        "claims": [
                          {
                            "element_id": "E0",
                            "claim_text": "Formats a greeting for the supplied name.",
                            "judgment": "Contradicted",
                            "evidence": "Synthetic verify test contradiction.",
                            "observed_behavior": "Synthetic mismatch.",
                            "recommendation": "likely_intentional_change"
                          }
                        ],
                        "proposed_edits": []
                      }
                      """
                    : """
                      {
                        "claims": [],
                        "proposed_edits": []
                      }
                      """;
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                FinishReason = ChatFinishReason.Stop
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class GenerationAndCleanChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var schemaName = (options?.ResponseFormat as ChatResponseFormatJson)?.SchemaName ?? string.Empty;
            var json = schemaName == "rescribe_generate_doc"
                ? """
                  {
                    "use_inheritdoc": false,
                    "sections": [
                      { "tag": "summary", "name": null, "content": "Builds a greeting message." },
                      { "tag": "param", "name": "name", "content": "The person to greet." },
                      { "tag": "returns", "name": null, "content": "The formatted greeting string." }
                    ]
                  }
                  """
                : """
                  {
                    "claims": [],
                    "proposed_edits": []
                  }
                  """;

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                FinishReason = ChatFinishReason.Stop
            });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class AlwaysRefuseChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Empty))
            {
                FinishReason = ChatFinishReason.ContentFilter
            });

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CancelOnCallChatClient(CancellationTokenSource cts) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cts.Cancel();
            cts.Token.ThrowIfCancellationRequested();
            throw new OperationCanceledException(cts.Token);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
