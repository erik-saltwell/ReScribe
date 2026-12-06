using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace ReScribe.Core.Workspace;

public enum WorkspaceLoadMode
{
    ExplicitProject,
    ExplicitSolution,
    FullSolution,
    SingleProject,
    SubsetSolution
}

public sealed record WorkspaceLoadPlan(
    WorkspaceLoadMode Mode,
    string? SolutionPath,
    IReadOnlyList<string> TargetProjectPaths,
    IReadOnlyList<string> SelectedCsFiles,
    bool IsFileScoped);

public sealed record OwnershipResolution(
    string? SolutionPath,
    IReadOnlyDictionary<string, IReadOnlyList<string>> FileToOwningProjects,
    IReadOnlyList<string> AmbiguousFiles,
    IReadOnlyList<string> UnmatchedFiles);

public sealed record RestoreCheckResult(
    bool IsRestored,
    IReadOnlyList<MissingRestoreAsset> MissingAssets);

public sealed record MissingRestoreAsset(
    string ProjectPath,
    string ExpectedAssetsPath);

public sealed record LoadedTargetDocument(
    string FilePath,
    Document Document,
    Project Project,
    Compilation Compilation,
    SyntaxTree SyntaxTree,
    SemanticModel SemanticModel);

public sealed class LoadedWorkspace : IDisposable
{
    public LoadedWorkspace(
        MSBuildWorkspace workspace,
        Solution solution,
        WorkspaceLoadPlan plan,
        IReadOnlyList<LoadedTargetDocument> targetDocuments,
        IReadOnlyDictionary<ProjectId, Compilation> compilations,
        IReadOnlyList<string> warnings,
        IReadOnlyList<string> infoLogs)
    {
        Workspace = workspace;
        Solution = solution;
        Plan = plan;
        TargetDocuments = targetDocuments;
        Compilations = compilations;
        Warnings = warnings;
        InfoLogs = infoLogs;
    }

    public MSBuildWorkspace Workspace { get; }

    public Solution Solution { get; }

    public WorkspaceLoadPlan Plan { get; }

    public IReadOnlyList<LoadedTargetDocument> TargetDocuments { get; }

    public IReadOnlyDictionary<ProjectId, Compilation> Compilations { get; }

    public IReadOnlyList<string> Warnings { get; }

    public IReadOnlyList<string> InfoLogs { get; }

    public void Dispose() => Workspace.Dispose();
}
