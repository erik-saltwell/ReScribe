using ReScribe.Core.Models;

namespace ReScribe.Core.Test;

public sealed class CoreModelsTests
{
    [Fact]
    public void DocSectionMatrix_HasClosedNineSectionSetAndAgreedV1Defaults()
    {
        Assert.Equal(9, DocSectionMatrix.AllSections.Count);

        Assert.Equal(SectionPolicy.Required, DocSectionMatrix.GetDefaultPolicy(DocSection.Summary));
        Assert.Equal(SectionPolicy.Required, DocSectionMatrix.GetDefaultPolicy(DocSection.Param));
        Assert.Equal(SectionPolicy.Required, DocSectionMatrix.GetDefaultPolicy(DocSection.Returns));
        Assert.Equal(SectionPolicy.Required, DocSectionMatrix.GetDefaultPolicy(DocSection.TypeParam));
        Assert.Equal(SectionPolicy.Optional, DocSectionMatrix.GetDefaultPolicy(DocSection.Value));
        Assert.Equal(SectionPolicy.Ignore, DocSectionMatrix.GetDefaultPolicy(DocSection.Exception));
        Assert.Equal(SectionPolicy.Ignore, DocSectionMatrix.GetDefaultPolicy(DocSection.Remarks));
        Assert.Equal(SectionPolicy.Ignore, DocSectionMatrix.GetDefaultPolicy(DocSection.Example));
        Assert.Equal(SectionPolicy.Ignore, DocSectionMatrix.GetDefaultPolicy(DocSection.SeeAlso));
    }

    [Fact]
    public void DocSectionMatrix_RejectsSemanticPoliciesOnNonSemanticV1Sections()
    {
        DocSection[] nonSemantic = [DocSection.Exception, DocSection.Remarks, DocSection.Example, DocSection.SeeAlso];

        foreach (var section in nonSemantic)
        {
            Assert.False(DocSectionMatrix.IsSupported(section, SectionPolicy.Required));
            Assert.False(DocSectionMatrix.IsSupported(section, SectionPolicy.Optional));
            Assert.True(DocSectionMatrix.IsSupported(section, SectionPolicy.Remove));
            Assert.True(DocSectionMatrix.IsSupported(section, SectionPolicy.Ignore));
        }

        Assert.False(DocSectionMatrix.TryParseSelector("exceptions", out _));
        Assert.False(DocSectionMatrix.TryParseSelector("inheritdoc", out _));
        Assert.False(DocSectionMatrix.TryParseSelector("include", out _));
    }

    [Fact]
    public void DiagnosticCatalog_RegistersAllV1DiagnosticsWithConsistentExitCodes()
    {
        Assert.Equal(12, DiagnosticCatalog.All.Count);
        Assert.Equal(DiagnosticCatalog.All.Count, DiagnosticCatalog.All.Select(d => d.Id).Distinct().Count());

        foreach (var descriptor in DiagnosticCatalog.All)
        {
            Assert.True(DiagnosticCatalog.TryGetById(descriptor.Id, out var resolved));
            Assert.Equal(descriptor, resolved);

            if (descriptor.Id.StartsWith("RS9", StringComparison.Ordinal))
            {
                Assert.True(DiagnosticCatalog.IsOperational(descriptor.Id));
                Assert.Equal(2, descriptor.DefaultExitCode);
            }
            else
            {
                Assert.False(DiagnosticCatalog.IsOperational(descriptor.Id));
                Assert.Equal(1, descriptor.DefaultExitCode);
            }
        }
    }

    [Fact]
    public void RunReport_ComputeExitCode_EnforcesStrictPrecedenceTwoOverOneOverZero()
    {
        var emptySummary = new RunSummary(1, 1, 1, 0, 0, 0, 0, 0);
        var cleanReport = new RunReport(1, "check", true, emptySummary, [], [], []);
        Assert.Equal(0, cleanReport.ComputeExitCode());

        var finding = new FindingItem(
            DiagnosticCatalog.ContradictedClaim.Id,
            "f-9a3c1e4b",
            FindingKind.ContractConflict,
            "src/Foo.cs",
            10,
            5,
            "M:Foo.Bar",
            "summary",
            "Contradicted claim");

        var findingReport = new RunReport(
            1,
            "check",
            true,
            new RunSummary(1, 1, 0, 0, 0, 1, 1, 0),
            [finding],
            [],
            []);
        Assert.Equal(1, findingReport.ComputeExitCode(exitZero: false));
        Assert.Equal(0, findingReport.ComputeExitCode(exitZero: true));

        var mixedErrorReport = new RunReport(
            1,
            "update",
            false,
            new RunSummary(1, 1, 0, 0, 0, 1, 1, 1),
            [finding],
            [],
            [new OperationalError(DiagnosticCatalog.AnalysisOrProviderFailure.Id, "src/Foo.cs", "M:Foo.Bar", "Timeout")]);

        // Exit 2 always wins over 1 and is never suppressed by --exit-zero.
        Assert.Equal(2, mixedErrorReport.ComputeExitCode(exitZero: false));
        Assert.Equal(2, mixedErrorReport.ComputeExitCode(exitZero: true));
    }

    [Fact]
    public void ConfigOrigin_FormatsExpectedProvenanceLabels()
    {
        Assert.Equal("[default]", ConfigOrigin.Default.Format());
        Assert.Equal("[cli]", ConfigOrigin.Cli.Format());
        Assert.Equal("[rescribe.toml:3]", new ConfigOrigin(ConfigLayer.Toml, "rescribe.toml", 3).Format());
        Assert.Equal("[.editorconfig:8]", new ConfigOrigin(ConfigLayer.EditorConfig, ".editorconfig", 8).Format());
    }
}
