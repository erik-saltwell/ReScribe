namespace ReScribe.Core.Config;

/// <summary>
/// Discovers C# source files for a project by enumerating directories and explicit paths under <paramref name="workingDirectory"/> or the requested input paths, applying exclusion patterns, <c>.gitignore</c> rules, always-excluded directories, and auto-generated file detection. Throws <see cref="ConfigurationException"/> when an input path does not exist or names an unsupported file type.
/// </summary>
public sealed class FileDiscoveryService
{
    private static readonly HashSet<string> AlwaysExcludedDirectories =
        new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".rescribe" };

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Discovers C# source files to include, scanning <paramref name="inputPaths"/> directories recursively or the working directory when it is empty, and applying the project's exclude patterns and git-ignore rules. Throws <see cref="ArgumentException"/> if <paramref name="workingDirectory"/> is <see langword="null"/>, empty, or whitespace-only, <see cref="ArgumentNullException"/> if <paramref name="inputPaths"/> or <paramref name="projectConfig"/> is <see langword="null"/>, or <see cref="ConfigurationException"/> if an input path does not exist or names an unsupported file type.
    /// </summary>
    /// <param name="workingDirectory">
    /// The base directory used to resolve relative input paths and to scan when <paramref name="inputPaths"/> is empty.
    /// </param>
    /// <param name="inputPaths">
    /// Directories, individual <c>.cs</c> files, or <c>.sln</c>, <c>.slnx</c>, or <c>.csproj</c> files to discover from. Entries that are <see langword="null"/>, empty, or whitespace-only are skipped. Solution and project files contribute the C# files beneath their containing directory.
    /// </param>
    /// <param name="projectConfig">
    /// The resolved project configuration supplying the workspace root for exclude and git-ignore matching, the exclude patterns, and whether explicitly listed files are subject to those exclusions.
    /// </param>
    /// <returns>
    /// The distinct full paths of the selected C# files, sorted in ordinal order. Auto-generated files are never included.
    /// </returns>
    public IReadOnlyList<string> DiscoverFiles(
        string workingDirectory,
        IReadOnlyList<string> inputPaths,
        ResolvedProjectConfig projectConfig)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(inputPaths);
        ArgumentNullException.ThrowIfNull(projectConfig);

        var fullWorkingDir = Path.GetFullPath(workingDirectory);
        var excludeMatcher = GitIgnoreMatcher.FromExcludePatterns(
            projectConfig.WorkspaceRoot,
            projectConfig.ExcludePatterns.Select(e => e.Value));

        var gitRoot = FindGitRoot(projectConfig.WorkspaceRoot) ?? FindGitRoot(fullWorkingDir);
        var gitIgnoreCache = new Dictionary<string, GitIgnoreMatcher?>(PathComparer);
        var selected = new HashSet<string>(PathComparer);

        if (inputPaths.Count == 0)
        {
            DiscoverDirectory(fullWorkingDir, gitRoot, excludeMatcher, gitIgnoreCache, selected);
        }
        else
        {
            foreach (var rawPath in inputPaths)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                var fullPath = Path.IsPathRooted(rawPath)
                    ? Path.GetFullPath(rawPath)
                    : Path.GetFullPath(rawPath, fullWorkingDir);

                if (Directory.Exists(fullPath))
                {
                    DiscoverDirectory(fullPath, gitRoot, excludeMatcher, gitIgnoreCache, selected);
                }
                else if (File.Exists(fullPath))
                {
                    HandleExplicitFile(fullPath, gitRoot, excludeMatcher, projectConfig.ForceExclude, gitIgnoreCache, selected);
                }
                else
                {
                    throw new ConfigurationException($"Path not found: '{rawPath}'.", rawPath);
                }
            }
        }

        var result = selected.ToList();
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="filePath"/> names a recognized auto-generated file by its file name suffix or by an auto-generated tag in its leading comment header.
    /// </summary>
    /// <param name="filePath">
    /// The path of the source file to examine. The file name is checked first, and the file header is read only when the name does not match.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the file is recognized as auto-generated; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsAutoGeneratedFile(string filePath)
    {
        if (HasAutoGeneratedFileName(filePath))
        {
            return true;
        }

        return HasAutoGeneratedHeader(filePath);
    }

    /// <summary>
    /// Determines whether the file name portion of <paramref name="filePath"/> ends with <c>.g.cs</c>, <c>.g.i.cs</c>, or <c>.Designer.cs</c>, using case-insensitive ordinal comparison. Directory portions of the path are ignored.
    /// </summary>
    /// <param name="filePath">The file path to examine. Only the final path segment is evaluated.</param>
    /// <returns>
    /// <see langword="true"/> if the file name ends with a recognized auto-generated suffix; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool HasAutoGeneratedFileName(string filePath)
    {
        var fileName = Path.GetFileName(filePath);
        return fileName.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns <see langword="true"/> if the leading comment header of the file at <paramref name="filePath"/> contains an auto-generated tag, scanning only the first 64 lines and stopping at the first non-comment, non-preprocessor, non-blank line. I/O errors, including a missing file, are suppressed and return <see langword="false"/>. Throws <see cref="System.ArgumentNullException"/> if <paramref name="filePath"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="filePath">The path of the source file to inspect.</param>
    /// <returns>
    /// <see langword="true"/> if an auto-generated tag is found in the header; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool HasAutoGeneratedHeader(string filePath)
    {
        try
        {
            using var reader = new StreamReader(filePath);
            var inBlockComment = false;
            var lineCount = 0;

            while (reader.ReadLine() is { } rawLine && lineCount < 64)
            {
                lineCount++;
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (inBlockComment)
                {
                    if (ContainsAutoGeneratedTag(line))
                    {
                        return true;
                    }

                    var endIdx = line.IndexOf("*/", StringComparison.Ordinal);
                    if (endIdx >= 0)
                    {
                        inBlockComment = false;
                    }

                    continue;
                }

                if (line.StartsWith("//", StringComparison.Ordinal))
                {
                    if (ContainsAutoGeneratedTag(line))
                    {
                        return true;
                    }

                    continue;
                }

                if (line.StartsWith("/*", StringComparison.Ordinal))
                {
                    if (ContainsAutoGeneratedTag(line))
                    {
                        return true;
                    }

                    if (!line.Contains("*/", StringComparison.Ordinal))
                    {
                        inBlockComment = true;
                    }

                    continue;
                }

                if (line.StartsWith('#'))
                {
                    // Leading preprocessor directives like #nullable or #pragma may precede or follow headers.
                    continue;
                }

                // Reached first code token.
                break;
            }
        }
        catch (IOException)
        {
            // Let downstream workspace loader surface I/O errors cleanly.
        }

        return false;
    }

    private static bool ContainsAutoGeneratedTag(string text) =>
        text.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("<autogenerated", StringComparison.OrdinalIgnoreCase);

    private static void HandleExplicitFile(
        string fullPath,
        string? gitRoot,
        GitIgnoreMatcher excludeMatcher,
        bool forceExclude,
        Dictionary<string, GitIgnoreMatcher?> gitIgnoreCache,
        HashSet<string> selected)
    {
        var ext = Path.GetExtension(fullPath);

        // Solution or project file: discover C# files beneath its containing directory in Phase 1.
        if (ext.Equals(".slnx", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".sln", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            var containerDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(containerDir) && Directory.Exists(containerDir))
            {
                DiscoverDirectory(containerDir, gitRoot, excludeMatcher, gitIgnoreCache, selected);
            }

            return;
        }

        if (!ext.Equals(".cs", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConfigurationException(
                $"Unsupported file type '{Path.GetFileName(fullPath)}'. Expected .cs, .csproj, .sln, .slnx, or a directory.",
                fullPath);
        }

        // Auto-generated files are never selected or edited.
        if (IsAutoGeneratedFile(fullPath))
        {
            return;
        }

        if (forceExclude)
        {
            if (IsInAlwaysExcludedDirectory(fullPath, excludeMatcher.BaseDirectory))
            {
                return;
            }

            if (excludeMatcher.IsExcluded(fullPath, isDirectory: false))
            {
                return;
            }

            if (IsGitIgnored(fullPath, isDirectory: false, gitRoot, gitIgnoreCache))
            {
                return;
            }
        }

        selected.Add(fullPath);
    }

    private static void DiscoverDirectory(
        string rootDirectory,
        string? gitRoot,
        GitIgnoreMatcher excludeMatcher,
        Dictionary<string, GitIgnoreMatcher?> gitIgnoreCache,
        HashSet<string> selected)
    {
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(rootDirectory));

        while (stack.Count > 0)
        {
            var currentDir = stack.Pop();

            foreach (var subDir in Directory.EnumerateDirectories(currentDir))
            {
                var dirName = Path.GetFileName(subDir);
                if (AlwaysExcludedDirectories.Contains(dirName))
                {
                    continue;
                }

                if (excludeMatcher.IsExcluded(subDir, isDirectory: true))
                {
                    continue;
                }

                if (IsGitIgnored(subDir, isDirectory: true, gitRoot, gitIgnoreCache))
                {
                    continue;
                }

                stack.Push(subDir);
            }

            foreach (var file in Directory.EnumerateFiles(currentDir, "*.cs"))
            {
                if (excludeMatcher.IsExcluded(file, isDirectory: false))
                {
                    continue;
                }

                if (IsGitIgnored(file, isDirectory: false, gitRoot, gitIgnoreCache))
                {
                    continue;
                }

                if (IsAutoGeneratedFile(file))
                {
                    continue;
                }

                selected.Add(Path.GetFullPath(file));
            }
        }
    }

    private static bool IsInAlwaysExcludedDirectory(string fullPath, string baseDirectory)
    {
        var relative = Path.GetRelativePath(baseDirectory, fullPath).Replace('\\', '/');
        if (relative.StartsWith("../", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = relative.Split('/');
        // Exclude the filename itself (last segment).
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (AlwaysExcludedDirectories.Contains(parts[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsGitIgnored(
        string fullPath,
        bool isDirectory,
        string? gitRoot,
        Dictionary<string, GitIgnoreMatcher?> cache)
    {
        var parentDir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parentDir))
        {
            return false;
        }

        var matchers = GetGitIgnoreChain(parentDir, gitRoot, cache);
        if (matchers.Count == 0)
        {
            return false;
        }

        var ignored = false;
        foreach (var matcher in matchers)
        {
            var decision = matcher.MatchPath(fullPath, isDirectory);
            if (decision is not null)
            {
                ignored = decision.Value;
            }
        }

        return ignored;
    }

    private static List<GitIgnoreMatcher> GetGitIgnoreChain(
        string startDir,
        string? gitRoot,
        Dictionary<string, GitIgnoreMatcher?> cache)
    {
        var dirs = new List<string>();
        var current = new DirectoryInfo(Path.GetFullPath(startDir));
        var normalizedGitRoot = gitRoot is not null ? Path.GetFullPath(gitRoot) : null;

        while (current is not null)
        {
            dirs.Add(current.FullName);

            if (normalizedGitRoot is not null &&
                PathComparer.Equals(current.FullName, normalizedGitRoot))
            {
                break;
            }

            current = current.Parent;
        }

        dirs.Reverse();

        var matchers = new List<GitIgnoreMatcher>();
        foreach (var dir in dirs)
        {
            if (!cache.TryGetValue(dir, out var matcher))
            {
                var gitIgnorePath = Path.Combine(dir, ".gitignore");
                matcher = File.Exists(gitIgnorePath)
                    ? GitIgnoreMatcher.FromGitIgnoreFile(gitIgnorePath)
                    : null;
                cache[dir] = matcher;
            }

            if (matcher is not null && matcher.HasRules)
            {
                matchers.Add(matcher);
            }
        }

        return matchers;
    }

    private static string? FindGitRoot(string startDirectory)
    {
        var current = new DirectoryInfo(Path.GetFullPath(startDirectory));
        while (current is not null)
        {
            var gitDir = Path.Combine(current.FullName, ".git");
            if (Directory.Exists(gitDir) || File.Exists(gitDir))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }
}
