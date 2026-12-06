using System.Text;
using System.Text.RegularExpressions;

namespace ReScribe.Core.Config;

public sealed class GitIgnoreMatcher
{
    private readonly IReadOnlyList<CompiledRule> _rules;
    private readonly string _baseDirectory;

    private GitIgnoreMatcher(string baseDirectory, IReadOnlyList<CompiledRule> rules)
    {
        _baseDirectory = Path.GetFullPath(baseDirectory);
        _rules = rules;
    }

    public string BaseDirectory => _baseDirectory;

    public bool HasRules => _rules.Count > 0;

    /// <summary>
    /// Creates a subtractive exclusion matcher from <c>rescribe.toml</c> and CLI <c>--exclude</c> patterns.
    /// Negation (<c>!</c>) is rejected with <see cref="ConfigurationException"/> (RS9001).
    /// </summary>
    public static GitIgnoreMatcher FromExcludePatterns(
        string baseDirectory,
        IEnumerable<string> patterns)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentNullException.ThrowIfNull(patterns);

        var rules = new List<CompiledRule>();
        foreach (var raw in patterns)
        {
            TomlConfigLoader.ValidateExcludePattern(raw, filePath: null, line: null);
            var normalized = raw.Trim().Replace('\\', '/');
            var compiled = CompileRule(normalized, isNegated: false);
            if (compiled is not null)
            {
                rules.Add(compiled);
            }
        }

