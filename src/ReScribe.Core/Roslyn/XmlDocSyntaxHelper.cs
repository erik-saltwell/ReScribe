using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Core.Roslyn;

/// <summary>
/// Provides static helpers that locate the documentation comment trivia attached to a declaration node, inspect its top-level XML elements and attributes, and extract and parse the raw inner XML of a documentation comment. Field declarations with a single variable are resolved to their enclosing field declaration when locating trivia.
/// </summary>
internal static class XmlDocSyntaxHelper
{
    /// <summary>
    /// Returns the field declaration node that hosts a variable declarator when <paramref name="declarationNode"/> is a field's variable declarator, otherwise returns <paramref name="declarationNode"/> unchanged.
    /// </summary>
    /// <param name="declarationNode">
    /// The syntax node to resolve, typically a declaration node used as the target for trivia such as XML documentation.
    /// </param>
    /// <returns>
    /// The enclosing <see cref="BaseFieldDeclarationSyntax"/> when the input is a variable declarator within a field declaration; otherwise, <paramref name="declarationNode"/>.
    /// </returns>
    public static SyntaxNode GetTriviaHostNode(SyntaxNode declarationNode)
    {
        if (declarationNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax fieldDecl } })
        {
            return fieldDecl;
        }

        return declarationNode;
    }

    /// <summary>
    /// Returns the last XML documentation comment trivia attached to the leading trivia of the declaration's trivia host node, or <see langword="null"/> if none is present. Only single-line and multi-line documentation comments are considered.
    /// </summary>
    /// <param name="declarationNode">
    /// The declaration node whose leading trivia is inspected. A variable declarator is resolved to its enclosing field declaration before inspection.
    /// </param>
    /// <returns>
    /// The <see cref="DocumentationCommentTriviaSyntax"/> of the last documentation comment found, or <see langword="null"/> if the host node has no documentation comment trivia.
    /// </returns>
    public static DocumentationCommentTriviaSyntax? GetDocumentationCommentTrivia(SyntaxNode declarationNode)
    {
        var host = GetTriviaHostNode(declarationNode);
        DocumentationCommentTriviaSyntax? lastDoc = null;

        foreach (var trivia in host.GetLeadingTrivia())
        {
            if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) ||
                trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
            {
                if (trivia.GetStructure() is DocumentationCommentTriviaSyntax doc)
                {
                    lastDoc = doc;
                }
            }
        }

        return lastDoc;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="declarationNode"/> has an XML documentation comment attached to its leading trivia, otherwise <see langword="false"/>.
    /// </summary>
    /// <param name="declarationNode">
    /// The declaration node to inspect for an attached XML documentation comment.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if a documentation comment is found; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool HasDocumentationComment(SyntaxNode declarationNode) =>
        GetDocumentationCommentTrivia(declarationNode) is not null;

    /// <summary>
    /// Returns <see langword="true"/> if any top-level node in <paramref name="doc"/>'s content is an element or empty-element whose local name equals <paramref name="tagName"/> using ordinal case-insensitive comparison; otherwise, <see langword="false"/>.
    /// </summary>
    /// <param name="doc">The documentation comment trivia whose top-level content is searched.</param>
    /// <param name="tagName">
    /// The element name to match, compared case-insensitively. Nodes without a local element name are ignored.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if a matching top-level element is found; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool HasTopLevelTag(DocumentationCommentTriviaSyntax doc, string tagName)
    {
        foreach (var node in doc.Content)
        {
            var name = GetTopLevelElementName(node);
            if (name is not null && name.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the local name of the top-level element represented by <paramref name="node"/>, taken from its start tag for element nodes or from its name for empty-element nodes. Returns <see langword="null"/> for any other kind of XML node.
    /// </summary>
    /// <param name="node">The XML node to inspect.</param>
    /// <returns>
    /// The local element name, or <see langword="null"/> if <paramref name="node"/> is neither an element nor an empty element.
    /// </returns>
    public static string? GetTopLevelElementName(XmlNodeSyntax node) => node switch
    {
        XmlElementSyntax elem => elem.StartTag.Name.LocalName.ValueText,
        XmlEmptyElementSyntax empty => empty.Name.LocalName.ValueText,
        _ => null
    };

    /// <summary>
    /// Returns the value of the attribute named <paramref name="attributeName"/> on <paramref name="node"/>, matching the attribute's local name case-insensitively. Name attributes return their identifier text, text attributes return their concatenated token text, and cref attributes return the cref expression as a string.
    /// </summary>
    /// <param name="node">
    /// The XML element or empty element whose attributes are searched. Other node kinds have no attributes and yield <see langword="null"/>.
    /// </param>
    /// <param name="attributeName">
    /// The local name of the attribute to find, compared using <see cref="System.StringComparison.OrdinalIgnoreCase"/>.
    /// </param>
    /// <returns>
    /// The value of the first matching attribute of a supported kind, or <see langword="null"/> if no such attribute exists.
    /// </returns>
    public static string? GetAttributeValue(XmlNodeSyntax node, string attributeName)
    {
        SyntaxList<XmlAttributeSyntax> attributes = node switch
        {
            XmlElementSyntax elem => elem.StartTag.Attributes,
            XmlEmptyElementSyntax empty => empty.Attributes,
            _ => default
        };

        foreach (var attr in attributes)
        {
            if (!attr.Name.LocalName.ValueText.Equals(attributeName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (attr)
            {
                case XmlNameAttributeSyntax nameAttr:
                    return nameAttr.Identifier.Identifier.ValueText;

                case XmlTextAttributeSyntax textAttr:
                    return string.Concat(textAttr.TextTokens.Select(t => t.ValueText));

                case XmlCrefAttributeSyntax crefAttr:
                    return crefAttr.Cref.ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the first <see cref="Microsoft.CodeAnalysis.CSharp.Syntax.XmlCrefAttributeSyntax"/> attribute on the start or empty-element tag of <paramref name="node"/>, or <see langword="null"/> if <paramref name="node"/> is not an element or has no cref attribute.
    /// </summary>
    /// <param name="node">
    /// The XML node to inspect. Only <see cref="Microsoft.CodeAnalysis.CSharp.Syntax.XmlElementSyntax"/> and <see cref="Microsoft.CodeAnalysis.CSharp.Syntax.XmlEmptyElementSyntax"/> nodes can supply attributes; other node kinds yield <see langword="null"/>.
    /// </param>
    /// <returns>The first cref attribute found, or <see langword="null"/> if none is present.</returns>
    public static XmlCrefAttributeSyntax? GetCrefAttribute(XmlNodeSyntax node)
    {
        SyntaxList<XmlAttributeSyntax> attributes = node switch
        {
            XmlElementSyntax elem => elem.StartTag.Attributes,
            XmlEmptyElementSyntax empty => empty.Attributes,
            _ => default
        };

        return attributes.OfType<XmlCrefAttributeSyntax>().FirstOrDefault();
    }

    /// <summary>
    /// Returns the raw inner XML text of <paramref name="doc"/> with comment delimiter prefixes removed, using multi-line or single-line handling based on whether the trivia originates from a <c>/** ... */</c> block comment.
    /// </summary>
    /// <param name="doc">The documentation comment trivia syntax to extract text from.</param>
    /// <returns>The comment text with delimiter prefixes stripped and line breaks normalized to <c>\n</c>.</returns>
    public static string ExtractRawInnerXml(DocumentationCommentTriviaSyntax doc)
    {
        var fullText = doc.ToFullString();
        var isMultiLine = doc.ParentTrivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
        return StripDocCommentPrefixes(fullText, isMultiLine);
    }

    /// <summary>
    /// Removes comment delimiter prefixes from each line of <paramref name="triviaText"/> and returns the remaining text with line breaks normalized to <c>\n</c>. Single-line mode strips a leading <c>///</c> marker and one following space from each line; multi-line mode strips a leading <c>/**</c> opener on the first line, a trailing <c>*/</c> closer on the last line, and a leading <c>*</c> (with one following space) from each line.
    /// </summary>
    /// <param name="triviaText">
    /// The raw documentation comment trivia text to process; line endings <c>\r\n</c> are converted to <c>\n</c>.
    /// </param>
    /// <param name="isMultiLine">
    /// <see langword="true"/> to process the text as a <c>/** ... */</c> block comment; <see langword="false"/> to process it as <c>///</c> single-line comment lines.
    /// </param>
    /// <returns>The comment text with prefixes removed and lines joined by <c>\n</c>.</returns>
    public static string StripDocCommentPrefixes(string triviaText, bool isMultiLine)
    {
        var normalized = triviaText.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (isMultiLine)
            {
                var trimmed = line.TrimStart();
                if (i == 0 && trimmed.StartsWith("/**", StringComparison.Ordinal))
                {
                    trimmed = trimmed[3..];
                }

                if (i == lines.Length - 1)
                {
                    var closeIdx = trimmed.LastIndexOf("*/", StringComparison.Ordinal);
                    if (closeIdx >= 0)
                    {
                        trimmed = trimmed[..closeIdx];
                    }
                }

                if (trimmed.StartsWith('*'))
                {
                    trimmed = trimmed[1..];
                    if (trimmed.StartsWith(' '))
                    {
                        trimmed = trimmed[1..];
                    }
                }
                else if (i == 0 && trimmed.StartsWith(' '))
                {
                    trimmed = trimmed[1..];
                }

                sb.Append(trimmed);
            }
            else
            {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("///", StringComparison.Ordinal))
                {
                    trimmed = trimmed[3..];
                    if (trimmed.StartsWith(' '))
                    {
                        trimmed = trimmed[1..];
                    }
                }

                sb.Append(trimmed);
            }

            if (i < lines.Length - 1)
            {
                sb.Append('\n');
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Parses <paramref name="innerXml"/> as the content of a wrapper root element and returns <see langword="true"/> when it is well-formed XML; DTD declarations are rejected and comments and whitespace are preserved. On success, <paramref name="wrapper"/> receives the wrapper root element; on failure, it is <see langword="null"/> and <paramref name="errorMessage"/> receives the XML parser's message.
    /// </summary>
    /// <param name="innerXml">
    /// The XML fragment to parse, which may contain multiple sibling nodes and must not include a DTD.
    /// </param>
    /// <param name="wrapper">
    /// When this method returns, the root element of the parsed fragment if parsing succeeded; otherwise <see langword="null"/>.
    /// </param>
    /// <param name="errorMessage">
    /// When this method returns, <see langword="null"/> if parsing succeeded; otherwise the message of the XML parsing error.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the fragment parsed as well-formed XML; otherwise <see langword="false"/>.
    /// </returns>
    public static bool TryParseXmlFragment(string innerXml, out XElement? wrapper, out string? errorMessage)
    {
        try
        {
            var wrapped = $"<doc>{innerXml}</doc>";
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreComments = false,
                IgnoreWhitespace = false
            };

            using var stringReader = new StringReader(wrapped);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            var doc = XDocument.Load(xmlReader, LoadOptions.PreserveWhitespace);
            wrapper = doc.Root;
            errorMessage = null;
            return wrapper is not null;
        }
        catch (XmlException ex)
        {
            wrapper = null;
            errorMessage = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Attempts to parse <paramref name="memberXml"/> as a single XML document with DTD processing prohibited and whitespace and comments preserved. Returns <see langword="false"/> and sets <paramref name="root"/> to <see langword="null"/> when the input is <see langword="null"/>, empty, whitespace-only, or not well-formed XML.
    /// </summary>
    /// <param name="memberXml">
    /// The XML text to parse. Must be a well-formed XML fragment; DTD declarations are rejected.
    /// </param>
    /// <param name="root">
    /// When this method returns, the root element of the parsed document, or <see langword="null"/> if parsing failed.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the XML was parsed and has a root element; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryParseMemberXml(string memberXml, out XElement? root)
    {
        if (string.IsNullOrWhiteSpace(memberXml))
        {
            root = null;
            return false;
        }

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreComments = false,
                IgnoreWhitespace = false
            };

            using var stringReader = new StringReader(memberXml);
            using var xmlReader = XmlReader.Create(stringReader, settings);
            var doc = XDocument.Load(xmlReader, LoadOptions.PreserveWhitespace);
            root = doc.Root;
            return root is not null;
        }
        catch (XmlException)
        {
            root = null;
            return false;
        }
    }
}
