using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Config;

public sealed class TomlConfigLoaderTests
{
    [Fact]
    public void Parse_ValidFullSchema_PreservesExactLineNumbers()
    {
        var toml = """
            min_visibility = "public"
            exclude = [
              "Migrations/",
              "src/Legacy/**"
            ]
            output_format = "json"
            cache_dir = ".custom-cache"

            [llm]
            provider = "openai"
            model = "gpt-5.4-mini"
            endpoint = "https://api.example.com/v1"
            api_key_env = "MY_OPENAI_KEY"
            concurrency = 8
            max_retries = 5
            timeout_seconds = 90

            [sections]
            all = "ignore"
            summary = "required"
            exception = "remove"
            """;

        var loader = new TomlConfigLoader();
        var doc = loader.Parse(toml, "/repo/rescribe.toml", "rescribe.toml");

        Assert.Equal(VisibilityLevel.Public, doc.MinVisibility!.Value);
        Assert.Equal("[rescribe.toml:1]", doc.MinVisibility.Origin.Format());

        Assert.Equal(2, doc.Exclude.Count);
        Assert.Equal("Migrations/", doc.Exclude[0].Value);
        Assert.Equal("[rescribe.toml:3]", doc.Exclude[0].Origin.Format());
        Assert.Equal("src/Legacy/**", doc.Exclude[1].Value);
        Assert.Equal("[rescribe.toml:4]", doc.Exclude[1].Origin.Format());

        Assert.Equal(OutputFormat.Json, doc.OutputFormat!.Value);
        Assert.Equal("[rescribe.toml:6]", doc.OutputFormat.Origin.Format());

        Assert.Equal(".custom-cache", doc.CacheDir!.Value);
        Assert.Equal("[rescribe.toml:7]", doc.CacheDir.Origin.Format());

        Assert.Equal(LlmProviderKind.OpenAi, doc.Llm.Provider!.Value);
        Assert.Equal("[rescribe.toml:10]", doc.Llm.Provider.Origin.Format());
        Assert.Equal("gpt-5.4-mini", doc.Llm.Model!.Value);
        Assert.Equal("[rescribe.toml:11]", doc.Llm.Model.Origin.Format());
        Assert.Equal(new Uri("https://api.example.com/v1"), doc.Llm.Endpoint!.Value);
        Assert.Equal("[rescribe.toml:12]", doc.Llm.Endpoint.Origin.Format());
        Assert.Equal("MY_OPENAI_KEY", doc.Llm.ApiKeyEnv!.Value);
        Assert.Equal("[rescribe.toml:13]", doc.Llm.ApiKeyEnv.Origin.Format());
        Assert.Equal(8, doc.Llm.Concurrency!.Value);
        Assert.Equal("[rescribe.toml:14]", doc.Llm.Concurrency.Origin.Format());
        Assert.Equal(5, doc.Llm.MaxRetries!.Value);
        Assert.Equal("[rescribe.toml:15]", doc.Llm.MaxRetries.Origin.Format());
        Assert.Equal(90, doc.Llm.TimeoutSeconds!.Value);
        Assert.Equal("[rescribe.toml:16]", doc.Llm.TimeoutSeconds.Origin.Format());

        Assert.Equal(SectionPolicy.Ignore, doc.SectionAll!.Value);
        Assert.Equal("[rescribe.toml:19]", doc.SectionAll.Origin.Format());
        Assert.Equal(SectionPolicy.Required, doc.Sections[DocSection.Summary].Value);
        Assert.Equal("[rescribe.toml:20]", doc.Sections[DocSection.Summary].Origin.Format());
        Assert.Equal(SectionPolicy.Remove, doc.Sections[DocSection.Exception].Value);
        Assert.Equal("[rescribe.toml:21]", doc.Sections[DocSection.Exception].Origin.Format());
    }

