using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;

namespace ReScribe.Core.Test.Roslyn;

internal static class RoslynTestHelper
{
    private static readonly IReadOnlyList<MetadataReference> CoreReferences = CreateCoreReferences();

    public static ResolvedFileConfig DefaultConfig(
        string filePath = "Test.cs",
        VisibilityLevel minVisibility = VisibilityLevel.Internal,
        IDictionary<DocSection, SectionPolicy>? overrides = null)
    {
        var sections = DocSectionMatrix.AllSections.ToDictionary(
            s => s,
            s => new ResolvedValue<SectionPolicy>(
                overrides is not null && overrides.TryGetValue(s, out var pol)
                    ? pol
                    : DocSectionMatrix.GetDefaultPolicy(s),
                ConfigOrigin.Default));

        return new ResolvedFileConfig(
            filePath,
            new ResolvedValue<VisibilityLevel>(minVisibility, ConfigOrigin.Default),
            sections);
    }

    public static IReadOnlyList<TargetMember> CollectFromSources(
        (string FilePath, string Code)[] files,
        ResolvedFileConfig? config = null,
        bool includeExternalXmlForSystem = false)
    {
        var parseOptions = new CSharpParseOptions(
            LanguageVersion.Preview,
            DocumentationMode.Diagnose);

        var trees = files
            .Select(f => CSharpSyntaxTree.ParseText(f.Code, parseOptions, path: f.FilePath))
            .ToArray();

        var refs = includeExternalXmlForSystem
            ? CoreReferences
            : CoreReferences;

        var compilation = CSharpCompilation.Create(
            "TestAssembly",
            trees,
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        // Verify test fixtures themselves compile without C# syntax/semantic errors (ignore XML doc warnings).
        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && !ReScribe.Core.Workspace.ProjectHealthVerifier.IsXmlDocDiagnostic(d.Id))
            .ToList();
        Assert.Empty(errors);

        var collector = new MemberCollector();
        var projectId = ProjectId.CreateNewId();
        var allMembers = new List<TargetMember>();

        for (var i = 0; i < trees.Length; i++)
        {
            var tree = trees[i];
            var filePath = files[i].FilePath;
            var fileConfig = config is not null
                ? config with { FilePath = filePath }
                : DefaultConfig(filePath);

            var docId = DocumentId.CreateNewId(projectId);
            var members = collector.CollectFromDocument(
                docId,
                filePath,
                tree,
                compilation.GetSemanticModel(tree),
                compilation,
                fileConfig);

            allMembers.AddRange(members);
        }

        return allMembers;
    }

    public static IReadOnlyList<TargetMember> CollectFromSource(
        string code,
        ResolvedFileConfig? config = null,
        string filePath = "Test.cs") =>
        CollectFromSources([(filePath, code)], config);

    private static IReadOnlyList<MetadataReference> CreateCoreReferences()
    {
        var trustedAssemblies = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            ?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            ?? [];

        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Runtime.dll",
            "System.Private.CoreLib.dll",
            "System.Collections.dll",
            "System.Linq.dll",
            "System.Console.dll",
            "System.Threading.Tasks.dll",
            "System.CodeDom.dll",
            "netstandard.dll"
        };

        var refs = new List<MetadataReference>();
        foreach (var path in trustedAssemblies)
        {
            if (needed.Contains(Path.GetFileName(path)))
            {
                refs.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return refs;
    }
}
