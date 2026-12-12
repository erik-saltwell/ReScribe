using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ReScribe.Core.Models;

namespace ReScribe.Core.Config;

/// <summary>
/// Resolves ReScribe documentation settings for a file by applying <c>rescribe_*</c> directives from the <c>.editorconfig</c> hierarchy that governs it, on top of supplied baseline values. Throws <see cref="ConfigurationException"/> when a directive has an unknown key, unknown section selector, or invalid value.
/// </summary>
public sealed class EditorConfigResolver
{
    private const string EditorConfigFileName = ".editorconfig";
    private const string RescribePrefix = "rescribe_";
    private const string MinVisibilityKey = "rescribe_min_visibility";
    private const string SectionAllKey = "rescribe_section_all";
    private const string SectionPrefix = "rescribe_section_";

    private readonly ConcurrentDictionary<string, ParsedEditorConfigFile> _cache =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>
    /// Applies the <c>rescribe_*</c> directives from the <c>.editorconfig</c> files that govern <paramref name="filePath"/>, ordered outermost to innermost, over the baseline visibility and section policies. Explicit per-section directives override <c>rescribe_section_all</c>, and <c>unset</c> restores the baseline. Throws <see cref="ConfigurationException"/> for unknown keys, unknown section selectors, or invalid values in a matching block.
    /// </summary>
    /// <param name="filePath">
    /// Path of the file whose effective documentation settings are resolved. It is converted to a full path before discovery.
    /// </param>
    /// <param name="workspaceRoot">
    /// Optional workspace root used during <c>.editorconfig</c> discovery, or <see langword="null"/> if none applies.
    /// </param>
    /// <param name="baselineMinVisibility">
    /// Minimum visibility used when no matching directive sets it, or when a directive is <c>unset</c>.
    /// </param>
    /// <param name="baselineSections">
    /// Section policies used for sections that no matching directive overrides. Each <c>unset</c> directive restores the baseline entry for its section.
    /// </param>
    /// <returns>
    /// A tuple whose <c>MinVisibility</c> is the effective minimum visibility and whose <c>Sections</c> contains the effective policy for every <see cref="ReScribe.Core.Models.DocSection"/>.
    /// </returns>
    public (ResolvedValue<VisibilityLevel> MinVisibility, Dictionary<DocSection, ResolvedValue<SectionPolicy>> Sections)
        ApplyForFile(
            string filePath,
            string? workspaceRoot,
            ResolvedValue<VisibilityLevel> baselineMinVisibility,
            IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> baselineSections)
    {
        var fullFilePath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullFilePath);
        if (string.IsNullOrEmpty(directory))
        {
            return (baselineMinVisibility, new Dictionary<DocSection, ResolvedValue<SectionPolicy>>(baselineSections));
        }

        var hierarchy = DiscoverHierarchy(directory, workspaceRoot);
        if (hierarchy.Count == 0)
        {
            return (baselineMinVisibility, new Dictionary<DocSection, ResolvedValue<SectionPolicy>>(baselineSections));
        }

        var minVisibility = baselineMinVisibility;
        ResolvedValue<SectionPolicy>? activeAll = null;
        var explicitOverrides = new Dictionary<DocSection, ResolvedValue<SectionPolicy>>();

