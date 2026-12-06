using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Editing;
using ReScribe.Core.Models;
using ReScribe.Core.Test.Roslyn;

namespace ReScribe.Core.Test.Editing;

public sealed class RoslynEditorInvariantTests
{
    [Fact]
    public void WriteTimeNormalizer_SanitizesFencesTripleSlashesEmptyTags_AndPreservesCodeBlocks()
    {
        const string raw = """
            ```xml
            /// Uses <see cref="Foo"></see> and <paramref name="x"></paramref>.
            ///
            /// <code>
            ///     var a = 1;
            ///       var b = 2;
            /// </code>
            ```
            """;

        var formatted = WriteTimeNormalizer.FormatSectionLines(
            DocSection.Summary,
            targetName: null,
            raw,
            indent: "    ",
            docPrefix: "/// ",
            eol: "\n");

        Assert.DoesNotContain("```", formatted);
        Assert.Contains("<see cref=\"Foo\"/>", formatted);
        Assert.Contains("<paramref name=\"x\"/>", formatted);
        // Blank line must be bare `///` with NO trailing space!
        Assert.Contains("    ///\n", formatted);
        Assert.DoesNotContain("    /// \n", formatted);
        // Internal indentation inside <code> preserved verbatim!
        Assert.Contains("    ///     var a = 1;\n", formatted);
        Assert.Contains("    ///       var b = 2;\n", formatted);
    }

