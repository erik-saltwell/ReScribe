using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Config;

public sealed class EditorConfigResolverTests
{
    private static (ResolvedValue<VisibilityLevel>, Dictionary<DocSection, ResolvedValue<SectionPolicy>>)
        CreateDefaultBaseline()
    {
        var minVis = new ResolvedValue<VisibilityLevel>(VisibilityLevel.Internal, ConfigOrigin.Default);
        var sections = DocSectionMatrix.AllSections.ToDictionary(
            s => s,
            s => new ResolvedValue<SectionPolicy>(DocSectionMatrix.GetDefaultPolicy(s), ConfigOrigin.Default));
        return (minVis, sections);
    }

    [Fact]
    public void ApplyForFile_StopsAtRootTrue_AndAppliesParentToChildTopToBottom()
    {
        using var ws = new TempWorkspace();
        // Outer file above root=true must be ignored.
        ws.WriteFile(".editorconfig", """
            [*.cs]
            rescribe_min_visibility = private
            rescribe_section_summary = ignore
            """);

        ws.WriteFile("repo/.editorconfig", """
            root = true

            [*.cs]
            rescribe_section_typeparam = optional
            rescribe_section_exception = remove

            [src/**.cs]
            rescribe_section_value = required
            """);

        ws.WriteFile("repo/src/.editorconfig", """
            [*.cs]
            rescribe_min_visibility = public
            """);

        var target = ws.WriteFile("repo/src/Metric.cs", "public class Metric {}");
        var repoRoot = Path.Combine(ws.RootPath, "repo");
        var (baseVis, baseSections) = CreateDefaultBaseline();

        var resolver = new EditorConfigResolver();
        var (vis, sections) = resolver.ApplyForFile(target, repoRoot, baseVis, baseSections);

        Assert.Equal(VisibilityLevel.Public, vis.Value);
        Assert.Equal("[src/.editorconfig:2]", vis.Origin.Format());

        // Outer .editorconfig's summary=ignore was blocked by root=true.
        Assert.Equal(SectionPolicy.Required, sections[DocSection.Summary].Value);
        Assert.Equal("[default]", sections[DocSection.Summary].Origin.Format());

        Assert.Equal(SectionPolicy.Optional, sections[DocSection.TypeParam].Value);
        Assert.Equal("[.editorconfig:4]", sections[DocSection.TypeParam].Origin.Format());

        Assert.Equal(SectionPolicy.Remove, sections[DocSection.Exception].Value);
        Assert.Equal("[.editorconfig:5]", sections[DocSection.Exception].Origin.Format());

        Assert.Equal(SectionPolicy.Required, sections[DocSection.Value].Value);
        Assert.Equal("[.editorconfig:8]", sections[DocSection.Value].Origin.Format());
    }

    [Fact]
    public void ApplyForFile_BlockOrderedSectionAll_ResetsEarlierBlocksButExplicitInSameBlockOverrides()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile(".editorconfig", """
            root = true

            [*.cs]
            rescribe_section_exception = remove
            rescribe_section_typeparam = optional

            [tests/**.cs]
            rescribe_section_summary = optional
            rescribe_section_all = ignore
            """);

        var testFile = ws.WriteFile("tests/Unit/OrderTests.cs", "class OrderTests {}");
        var (baseVis, baseSections) = CreateDefaultBaseline();

        var resolver = new EditorConfigResolver();
        var (_, sections) = resolver.ApplyForFile(testFile, ws.RootPath, baseVis, baseSections);

        // Explicit key in the same block overrides rescribe_section_all even when written before it.
        Assert.Equal(SectionPolicy.Optional, sections[DocSection.Summary].Value);
        Assert.Equal("[.editorconfig:8]", sections[DocSection.Summary].Origin.Format());

