using System.Text;
using System.Text.RegularExpressions;
using ReScribe.Core.Models;

namespace ReScribe.Core.Editing;

/// <summary>
/// Static utility that normalizes XML documentation content before it is written into C# source, including sanitizing inner XML, formatting section and inheritdoc lines, and normalizing empty inline tags.
/// </summary>
public static partial class WriteTimeNormalizer
{
    /// <summary>
    /// Normalizes raw XML documentation text for inner-XML output by converting line endings to <c>\n</c>, trimming the text, removing enclosing markdown code fences, stripping leaked leading <c>///</c> prefixes, collapsing empty inline tag pairs outside <c>code</c> blocks, and removing leading and trailing blank lines. Lines inside <c>code</c> blocks keep their internal indentation. Returns an empty string when <paramref name="raw"/> is null, empty, or whitespace-only.
    /// </summary>
    /// <param name="raw">The raw XML documentation text to sanitize; may be <see langword="null"/>.</param>
    /// <returns>
    /// The sanitized inner XML text with <c>\n</c> line separators, or an empty string if no content remains.
    /// </returns>
    public static string SanitizeInnerXml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var normalized = raw.Replace("\r\n", "\n").Replace("\r", "\n").Trim();

        // Strip enclosing markdown code fences (e.g. ```xml ... ``` or ``` ... ```).
        normalized = StripEnclosingCodeFences(normalized);

        // Process line-by-line while preserving whitespace verbatim inside <code>...</code> blocks.
        var rawLines = normalized.Split('\n');
        var cleanedLines = new List<string>(rawLines.Length);
        var inCodeBlock = false;

        foreach (var rawLine in rawLines)
        {
            var line = rawLine;

            // Strip leaked leading `///` prefix (and at most one space after it).
            var trimmedStart = line.TrimStart(' ', '\t');
            if (trimmedStart.StartsWith("///", StringComparison.Ordinal))
            {
                var afterSlashes = trimmedStart[3..];
                if (afterSlashes.StartsWith(' '))
                {
                    afterSlashes = afterSlashes[1..];
                }

                line = afterSlashes;
            }

            if (inCodeBlock)
            {
                // Preserve leading/internal indentation verbatim inside <code>; trim only trailing \r.
                cleanedLines.Add(line.TrimEnd('\r'));
                if (ContainsClosingCodeTag(line))
                {
                    inCodeBlock = false;
                }
            }
            else
            {
                var opensCode = ContainsOpeningCodeTag(line);
                var closesCode = ContainsClosingCodeTag(line);
                if (opensCode && !closesCode)
                {
                    inCodeBlock = true;
                }

                var trimmedEnd = line.TrimEnd(' ', '\t');
                cleanedLines.Add(NormalizeEmptyInlineTags(trimmedEnd));
            }
        }

        // Trim leading/trailing empty lines.
        while (cleanedLines.Count > 0 && string.IsNullOrWhiteSpace(cleanedLines[0]))
        {
            cleanedLines.RemoveAt(0);
        }

        while (cleanedLines.Count > 0 && string.IsNullOrWhiteSpace(cleanedLines[^1]))
        {
            cleanedLines.RemoveAt(cleanedLines.Count - 1);
        }