        foreach (var file in hierarchy)
        {
            var relativePath = Path.GetRelativePath(file.DirectoryPath, fullFilePath).Replace('\\', '/');

            foreach (var section in file.Sections)
            {
                if (!section.Matcher.IsMatch(relativePath))
                {
                    continue;
                }

                // First validate and extract any rescribe_* directives in this matching block.
                // Within a single block, rescribe_section_all is applied before individual
                // rescribe_section_<name> assignments so explicit keys override `all` regardless of line order.
                bool hasAll = false;
                bool allIsUnset = false;
                ResolvedValue<SectionPolicy>? blockAllValue = null;
                var blockSectionProps = new List<(DocSection Section, bool IsUnset, ResolvedValue<SectionPolicy>? Value)>();

                foreach (var prop in section.RescribeProperties)
                {
                    var origin = new ConfigOrigin(ConfigLayer.EditorConfig, file.DisplayPath, prop.LineNumber);

                    if (prop.Key.Equals(MinVisibilityKey, StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.Equals("unset", StringComparison.OrdinalIgnoreCase))
                        {
                            minVisibility = baselineMinVisibility;
                        }
                        else if (ConfigParsingHelpers.TryParseVisibility(prop.Value, out var visibility))
                        {
                            minVisibility = new ResolvedValue<VisibilityLevel>(visibility, origin);
                        }
                        else
                        {
                            throw new ConfigurationException(
                                $"Invalid value '{prop.Value}' for '{MinVisibilityKey}'. Expected one of: public, internal, private, unset.",
                                file.DisplayPath,
                                prop.LineNumber);
                        }

                        continue;
                    }

                    if (prop.Key.Equals(SectionAllKey, StringComparison.OrdinalIgnoreCase))
                    {
                        hasAll = true;
                        if (prop.Value.Equals("unset", StringComparison.OrdinalIgnoreCase))
                        {
                            allIsUnset = true;
                            blockAllValue = null;
                        }
                        else if (ConfigParsingHelpers.TryParseSectionPolicy(prop.Value, out var policy))
                        {
                            allIsUnset = false;
                            blockAllValue = new ResolvedValue<SectionPolicy>(policy, origin);
                        }
                        else
                        {
                            throw new ConfigurationException(
                                $"Invalid value '{prop.Value}' for '{SectionAllKey}'. Expected one of: required, optional, remove, ignore, unset.",
                                file.DisplayPath,
                                prop.LineNumber);
                        }

                        continue;
                    }

                    if (prop.Key.StartsWith(SectionPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var selectorName = prop.Key[SectionPrefix.Length..];
                        if (!DocSectionMatrix.TryParseSelector(selectorName, out var docSection))
                        {
                            throw new ConfigurationException(
                                $"Unknown section selector '{selectorName}' in EditorConfig key '{prop.Key}'. Valid selectors are: all, {string.Join(", ", DocSectionMatrix.AllSections.Select(DocSectionMatrix.ToSelectorName))}.",
                                file.DisplayPath,
                                prop.LineNumber);
                        }

                        if (prop.Value.Equals("unset", StringComparison.OrdinalIgnoreCase))
                        {
                            blockSectionProps.Add((docSection, true, null));
                        }
                        else if (ConfigParsingHelpers.TryParseSectionPolicy(prop.Value, out var policy))
                        {
                            blockSectionProps.Add((docSection, false, new ResolvedValue<SectionPolicy>(policy, origin)));
                        }
                        else
                        {
                            throw new ConfigurationException(
                                $"Invalid value '{prop.Value}' for '{prop.Key}'. Expected one of: required, optional, remove, ignore, unset.",
                                file.DisplayPath,
                                prop.LineNumber);
                        }

                        continue;
                    }

                    throw new ConfigurationException(
                        $"Unknown ReScribe EditorConfig key '{prop.Key}'.",
                        file.DisplayPath,
                        prop.LineNumber);
                }

                if (hasAll)
                {
                    if (allIsUnset)
                    {
                        activeAll = null;
                    }
                    else
                    {
                        activeAll = blockAllValue;
                        explicitOverrides.Clear();
                    }
                }

                foreach (var (docSection, isUnset, value) in blockSectionProps)
                {
                    if (isUnset)
                    {
                        explicitOverrides[docSection] = baselineSections[docSection];
                    }
                    else
                    {
                        explicitOverrides[docSection] = value!;
                    }
                }
            }
        }

        var result = new Dictionary<DocSection, ResolvedValue<SectionPolicy>>(DocSectionMatrix.AllSections.Count);
        foreach (var section in DocSectionMatrix.AllSections)
        {
            if (explicitOverrides.TryGetValue(section, out var overridden))
            {
                result[section] = overridden;
            }
            else if (activeAll is not null)
            {
                result[section] = activeAll;
            }
            else
            {
                result[section] = baselineSections[section];
            }
        }

        return (minVisibility, result);
    }

