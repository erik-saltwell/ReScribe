using Microsoft.CodeAnalysis;

namespace ReScribe.Core.Workspace;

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
    /// Verifies that a target project loaded cleanly enough for reliable semantic analysis.
    /// Isolates benign .NET 11 SDK package-pruning notices emitted through WorkspaceFailed by pairing
    /// diagnostics with actual project health (metadata references, document presence, and absence
    /// of syntax or missing-reference errors blocking semantic binding on selected trees).
    /// </summary>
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
                $"Project '{project.Name}' loaded with zero metadata references (restore or MSBuild design-time build failed).{detail}",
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