        return string.Join("\n", cleanedLines);
    }

    /// <summary>
    /// Formats <paramref name="rawContent"/> as a complete XML documentation element for <paramref name="section"/>, using <paramref name="targetName"/> as its name or cref attribute when provided, and returns the lines, each prefixed by <paramref name="indent"/> and <paramref name="docPrefix"/>, except that blank lines are emitted as a bare <c>///</c>. Content that is short, single-line, and contains no code tags is emitted on one line; otherwise the element is split across lines.
    /// </summary>
    /// <param name="section">The documentation section whose selector name becomes the element tag.</param>
    /// <param name="targetName">
    /// The name or cref value for the opening tag; omitted from the tag when <see langword="null"/>, empty, or whitespace-only.
    /// </param>
    /// <param name="rawContent">
    /// The raw inner XML text to sanitize and format; may contain a wrapping element of the same tag, which is unwrapped.
    /// </param>
    /// <param name="indent">The leading whitespace prepended to every emitted line.</param>
    /// <param name="docPrefix">
    /// The comment prefix, such as <c>///</c>, placed after the indent on each content and tag line.
    /// </param>
    /// <param name="eol">The line terminator appended to each emitted line.</param>
    /// <returns>
    /// The formatted documentation lines, each terminated by <paramref name="eol"/>, including the opening and closing tags.
    /// </returns>
    public static string FormatSectionLines(
        DocSection section,
        string? targetName,
        string rawContent,
        string indent,
        string docPrefix,
        string eol)
    {
        var tag = DocSectionMatrix.ToSelectorName(section);
        var inner = SanitizeInnerXml(rawContent);
        inner = UnwrapOuterTagIfPresent(inner, tag);

        var openTag = BuildOpeningTag(tag, targetName);
        var closeTag = $"</{tag}>";

        if (!inner.Contains('\n') && !ContainsOpeningCodeTag(inner) &&
            openTag.Length + inner.Length + closeTag.Length <= 110)
        {
            return $"{indent}{docPrefix}{openTag}{inner}{closeTag}{eol}";
        }

        var sb = new StringBuilder();
        sb.Append(indent).Append(docPrefix).Append(openTag).Append(eol);

        var lines = inner.Split('\n');
        var inCodeBlock = false;

        foreach (var line in lines)
        {
            if (inCodeBlock)
            {
                if (line.Length == 0)
                {
                    // Intentional blank line inside doc comment -> bare `///` (no trailing space).
                    sb.Append(indent).Append("///").Append(eol);
                }
                else
                {
                    sb.Append(indent).Append(docPrefix).Append(line).Append(eol);
                }

                if (ContainsClosingCodeTag(line))
                {
                    inCodeBlock = false;
                }

                continue;
            }

            if (ContainsOpeningCodeTag(line) && !ContainsClosingCodeTag(line))
            {
                inCodeBlock = true;
            }

            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                sb.Append(indent).Append("///").Append(eol);
            }
            else
            {
                sb.Append(indent).Append(docPrefix).Append(trimmed).Append(eol);
            }
        }

        sb.Append(indent).Append(docPrefix).Append(closeTag).Append(eol);
        return sb.ToString();
    }

    /// <summary>
    /// Formats a single XML documentation line containing an <c>inheritdoc</c> tag, prefixed by <paramref name="indent"/> and <paramref name="docPrefix"/> and terminated by <paramref name="eol"/>. The tag includes a <c>cref</c> attribute only when <paramref name="cref"/> is not null or white-space.
    /// </summary>
    /// <param name="cref">
    /// The member reference to place in the <c>cref</c> attribute of the <c>inheritdoc</c> tag, XML-escaped before use; if <see langword="null"/>, empty, or white-space, a bare <c>inheritdoc</c> tag is emitted.
    /// </param>
    /// <param name="indent">The leading whitespace written before the documentation prefix.</param>
    /// <param name="docPrefix">
    /// The documentation comment prefix written after <paramref name="indent"/>, such as <c>///</c>.
    /// </param>
    /// <param name="eol">The line terminator appended to the formatted line.</param>
    /// <returns>
    /// The formatted line consisting of <paramref name="indent"/>, <paramref name="docPrefix"/>, the inheritdoc tag, and <paramref name="eol"/>, in that order.
    /// </returns>
    public static string FormatInheritDocLine(string? cref, string indent, string docPrefix, string eol)
    {
        var tag = string.IsNullOrWhiteSpace(cref)
            ? "<inheritdoc/>"
            : $"<inheritdoc cref=\"{EscapeXmlAttribute(cref)}\"/>";
        return $"{indent}{docPrefix}{tag}{eol}";
    }

    /// <summary>
    /// Collapses empty inline XML tag pairs for <c>see</c>, <c>paramref</c>, <c>typeparamref</c>, and <c>inheritdoc</c> into self-closing form, preserving each tag's name and attributes. Returns <paramref name="text"/> unchanged when it contains no closing tag sequence.
    /// </summary>
    /// <param name="text">The XML documentation text to normalize.</param>
    /// <returns>
    /// The input text with each empty inline tag pair replaced by its self-closing equivalent, or the original text if no replacements apply.
    /// </returns>
    public static string NormalizeEmptyInlineTags(string text)
    {
        if (!text.Contains("</", StringComparison.Ordinal))
        {
            return text;
        }

        return EmptySelfClosingTagRegex().Replace(text, match =>
        {
            var tagName = match.Groups[1].Value;
            var attrs = match.Groups[2].Value.TrimEnd();
            return attrs.Length == 0 ? $"<{tagName}/>" : $"<{tagName}{attrs}/>";
        });
    }

    private static string BuildOpeningTag(string tag, string? targetName)
    {
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return $"<{tag}>";
        }

        if (tag.Equals("exception", StringComparison.OrdinalIgnoreCase) ||
            tag.Equals("seealso", StringComparison.OrdinalIgnoreCase))
        {
            return $"<{tag} cref=\"{EscapeXmlAttribute(targetName)}\">";
        }

        return $"<{tag} name=\"{EscapeXmlAttribute(targetName)}\">";
    }

    /// <summary>
    /// Removes an enclosing <c>&lt;tag&gt;</c> wrapper, or a stray trailing <c>&lt;/tag&gt;</c> with no matching opening element, from <paramref name="text"/> and returns the sanitized inner XML. Returns <paramref name="text"/> unchanged when the element is absent, is nested or repeated, or the wrapper is otherwise ambiguous.
    /// </summary>
    /// <param name="text">
    /// The text to examine. Leading and trailing whitespace is ignored when matching the element.
    /// </param>
    /// <param name="tag">The XML element name to unwrap, matched case-insensitively.</param>
    /// <returns>
    /// The sanitized inner XML when unwrapping applies, otherwise <paramref name="text"/> unchanged.
    /// </returns>
    internal static string UnwrapOuterTagIfPresent(string text, string tag)
    {
        var trimmed = text.Trim();
        var closeTag = $"</{tag}>";
        if (!trimmed.EndsWith(closeTag, StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var openPattern = new Regex($@"^\s*<{Regex.Escape(tag)}(?:\s+[^>]*)?>", RegexOptions.IgnoreCase);
        var match = openPattern.Match(trimmed);
        if (match.Success)
        {
            // Enclosing `<tag ...>...</tag>`: verify there isn't a second occurrence of the same top-level tag.
            var innerStart = match.Length;
            var innerEnd = trimmed.Length - closeTag.Length;
            if (innerEnd < innerStart)
            {
                return text;
            }

            var inner = trimmed[innerStart..innerEnd];
            if (inner.Contains(closeTag, StringComparison.OrdinalIgnoreCase))
            {
                return text;
            }

            return SanitizeInnerXml(inner);
        }

        // Stray unmatched trailing `</tag>` leaked at the end of content when no opening `<tag>` exists.
        var withoutTrailing = trimmed[..^closeTag.Length];
        var anyOpenPattern = new Regex($@"<{Regex.Escape(tag)}(?:\s+[^>]*)?>", RegexOptions.IgnoreCase);
        if (!anyOpenPattern.IsMatch(withoutTrailing) &&
            !withoutTrailing.Contains(closeTag, StringComparison.OrdinalIgnoreCase))
        {
            return SanitizeInnerXml(withoutTrailing);
        }

        return text;
    }

    private static string StripEnclosingCodeFences(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var lines = text.Split('\n');
        if (lines.Length >= 2 && lines[^1].Trim().StartsWith("```", StringComparison.Ordinal))
        {
            return string.Join("\n", lines[1..^1]);
        }

        return text;
    }

    private static bool ContainsOpeningCodeTag(string line) =>
        line.Contains("<code", StringComparison.OrdinalIgnoreCase) &&
        !line.Contains("<code/>", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsClosingCodeTag(string line) =>
        line.Contains("</code>", StringComparison.OrdinalIgnoreCase);

    private static string EscapeXmlAttribute(string value) =>
        value.Replace("&", "&amp;")
             .Replace("\"", "&quot;")
             .Replace("<", "&lt;")
             .Replace(">", "&gt;");

    [GeneratedRegex(@"<(see|paramref|typeparamref|inheritdoc)(\s+[^<>]*?)?>\s*</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex EmptySelfClosingTagRegex();
}