    private List<ParsedEditorConfigFile> DiscoverHierarchy(string startDirectory, string? workspaceRoot)
    {
        var files = new List<ParsedEditorConfigFile>();
        var current = new DirectoryInfo(startDirectory);

        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, EditorConfigFileName);
            if (File.Exists(candidate))
            {
                var parsed = _cache.GetOrAdd(candidate, path => ParseFile(path, workspaceRoot));
                files.Add(parsed);
                if (parsed.IsRoot)
                {
                    break;
                }
            }

            current = current.Parent;
        }

        // Apply parent -> child (outermost -> innermost).
        files.Reverse();
        return files;
    }

    /// <summary>
    /// Parses <paramref name="content"/> as EditorConfig text into a <c>ParsedEditorConfigFile</c> for <paramref name="fullPath"/>. Recognizes <c>root = true</c> only before the first section header, and captures each <c>rescribe_</c> prefixed property with its one-based line number and a compiled matcher for each section glob. Blank lines and lines starting with <c>#</c> or <c>;</c> are ignored.
    /// </summary>
    /// <param name="content">
    /// The raw EditorConfig text to parse. A leading byte order mark on the first line is ignored.
    /// </param>
    /// <param name="fullPath">
    /// The full path of the EditorConfig file. Its directory and a display path derived from it are recorded in the result.
    /// </param>
    /// <param name="workspaceRoot">
    /// The optional workspace root used to format the display path. When <see langword="null"/>, the absolute path is used for display.
    /// </param>
    /// <returns>
    /// A <c>ParsedEditorConfigFile</c> describing the file's location, root status, and parsed sections in declaration order.
    /// </returns>
    internal static ParsedEditorConfigFile ParseContent(string content, string fullPath, string? workspaceRoot)
    {
        var directoryPath = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var displayPath = ConfigParsingHelpers.FormatDisplayPath(fullPath, workspaceRoot);
        var isRoot = false;
        var sections = new List<ParsedEditorConfigSection>();

        List<ParsedProperty>? currentProperties = null;
        var lineNumber = 0;

        using var reader = new StringReader(content);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            lineNumber++;
            if (lineNumber == 1 && rawLine.Length > 0 && rawLine[0] == '\uFEFF')
            {
                rawLine = rawLine[1..];
            }

            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed[0] == ';')
            {
                continue;
            }

            if (trimmed[0] == '[' && trimmed[^1] == ']')
            {
                var glob = trimmed[1..^1];
                currentProperties = [];
                sections.Add(new ParsedEditorConfigSection(glob, CompileEditorConfigGlob(glob), currentProperties));
                continue;
            }

            var eqIndex = trimmed.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = trimmed[..eqIndex].Trim();
            var value = trimmed[(eqIndex + 1)..].Trim();

            if (currentProperties is null)
            {
                if (key.Equals("root", StringComparison.OrdinalIgnoreCase) &&
                    value.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    isRoot = true;
                }

                continue;
            }

            if (key.StartsWith(RescribePrefix, StringComparison.OrdinalIgnoreCase))
            {
                currentProperties.Add(new ParsedProperty(key, value, lineNumber));
            }
        }

        return new ParsedEditorConfigFile(fullPath, directoryPath, displayPath, isRoot, sections);
    }

    private static ParsedEditorConfigFile ParseFile(string fullPath, string? workspaceRoot)
    {
        var content = File.ReadAllText(fullPath);
        return ParseContent(content, fullPath, workspaceRoot);
    }

    /// <summary>
    /// Compiles an EditorConfig glob <paramref name="pattern"/> into a <see cref="System.Text.RegularExpressions.Regex"/> that matches file paths. A leading <c>/</c> anchors the pattern to the root; patterns without an unescaped slash match at any directory depth. On Windows the regex is case-insensitive.
    /// </summary>
    /// <param name="pattern">
    /// The EditorConfig glob pattern to compile. A leading <c>/</c> is removed before translation.
    /// </param>
    /// <returns>
    /// A compiled, culture-invariant <see cref="System.Text.RegularExpressions.Regex"/> that matches the glob against the full path.
    /// </returns>
    internal static Regex CompileEditorConfigGlob(string pattern)
    {
        var hasSlash = ContainsUnescapedSlash(pattern);
        var normalized = pattern;
        if (normalized.StartsWith('/'))
        {
            normalized = normalized[1..];
        }

        var sb = new StringBuilder();
        sb.Append(hasSlash ? "^" : "(?:^|.*/)");
        AppendGlobRegex(sb, normalized, 0, normalized.Length);
        sb.Append('$');

        var options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
        if (OperatingSystem.IsWindows())
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new Regex(sb.ToString(), options);
    }

    private static bool ContainsUnescapedSlash(string pattern)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '\\' && i + 1 < pattern.Length)
            {
                i++;
                continue;
            }

            if (pattern[i] == '/')
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendGlobRegex(StringBuilder sb, string pattern, int start, int end)
    {
        var i = start;
        while (i < end)
        {
            var c = pattern[i];
            switch (c)
            {
                case '\\':
                    if (i + 1 < end)
                    {
                        sb.Append(Regex.Escape(pattern[i + 1].ToString()));
                        i += 2;
                    }
                    else
                    {
                        sb.Append(@"\\");
                        i++;
                    }
                    break;

                case '/':
                    // Handle /**/ (matches zero or more intermediate directories).
                    if (i + 3 < end && pattern[i + 1] == '*' && pattern[i + 2] == '*' && pattern[i + 3] == '/')
                    {
                        sb.Append("(?:/|/.*/)");
                        i += 4;
                    }
                    else
                    {
                        sb.Append('/');
                        i++;
                    }
                    break;

                case '*':
                    if (i + 1 < end && pattern[i + 1] == '*')
                    {
                        // Handle leading **/ (matches zero or more directories).
                        if (i == start && i + 2 < end && pattern[i + 2] == '/')
                        {
                            sb.Append("(?:.*/)?");
                            i += 3;
                        }
                        else
                        {
                            sb.Append(".*");
                            i += 2;
                        }
                    }
                    else
                    {
                        sb.Append("[^/]*");
                        i++;
                    }
                    break;

                case '?':
                    sb.Append("[^/]");
                    i++;
                    break;

                case '[':
                    i = AppendCharClass(sb, pattern, i, end);
                    break;

                case '{':
                    i = AppendBraceExpansion(sb, pattern, i, end);
                    break;

                default:
                    sb.Append(Regex.Escape(c.ToString()));
                    i++;
                    break;
            }
        }
    }

    private static int AppendCharClass(StringBuilder sb, string pattern, int openIndex, int end)
    {
        var closeIndex = -1;
        var j = openIndex + 1;
        if (j < end && (pattern[j] == '!' || pattern[j] == '^'))
        {
            j++;
        }

        if (j < end && pattern[j] == ']')
        {
            j++;
        }

        for (; j < end; j++)
        {
            if (pattern[j] == '\\' && j + 1 < end)
            {
                j++;
                continue;
            }

            if (pattern[j] == ']')
            {
                closeIndex = j;
                break;
            }
        }

        if (closeIndex < 0)
        {
            sb.Append(@"\[");
            return openIndex + 1;
        }

        var inner = pattern[(openIndex + 1)..closeIndex];
        var negated = inner.StartsWith('!');
        var body = negated ? inner[1..] : inner;

        if (negated)
        {
            sb.Append("[^/").Append(EscapeCharClassBody(body)).Append(']');
        }
        else
        {
            // Positive class must still never match '/'.
            sb.Append("(?!/)[").Append(EscapeCharClassBody(body)).Append(']');
        }

        return closeIndex + 1;
    }

    private static string EscapeCharClassBody(string body) =>
        body.Replace("[", @"\[");

    private static int AppendBraceExpansion(StringBuilder sb, string pattern, int openIndex, int end)
    {
        var depth = 0;
        var closeIndex = -1;
        var commaPositions = new List<int>();

        for (var j = openIndex; j < end; j++)
        {
            if (pattern[j] == '\\' && j + 1 < end)
            {
                j++;
                continue;
            }

            if (pattern[j] == '{')
            {
                depth++;
            }
            else if (pattern[j] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    closeIndex = j;
                    break;
                }
            }
            else if (pattern[j] == ',' && depth == 1)
            {
                commaPositions.Add(j);
            }
        }

        if (closeIndex < 0)
        {
            sb.Append(@"\{");
            return openIndex + 1;
        }

        if (commaPositions.Count > 0)
        {
            sb.Append("(?:");
            var segStart = openIndex + 1;
            foreach (var comma in commaPositions)
            {
                AppendGlobRegex(sb, pattern, segStart, comma);
                sb.Append('|');
                segStart = comma + 1;
            }

            AppendGlobRegex(sb, pattern, segStart, closeIndex);
            sb.Append(')');
            return closeIndex + 1;
        }

        // Check for numeric range {num1..num2}.
        var inner = pattern[(openIndex + 1)..closeIndex];
        var dotsIndex = inner.IndexOf("..", StringComparison.Ordinal);
        if (dotsIndex > 0 &&
            int.TryParse(inner[..dotsIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out var num1) &&
            int.TryParse(inner[(dotsIndex + 2)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var num2))
        {
            var lo = Math.Min(num1, num2);
            var hi = Math.Max(num1, num2);
            if ((long)hi - lo <= 512)
            {
                sb.Append("(?:");
                for (var n = lo; n <= hi; n++)
                {
                    if (n > lo)
                    {
                        sb.Append('|');
                    }

                    sb.Append(Regex.Escape(n.ToString(CultureInfo.InvariantCulture)));
                }

                sb.Append(')');
                return closeIndex + 1;
            }
        }

        // EditorConfig spec: `{single}` with no comma and no numeric range is literal.
        sb.Append(@"\{");
        AppendGlobRegex(sb, pattern, openIndex + 1, closeIndex);
        sb.Append(@"\}");
        return closeIndex + 1;
    }

    /// <summary>
    /// Represents a single key-value property parsed from an EditorConfig file, along with the one-based line number on which it was declared.
    /// </summary>
    /// <param name="Key">The property name as parsed from the EditorConfig line.</param>
    /// <param name="Value">The property value as parsed from the EditorConfig line.</param>
    /// <param name="LineNumber">The line number in the source file where the property was declared.</param>
    internal sealed record ParsedProperty(string Key, string Value, int LineNumber);

    /// <summary>
    /// Pairs an EditorConfig section pattern with the regular expression used to match it and the ReScribe properties declared in that section.
    /// </summary>
    /// <param name="Pattern">The section header pattern text from the EditorConfig file.</param>
    /// <param name="Matcher">
    /// The <see cref="System.Text.RegularExpressions.Regex"/> used to test whether a file path matches <paramref name="Pattern"/>.
    /// </param>
    /// <param name="RescribeProperties">The ReScribe properties parsed from the section.</param>
    internal sealed record ParsedEditorConfigSection(
        string Pattern,
        Regex Matcher,
        IReadOnlyList<ParsedProperty> RescribeProperties);

    /// <summary>
    /// Represents a parsed <c>.editorconfig</c> file, including its location, whether it is a root configuration file, and its parsed sections.
    /// </summary>
    /// <param name="FullPath">The full file system path of the <c>.editorconfig</c> file.</param>
    /// <param name="DirectoryPath">
    /// The full file system path of the directory containing the <c>.editorconfig</c> file.
    /// </param>
    /// <param name="DisplayPath">The path used to identify the file in diagnostics and output.</param>
    /// <param name="IsRoot">
    /// <see langword="true"/> if the file declares <c>root = true</c>; otherwise, <see langword="false"/>.
    /// </param>
    /// <param name="Sections">The sections parsed from the file, in the order they appear.</param>
    internal sealed record ParsedEditorConfigFile(
        string FullPath,
        string DirectoryPath,
        string DisplayPath,
        bool IsRoot,
        IReadOnlyList<ParsedEditorConfigSection> Sections);
}
