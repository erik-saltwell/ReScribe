using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Spike14.CommentQuality;

public static partial class XmlDocValidator
{
    public static string RenderXmlDoc(XmlDocDraft draft)
    {
        var sb = new StringBuilder();
        AppendTag(sb, "summary", null, draft.Summary);

        foreach (var tp in draft.TypeParams ?? [])
            AppendTag(sb, "typeparam", tp.Name, tp.Description);

        foreach (var p in draft.Params ?? [])
            AppendTag(sb, "param", p.Name, p.Description);

        if (!string.IsNullOrWhiteSpace(draft.Returns))
            AppendTag(sb, "returns", null, draft.Returns!);

        return sb.ToString().TrimEnd();
    }

    private static void AppendTag(StringBuilder sb, string tag, string? nameAttr, string body)
    {
        var cleaned = (body ?? string.Empty).Trim();
        var open = nameAttr is null ? $"<{tag}>" : $"<{tag} name=\"{EscapeAttr(nameAttr)}\">";
        var close = $"</{tag}>";

        if (!cleaned.Contains('\n') && cleaned.Length <= 110)
        {
            sb.AppendLine($"/// {open}{cleaned}{close}");
        }
        else
        {
            sb.AppendLine($"/// {open}");
            foreach (var line in cleaned.Replace("\r\n", "\n").Split('\n'))
                sb.AppendLine($"/// {line.Trim()}");
            sb.AppendLine($"/// {close}");
        }
    }

    private static string EscapeAttr(string s) => s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static DeterministicValidationResult Validate(EvalCase evalCase, XmlDocDraft draft, string renderedXml)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(draft.Summary))
            errors.Add("Missing <summary> text.");

        // 1. Check for markdown backticks (D5 rule)
        if (renderedXml.Contains('`'))
            errors.Add("Contains markdown backticks (`) instead of XML tags (<c>, <paramref>, <see>).");

        // 2. Parse as XML fragment
        var strippedXml = string.Join("\n", renderedXml.Split('\n').Select(l => l.TrimStart().StartsWith("///") ? l.TrimStart()[3..].TrimStart() : l));
        try
        {
            var doc = XDocument.Parse($"<root>{strippedXml}</root>", LoadOptions.None);
            _ = doc.Root;
        }
        catch (XmlException ex)
        {
            errors.Add($"Malformed XML: {ex.Message}");
        }

        // 3. Roslyn DocumentationMode.Diagnose syntax check
        var dummyCode = $$"""
            public class Dummy
            {
            {{renderedXml}}
                public void Placeholder() { }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(
            dummyCode,
            new CSharpParseOptions(LanguageVersion.CSharp13, DocumentationMode.Diagnose));
        var xmlDiags = tree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            .ToArray();
        foreach (var d in xmlDiags)
            errors.Add($"Roslyn diagnostic {d.Id}: {d.GetMessage()}");

        // 4. Parameter name exact matching
        var actualParams = (draft.Params ?? []).Select(p => p.Name).ToArray();
        if (!actualParams.OrderBy(x => x).SequenceEqual(evalCase.ExpectedParams.OrderBy(x => x)))
        {
            errors.Add($"Param mismatch: expected [{string.Join(", ", evalCase.ExpectedParams)}], got [{string.Join(", ", actualParams)}].");
        }
        if (actualParams.Length != actualParams.Distinct().Count())
            errors.Add("Duplicate <param> tags.");

        // 5. Type parameter exact matching
        var actualTypeParams = (draft.TypeParams ?? []).Select(p => p.Name).ToArray();
        if (!actualTypeParams.OrderBy(x => x).SequenceEqual(evalCase.ExpectedTypeParams.OrderBy(x => x)))
        {
            errors.Add($"TypeParam mismatch: expected [{string.Join(", ", evalCase.ExpectedTypeParams)}], got [{string.Join(", ", actualTypeParams)}].");
        }

        // 6. <returns> applicability (Problem 8)
        var hasReturns = !string.IsNullOrWhiteSpace(draft.Returns);
        if (evalCase.RequiresReturns && !hasReturns)
            errors.Add("Missing required <returns> section.");
        if (evalCase.ForbidsReturns && hasReturns)
            errors.Add($"Forbidden <returns> section emitted on {evalCase.Kind} (Problem 8 forbids <returns> on bare Task/ValueTask, properties, indexers, constructors).");

        // 7. Empty parameter descriptions
        foreach (var p in draft.Params ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.Description))
                errors.Add($"Empty description for <param name=\"{p.Name}\">.");
        }

        return new DeterministicValidationResult(errors.Count == 0, errors.ToArray());
    }

    public static (int Words, int ApproxTokens) MeasureLength(string renderedXml)
    {
        // Strip XML tags and /// markers to count pure prose words, and measure approx LLM tokens over full XML text
        var prose = XmlTagRegex().Replace(renderedXml.Replace("///", " "), " ");
        var words = prose.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        // Standard ~4 chars per token approximation for XML doc text (excluding leading /// prefixes)
        var stripped = string.Join(" ", renderedXml.Split('\n').Select(l => l.TrimStart().StartsWith("///") ? l.TrimStart()[3..].Trim() : l.Trim()));
        var approxTokens = Math.Max(1, (int)Math.Ceiling(stripped.Length / 4.0));
        return (words, approxTokens);
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex XmlTagRegex();
}
