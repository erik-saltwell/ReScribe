using System.Reflection;
using ReScribe.Core.Config;
using ReScribe.Core.Editing;

namespace ReScribe.Cli.Skills;

/// <summary>
/// Represents the result of installing a skill file, identifying the written target path and skill version and whether an existing file was replaced.
/// </summary>
/// <param name="TargetFilePath">The path of the skill file that was written.</param>
/// <param name="Version">The version of the installed skill.</param>
/// <param name="OverwroteExisting">
/// <see langword="true"/> if an existing file at <paramref name="TargetFilePath"/> was replaced; otherwise, <see langword="false"/>.
/// </param>
public sealed record SkillInstallResult(
    string TargetFilePath,
    string Version,
    bool OverwroteExisting);

/// <summary>
/// Provides static operations for installing the bundled <c>rescribe-review</c> agent skill markdown into project-scoped, custom, or user-level skill directories, and for detecting whether that skill is already installed.
/// </summary>
public static class SkillInstaller
{
    /// <summary>
    /// Gets the name of the directory, <c>rescribe-review</c>, under which the ReScribe review skill is installed.
    /// </summary>
    public const string SkillDirectoryName = "rescribe-review";
    /// <summary>
    /// The file name, <c>SKILL.md</c>, used for the skill definition file written into an installed skill directory.
    /// </summary>
    public const string SkillFileName = "SKILL.md";
    private const string ResourceName = "ReScribe.Cli.Skills.rescribe-review.SKILL.md";
    private const string VersionPlaceholder = "{{RESCRIBE_VERSION}}";

    /// <summary>
    /// Returns the assembly's informational version with any <c>+</c> build metadata suffix removed, falling back to the assembly version's first three components when no informational version is present.
    /// </summary>
    /// <returns>
    /// The CLI version string derived from the containing assembly's <see cref="T:System.Reflection.AssemblyInformationalVersionAttribute"/>, or the first three components of its version, or <c>0.1.0</c> if neither is available.
    /// </returns>
    public static string GetCliVersion()
    {
        var asm = typeof(SkillInstaller).Assembly;
        var infoVersion = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            var plusIdx = infoVersion.IndexOf('+');
            return plusIdx > 0 ? infoVersion[..plusIdx] : infoVersion;
        }

