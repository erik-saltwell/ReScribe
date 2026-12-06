using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Core.Canonicalization;

/// <summary>
/// Production port of Spike 13's custom XDocument/XmlWriter XML documentation canonicalizer.
/// Sorts attributes, normalizes entities and empty tags, collapses prose whitespace while preserving
/// inline spacing and verbatim &lt;code&gt;/&lt;c&gt;/xml:space="preserve" blocks, and gracefully falls
/// back on malformed XML without throwing.
/// </summary>
public static class XmlDocCanonicalizer
{
    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "doc", "summary", "remarks", "returns", "value", "param", "typeparam",
        "exception", "example", "para", "list", "listheader", "item", "term",
        "description", "permission", "seealso", "inheritdoc", "include", "note"
    };

    private static readonly HashSet<string> WhitespacePreservingElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "code", "c"
    };

    public static string CanonicalizeDeclaration(SyntaxNode declarationNode)
    {
        var (hasDoc, rawXml) = ExtractLeadingDocXml(declarationNode);
        return hasDoc ? CanonicalizeRawXml(rawXml) : "NONE";
    }

    public static string ComputeDeclarationHash(SyntaxNode declarationNode) =>
        Sha256Hex(CanonicalizeDeclaration(declarationNode));

    public static string ComputeHash(string? rawDocXml) =>
        Sha256Hex(CanonicalizeRawXml(rawDocXml));

    public static string CanonicalizeRawXml(string? rawDocXml)
    {
        if (rawDocXml is null)
        {
            return "NONE";
        }

        var normalizedInput = rawDocXml.Replace("\r\n", "\n").Replace("\r", "\n");
        var wrapped = $"<doc>{normalizedInput}</doc>";

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreComments = false,
                IgnoreWhitespace = false,
                CheckCharacters = false
            };

            using var sr = new StringReader(wrapped);
            using var reader = XmlReader.Create(sr, settings);
            var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            var canonicalRoot = CanonicalizeElement(doc.Root!, preserveWhitespace: false);

            var sb = new StringBuilder();
            var writerSettings = new XmlWriterSettings
            {
                OmitXmlDeclaration = true,
                Indent = false,
                NewLineChars = "\n",
                NewLineHandling = NewLineHandling.Replace,
                CheckCharacters = false
            };

            using (var writer = XmlWriter.Create(sb, writerSettings))
            {
                WriteCanonicalElement(writer, canonicalRoot);
            }

            return "XML:" + sb;
        }
        catch (XmlException)
        {
            return FallbackMalformed(normalizedInput);
        }
    }

    public static (bool HasDoc, string? RawXml) ExtractLeadingDocXml(SyntaxNode declarationNode)
    {
        var host = declarationNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax fieldDecl } }
            ? fieldDecl
            : declarationNode;

        var docTrivias = host.GetLeadingTrivia()
            .Where(CodeCanonicalizer.IsDocCommentTrivia)
            .ToList();

        if (docTrivias.Count == 0)
        {
            return (false, null);
        }

        var sb = new StringBuilder();
        foreach (var trivia in docTrivias)
        {
            if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                AppendSingleLineDocComment(trivia, sb);
            }
            else if (trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
            {
                AppendMultiLineDocComment(trivia, sb);
            }
        }

        return (true, sb.ToString());
    }

    private static void AppendSingleLineDocComment(SyntaxTrivia trivia, StringBuilder sb)
    {
        var text = trivia.ToFullString().Replace("\r\n", "\n").Replace("\r", "\n");
        var lines = text.Split('\n');

        var count = lines.Length;
        if (count > 0 && lines[count - 1].Length == 0)
        {
            count--;
        }

        for (var i = 0; i < count; i++)
        {
            var line = lines[i];
            var pos = 0;
            while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t'))
            {
                pos++;
            }

            if (pos + 3 <= line.Length && line[pos] == '/' && line[pos + 1] == '/' && line[pos + 2] == '/')
            {
                pos += 3;
                if (pos < line.Length && line[pos] == ' ')
                {
                    pos++;
                }
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            sb.Append(line, pos, line.Length - pos);
        }
    }

    private static void AppendMultiLineDocComment(SyntaxTrivia trivia, StringBuilder sb)
    {
        var text = trivia.ToFullString().Replace("\r\n", "\n").Replace("\r", "\n");

        if (text.StartsWith("/**", StringComparison.Ordinal))
        {
            text = text[3..];
        }

        var endIdx = text.LastIndexOf("*/", StringComparison.Ordinal);
        if (endIdx >= 0)
        {
            text = text[..endIdx];
        }

        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var pos = 0;
            if (i > 0)
            {
                while (pos < line.Length && (line[pos] == ' ' || line[pos] == '\t'))
                {
                    pos++;
                }

                if (pos < line.Length && line[pos] == '*')
                {
                    pos++;
                    if (pos < line.Length && line[pos] == ' ')
                    {
                        pos++;
                    }
                }
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            sb.Append(line, pos, line.Length - pos);
        }
    }

    private static XElement CanonicalizeElement(XElement element, bool preserveWhitespace)
    {
        var xmlSpaceAttr = element.Attribute(XNamespace.Xml + "space")?.Value;
        var preserveHere = preserveWhitespace
            || WhitespacePreservingElements.Contains(element.Name.LocalName)
            || string.Equals(xmlSpaceAttr, "preserve", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(xmlSpaceAttr, "default", StringComparison.OrdinalIgnoreCase)
            && !WhitespacePreservingElements.Contains(element.Name.LocalName))
        {
            preserveHere = false;
        }

        var sortedAttrs = element.Attributes()
            .OrderBy(a => a.Name.NamespaceName, StringComparer.Ordinal)
            .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal)
            .Select(a => new XAttribute(a.Name, a.Value.Replace("\r\n", "\n").Replace("\r", "\n")));

        var isBlock = BlockElements.Contains(element.Name.LocalName);
        var rawChildren = new List<XNode>();

        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XElement childEl:
                    rawChildren.Add(CanonicalizeElement(childEl, preserveHere));
                    break;

                case XCData cdata:
                    rawChildren.Add(new XText(cdata.Value.Replace("\r\n", "\n").Replace("\r", "\n")));
                    break;

                case XText text:
                    var val = text.Value.Replace("\r\n", "\n").Replace("\r", "\n");
                    if (preserveHere)
                    {
                        rawChildren.Add(new XText(val));
                    }
                    else
                    {
                        var collapsed = CollapseWhitespace(val);
                        if (collapsed.Length > 0)
                        {
                            rawChildren.Add(new XText(collapsed));
                        }
                    }
                    break;

                case XComment comment:
                    rawChildren.Add(new XComment(comment.Value.Replace("\r\n", "\n").Replace("\r", "\n").Trim()));
                    break;
            }
        }

        var merged = new List<XNode>(rawChildren.Count);
        foreach (var child in rawChildren)
        {
            if (child is XText t && merged.Count > 0 && merged[^1] is XText prev)
            {
                var combined = prev.Value + t.Value;
                merged[^1] = new XText(preserveHere ? combined : CollapseWhitespace(combined));
            }
            else
            {
                merged.Add(child);
            }
        }

        if (!preserveHere && isBlock)
        {
            if (merged.Count > 0 && merged[0] is XText firstText)
            {
                var trimmed = firstText.Value.TrimStart(' ');
                if (trimmed.Length == 0)
                {
                    merged.RemoveAt(0);
                }
                else
                {
                    merged[0] = new XText(trimmed);
                }
            }

            if (merged.Count > 0 && merged[^1] is XText lastText)
            {
                var trimmed = lastText.Value.TrimEnd(' ');
                if (trimmed.Length == 0)
                {
                    merged.RemoveAt(merged.Count - 1);
                }
                else
                {
                    merged[^1] = new XText(trimmed);
                }
            }

            var cleaned = new List<XNode>(merged.Count);
            for (var i = 0; i < merged.Count; i++)
            {
                if (merged[i] is XText ws && ws.Value == " ")
                {
                    var prevIsBlock = i > 0 && merged[i - 1] is XElement pe && IsBlockOrCodeElement(pe);
                    var nextIsBlock = i + 1 < merged.Count && merged[i + 1] is XElement ne && IsBlockOrCodeElement(ne);
                    if (prevIsBlock || nextIsBlock)
                    {
                        continue;
                    }
                }

                cleaned.Add(merged[i]);
            }

            merged = cleaned;
        }

        return new XElement(element.Name, sortedAttrs.Cast<object>().Concat(merged));
    }

    private static bool IsBlockOrCodeElement(XElement el) =>
        BlockElements.Contains(el.Name.LocalName) ||
        string.Equals(el.Name.LocalName, "code", StringComparison.OrdinalIgnoreCase);

    private static void WriteCanonicalElement(XmlWriter writer, XElement element)
    {
        writer.WriteStartElement(element.Name.LocalName, element.Name.NamespaceName);
        foreach (var attr in element.Attributes())
        {
            writer.WriteAttributeString(attr.Name.LocalName, attr.Name.NamespaceName, attr.Value);
        }

        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XElement child:
                    WriteCanonicalElement(writer, child);
                    break;
                case XText text:
                    writer.WriteString(text.Value);
                    break;
                case XComment comment:
                    writer.WriteComment(comment.Value);
                    break;
            }
        }

        writer.WriteEndElement();
    }

    private static string CollapseWhitespace(string input)
    {
        var sb = new StringBuilder(input.Length);
        var inWs = false;
        foreach (var c in input)
        {
            if (c is ' ' or '\t' or '\n' or '\r')
            {
                if (!inWs)
                {
                    sb.Append(' ');
                    inWs = true;
                }
            }
            else
            {
                sb.Append(c);
                inWs = false;
            }
        }

        return sb.ToString();
    }

    private static string FallbackMalformed(string normalizedInput)
    {
        var lines = normalizedInput.Split('\n');
        var sb = new StringBuilder("MALFORMED:\n");
        var any = false;
        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (any)
            {
                sb.Append('\n');
            }

            sb.Append(trimmed);
            any = true;
        }

        return sb.ToString();
    }

    private static string Sha256Hex(string text)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), digest);
        return Convert.ToHexStringLower(digest);
    }
}
