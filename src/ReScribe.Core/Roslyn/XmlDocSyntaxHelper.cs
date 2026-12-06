using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReScribe.Core.Roslyn;

internal static class XmlDocSyntaxHelper
{
    public static SyntaxNode GetTriviaHostNode(SyntaxNode declarationNode)
    {
        if (declarationNode is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax fieldDecl } })
        {
            return fieldDecl;
        }

        return declarationNode;
    }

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

    public static bool HasDocumentationComment(SyntaxNode declarationNode) =>
        GetDocumentationCommentTrivia(declarationNode) is not null;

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

    public static string? GetTopLevelElementName(XmlNodeSyntax node) => node switch
    {
        XmlElementSyntax elem => elem.StartTag.Name.LocalName.ValueText,
        XmlEmptyElementSyntax empty => empty.Name.LocalName.ValueText,
        _ => null
    };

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

    public static string ExtractRawInnerXml(DocumentationCommentTriviaSyntax doc)
    {
        var fullText = doc.ToFullString();
        var isMultiLine = doc.ParentTrivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
        return StripDocCommentPrefixes(fullText, isMultiLine);
    }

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
