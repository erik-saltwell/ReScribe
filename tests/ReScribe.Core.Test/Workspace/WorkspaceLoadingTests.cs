using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Config;
using ReScribe.Core.Roslyn;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Test.Workspace;

public sealed class WorkspaceLoadingTests(EdgeCaseFixturesHost fixtures) : IClassFixture<EdgeCaseFixturesHost>
{
    [Fact]
    public async Task E1_SlnxSlnCsproj_LoadCleanlyAndStrategyBPlusMatchesStrategyA()
    {
        var e1Dir = Path.Combine(fixtures.EdgeRoot, "E1_Slnx");
        var slnxPath = Path.Combine(e1Dir, "E1.slnx");
        var slnPath = Path.Combine(e1Dir, "E1.sln");
        var calcCs = Path.Combine(e1Dir, "E1.Core", "Calculator.cs");
        var orderCs = Path.Combine(e1Dir, "E1.App", "OrderTotalService.cs");

        var loader = new MsBuildWorkspaceLoader();
        var collector = new MemberCollector();
        var configResolver = ConfigResolver.Create(e1Dir, new CliConfigOverrides(Isolated: true));

        // 1) Strategy A via .slnx
        using var wsA = await loader.LoadAsync(e1Dir, [slnxPath], [calcCs, orderCs]);
        Assert.Equal(WorkspaceLoadMode.ExplicitSolution, wsA.Plan.Mode);
        Assert.Equal(2, wsA.TargetDocuments.Count);

        // Verify cross-project SemanticModel binding: _calc.Add -> E1.Core.Calculator.Add
        var orderDocA = wsA.TargetDocuments.Single(d => d.FilePath == orderCs);
        var invA = orderDocA.SyntaxTree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        var symA = orderDocA.SemanticModel.GetSymbolInfo(invA).Symbol;
        Assert.Equal("M:E1.Core.Calculator.Add(System.Int32,System.Int32)", symA?.GetDocumentationCommentId());

        var membersA = collector.CollectFromWorkspace(wsA, configResolver);

        // 2) Classic .sln
        using var wsSln = await loader.LoadAsync(e1Dir, [slnPath], [calcCs, orderCs]);
        Assert.Equal(2, wsSln.TargetDocuments.Count);

        // 3) Strategy B+ single-owner file-scoped (OrderTotalService.cs -> SingleProject E1.App.csproj + transitive E1.Core)
        // Note: E1_Slnx has both E1.slnx and E1.sln, so pass --project OR test SubsetSolution via two explicit .csproj.
        // First verify ambiguous solution detection fails fast with RS9002 when both E1.slnx and E1.sln coexist!
        var ambigEx = await Assert.ThrowsAsync<WorkspaceLoadException>(() =>
            loader.LoadAsync(e1Dir, [orderCs], [orderCs]));
        Assert.Equal("RS9002", ambigEx.DiagnosticId);
        Assert.Contains("Multiple solution files", ambigEx.Message);

        // Explicit SingleProject load via E1.App.csproj
        var appCsproj = Path.Combine(e1Dir, "E1.App", "E1.App.csproj");
        using var wsSingle = await loader.LoadAsync(e1Dir, [orderCs], [orderCs], explicitProjectPath: appCsproj);
        Assert.Equal(WorkspaceLoadMode.ExplicitProject, wsSingle.Plan.Mode);
        var orderDocB = Assert.Single(wsSingle.TargetDocuments);
        var invB = orderDocB.SyntaxTree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        var symB = orderDocB.SemanticModel.GetSymbolInfo(invB).Symbol;
        Assert.Equal(symA?.GetDocumentationCommentId(), symB?.GetDocumentationCommentId());

        // Strategy B+ SubsetSolution (2 owning projects on one BuildHost)
        var coreCsproj = Path.Combine(e1Dir, "E1.Core", "E1.Core.csproj");
        var subsetPlan = new WorkspaceLoadPlan(
            WorkspaceLoadMode.SubsetSolution,
            SolutionPath: null,
            TargetProjectPaths: [appCsproj, coreCsproj],
            SelectedCsFiles: [calcCs, orderCs],
            IsFileScoped: true);
        using var wsSubset = await loader.LoadAsync(subsetPlan);
        var membersSubset = collector.CollectFromWorkspace(wsSubset, configResolver);

        // Semantic equivalence: identical member DocIds & structural finding counts between Strategy A and B+!
        Assert.Equal(
            membersA.Select(m => (m.DocId, m.StructuralFindings.Count)).OrderBy(x => x.DocId),
            membersSubset.Select(m => (m.DocId, m.StructuralFindings.Count)).OrderBy(x => x.DocId));
    }

