using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Identifies the strategy used to load a workspace, such as an explicit project or solution, a single project, a subset of a solution, or a full solution.
/// </summary>
public enum WorkspaceLoadMode
{
    /// <summary>
    /// Specifies that the workspace is loaded from the explicitly provided project file rather than by discovering projects from a solution or directory.
    /// </summary>
    ExplicitProject,
    /// <summary>
    /// Indicates that the workspace should be loaded from an explicitly specified solution file rather than discovered automatically.
    /// </summary>
    ExplicitSolution,
    /// <summary>
    /// Requests loading every project in the solution rather than only the project containing the target document.
    /// </summary>
    FullSolution,
    /// <summary>
    /// Specifies that the workspace is loaded from a single project file rather than from a solution or a collection of project files.
    /// </summary>
    SingleProject,
    /// <summary>
    /// Load mode that restricts the workspace to the projects selected from a solution, rather than loading the entire solution.
    /// </summary>
    SubsetSolution
}

/// <summary>
/// Describes which projects and C# files a workspace load should include, along with the load mode and whether the load is limited to selected files.
/// </summary>
/// <param name="Mode">The <see cref="WorkspaceLoadMode"/> that determines how the workspace is loaded.</param>
/// <param name="SolutionPath">
/// The path to the solution file to load, or <see langword="null"/> when no solution is used.
/// </param>
/// <param name="TargetProjectPaths">The paths of the project files to load.</param>
/// <param name="SelectedCsFiles">The paths of the C# files selected for this load.</param>
/// <param name="IsFileScoped">
/// <see langword="true"/> when the load is limited to the files in <paramref name="SelectedCsFiles"/>; otherwise, <see langword="false"/>.
/// </param>
public sealed record WorkspaceLoadPlan(
    WorkspaceLoadMode Mode,
    string? SolutionPath,
    IReadOnlyList<string> TargetProjectPaths,
    IReadOnlyList<string> SelectedCsFiles,
    bool IsFileScoped);

/// <summary>
/// Represents the outcome of resolving which projects own the files in a solution, including files owned by multiple projects and files owned by none.
/// </summary>
/// <param name="SolutionPath">
/// The path of the solution the resolution applies to, or <see langword="null"/> if no solution path is associated.
/// </param>
/// <param name="FileToOwningProjects">
/// Maps each resolved file path to the paths of the projects that own it.
/// </param>
/// <param name="AmbiguousFiles">The file paths owned by more than one project.</param>
/// <param name="UnmatchedFiles">The file paths not owned by any project.</param>
public sealed record OwnershipResolution(
    string? SolutionPath,
    IReadOnlyDictionary<string, IReadOnlyList<string>> FileToOwningProjects,
    IReadOnlyList<string> AmbiguousFiles,
    IReadOnlyList<string> UnmatchedFiles);

/// <summary>
/// Reports the outcome of a restore check, including whether the restore is complete and which <see cref="MissingRestoreAsset"/> entries were not found.
/// </summary>
/// <param name="IsRestored">Indicates whether the restore check found all required assets restored.</param>
/// <param name="MissingAssets">
/// The <see cref="MissingRestoreAsset"/> entries identified as missing during the restore check.
/// </param>
public sealed record RestoreCheckResult(
    bool IsRestored,
    IReadOnlyList<MissingRestoreAsset> MissingAssets);

/// <summary>
/// Represents a project whose expected restore assets file is missing from the expected location.
/// </summary>
/// <param name="ProjectPath">The path to the project whose restore assets are missing.</param>
/// <param name="ExpectedAssetsPath">
/// The path where the missing restore assets file was expected to be found.
/// </param>
public sealed record MissingRestoreAsset(
    string ProjectPath,
    string ExpectedAssetsPath);

/// <summary>
/// Bundles a target source file with its associated Roslyn <see cref="Document"/>, <see cref="Project"/>, <see cref="Compilation"/>, <see cref="SyntaxTree"/>, and <see cref="SemanticModel"/> for analysis.
/// </summary>
/// <param name="FilePath">The path of the source file that was loaded.</param>
/// <param name="Document">The Roslyn document representing the loaded source file.</param>
/// <param name="Project">The project that contains <paramref name="Document"/>.</param>
/// <param name="Compilation">
/// The compilation of <paramref name="Project"/> used to produce <paramref name="SemanticModel"/>.
/// </param>
/// <param name="SyntaxTree">The syntax tree parsed from the source file at <paramref name="FilePath"/>.</param>
/// <param name="SemanticModel">
/// The semantic model for <paramref name="SyntaxTree"/> within <paramref name="Compilation"/>.
/// </param>
public sealed record LoadedTargetDocument(
    string FilePath,
    Document Document,
    Project Project,
    Compilation Compilation,
    SyntaxTree SyntaxTree,
    SemanticModel SemanticModel);

/// <summary>
/// Represents a loaded MSBuild workspace together with its solution, load plan, target documents, per-project compilations, and load warnings and info logs. Disposing this instance disposes the underlying <see cref="MSBuildWorkspace"/>.
/// </summary>
public sealed class LoadedWorkspace : IDisposable
{
    /// <summary>
    /// Creates a loaded workspace snapshot from the MSBuild workspace, solution, load plan, target documents, per-project compilations, and load diagnostics, exposing each as a read-only property.
    /// </summary>
    /// <param name="workspace">
    /// The MSBuild workspace that was opened for the loaded solution or project; remains valid until this instance is disposed.
    /// </param>
    /// <param name="solution">The Roslyn solution loaded from <paramref name="workspace"/>.</param>
    /// <param name="plan">The load plan describing the workspace inputs this instance was loaded from.</param>
    /// <param name="targetDocuments">The target documents discovered during loading, in discovery order.</param>
    /// <param name="compilations">The compilations keyed by project identifier for the loaded projects.</param>
    /// <param name="warnings">The non-fatal warnings recorded while loading the workspace.</param>
    /// <param name="infoLogs">The informational log messages recorded while loading the workspace.</param>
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

    /// <summary>
    /// Gets the MSBuild workspace that was opened for the loaded solution or project, which remains valid until this <see cref="LoadedWorkspace"/> is disposed.
    /// </summary>
    public MSBuildWorkspace Workspace { get; }

    /// <summary>Gets the Roslyn <see cref="Microsoft.CodeAnalysis.Solution"/> loaded from the workspace.</summary>
    public Solution Solution { get; }

    /// <summary>
    /// Gets the load plan that describes the workspace inputs this <see cref="LoadedWorkspace"/> was loaded from.
    /// </summary>
    public WorkspaceLoadPlan Plan { get; }

    /// <summary>Gets the target documents loaded from the workspace, in the order they were discovered.</summary>
    public IReadOnlyList<LoadedTargetDocument> TargetDocuments { get; }

    /// <summary>
    /// Gets the compilations created for the loaded workspace projects, keyed by <see cref="Microsoft.CodeAnalysis.ProjectId"/>.
    /// </summary>
    public IReadOnlyDictionary<ProjectId, Compilation> Compilations { get; }

    /// <summary>
    /// Gets the non-fatal warnings produced while loading the workspace, such as files that were skipped or could not be parsed.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Gets the informational log messages recorded while loading the workspace.</summary>
    public IReadOnlyList<string> InfoLogs { get; }

    /// <inheritdoc/>
    public void Dispose() => Workspace.Dispose();
}
