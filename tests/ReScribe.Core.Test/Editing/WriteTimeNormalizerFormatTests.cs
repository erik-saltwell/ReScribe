using ReScribe.Core.Editing;
using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Editing;

public sealed class WriteTimeNormalizerFormatTests
{
    private static string Format(string content) =>
        WriteTimeNormalizer.FormatSectionLines(
            DocSection.Remarks,
            targetName: null,
            content,
            indent: "",
            docPrefix: "/// ",
            eol: "\n");

    [Theory]
    [InlineData("<code>var a = 1;</code>")]
    [InlineData("<code language=\"csharp\">var a = 1;</code>")]
    public void FormatSectionLines_ShortContentWithCodeElement_IsEmittedAcrossMultipleLines(string content)
    {
        var formatted = Format(content);

        Assert.Equal(3, formatted.TrimEnd('\n').Split('\n').Length);
    }

    [Fact]
    public void FormatSectionLines_ShortContentWithoutCodeElement_IsEmittedOnOneLine()
    {
        var formatted = Format("Plain text with <c>inline</c> code.");

        Assert.Equal("/// <remarks>Plain text with <c>inline</c> code.</remarks>\n", formatted);
    }
}