        return asm.GetName().Version?.ToString(3) ?? "0.1.0";
    }

    /// <summary>
    /// Returns the embedded <c>rescribe-review</c> skill markdown template with its version placeholder replaced by the supplied version or the CLI version. Throws <see cref="InvalidOperationException"/> if the embedded skill resource cannot be found.
    /// </summary>
    /// <param name="versionOverride">
    /// The version to substitute for the version placeholder after trimming, or <see langword="null"/>, empty, or whitespace to use the CLI version.
    /// </param>
    /// <returns>
    /// The skill markdown with every occurrence of the version placeholder replaced by the resolved version string.
    /// </returns>
    public static string RenderBundledSkillMarkdown(string? versionOverride = null)
    {
        var asm = typeof(SkillInstaller).Assembly;
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded skill resource '{ResourceName}' was not found.");
        using var reader = new StreamReader(stream);
        var template = reader.ReadToEnd();
        var version = string.IsNullOrWhiteSpace(versionOverride) ? GetCliVersion() : versionOverride.Trim();
        return template.Replace(VersionPlaceholder, version, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves the full path of the skill install file (<c>rescribe-review/SKILL.md</c>) under the skills directory selected by the scope and location arguments. Throws <see cref="ConfigurationException"/> if <paramref name="projectScope"/> is <see langword="true"/> and <paramref name="customBaseDir"/> is not blank, or if no user home directory can be determined for a user-scope install.
    /// </summary>
    /// <param name="workspaceRoot">
    /// Workspace root directory. Used as the base for project-scoped installs and for resolving a relative <paramref name="customBaseDir"/>.
    /// </param>
    /// <param name="projectScope">
    /// <see langword="true"/> to install under <c>.agents/skills</c> within <paramref name="workspaceRoot"/>; <see langword="false"/> to install under the user home directory. Cannot be combined with a non-blank <paramref name="customBaseDir"/>.
    /// </param>
    /// <param name="customBaseDir">
    /// Optional base skills directory. Rooted paths are normalized as given; relative paths are resolved against <paramref name="workspaceRoot"/>. <see langword="null"/>, empty, or white-space values are ignored.
    /// </param>
    /// <param name="userHomeOverride">
    /// Optional home directory used for user-scope installs in place of the user profile folder. Ignored when blank or when a project or custom location is used.
    /// </param>
    /// <returns>
    /// The full file path to <c>SKILL.md</c> inside the resolved <c>rescribe-review</c> skill directory.
    /// </returns>
    public static string ResolveInstallFilePath(
        string workspaceRoot,
        bool projectScope,
        string? customBaseDir,
        string? userHomeOverride = null)
    {
        if (projectScope && !string.IsNullOrWhiteSpace(customBaseDir))
        {
            throw new ConfigurationException(
                "Options '--project' and '--path' cannot be combined. Specify either '--project' or '--path DIR'.");
        }

        string baseSkillsDir;
        if (!string.IsNullOrWhiteSpace(customBaseDir))
        {
            baseSkillsDir = Path.IsPathRooted(customBaseDir)
                ? Path.GetFullPath(customBaseDir)
                : Path.GetFullPath(customBaseDir, workspaceRoot);
        }
        else if (projectScope)
        {
            baseSkillsDir = Path.Combine(Path.GetFullPath(workspaceRoot), ".agents", "skills");
        }
        else
        {
            var home = !string.IsNullOrWhiteSpace(userHomeOverride)
                ? Path.GetFullPath(userHomeOverride)
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home))
            {
                throw new ConfigurationException(
                    "Unable to determine user home directory for default skill install. Pass '--project' or '--path DIR'.");
            }

            baseSkillsDir = Path.Combine(home, ".agents", "skills");
        }

        return Path.Combine(baseSkillsDir, SkillDirectoryName, SkillFileName);
    }

    private static readonly string[] DetectedAgentDirectories = [".claude", ".cursor", ".codex"];

    /// <summary>
    /// Returns the primary skill install file path from <see cref="ResolveInstallFilePath"/>, followed by <c>rescribe-review/SKILL.md</c> paths under the <c>.claude</c>, <c>.cursor</c>, and <c>.codex</c> agent directories that exist beneath the resolved root directory. Returns only the primary path when <paramref name="customBaseDir"/> is not blank. Throws <see cref="ConfigurationException"/> under the conditions documented by <see cref="ResolveInstallFilePath"/>.
    /// </summary>
    /// <param name="workspaceRoot">
    /// Workspace root directory used as the root for project-scoped searches and for resolving a relative <paramref name="customBaseDir"/>.
    /// </param>
    /// <param name="projectScope">
    /// <see langword="true"/> to search agent directories under the full path of <paramref name="workspaceRoot"/>; <see langword="false"/> to search under the user home directory.
    /// </param>
    /// <param name="customBaseDir">
    /// Optional custom base skills directory. When not blank, only the primary path is returned and no agent directories are probed.
    /// </param>
    /// <param name="userHomeOverride">
    /// Optional home directory used in place of the user profile folder for user-scope searches. Ignored when blank.
    /// </param>
    /// <returns>
    /// Read-only list of full file paths to <c>SKILL.md</c>, with the primary path first and no duplicate entries.
    /// </returns>
    public static IReadOnlyList<string> ResolveInstallFilePaths(
        string workspaceRoot,
        bool projectScope,
        string? customBaseDir,
        string? userHomeOverride = null)
    {
        var primary = ResolveInstallFilePath(workspaceRoot, projectScope, customBaseDir, userHomeOverride);
        if (!string.IsNullOrWhiteSpace(customBaseDir))
        {
            return [primary];
        }

        var rootDir = projectScope
            ? Path.GetFullPath(workspaceRoot)
            : !string.IsNullOrWhiteSpace(userHomeOverride)
                ? Path.GetFullPath(userHomeOverride)
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var paths = new List<string> { primary };
        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        {
            primary
        };

        if (!string.IsNullOrWhiteSpace(rootDir))
        {
            foreach (var agentDir in DetectedAgentDirectories)
            {
                var agentRoot = Path.Combine(rootDir, agentDir);
                if (!Directory.Exists(agentRoot))
                {
                    continue;
                }

                var candidate = Path.Combine(agentRoot, "skills", SkillDirectoryName, SkillFileName);
                if (seen.Add(candidate))
                {
                    paths.Add(candidate);
                }
            }
        }

        return paths;
    }

    /// <summary>
    /// Installs the bundled <c>rescribe-review</c> skill markdown, rendered with the current CLI version, to every target path resolved by <see cref="ResolveInstallFilePaths"/> and returns one result per written file. Existing files at target paths are replaced, and missing parent directories are created.
    /// </summary>
    /// <param name="workspaceRoot">Workspace root directory used to resolve project-scoped install locations.</param>
    /// <param name="projectScope">
    /// <see langword="true"/> to install under the workspace root; <see langword="false"/> to install under the user home directory.
    /// </param>
    /// <param name="customBaseDir">
    /// Optional custom base skills directory. When not blank, only the primary install path is written.
    /// </param>
    /// <param name="userHomeOverride">
    /// Optional home directory used in place of the user profile folder for user-scope installs. Ignored when blank.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests during the write operations.
    /// </param>
    /// <returns>
    /// Read-only list of <see cref="SkillInstallResult"/> values, one per target path in resolution order, each indicating whether an existing file was overwritten.
    /// </returns>
    public static async Task<IReadOnlyList<SkillInstallResult>> InstallAllAsync(
        string workspaceRoot,
        bool projectScope,
        string? customBaseDir,
        string? userHomeOverride = null,
        CancellationToken cancellationToken = default)
    {
        var targets = ResolveInstallFilePaths(workspaceRoot, projectScope, customBaseDir, userHomeOverride);
        var version = GetCliVersion();
        var content = RenderBundledSkillMarkdown(version);
        var results = new List<SkillInstallResult>(targets.Count);

        foreach (var targetPath in targets)
        {
            var existed = File.Exists(targetPath);
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await AtomicFileWriter.WriteAtomicAsync(targetPath, content, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            results.Add(new SkillInstallResult(targetPath, version, existed));
        }

        return results;
    }

    /// <summary>
    /// Writes the bundled <c>rescribe-review</c> skill markdown to the install path resolved from the scope and location arguments, creating missing directories and replacing any existing file. Throws <see cref="ConfigurationException"/> if the scope and location arguments are invalid, as reported by path resolution.
    /// </summary>
    /// <param name="workspaceRoot">
    /// The workspace root directory used as the base for project-scoped installs and for resolving a relative <paramref name="customBaseDir"/>.
    /// </param>
    /// <param name="projectScope">
    /// <see langword="true"/> to install under <c>.agents/skills</c> within <paramref name="workspaceRoot"/>; <see langword="false"/> to install under the user home directory. Cannot be combined with a non-blank <paramref name="customBaseDir"/>.
    /// </param>
    /// <param name="customBaseDir">
    /// Optional base skills directory. Relative paths are resolved against <paramref name="workspaceRoot"/>; <see langword="null"/>, empty, or white-space values are ignored.
    /// </param>
    /// <param name="userHomeOverride">
    /// Optional home directory used for user-scope installs in place of the user profile folder. Ignored when blank or when a project or custom location is used.
    /// </param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests during the file write.</param>
    /// <returns>
    /// A <see cref="SkillInstallResult"/> containing the written file path, the CLI version embedded in the skill, and whether an existing file was replaced.
    /// </returns>
    public static async Task<SkillInstallResult> InstallAsync(
        string workspaceRoot,
        bool projectScope,
        string? customBaseDir,
        string? userHomeOverride = null,
        CancellationToken cancellationToken = default)
    {
        var targetPath = ResolveInstallFilePath(workspaceRoot, projectScope, customBaseDir, userHomeOverride);
        var existed = File.Exists(targetPath);
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var version = GetCliVersion();
        var content = RenderBundledSkillMarkdown(version);
        await AtomicFileWriter.WriteAtomicAsync(targetPath, content, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return new SkillInstallResult(targetPath, version, existed);
    }

    /// <summary>
    /// Returns <see langword="true"/> if a ReScribe skill file is installed under <paramref name="workspaceRoot"/> or under the user home directory, checking the workspace first. The home directory is <paramref name="userHomeOverride"/> when it is non-blank, otherwise the current user's profile folder. Throws <see cref="System.ArgumentNullException"/> if <paramref name="workspaceRoot"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="workspaceRoot">
    /// The workspace root directory to check. It is resolved to an absolute path before the check.
    /// </param>
    /// <param name="userHomeOverride">
    /// An optional home directory to check instead of the current user's profile folder. Ignored when <see langword="null"/>, empty, or whitespace-only; otherwise resolved to an absolute path.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if a skill file is found under the workspace or home root; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool IsAnySkillInstalled(string workspaceRoot, string? userHomeOverride = null)
    {
        var fullWorkspace = Path.GetFullPath(workspaceRoot);
        if (HasSkillUnderRoot(fullWorkspace))
        {
            return true;
        }

        var home = !string.IsNullOrWhiteSpace(userHomeOverride)
            ? Path.GetFullPath(userHomeOverride)
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!string.IsNullOrWhiteSpace(home) && HasSkillUnderRoot(home))
        {
            return true;
        }

        return false;
    }

    private static bool HasSkillUnderRoot(string rootDir)
    {
        if (File.Exists(Path.Combine(rootDir, ".agents", "skills", SkillDirectoryName, SkillFileName)))
        {
            return true;
        }

        foreach (var agentDir in DetectedAgentDirectories)
        {
            if (File.Exists(Path.Combine(rootDir, agentDir, "skills", SkillDirectoryName, SkillFileName)))
            {
                return true;
            }
        }

        return false;
    }
}
