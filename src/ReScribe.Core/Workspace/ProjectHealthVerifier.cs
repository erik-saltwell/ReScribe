using Microsoft.CodeAnalysis;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Verifies that a loaded <see cref="Project"/> is usable for analysis by checking for missing metadata references, an empty document set when <paramref name="selectedTrees"/> is non-empty, and blocking compilation errors in the selected trees or fatal missing-reference diagnostics. Throws <see cref="WorkspaceLoadException"/> when any of these conditions is detected.
/// </summary>
public sealed class ProjectHealthVerifier
{
    private static readonly HashSet<string> FatalReferenceErrorIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "CS0006", // Metadata file could not be found
        "CS0012", // The type is defined in an assembly that is not referenced
        "CS0234", // The type or namespace name does not exist in the namespace
        "CS0246", // The type or namespace name could not be found
        "CS0518"  // Predefined type is not defined or imported
    };

    /// <summary>
    /// Verifies that <paramref name="project"/> loaded usable metadata references and documents and that <paramref name="compilation"/> has no blocking error diagnostics for <paramref name="selectedTrees"/> or fatal missing-reference errors, ignoring XML documentation diagnostics. Throws <see cref="WorkspaceLoadException"/> if any check fails.
    /// </summary>
    /// <param name="project">
    /// The project to verify. A <see cref="WorkspaceLoadException"/> is thrown if it has no metadata references, or if it has no documents while <paramref name="selectedTrees"/> is non-empty.
    /// </param>
    /// <param name="compilation">
    /// The compilation whose error diagnostics are checked. Errors are blocking if they are fatal missing-reference errors or are located in a tree within <paramref name="selectedTrees"/>.
    /// </param>
    /// <param name="selectedTrees">
    /// The syntax trees targeted for analysis. Their error diagnostics block verification.
    /// </param>
    /// <param name="workspaceDiagnostics">
    /// Workspace load diagnostic messages. The first message referencing the project file name or project name is appended to the exception message when a load failure is reported.
    /// </param>
    public void VerifyTargetProjectHealth(
        Project project,
        Compilation compilation,
        IReadOnlyList<SyntaxTree> selectedTrees,
        IReadOnlyList<string> workspaceDiagnostics)
    {
        var projectLabel = project.FilePath ?? project.Name;

        if (project.MetadataReferences.Count == 0)
        {
            var detail = FindRelevantWorkspaceDiagnostic(project, workspaceDiagnostics);
            throw new WorkspaceLoadException(
                $"Project '{project.Name}' loaded with zero metadata references (restore or MSBuild design-time build failed). Run 'dotnet restore' and verify 'dotnet build' succeeds.{detail}",
                projectLabel);
        }

        if (!project.Documents.Any() && selectedTrees.Count > 0)
        {
            var detail = FindRelevantWorkspaceDiagnostic(project, workspaceDiagnostics);
            throw new WorkspaceLoadException(
                $"Project '{project.Name}' loaded with zero documents.{detail}",
                projectLabel);
        }

        var selectedTreeSet = new HashSet<SyntaxTree>(selectedTrees);

        // Check for blocking syntax or binding errors in selected files, plus project-wide fatal missing
        // references. When most of the project is selected, use Roslyn's internally parallelized
        // compilation.GetDiagnostics(); for narrow file-scoped runs, use GetDeclarationDiagnostics()
        // plus per-selected-tree SemanticModel.GetDiagnostics() to avoid binding unselected method bodies.
        var blockingErrors = new List<Diagnostic>();

        if (selectedTrees.Count * 2 >= compilation.SyntaxTrees.Count())
        {
            foreach (var diag in compilation.GetDiagnostics())
            {
                if (diag.Severity != DiagnosticSeverity.Error || IsXmlDocDiagnostic(diag.Id))
                {
                    continue;
                }

                if (FatalReferenceErrorIds.Contains(diag.Id) ||
                    (diag.Location.SourceTree is { } sourceTree && selectedTreeSet.Contains(sourceTree)))
                {
                    blockingErrors.Add(diag);
                }
            }
        }
        else
        {
            var seenDiagKeys = new HashSet<(string Id, SyntaxTree? Tree, int SpanStart)>();

            foreach (var diag in compilation.GetDeclarationDiagnostics())
            {
                if (diag.Severity != DiagnosticSeverity.Error || IsXmlDocDiagnostic(diag.Id))
                {
                    continue;
                }

                if (FatalReferenceErrorIds.Contains(diag.Id) ||
                    (diag.Location.SourceTree is { } sourceTree && selectedTreeSet.Contains(sourceTree)))
                {
                    if (seenDiagKeys.Add((diag.Id, diag.Location.SourceTree, diag.Location.SourceSpan.Start)))
                    {
                        blockingErrors.Add(diag);
                    }
                }
            }

            if (selectedTrees.Count == 1)
            {
                var model = compilation.GetSemanticModel(selectedTrees[0]);
                foreach (var diag in model.GetDiagnostics())
                {
                    if (diag.Severity != DiagnosticSeverity.Error || IsXmlDocDiagnostic(diag.Id))
                    {
                        continue;
                    }

                    if (seenDiagKeys.Add((diag.Id, diag.Location.SourceTree, diag.Location.SourceSpan.Start)))
                    {
                        blockingErrors.Add(diag);
                    }
                }
            }
            else if (selectedTrees.Count > 1)
            {
                var perTreeErrors = new List<Diagnostic>[selectedTrees.Count];
                Parallel.For(0, selectedTrees.Count, i =>
                {
                    var list = new List<Diagnostic>();
                    var model = compilation.GetSemanticModel(selectedTrees[i]);
                    foreach (var diag in model.GetDiagnostics())
                    {
                        if (diag.Severity == DiagnosticSeverity.Error && !IsXmlDocDiagnostic(diag.Id))
                        {
                            list.Add(diag);
                        }
                    }

                    perTreeErrors[i] = list;
                });

                foreach (var list in perTreeErrors)
                {
                    foreach (var diag in list)
                    {
                        if (seenDiagKeys.Add((diag.Id, diag.Location.SourceTree, diag.Location.SourceSpan.Start)))
                        {
                            blockingErrors.Add(diag);
                        }
                    }
                }
            }
        }

        if (blockingErrors.Count > 0)
        {
            var sample = string.Join("; ", blockingErrors.Take(3).Select(FormatDiagnostic));
            throw new WorkspaceLoadException(
                $"Project '{project.Name}' has {blockingErrors.Count} blocking compilation error(s): {sample}",
                projectLabel);
        }
    }

    /// <summary>
    /// Determines whether <paramref name="id"/> is a C# compiler XML documentation diagnostic identifier, meaning a <c>CS</c> code in the range CS1570 through CS1591 or CS1710 through CS1735.
    /// </summary>
    /// <param name="id">
    /// The diagnostic identifier to test, such as <c>CS1591</c>. The <c>CS</c> prefix is matched case-insensitively.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if <paramref name="id"/> is six characters long, begins with <c>CS</c>, and its numeric part falls within one of the documented ranges; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsXmlDocDiagnostic(string id)
    {
        if (!id.StartsWith("CS", StringComparison.OrdinalIgnoreCase) || id.Length != 6)
        {
            return false;
        }

        if (!int.TryParse(id.AsSpan(2), out var code))
        {
            return false;
        }

        return code is (>= 1570 and <= 1591) or (>= 1710 and <= 1735);
    }

    private static string FormatDiagnostic(Diagnostic diag)
    {
        var lineSpan = diag.Location.GetLineSpan();
        var file = Path.GetFileName(lineSpan.Path);
        var line = lineSpan.StartLinePosition.Line + 1;
        return string.IsNullOrEmpty(file)
            ? $"{diag.Id}: {diag.GetMessage()}"
            : $"{file}({line}): {diag.Id}: {diag.GetMessage()}";
    }

    private static string FindRelevantWorkspaceDiagnostic(Project project, IReadOnlyList<string> diagnostics)
    {
        var fileName = Path.GetFileName(project.FilePath ?? project.Name);
        var match = diagnostics.FirstOrDefault(d =>
            d.Contains(fileName, StringComparison.OrdinalIgnoreCase) ||
            d.Contains(project.Name, StringComparison.OrdinalIgnoreCase));

        return match is null ? string.Empty : $" Diagnostic: {match}";
    }
}