    [Fact]
    public void XmlSpanSplicer_PreservesIgnoredCustomAndIncludeSpansByteIdentically_AndInsertsInCanonicalSlot()
    {
        const string original = """
            namespace Demo;

            /// <summary>Service docs.</summary>
            public sealed class Service
            {
                /// <summary>Computes a value.</summary>
                /// <param name="a">First input.</param>
                /// <returns>The result.</returns>
                /// <remarks>
                ///     Custom   hand-formatted
                ///       remark spacing preserved!
                /// </remarks>
                /// <response code="200">Custom OpenAPI tag.</response>
                public int Compute(int a, int b) => a + b;

                /// <include file="docs.xml" path="doc/member/*" />
                public void ExternalDoc() { }
            }
            """;

        var cfg = RoslynTestHelper.DefaultConfig(overrides: new Dictionary<DocSection, SectionPolicy>
        {
            [DocSection.Remarks] = SectionPolicy.Ignore
        });

        var members = RoslynTestHelper.CollectFromSource(original, cfg);
        var compute = members.Single(m => m.Symbol.Name == "Compute");

        var splicer = new XmlSpanSplicer();
        var origText = SourceText.From(original);
        var plan = splicer.ApplyEdits(
            origText,
            [
                (compute, [
                    new ApprovedSpanEdit(
                        compute.DocId,
                        DocEditOperation.AddSection,
                        DocSection.Param,
                        TargetName: "b",
                        XmlContent: "Second input.")
                ])
            ]);

        var updated = plan.UpdatedText.ToString();

        // Canonical slot: <param name="b"> MUST land after <param name="a"> and before <returns>,
        // without moving or reformatting any untouched sibling!
        var idxA = updated.IndexOf("<param name=\"a\">", StringComparison.Ordinal);
        var idxB = updated.IndexOf("<param name=\"b\">", StringComparison.Ordinal);
        var idxRet = updated.IndexOf("<returns>", StringComparison.Ordinal);
        Assert.True(idxA < idxB && idxB < idxRet, $"Expected param b between param a and returns:\n{updated}");

        // Ignored <remarks>, custom <response>, and <include> MUST remain 100% byte-identical!
        const string expectedRemarks = """
                /// <remarks>
                ///     Custom   hand-formatted
                ///       remark spacing preserved!
                /// </remarks>
            """;
        Assert.Contains(expectedRemarks, updated, StringComparison.Ordinal);
        Assert.Contains("    /// <response code=\"200\">Custom OpenAPI tag.</response>", updated, StringComparison.Ordinal);
        Assert.Contains("    /// <include file=\"docs.xml\" path=\"doc/member/*\" />", updated, StringComparison.Ordinal);

        // Hard 3-part post-edit verification gate MUST pass!
        var gate = new PostEditVerificationGate().Verify(
            origText,
            plan.UpdatedText,
            new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose),
            plan.AppliedChanges,
            plan.ProtectedSpans);
        Assert.True(gate.Passed, string.Join("; ", gate.Errors));
    }

    [Fact]
    public void XmlSpanSplicer_PreservesCrlfAndTabs_AndCanonicalOrderForNewDocBlock()
    {
        const string original =
            "namespace Demo;\r\n" +
            "\r\n" +
            "public sealed class Worker\r\n" +
            "{\r\n" +
            "\t[System.Obsolete]\r\n" +
            "\tpublic T Run<T>(int first, string second) => default!;\r\n" +
            "}\r\n";

        var members = RoslynTestHelper.CollectFromSource(original);
        var run = members.Single(m => m.Symbol.Name == "Run");

        var splicer = new XmlSpanSplicer();
        var origText = SourceText.From(original);
        var plan = splicer.ApplyEdits(
            origText,
            [
                // Intentionally submit sections out of canonical order.
                (run, [
                    new ApprovedSpanEdit(run.DocId, DocEditOperation.AddSection, DocSection.Returns, XmlContent: "Default value."),
                    new ApprovedSpanEdit(run.DocId, DocEditOperation.AddSection, DocSection.Param, TargetName: "second", XmlContent: "Second arg."),
                    new ApprovedSpanEdit(run.DocId, DocEditOperation.AddSection, DocSection.Param, TargetName: "first", XmlContent: "First arg."),
                    new ApprovedSpanEdit(run.DocId, DocEditOperation.AddSection, DocSection.TypeParam, TargetName: "T", XmlContent: "Return type."),
                    new ApprovedSpanEdit(run.DocId, DocEditOperation.AddSection, DocSection.Summary, XmlContent: "Runs the task.")
                ])
            ]);

        var updated = plan.UpdatedText.ToString();

        // Exact expected block: tabs + CRLF + canonical order right above [System.Obsolete]!
        const string expectedBlock =
            "\t/// <summary>Runs the task.</summary>\r\n" +
            "\t/// <typeparam name=\"T\">Return type.</typeparam>\r\n" +
            "\t/// <param name=\"first\">First arg.</param>\r\n" +
            "\t/// <param name=\"second\">Second arg.</param>\r\n" +
            "\t/// <returns>Default value.</returns>\r\n" +
            "\t[System.Obsolete]\r\n";

        Assert.Contains(expectedBlock, updated, StringComparison.Ordinal);
        // Zero bare LF characters introduced!
        Assert.DoesNotContain("\n", updated.Replace("\r\n", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void XmlSpanSplicer_LeavesMalformedXmlBlockCompletelyUntouched()
    {
        const string original = """
            namespace Demo;

            public sealed class Broken
            {
                /// <summary>Unclosed summary
                public void Run() { }
            }
            """;

        var members = RoslynTestHelper.CollectFromSource(original);
        var run = members.Single(m => m.Symbol.Name == "Run");
        Assert.True(run.HasMalformedXml);

        var splicer = new XmlSpanSplicer();
        var origText = SourceText.From(original);
        var plan = splicer.ApplyEdits(
            origText,
            [
                (run, [
                    new ApprovedSpanEdit(run.DocId, DocEditOperation.AddSection, DocSection.Summary, XmlContent: "Fixed.")
                ])
            ]);

        Assert.Empty(plan.AppliedChanges);
        Assert.Equal(original, plan.UpdatedText.ToString());
    }

    [Fact]
    public void PostEditVerificationGate_RejectsBrokenTokenChange_BrokenXml_AndProtectedOverlap()
    {
        const string original = """
            #nullable enable
            namespace Demo;

            public sealed class GateTest
            {
                /// <summary>Old.</summary>
                /// <remarks>Protected.</remarks>
                public int Compute(int x) => x + 1;
            }
            """;

        var origText = SourceText.From(original);
        var parseOpts = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);
        var gate = new PostEditVerificationGate();

        // 1. Simulated broken edit that mutates executable code (`x + 1` -> `x + 2`).
        var codeIdx = original.IndexOf("x + 1", StringComparison.Ordinal);
        var codeChange = new TextChange(new TextSpan(codeIdx, 5), "x + 2");
        var resToken = gate.Verify(origText, origText.WithChanges(codeChange), parseOpts, [codeChange]);
        Assert.False(resToken.Passed);
        Assert.False(resToken.ExecutableTokensAndDirectivesIdentical);

        // 2. Simulated broken edit that introduces malformed XML (CS1570).
        var sumIdx = original.IndexOf("Old.</summary>", StringComparison.Ordinal);
        var xmlChange = new TextChange(new TextSpan(sumIdx, "Old.</summary>".Length), "Broken <unclosed>");
        var resXml = gate.Verify(origText, origText.WithChanges(xmlChange), parseOpts, [xmlChange]);
        Assert.False(resXml.Passed);
        Assert.False(resXml.ZeroNewDiagnostics);

        // 3. Simulated edit overlapping a protected <remarks> span.
        var remIdx = original.IndexOf("/// <remarks>", StringComparison.Ordinal);
        var remSpan = new TextSpan(remIdx, "/// <remarks>Protected.</remarks>".Length);
        var remChange = new TextChange(remSpan, "/// <remarks>Hacked.</remarks>");
        var resProt = gate.Verify(origText, origText.WithChanges(remChange), parseOpts, [remChange], [remSpan]);
        Assert.False(resProt.Passed);
        Assert.False(resProt.UntouchedSpansByteIdentical);

        // VerifyOrThrow emits RS9004 PostEditVerificationException.
        var ex = Assert.Throws<PostEditVerificationException>(() =>
            gate.VerifyOrThrow("GateTest.cs", origText, origText.WithChanges(xmlChange), parseOpts, [xmlChange]));
        Assert.Equal("RS9004", ex.DiagnosticId);
    }

    [Fact]
    public async Task AtomicFileWriter_PreservesUtf8BomAndNoBomVerbatim_WithoutLeavingTempFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"rescribe-atomic-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var bomPath = Path.Combine(dir, "WithBom.cs");
            var noBomPath = Path.Combine(dir, "NoBom.cs");

            await File.WriteAllTextAsync(bomPath, "class A {}", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            await File.WriteAllTextAsync(noBomPath, "class B {}", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            await AtomicFileWriter.WriteAtomicAsync(bomPath, "/// <summary>A</summary>\nclass A {}");
            await AtomicFileWriter.WriteAtomicAsync(noBomPath, "/// <summary>B</summary>\nclass B {}");

            var bomBytes = await File.ReadAllBytesAsync(bomPath);
            Assert.True(bomBytes.Length >= 3 && bomBytes[0] == 0xEF && bomBytes[1] == 0xBB && bomBytes[2] == 0xBF);

            var noBomBytes = await File.ReadAllBytesAsync(noBomPath);
            Assert.False(noBomBytes.Length >= 3 && noBomBytes[0] == 0xEF && noBomBytes[1] == 0xBB && noBomBytes[2] == 0xBF);

            // No temp sibling files left behind.
            Assert.Empty(Directory.GetFiles(dir, ".rescribe-tmp-*"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
