using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CSharpier.Core;
using CSharpier.Core.Xml;

namespace ReScribe.Spike13.Canonicalization.Canonicalizers;

public interface IXmlDocCanonicalizer
{
    string Name { get; }
    string ComputeHash(ExtractedMember extracted);
    string GetCanonicalRepresentation(ExtractedMember extracted);
}

/// <summary>
/// Custom XDocument / XmlWriter canonicalizer (Candidate A &amp; B-XDoc).
/// - Sorts attributes lexicographically
/// - Unifies self-closing vs empty-pair tags (&lt;see cref="T"/&gt; == &lt;see cref="T"&gt;&lt;/see&gt;)
/// - Collapses prose whitespace outside &lt;code&gt;/&lt;c&gt;/xml:space="preserve" while preserving inline spacing
/// - Preserves whitespace and indentation verbatim inside &lt;code&gt; and &lt;c&gt; (normalizing CRLF -&gt; LF)
/// - Gracefully falls back on malformed XML without crashing
/// </summary>
public sealed class CustomXDocumentXmlCanonicalizer : IXmlDocCanonicalizer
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

    public string Name => "Custom XDocument/XmlWriter";

    public string ComputeHash(ExtractedMember extracted) =>
        HashHelper.Sha256Hex(GetCanonicalRepresentation(extracted));

    public string GetCanonicalRepresentation(ExtractedMember extracted)
    {
        if (!extracted.HasDocComment || extracted.RawDocXml is null)
        {
            return "NONE";
        }

        var normalizedInput = extracted.RawDocXml.Replace("\r\n", "\n").Replace("\r", "\n");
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

    internal static XElement CanonicalizeElement(XElement element, bool preserveWhitespace)
    {
        var xmlSpaceAttr = element.Attribute(XNamespace.Xml + "space")?.Value;
        bool preserveHere = preserveWhitespace
            || WhitespacePreservingElements.Contains(element.Name.LocalName)
            || string.Equals(xmlSpaceAttr, "preserve", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(xmlSpaceAttr, "default", StringComparison.OrdinalIgnoreCase)
            && !WhitespacePreservingElements.Contains(element.Name.LocalName))
        {
            preserveHere = false;
        }

        // Sort attributes canonically by (NamespaceName, LocalName)
        var sortedAttrs = element.Attributes()
            .OrderBy(a => a.Name.NamespaceName, StringComparer.Ordinal)
            .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal)
            .Select(a => new XAttribute(a.Name, a.Value.Replace("\r\n", "\n").Replace("\r", "\n")));

        bool isBlock = BlockElements.Contains(element.Name.LocalName);
        var rawChildren = new List<XNode>();

        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XElement childEl:
                    rawChildren.Add(CanonicalizeElement(childEl, preserveHere));
                    break;

                case XCData cdata:
                    // Keep CDATA text normalized to LF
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

        // Merge adjacent text nodes (can happen when CDATA sits next to text)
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
            // Trim leading whitespace on first child text node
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

            // Trim trailing whitespace on last child text node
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

            // Drop pure-whitespace text nodes adjacent to block-level child elements
            // (e.g., blank lines between </summary> and <param>, or between <para> and <para>),
            // while keeping a single space between inline elements like <see cref="A"/> <see cref="B"/>.
            var cleaned = new List<XNode>(merged.Count);
            for (int i = 0; i < merged.Count; i++)
            {
                if (merged[i] is XText ws && ws.Value == " ")
                {
                    bool prevIsBlock = i > 0 && merged[i - 1] is XElement pe && IsBlockOrCodeElement(pe);
                    bool nextIsBlock = i + 1 < merged.Count && merged[i + 1] is XElement ne && IsBlockOrCodeElement(ne);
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

        // WriteEndElement emits <tag /> consistently for all empty elements,
        // unifying <see cref="Foo"/> and <see cref="Foo"></see>.
        writer.WriteEndElement();
    }

    internal static string CollapseWhitespace(string input)
    {
        var sb = new StringBuilder(input.Length);
        bool inWs = false;
        foreach (char c in input)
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

    internal static string FallbackMalformed(string normalizedInput)
    {
        var lines = normalizedInput.Split('\n');
        var sb = new StringBuilder("MALFORMED:");
        bool any = false;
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
}

/// <summary>
/// Candidate B-C14N (raw): W3C Canonical XML via System.Security.Cryptography.Xml.XmlDsigC14NTransform.
/// Optionally applies prose whitespace normalization beforehand to measure both raw C14N and C14N+Norm.
/// </summary>
public sealed class W3cC14nXmlCanonicalizer(bool preNormalizeProse = false) : IXmlDocCanonicalizer
{
    public string Name => preNormalizeProse
        ? "W3C C14N (+prose norm)"
        : "W3C C14N (raw XmlDsigC14NTransform)";

    public string ComputeHash(ExtractedMember extracted) =>
        HashHelper.Sha256Hex(GetCanonicalRepresentation(extracted));

    public string GetCanonicalRepresentation(ExtractedMember extracted)
    {
        if (!extracted.HasDocComment || extracted.RawDocXml is null)
        {
            return "NONE";
        }

        var normalizedInput = extracted.RawDocXml.Replace("\r\n", "\n").Replace("\r", "\n");
        var wrapped = $"<doc>{normalizedInput}</doc>";

        try
        {
            string xmlForC14n = wrapped;
            if (preNormalizeProse)
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false };
                using var sr = new StringReader(wrapped);
                using var reader = XmlReader.Create(sr, settings);
                var xdoc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                var canonicalRoot = CustomXDocumentXmlCanonicalizer.CanonicalizeElement(xdoc.Root!, preserveWhitespace: false);
                xmlForC14n = canonicalRoot.ToString(SaveOptions.DisableFormatting);
            }

            var xmlDoc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (var sr2 = new StringReader(xmlForC14n))
            using (var reader2 = XmlReader.Create(sr2, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = false }))
            {
                xmlDoc.Load(reader2);
            }

            var transform = new XmlDsigC14NTransform(includeComments: true);
            transform.LoadInput(xmlDoc);
            using var stream = (Stream)transform.GetOutput(typeof(Stream));
            using var streamReader = new StreamReader(stream, Encoding.UTF8);
            return "C14N:" + streamReader.ReadToEnd();
        }
        catch (XmlException)
        {
            return CustomXDocumentXmlCanonicalizer.FallbackMalformed(normalizedInput);
        }
    }
}