        // Earlier block's exception=remove and typeparam=optional were wiped by block 2's rescribe_section_all=ignore.
        Assert.Equal(SectionPolicy.Ignore, sections[DocSection.Exception].Value);
        Assert.Equal("[.editorconfig:9]", sections[DocSection.Exception].Origin.Format());
        Assert.Equal(SectionPolicy.Ignore, sections[DocSection.TypeParam].Value);
        Assert.Equal("[.editorconfig:9]", sections[DocSection.TypeParam].Origin.Format());
        Assert.Equal(SectionPolicy.Ignore, sections[DocSection.Param].Value);
    }

    [Fact]
    public void ApplyForFile_Unset_RestoresPostTomlBaseline()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile(".editorconfig", """
            root = true

            [*.cs]
            rescribe_min_visibility = private
            rescribe_section_all = ignore
            rescribe_section_exception = ignore

            [src/**.cs]
            rescribe_min_visibility = unset
            rescribe_section_exception = unset
            rescribe_section_all = unset
            """);

        var srcFile = ws.WriteFile("src/Billing.cs", "class Billing {}");

        var tomlOriginVis = new ConfigOrigin(ConfigLayer.Toml, "rescribe.toml", 1);
        var tomlOriginExc = new ConfigOrigin(ConfigLayer.Toml, "rescribe.toml", 4);
        var baseVis = new ResolvedValue<VisibilityLevel>(VisibilityLevel.Public, tomlOriginVis);
        var baseSections = DocSectionMatrix.AllSections.ToDictionary(
            s => s,
            s => new ResolvedValue<SectionPolicy>(DocSectionMatrix.GetDefaultPolicy(s), ConfigOrigin.Default));
        baseSections[DocSection.Exception] = new ResolvedValue<SectionPolicy>(SectionPolicy.Remove, tomlOriginExc);

        var resolver = new EditorConfigResolver();
        var (vis, sections) = resolver.ApplyForFile(srcFile, ws.RootPath, baseVis, baseSections);

        // Restored back to post-TOML baseline, not default!
        Assert.Equal(VisibilityLevel.Public, vis.Value);
        Assert.Equal("[rescribe.toml:1]", vis.Origin.Format());

        Assert.Equal(SectionPolicy.Remove, sections[DocSection.Exception].Value);
        Assert.Equal("[rescribe.toml:4]", sections[DocSection.Exception].Origin.Format());

        // rescribe_section_all = unset restored non-explicit sections back to default baseline.
        Assert.Equal(SectionPolicy.Required, sections[DocSection.Summary].Value);
        Assert.Equal("[default]", sections[DocSection.Summary].Origin.Format());
    }

    [Theory]
    [InlineData("*.cs", "Foo.cs", true)]
    [InlineData("*.cs", "src/Sub/Foo.cs", true)]
    [InlineData("*.cs", "Foo.csx", false)]
    [InlineData("src/PublicApi/**.cs", "src/PublicApi/Api.cs", true)]
    [InlineData("src/PublicApi/**.cs", "src/PublicApi/V1/Api.cs", true)]
    [InlineData("src/PublicApi/**.cs", "other/src/PublicApi/Api.cs", false)]
    [InlineData("src/**/Foo.cs", "src/Foo.cs", true)]
    [InlineData("src/**/Foo.cs", "src/A/B/Foo.cs", true)]
    [InlineData("{Alpha,Beta}.cs", "src/Alpha.cs", true)]
    [InlineData("{Alpha,Beta}.cs", "src/Beta.cs", true)]
    [InlineData("{Alpha,Beta}.cs", "src/Gamma.cs", false)]
    [InlineData("File{1..3}.cs", "File2.cs", true)]
    [InlineData("File{1..3}.cs", "File4.cs", false)]
    [InlineData("Item[0-9].cs", "Item7.cs", true)]
    [InlineData("Item[!0-9].cs", "ItemA.cs", true)]
    [InlineData("Item[!0-9].cs", "Item7.cs", false)]
    public void CompileEditorConfigGlob_MatchesSpecPatterns(string glob, string path, bool expected)
    {
        var regex = EditorConfigResolver.CompileEditorConfigGlob(glob);
        Assert.Equal(expected, regex.IsMatch(path));
    }

    [Fact]
    public void ApplyForFile_UnknownRescribeKey_ThrowsRS9001WithLineNumber()
    {
        using var ws = new TempWorkspace();
        ws.WriteFile(".editorconfig", """
            root = true

            [*.cs]
            rescribe_section_exceptions = remove
            """);

        var target = ws.WriteFile("Foo.cs", "class Foo {}");
        var (baseVis, baseSections) = CreateDefaultBaseline();

        var resolver = new EditorConfigResolver();
        var ex = Assert.Throws<ConfigurationException>(() =>
            resolver.ApplyForFile(target, ws.RootPath, baseVis, baseSections));

        Assert.Equal("RS9001", ex.DiagnosticId);
        Assert.Equal(4, ex.LineNumber);
    }
}