    [Fact]
    public async Task E2_MultiTarget_SelectsHighestTfmWithoutCorruptingSingleNet8Sibling()
    {
        var e2Dir = Path.Combine(fixtures.EdgeRoot, "E2_MultiTarget");
        var slnx = Path.Combine(e2Dir, "E2.slnx");
        var platformCs = Path.Combine(e2Dir, "E2.MultiTarget", "PlatformFeature.cs");
        var legacyCs = Path.Combine(e2Dir, "E2.SingleNet8", "LegacyWidget.cs");

        var loader = new MsBuildWorkspaceLoader();
        using var ws = await loader.LoadAsync(e2Dir, [slnx], [platformCs, legacyCs]);

        Assert.Equal(2, ws.TargetDocuments.Count);

        var mtDoc = ws.TargetDocuments.Single(d => d.FilePath == platformCs);
        Assert.Contains("net11.0", mtDoc.Project.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("NET11_0_OR_GREATER", mtDoc.Project.ParseOptions!.PreprocessorSymbolNames);
        Assert.Contains(ws.InfoLogs, log => log.Contains("net11.0", StringComparison.OrdinalIgnoreCase));

        // Verify Net11OnlyHelper is visible in the chosen TFM compilation.
        var typeSym = mtDoc.Compilation.GetTypeByMetadataName("E2.MultiTarget.PlatformFeature");
        Assert.NotNull(typeSym);
        Assert.Single(typeSym.GetMembers("Net11OnlyHelper"));

        // Verify single-targeted net8.0 sibling remained net8.0!
        var singleDoc = ws.TargetDocuments.Single(d => d.FilePath == legacyCs);
        Assert.Contains("NET8_0", singleDoc.Project.ParseOptions!.PreprocessorSymbolNames);
    }

    [Fact]
    public async Task E3_SourceGenerators_ResolveGeneratedSymbolsAndExcludeOnlyGeneratedTrees()
    {
        var e3Dir = Path.Combine(fixtures.EdgeRoot, "E3_SourceGen");
        var csproj = Path.Combine(e3Dir, "E3.SourceGen.csproj");
        var orderParserCs = Path.Combine(e3Dir, "OrderParser.cs");
        var designerCs = Path.Combine(e3Dir, "LegacyForm.Designer.cs");

        var loader = new MsBuildWorkspaceLoader();
        using var ws = await loader.LoadAsync(e3Dir, [csproj], [orderParserCs, designerCs]);

        // OrderParser.cs MUST stay editable (NOT excluded by [GeneratedCode] merged from source-generated partial half!).
        // LegacyForm.Designer.cs MUST be excluded.
        var onlyDoc = Assert.Single(ws.TargetDocuments);
        Assert.Equal(orderParserCs, onlyDoc.FilePath);

        // Verify [GeneratedRegex] and [JsonSerializable] calls resolve cleanly.
        var invocations = onlyDoc.SyntaxTree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
        Assert.NotEmpty(invocations);
        foreach (var inv in invocations)
        {
            Assert.NotNull(onlyDoc.SemanticModel.GetSymbolInfo(inv).Symbol);
        }
    }

    [Fact]
    public async Task E4_LinkedFile_DetectsAmbiguityPreMsBuildAndAllowsExplicitProjectDisambiguation()
    {
        var e4Dir = Path.Combine(fixtures.EdgeRoot, "E4_LinkedFile");
        var sharedCs = Path.Combine(e4Dir, "Shared", "SharedUtil.cs");
        var projACsproj = Path.Combine(e4Dir, "E4.ProjA", "E4.ProjA.csproj");

        var loader = new MsBuildWorkspaceLoader();

        // Without --project: fails fast pre-MSBuild with RS9002 listing both projects.
        var ex = await Assert.ThrowsAsync<WorkspaceLoadException>(() =>
            loader.LoadAsync(e4Dir, [sharedCs], [sharedCs]));

        Assert.Equal("RS9002", ex.DiagnosticId);
        Assert.Contains("E4.ProjA.csproj", ex.Message);
        Assert.Contains("E4.ProjB.csproj", ex.Message);

        // With explicit --project E4.ProjA.csproj: loads cleanly with FEATURE_A active!
        using var ws = await loader.LoadAsync(e4Dir, [sharedCs], [sharedCs], explicitProjectPath: projACsproj);
        var doc = Assert.Single(ws.TargetDocuments);
        Assert.Equal(sharedCs, doc.FilePath);
        Assert.Contains("FEATURE_A", doc.Project.ParseOptions!.PreprocessorSymbolNames);
        Assert.DoesNotContain("FEATURE_B", doc.Project.ParseOptions!.PreprocessorSymbolNames);
    }

    [Fact]
    public async Task E5_UnrestoredProject_FailsFastBeforeMsBuildWithoutImplicitRestore()
    {
        var e5Dir = Path.Combine(fixtures.EdgeRoot, "E5_Unrestored");
        var csproj = Path.Combine(e5Dir, "E5.Unrestored.csproj");
        var csFile = Path.Combine(e5Dir, "DiBootstrapper.cs");
        var assetsPath = Path.Combine(e5Dir, "obj", "project.assets.json");

        Assert.False(File.Exists(assetsPath));

        var loader = new MsBuildWorkspaceLoader();
        var ex = await Assert.ThrowsAsync<WorkspaceLoadException>(() =>
            loader.LoadAsync(e5Dir, [csproj], [csFile]));

        Assert.Equal("RS9002", ex.DiagnosticId);
        Assert.Contains("dotnet restore", ex.Message);
        // Must NEVER run implicit restore!
        Assert.False(File.Exists(assetsPath));
    }

    [Fact]
    public async Task E6_PartialSolutionFailure_IsolatesHealthyProjectInStrategyBPlusAndFullSolution()
    {
        var e6Dir = Path.Combine(fixtures.EdgeRoot, "E6_PartialFailure");
        var slnx = Path.Combine(e6Dir, "E6.slnx");
        var healthyCs = Path.Combine(e6Dir, "HealthyApp", "HealthyService.cs");

        var loader = new MsBuildWorkspaceLoader();

        // Strategy B+ file-scoped: opens ONLY E6.HealthyApp.csproj; zero warnings, broken siblings untouched.
        using (var wsB = await loader.LoadAsync(e6Dir, [healthyCs], [healthyCs]))
        {
            Assert.Equal(WorkspaceLoadMode.SingleProject, wsB.Plan.Mode);
            var doc = Assert.Single(wsB.TargetDocuments);
            Assert.Equal(healthyCs, doc.FilePath);
            Assert.Empty(wsB.Warnings);
        }

        // Full solution run targeting HealthyApp's file: HealthyApp loads cleanly while broken siblings warn without blocking.
        using (var wsA = await loader.LoadAsync(e6Dir, [slnx], [healthyCs]))
        {
            Assert.Equal(WorkspaceLoadMode.ExplicitSolution, wsA.Plan.Mode);
            var doc = Assert.Single(wsA.TargetDocuments);
            Assert.Equal(healthyCs, doc.FilePath);
            Assert.NotEmpty(wsA.Warnings);
        }
    }
}