        return new GitIgnoreMatcher(baseDirectory, rules);
    }

    /// <summary>
    /// Parses a standard <c>.gitignore</c> file (supporting comments, blank lines, and <c>!</c> negation).
    /// </summary>
    public static GitIgnoreMatcher FromGitIgnoreContent(string baseDirectory, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentNullException.ThrowIfNull(content);

        var rules = new List<CompiledRule>();
        using var reader = new StringReader(content);
        string? line;
        var lineIndex = 0;

        while ((line = reader.ReadLine()) is not null)
        {
            lineIndex++;
            if (lineIndex == 1 && line.Length > 0 && line[0] == '\uFEFF')
            {
                line = line[1..];
            }

            var trimmedEnd = TrimUnescapedTrailingSpaces(line);
            if (trimmedEnd.Length == 0 || trimmedEnd[0] == '#')
            {
                continue;
            }

            var isNegated = false;
            var pattern = trimmedEnd;
            if (pattern[0] == '!')
            {
                isNegated = true;
                pattern = pattern[1..];
            }
            else if (pattern.StartsWith(@"\#", StringComparison.Ordinal) ||
                     pattern.StartsWith(@"\!", StringComparison.Ordinal))
            {
                pattern = pattern[1..];
            }

            if (pattern.Length == 0)
            {
                continue;
            }

            var compiled = CompileRule(pattern, isNegated);
            if (compiled is not null)
            {
                rules.Add(compiled);
            }
        }

        return new GitIgnoreMatcher(baseDirectory, rules);
    }

    public static GitIgnoreMatcher FromGitIgnoreFile(string gitIgnoreFilePath)
    {
        var fullPath = Path.GetFullPath(gitIgnoreFilePath);
        var baseDir = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var content = File.ReadAllText(fullPath);
        return FromGitIgnoreContent(baseDir, content);
    }

    /// <summary>
    /// Evaluates whether <paramref name="fullPath"/> is matched (ignored/excluded) by this matcher.
    /// Checks ancestor directory segments first so directory-only exclusions (e.g. <c>Migrations/</c>)
    /// also exclude files inside those directories.
    /// </summary>
    public bool? MatchPath(string fullPath, bool isDirectory)
    {
        if (_rules.Count == 0)
        {
            return null;
        }

        var normalizedFull = Path.GetFullPath(fullPath);
        var relative = Path.GetRelativePath(_baseDirectory, normalizedFull).Replace('\\', '/');
        if (relative == "." || relative.StartsWith("../", StringComparison.Ordinal) || relative == "..")
        {
            return null;
        }

        // Check ancestor directories first (top-down); if an ancestor dir is ignored, everything inside is ignored.
        var slashIndex = relative.IndexOf('/');
        while (slashIndex >= 0)
        {
            var ancestorDir = relative[..slashIndex];
            var dirDecision = EvaluateSinglePath(ancestorDir, isDirectory: true);
            if (dirDecision == true)
            {
                return true;
            }

            slashIndex = relative.IndexOf('/', slashIndex + 1);
        }

        return EvaluateSinglePath(relative, isDirectory);
    }

    public bool IsExcluded(string fullPath, bool isDirectory = false) =>
        MatchPath(fullPath, isDirectory) == true;

    private bool? EvaluateSinglePath(string relativePath, bool isDirectory)
    {
        bool? decision = null;
        foreach (var rule in _rules)
        {
            if (rule.DirectoryOnly && !isDirectory)
            {
                continue;
            }

            if (rule.Regex.IsMatch(relativePath))
            {
                decision = !rule.IsNegated;
            }
        }

        return decision;
    }

    private static string TrimUnescapedTrailingSpaces(string line)
    {
        var end = line.Length;
        while (end > 0 && line[end - 1] == ' ')
        {
            // Count preceding backslashes.
            var slashCount = 0;
            var j = end - 2;
            while (j >= 0 && line[j] == '\\')
            {
                slashCount++;
                j--;
            }

            if (slashCount % 2 == 1)
            {
                break;
            }

            end--;
        }

        return line[..end];
    }

    private static CompiledRule? CompileRule(string rawPattern, bool isNegated)
    {
        var directoryOnly = rawPattern.EndsWith('/');
        var pattern = directoryOnly ? rawPattern.TrimEnd('/') : rawPattern;
        if (pattern.Length == 0)
        {
            return null;
        }

        // Per .gitignore spec: a pattern containing '/' anywhere (before stripping leading '/')
        // is anchored to the base directory; a pattern without '/' matches at any depth.
        var anchored = pattern.Contains('/');
        if (pattern.StartsWith('/'))
        {
            pattern = pattern[1..];
        }

        if (pattern.Length == 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.Append(anchored ? "^" : "(?:^|.*/)");
        AppendGitIgnoreGlob(sb, pattern);
        sb.Append('$');

        var options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
        if (OperatingSystem.IsWindows())
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new CompiledRule(new Regex(sb.ToString(), options), directoryOnly, isNegated);
    }

    private static void AppendGitIgnoreGlob(StringBuilder sb, string pattern)
    {
        var i = 0;
        var length = pattern.Length;
        while (i < length)
        {
            var c = pattern[i];
            switch (c)
            {
                case '\\':
                    if (i + 1 < length)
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
                    if (i + 3 < length && pattern[i + 1] == '*' && pattern[i + 2] == '*' && pattern[i + 3] == '/')
                    {
                        // `/**/` matches zero or more directories.
                        sb.Append("(?:/|/.*/)");
                        i += 4;
                    }
                    else if (i + 3 == length && pattern[i + 1] == '*' && pattern[i + 2] == '*')
                    {
                        // Trailing `/**` matches everything inside the directory.
                        sb.Append("/.*");
                        i += 3;
                    }
                    else
                    {
                        sb.Append('/');
                        i++;
                    }
                    break;

                case '*':
                    if (i + 1 < length && pattern[i + 1] == '*')
                    {
                        if (i == 0 && i + 2 < length && pattern[i + 2] == '/')
                        {
                            // Leading `**/` matches zero or more parent directories.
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
                    i = AppendCharClass(sb, pattern, i, length);
                    break;

                default:
                    sb.Append(Regex.Escape(c.ToString()));
                    i++;
                    break;
            }
        }
    }

    private static int AppendCharClass(StringBuilder sb, string pattern, int openIndex, int length)
    {
        var closeIndex = -1;
        var j = openIndex + 1;
        if (j < length && (pattern[j] == '!' || pattern[j] == '^'))
        {
            j++;
        }

        if (j < length && pattern[j] == ']')
        {
            j++;
        }

        for (; j < length; j++)
        {
            if (pattern[j] == '\\' && j + 1 < length)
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
        var negated = inner.StartsWith('!') || inner.StartsWith('^');
        var body = negated ? inner[1..] : inner;
        var escapedBody = body.Replace("[", @"\[");

        if (negated)
        {
            sb.Append("[^/").Append(escapedBody).Append(']');
        }
        else
        {
            sb.Append("(?!/)[").Append(escapedBody).Append(']');
        }

        return closeIndex + 1;
    }

    private sealed record CompiledRule(Regex Regex, bool DirectoryOnly, bool IsNegated);
}
