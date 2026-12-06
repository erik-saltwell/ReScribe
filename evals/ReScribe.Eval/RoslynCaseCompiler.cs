using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Context;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;
using ReScribe.Eval.Models;

namespace ReScribe.Eval;

public sealed record CompiledCaseTarget(
    SyntaxTree SyntaxTree,
    SemanticModel SemanticModel,
    Compilation Compilation,
    TargetMember TargetMember,
    ResolvedFileConfig FileConfig);

public sealed record DynamicRunOutcome(bool Passed, bool CompileFailed, bool TimedOut, string Error);

/// <summary>
/// Compiles evaluation case sources in-memory with Roslyn (<see cref="DocumentationMode.Diagnose"/>),
/// resolves target members using production <see cref="MemberCollector"/>, strips XML docs for generation cases,
/// and verifies corpus sanity tests (R &amp; P pass, F fails).
/// </summary>
public static class RoslynCaseCompiler
{
    public static readonly Lazy<MetadataReference[]> DefaultReferences = new(() =>
    {
        var tpa = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        return tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => MetadataReference.CreateFromFile(p))
            .ToArray<MetadataReference>();
    });

    public static ResolvedFileConfig BuildCaseFileConfig(string filePath, IReadOnlyList<string> ignoredSections)
    {
        var sections = DocSectionMatrix.AllSections.ToDictionary(
            s => s,
            s => new ResolvedValue<SectionPolicy>(DocSectionMatrix.GetDefaultPolicy(s), ConfigOrigin.Default));

        foreach (var raw in ignoredSections)
        {
            if (DocSectionMatrix.TryParseSelector(raw, out var sec))
            {
                sections[sec] = new ResolvedValue<SectionPolicy>(SectionPolicy.Ignore, ConfigOrigin.Cli);
            }
        }

        return new ResolvedFileConfig(
            filePath,
            new ResolvedValue<VisibilityLevel>(VisibilityLevel.Internal, ConfigOrigin.Default),
            sections);
    }

    public static CompiledCaseTarget CompileAndResolveTarget(
        string sourceCode,
        EvalCaseDefinition evalCase,
        string virtualFileName = "Subject.cs")
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);
        var tree = CSharpSyntaxTree.ParseText(sourceCode, parseOptions, path: virtualFileName);

        var compilation = CSharpCompilation.Create(
            assemblyName: $"EvalCase_{evalCase.Id}_{Guid.NewGuid():N}",
            syntaxTrees: [tree],
            references: DefaultReferences.Value,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        var semanticModel = compilation.GetSemanticModel(tree);
        var fileConfig = BuildCaseFileConfig(virtualFileName, evalCase.IgnoredSections);
        var collector = new MemberCollector();

        var docId = DocumentId.CreateNewId(ProjectId.CreateNewId());
        var collected = collector.CollectFromDocument(
            docId,
            virtualFileName,
            tree,
            semanticModel,
            compilation,
            fileConfig);

        var target = FindMatchingMember(collected, evalCase)
            ?? throw new InvalidOperationException(
                $"Could not resolve target member '{evalCase.MemberName}' (type='{evalCase.TargetType ?? "*"}') in case '{evalCase.Id}'. " +
                $"Collected: {string.Join(", ", collected.Select(m => m.DocId))}");

        return new CompiledCaseTarget(tree, semanticModel, compilation, target, fileConfig);
    }

    /// <summary>
    /// Strips ONLY the target member's leading XML documentation comment trivia using Roslyn,
    /// leaving all other declarations, callee XML docs, and formatting intact.
    /// </summary>
    public static string StripTargetMemberDoc(string sourceCode, EvalCaseDefinition evalCase)
    {
        var compiled = CompileAndResolveTarget(sourceCode, evalCase);
        var decl = compiled.TargetMember.DeclarationNode;
        var docTrivia = GetLeadingDocTrivia(decl);
        if (docTrivia is null)
        {
            return sourceCode;
        }

        // Remove the documentation trivia span including its leading indentation on the first doc line.
        var fullSpan = docTrivia.FullSpan;
        var start = fullSpan.Start;
        var end = fullSpan.End;

        while (start > 0 && (sourceCode[start - 1] == ' ' || sourceCode[start - 1] == '\t'))
        {
            start--;
        }

        // Also eat a single trailing newline after the doc block if not already included.
        if (end < sourceCode.Length && sourceCode[end] == '\r')
        {
            end++;
        }

        if (end < sourceCode.Length && sourceCode[end] == '\n')
        {
            end++;
        }

        return string.Concat(sourceCode.AsSpan(0, start), sourceCode.AsSpan(end));
    }

    /// <summary>
    /// Extracts the target member's current leading XML doc comment text (for reporting / scoring).
    /// </summary>
    public static string? ExtractTargetMemberDocText(string sourceCode, EvalCaseDefinition evalCase)
    {
        var compiled = CompileAndResolveTarget(sourceCode, evalCase);
        var docTrivia = GetLeadingDocTrivia(compiled.TargetMember.DeclarationNode);
        return docTrivia?.ToFullString().Trim();
    }

    private static DocumentationCommentTriviaSyntax? GetLeadingDocTrivia(SyntaxNode declarationNode)
    {
        var host = declarationNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax field } }
            ? field
            : declarationNode;

        foreach (var trivia in host.GetLeadingTrivia())
        {
            if (trivia.GetStructure() is DocumentationCommentTriviaSyntax doc)
            {
                return doc;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds a black-box signature-only view (declarations + XML docs on types/members, bodies stripped)
    /// for optional downstream black-box test generation.
    /// </summary>
    public static string BuildBlackBoxApiSurface(string sourceCode, EvalCaseDefinition evalCase)
    {
        var compiled = CompileAndResolveTarget(sourceCode, evalCase);
        var root = compiled.SyntaxTree.GetRoot();
        var rewriter = new BodyStrippingRewriter();
        return rewriter.Visit(root).ToFullString();
    }

    public static void VerifyCorpusSanity(IReadOnlyList<EvalCaseDefinition> cases)
    {
        var packetBuilder = new ContextPacketBuilder();

        foreach (var c in cases)
        {
            VerifySourceCompilesAndResolves(c, c.ReferenceSource, "R", packetBuilder, requireZeroXmlWarnings: c.Kind == EvalCaseKind.Triplet);

            if (c.Kind == EvalCaseKind.Triplet)
            {
                VerifySourceCompilesAndResolves(c, c.RefactoredSource!, "P", packetBuilder, requireZeroXmlWarnings: true);
                VerifySourceCompilesAndResolves(c, c.FaultySource!, "F", packetBuilder, requireZeroXmlWarnings: true);

                // Verify stripped generation version compiles and triggers missing-doc RS2001.
                var stripped = StripTargetMemberDoc(c.ReferenceSource, c);
                var strippedCompiled = CompileAndResolveTarget(stripped, c);
                if (strippedCompiled.TargetMember.ManagedElements.Count != 0)
                {
                    throw new InvalidOperationException($"Failed to strip target doc on '{c.Id}'.");
                }

                if (!string.IsNullOrWhiteSpace(c.SanityTest))
                {
                    var fakes = c.SanityFakes ?? string.Empty;
                    var rRun = CompileAndRunHarness(c.ReferenceSource, fakes, c.SanityTest);
                    if (!rRun.Passed)
                    {
                        throw new InvalidOperationException($"Sanity test failed on R for '{c.Id}': {rRun.Error}");
                    }

                    var pRun = CompileAndRunHarness(c.RefactoredSource!, fakes, c.SanityTest);
                    if (!pRun.Passed)
                    {
                        throw new InvalidOperationException($"Sanity test failed on P for '{c.Id}': {pRun.Error}");
                    }

                    var fRun = CompileAndRunHarness(c.FaultySource!, fakes, c.SanityTest);
                    if (fRun.Passed)
                    {
                        throw new InvalidOperationException($"Sanity test failed to kill mutant F for '{c.Id}'!");
                    }
                }
            }
        }
    }

    public static IReadOnlyList<Diagnostic> CheckXmlAndCompileDiagnostics(string sourceCode)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);
        var tree = CSharpSyntaxTree.ParseText(sourceCode, parseOptions);
        var compilation = CSharpCompilation.Create(
            $"DiagCheck_{Guid.NewGuid():N}",
            [tree],
            DefaultReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error ||
                        d.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            .ToArray();
    }

    public static DynamicRunOutcome CompileAndRunHarness(
        string subjectSource,
        string helperTypes,
        string testBody,
        int timeoutMs = 3000)
    {
        var runnerSource = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading;
            using System.Threading.Tasks;
            using EvalSubject;

            namespace TestHarness
            {
                {{helperTypes}}

                public static class Runner
                {
                    public static void Execute()
                    {
                        {{testBody}}
                    }
                }
            }
            """;

        var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Parse);
        var subjectTree = CSharpSyntaxTree.ParseText(subjectSource, parseOpts);
        var runnerTree = CSharpSyntaxTree.ParseText(runnerSource, parseOpts);

        var compilation = CSharpCompilation.Create(
            assemblyName: $"EvalRun_{Guid.NewGuid():N}",
            syntaxTrees: [subjectTree, runnerTree],
            references: DefaultReferences.Value,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Debug,
                nullableContextOptions: NullableContextOptions.Enable));

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        if (!emit.Success)
        {
            var diags = string.Join("; ", emit.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.ToString()));
            return new DynamicRunOutcome(Passed: false, CompileFailed: true, TimedOut: false, Error: diags);
        }

        ms.Position = 0;
        var alc = new CollectibleAlc();
        try
        {
            var asm = alc.LoadFromStream(ms);
            var method = asm.GetType("TestHarness.Runner")?.GetMethod("Execute", BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException("TestHarness.Runner.Execute not found.");

            Exception? caught = null;
            var task = Task.Run(() =>
            {
                try
                {
                    method.Invoke(null, null);
                }
                catch (TargetInvocationException tie)
                {
                    caught = tie.InnerException ?? tie;
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });

            if (!task.Wait(TimeSpan.FromMilliseconds(timeoutMs)))
            {
                return new DynamicRunOutcome(Passed: false, CompileFailed: false, TimedOut: true, Error: $"Timed out after {timeoutMs}ms.");
            }

            return caught is null
                ? new DynamicRunOutcome(Passed: true, CompileFailed: false, TimedOut: false, Error: string.Empty)
                : new DynamicRunOutcome(Passed: false, CompileFailed: false, TimedOut: false, Error: $"{caught.GetType().Name}: {caught.Message}");
        }
        finally
        {
            alc.Unload();
        }
    }

    private static void VerifySourceCompilesAndResolves(
        EvalCaseDefinition c,
        string source,
        string variant,
        ContextPacketBuilder packetBuilder,
        bool requireZeroXmlWarnings)
    {
        var diags = CheckXmlAndCompileDiagnostics(source);
        var relevant = requireZeroXmlWarnings
            ? diags
            : diags.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS1570").ToArray();

        if (relevant.Count > 0)
        {
            throw new InvalidOperationException(
                $"Roslyn diagnostics on {c.Id}:{variant}:\n{string.Join("\n", relevant.Select(d => d.ToString()))}");
        }

        var compiled = CompileAndResolveTarget(source, c);
        if (compiled.TargetMember.ManagedElements.Count == 0)
        {
            throw new InvalidOperationException($"Expected managed XML elements on {c.Id}:{variant}.");
        }

        // Also ensure ContextPacketBuilder succeeds cleanly.
        var packet = packetBuilder.Build(compiled.TargetMember, compiled.SemanticModel, compiled.Compilation);
        if (string.IsNullOrWhiteSpace(packet.PromptPayload))
        {
            throw new InvalidOperationException($"ContextPacketBuilder produced empty payload for {c.Id}:{variant}.");
        }
    }

    private static TargetMember? FindMatchingMember(IReadOnlyList<TargetMember> members, EvalCaseDefinition c)
    {
        var candidates = members.Where(m =>
        {
            if (!string.IsNullOrWhiteSpace(c.TargetType))
            {
                var containingName = m.Symbol.ContainingType?.Name ?? m.Symbol.Name;
                if (!string.Equals(containingName, c.TargetType, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return MatchesMemberName(m, c.MemberName);
        }).ToList();

        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        if (candidates.Count > 1)
        {
            // Prefer exact method/property/indexer/ctor match over containing type when MemberName == TypeName (constructors!)
            var ctor = candidates.FirstOrDefault(m => m.Symbol is IMethodSymbol { MethodKind: MethodKind.Constructor });
            if (ctor is not null)
            {
                return ctor;
            }

            return candidates[0];
        }

        return null;
    }

    private static bool MatchesMemberName(TargetMember m, string requestedName)
    {
        var sym = m.Symbol;

        // Indexer convention: "this[...]"
        if (requestedName.StartsWith("this[", StringComparison.Ordinal) &&
            sym is IPropertySymbol { IsIndexer: true })
        {
            return true;
        }

        // Constructor convention: requestedName == containing type name
        if (sym is IMethodSymbol { MethodKind: MethodKind.Constructor } &&
            string.Equals(sym.ContainingType?.Name, requestedName, StringComparison.Ordinal))
        {
            return true;
        }

        // Exact symbol name
        if (string.Equals(sym.Name, requestedName, StringComparison.Ordinal))
        {
            return true;
        }

        // Explicit interface implementation (e.g., "IKeyLookup<string>.TryResolve" or "ITokenFormatter.Format")
        if (sym is IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 } method)
        {
            var decl = m.DeclarationNode as MethodDeclarationSyntax;
            var explicitName = decl?.ExplicitInterfaceSpecifier is not null
                ? $"{decl.ExplicitInterfaceSpecifier.Name}.{decl.Identifier.Text}"
                : null;
            if (string.Equals(explicitName, requestedName, StringComparison.Ordinal))
            {
                return true;
            }

            var shortIfaceName = method.ExplicitInterfaceImplementations[0].Name;
            if (requestedName.EndsWith("." + shortIfaceName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        // DocId suffix match
        if (m.DocId.EndsWith("." + requestedName, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private sealed class CollectibleAlc() : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }

    private sealed class BodyStrippingRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            if (node.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)))
            {
                return null;
            }

            return node
                .WithBody(null)
                .WithExpressionBody(null)
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed));
        }

        public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node) =>
            node.WithBody(null)
                .WithExpressionBody(null)
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed));

        public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
        {
            if (node.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)))
            {
                return null;
            }

            if (node.ExpressionBody is not null)
            {
                return node
                    .WithExpressionBody(null)
                    .WithSemicolonToken(default)
                    .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(
                        SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)))));
            }

            return base.VisitPropertyDeclaration(node);
        }

        public override SyntaxNode? VisitAccessorDeclaration(AccessorDeclarationSyntax node) =>
            node.WithBody(null)
                .WithExpressionBody(null)
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));

        public override SyntaxNode? VisitFieldDeclaration(FieldDeclarationSyntax node) =>
            node.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)) ? null : node;
    }
}