    [Fact]
    public void Load_ClosestSingleToml_DoesNotCascadeMergeParentToml()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", """
            min_visibility = "private"
            [sections]
            exception = "remove"
            """);
        ws.WriteFile("sub/rescribe.toml", """
            output_format = "full"
            """);
        var leafDir = ws.CreateDirectory("sub/deep");

        var loader = new TomlConfigLoader();
        var doc = loader.Load(leafDir, explicitConfigPath: null, isolated: false);

        Assert.NotNull(doc);
        Assert.Equal(Path.Combine(ws.RootPath, "sub", "rescribe.toml"), doc.FilePath);
        Assert.Equal(OutputFormat.Full, doc.OutputFormat!.Value);
        // Parent's min_visibility and sections.exception must NOT bleed into child.
        Assert.Null(doc.MinVisibility);
        Assert.Empty(doc.Sections);
    }

    [Fact]
    public void Load_ExplicitConfigMissing_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        var loader = new TomlConfigLoader();

        var ex = Assert.Throws<ConfigurationException>(() =>
            loader.Load(ws.RootPath, "does-not-exist.toml", isolated: false));

        Assert.Equal("RS9001", ex.DiagnosticId);
    }

    [Fact]
    public void Load_ConfigCombinedWithIsolated_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile("rescribe.toml", "output_format = \"concise\"");
        var loader = new TomlConfigLoader();

        var ex = Assert.Throws<ConfigurationException>(() =>
            loader.Load(ws.RootPath, "rescribe.toml", isolated: true));

        Assert.Equal("RS9001", ex.DiagnosticId);
    }

    [Theory]
    [InlineData("unknown_key = true")]
    [InlineData("[unknown_table]\nfoo = 1")]
    [InlineData("[[affirmation]]\nmember = \"x\"")]
    [InlineData("[llm]\nunknown_llm = \"x\"")]
    [InlineData("[sections]\nexceptions = \"remove\"")]
    [InlineData("[sections]\nSummary = \"required\"")]
    [InlineData("min_visibility = \"protected\"")]
    [InlineData("output_format = \"sarif\"")]
    [InlineData("[llm]\nprovider = \"bedrock\"")]
    [InlineData("[llm]\nconcurrency = 0")]
    [InlineData("[llm]\nconcurrency = 33")]
    [InlineData("[llm]\nmax_retries = 11")]
    [InlineData("[llm]\ntimeout_seconds = 4")]
    [InlineData("[llm]\nendpoint = \"ftp://example.com\"")]
    [InlineData("[llm]\napi_key_env = \"BAD KEY=123\"")]
    [InlineData("exclude = [\"!keep.cs\"]")]
    [InlineData("not valid toml === [")]
    public void Parse_InvalidSchemaOrValues_ThrowsRS9001(string toml)
    {
        var loader = new TomlConfigLoader();

        var ex = Assert.Throws<ConfigurationException>(() =>
            loader.Parse(toml, "/repo/rescribe.toml", "rescribe.toml"));

        Assert.Equal("RS9001", ex.DiagnosticId);
        Assert.True(ex.LineNumber >= 1);
    }

    [Fact]
    public void Parse_DottedKeysAndInlineTables_AreSupportedWithLineNumbers()
    {
        var toml = """
            llm.provider = "anthropic"
            llm.model = "claude-sonnet"
            sections = { summary = "optional", exception = "remove" }
            """;

        var loader = new TomlConfigLoader();
        var doc = loader.Parse(toml, "/repo/rescribe.toml", "rescribe.toml");

        Assert.Equal(LlmProviderKind.Anthropic, doc.Llm.Provider!.Value);
        Assert.Equal(1, doc.Llm.Provider.Origin.LineNumber);
        Assert.Equal("claude-sonnet", doc.Llm.Model!.Value);
        Assert.Equal(2, doc.Llm.Model.Origin.LineNumber);
        Assert.Equal(SectionPolicy.Optional, doc.Sections[DocSection.Summary].Value);
        Assert.Equal(SectionPolicy.Remove, doc.Sections[DocSection.Exception].Value);
        Assert.Equal(3, doc.Sections[DocSection.Summary].Origin.LineNumber);
    }
}