/// <summary>
/// Candidate C (XML): CSharpier.Core.Xml.XmlFormatter.Format on wrapped XML doc fragment.
/// </summary>
public sealed class CSharpierXmlCanonicalizer : IXmlDocCanonicalizer
{
    private static readonly CodeFormatterOptions Options = new()
    {
        Width = 100,
        IndentStyle = IndentStyle.Spaces,
        IndentSize = 2,
        EndOfLine = EndOfLine.LF
    };

    public string Name => "CSharpier.Core XmlFormatter";

    public string ComputeHash(ExtractedMember extracted) =>
        HashHelper.Sha256Hex(GetCanonicalRepresentation(extracted));

    public string GetCanonicalRepresentation(ExtractedMember extracted)
    {
        if (!extracted.HasDocComment || extracted.RawDocXml is null)
        {
            return "NONE";
        }

        var normalizedInput = extracted.RawDocXml.Replace("\r\n", "\n").Replace("\r", "\n");
        var wrapped = $"<doc>\n{normalizedInput}\n</doc>";

        try
        {
            var result = XmlFormatter.Format(wrapped, Options);
            if (result.ErrorDiagnostics.Any())
            {
                return CustomXDocumentXmlCanonicalizer.FallbackMalformed(normalizedInput);
            }
            return "CSHARPIER_XML:" + result.Code;
        }
        catch (Exception)
        {
            return CustomXDocumentXmlCanonicalizer.FallbackMalformed(normalizedInput);
        }
    }
}
