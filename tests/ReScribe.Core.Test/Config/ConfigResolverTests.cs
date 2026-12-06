using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Config;

public sealed class ConfigResolverTests
{
    [Fact]
    public void ResolveForFile_BuiltInDefaults_MatchAgreedV1Matrix()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("Metric.cs", "public class Metric {}");

        var resolver = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, new FakeEnvironmentReader());
        var resolved = resolver.ResolveForFile(file);

        Assert.Equal(VisibilityLevel.Internal, resolved.MinVisibility.Value);
        Assert.Equal("[default]", resolved.MinVisibility.Origin.Format());

        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Summary].Value);
        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Param].Value);
        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Returns].Value);
        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.TypeParam].Value);
        Assert.Equal(SectionPolicy.Optional, resolved.Sections[DocSection.Value].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Exception].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Remarks].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Example].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.SeeAlso].Value);

        Assert.Equal(
            Path.GetFullPath(Path.Combine(ws.RootPath, ".rescribe", "cache")),
            resolver.ProjectConfig.CacheDir.Value);
    }

    [Fact]
    public void ResolveForFile_AllFourPrecedenceLayers_MergePerSettingWithExactProvenance()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", """
            [sections]
            exception = "remove"
            """);
        ws.WriteFile(".editorconfig", """
            root = true

            [*.cs]
            rescribe_section_typeparam = optional
            """);
        var file = ws.WriteFile("src/Metric.cs", "public class Metric {}");

        var cli = new CliConfigOverrides(IgnoreSelectors: ["returns"]);
        var resolver = ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader());
        var resolved = resolver.ResolveForFile(file);

        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Summary].Value);
        Assert.Equal("[default]", resolved.Sections[DocSection.Summary].Origin.Format());

        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Param].Value);
        Assert.Equal("[default]", resolved.Sections[DocSection.Param].Origin.Format());

        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Returns].Value);
        Assert.Equal("[cli]", resolved.Sections[DocSection.Returns].Origin.Format());

        Assert.Equal(SectionPolicy.Optional, resolved.Sections[DocSection.TypeParam].Value);
        Assert.Equal("[.editorconfig:4]", resolved.Sections[DocSection.TypeParam].Origin.Format());

        Assert.Equal(SectionPolicy.Remove, resolved.Sections[DocSection.Exception].Value);
        Assert.Equal("[rescribe.toml:2]", resolved.Sections[DocSection.Exception].Origin.Format());

        Assert.Equal(SectionPolicy.Optional, resolved.Sections[DocSection.Value].Value);
        Assert.Equal("[default]", resolved.Sections[DocSection.Value].Origin.Format());
    }

    [Fact]
    public void ResolveForFile_CliAllAndExplicit_ExplicitWinsRegardlessOfOrder()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("Foo.cs", "public class Foo {}");

        var cli = new CliConfigOverrides(
            RequireSelectors: ["summary"],
            RemoveSelectors: ["exception"],
            IgnoreSelectors: ["all"]);

        var resolver = ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader());
        var resolved = resolver.ResolveForFile(file);

        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Summary].Value);
        Assert.Equal(SectionPolicy.Remove, resolved.Sections[DocSection.Exception].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Param].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Returns].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.TypeParam].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Value].Value);
    }

    [Fact]
    public void Create_CliConflictingSectionPolicies_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        var cli = new CliConfigOverrides(
            RequireSelectors: ["summary"],
            IgnoreSelectors: ["summary"]);

        var ex = Assert.Throws<ConfigurationException>(() =>
            ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader()));

        Assert.Equal("RS9001", ex.DiagnosticId);
        Assert.Contains("summary", ex.Message);
    }

    [Fact]
    public void Create_CliConflictingAllPolicies_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        var cli = new CliConfigOverrides(
            RemoveSelectors: ["all"],
            IgnoreSelectors: ["all"]);

        var ex = Assert.Throws<ConfigurationException>(() =>
            ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader()));

        Assert.Equal("RS9001", ex.DiagnosticId);
    }

    [Fact]
    public void ResolveForFile_UnsupportedEffectivePolicy_RequireAll_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("Foo.cs", "public class Foo {}");

        var cli = new CliConfigOverrides(RequireSelectors: ["all"]);
        var resolver = ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader());

        var ex = Assert.Throws<ConfigurationException>(() => resolver.ResolveForFile(file));

        Assert.Equal("RS9001", ex.DiagnosticId);
        Assert.Contains("exception=required", ex.Message);
        Assert.Contains("remarks=required", ex.Message);
        Assert.Contains("example=required", ex.Message);
        Assert.Contains("seealso=required", ex.Message);
    }

    [Fact]
    public void ResolveForFile_RequireAllWithUnsupportedExplicitlyIgnored_Succeeds()
    {
        using var ws = new TempWorkspace();
        var file = ws.WriteFile("Foo.cs", "public class Foo {}");

        var cli = new CliConfigOverrides(
            RequireSelectors: ["all"],
            IgnoreSelectors: ["exception,remarks,example,seealso"]);
        var resolver = ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader());
        var resolved = resolver.ResolveForFile(file);

        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Summary].Value);
        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.Value].Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Exception].Value);
    }

    [Fact]
    public void ResolveForFile_TomlExceptionRequired_ThrowsRS9001WithTomlOrigin()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", """
            [sections]
            exception = "required"
            """);
        var file = ws.WriteFile("Foo.cs", "public class Foo {}");

        var resolver = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, new FakeEnvironmentReader());
        var ex = Assert.Throws<ConfigurationException>(() => resolver.ResolveForFile(file));

        Assert.Equal("RS9001", ex.DiagnosticId);
        Assert.Contains("[rescribe.toml:2]", ex.Message);
    }

    [Fact]
    public void Create_UnknownCliSelector_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        var cli = new CliConfigOverrides(RemoveSelectors: ["exceptions"]);

        var ex = Assert.Throws<ConfigurationException>(() =>
            ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader()));

        Assert.Equal("RS9001", ex.DiagnosticId);
        Assert.Contains("exceptions", ex.Message);
    }

    [Fact]
    public void ResolveForFile_Isolated_IgnoresBothTomlAndEditorConfig()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", """
            min_visibility = "public"
            [sections]
            exception = "remove"
            """);
        ws.WriteFile(".editorconfig", """
            root = true
            [*.cs]
            rescribe_section_typeparam = optional
            """);
        var file = ws.WriteFile("Foo.cs", "public class Foo {}");

        var cli = new CliConfigOverrides(Isolated: true);
        var resolver = ConfigResolver.Create(ws.RootPath, cli, new FakeEnvironmentReader());
        var resolved = resolver.ResolveForFile(file);

        Assert.Equal(VisibilityLevel.Internal, resolved.MinVisibility.Value);
        Assert.Equal(SectionPolicy.Ignore, resolved.Sections[DocSection.Exception].Value);
        Assert.Equal(SectionPolicy.Required, resolved.Sections[DocSection.TypeParam].Value);
    }

    [Fact]
    public void LlmCredentials_ResolveFromEnvOnly_AndValidateReadiness()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", """
            [llm]
            provider = "openai"
            model = "gpt-5.4-mini"
            """);

        var missingEnv = new FakeEnvironmentReader();
        var resolverMissing = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, missingEnv);
        Assert.Equal("OPENAI_API_KEY", resolverMissing.ProjectConfig.Llm.ApiKeyEnv.Value);
        Assert.False(resolverMissing.ProjectConfig.Llm.ApiKeyPresent);
        Assert.Throws<ConfigurationException>(() => resolverMissing.ValidateLlmReadyForAnalysis());

        var presentEnv = new FakeEnvironmentReader(new Dictionary<string, string>
        {
            ["OPENAI_API_KEY"] = "sk-super-secret-value"
        });
        var resolverPresent = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, presentEnv);
        Assert.True(resolverPresent.ProjectConfig.Llm.ApiKeyPresent);
        resolverPresent.ValidateLlmReadyForAnalysis();
    }

    [Fact]
    public void LlmProvider_OpenAiCompatible_RequiresEndpointAndAllowsNoApiKey()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", """
            [llm]
            provider = "openai-compatible"
            model = "qwen3:14b"
            """);

        // Missing endpoint fails fast.
        var ex = Assert.Throws<ConfigurationException>(() =>
            ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, new FakeEnvironmentReader()));
        Assert.Equal("RS9001", ex.DiagnosticId);

        ws.WriteFile("rescribe.toml", """
            [llm]
            provider = "openai-compatible"
            model = "qwen3:14b"
            endpoint = "http://localhost:11434/v1"
            """);

        var resolver = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, new FakeEnvironmentReader());
        Assert.Null(resolver.ProjectConfig.Llm.ApiKeyEnv.Value);
        resolver.ValidateLlmReadyForAnalysis();
    }
}
