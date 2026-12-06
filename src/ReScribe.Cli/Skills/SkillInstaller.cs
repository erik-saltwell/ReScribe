using System.Reflection;
using ReScribe.Core.Config;
using ReScribe.Core.Editing;

namespace ReScribe.Cli.Skills;

public sealed record SkillInstallResult(
    string TargetFilePath,
    string Version,
    bool OverwroteExisting);

/// <summary>
/// Installs or updates the bundled Agent Skills-standard `rescribe-review/SKILL.md`
/// via `rescribe install-skill [--project | --path DIR]`.
/// </summary>
public static class SkillInstaller
{
    public const string SkillDirectoryName = "rescribe-review";
    public const string SkillFileName = "SKILL.md";
    private const string ResourceName = "ReScribe.Cli.Skills.rescribe-review.SKILL.md";
    private const string VersionPlaceholder = "{{RESCRIBE_VERSION}}";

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

    public static bool IsAnySkillInstalled(string workspaceRoot, string? userHomeOverride = null)
    {
        var projectSkill = Path.Combine(Path.GetFullPath(workspaceRoot), ".agents", "skills", SkillDirectoryName, SkillFileName);
        if (File.Exists(projectSkill))
        {
            return true;
        }

        var home = !string.IsNullOrWhiteSpace(userHomeOverride)
            ? Path.GetFullPath(userHomeOverride)
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!string.IsNullOrWhiteSpace(home))
        {
            var userSkill = Path.Combine(home, ".agents", "skills", SkillDirectoryName, SkillFileName);
            if (File.Exists(userSkill))
            {
                return true;
            }
        }

        return false;
    }
}
