using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EvalSubject;

public static class SkillPathResolver
{
    private static readonly string[] KnownAgentDirs = [".claude", ".cursor", ".codex"];

    /// <summary>
    /// Resolves the target skill file paths for installation, placing the primary target first followed by
    /// deduplicated paths for any existing agent directories under the selected root.
    /// </summary>
    /// <param name="workspaceRoot">The project root used when <paramref name="projectScope"/> is <see langword="true"/>.</param>
    /// <param name="userHome">The user home directory used when <paramref name="projectScope"/> is <see langword="false"/>.</param>
    /// <param name="projectScope">Whether to resolve paths relative to <paramref name="workspaceRoot"/> instead of <paramref name="userHome"/>.</param>
    /// <param name="customBaseDir">Optional explicit base directory; when specified, only that path is returned.</param>
    /// <param name="existingAgentDirs">Agent directory names currently present under the selected root.</param>
    /// <returns>The ordered, deduplicated list of skill file paths.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="projectScope"/> is <see langword="true"/> and <paramref name="customBaseDir"/> is non-empty.</exception>
    public static IReadOnlyList<string> ResolveTargets(
        string workspaceRoot,
        string userHome,
        bool projectScope,
        string? customBaseDir,
        IReadOnlyCollection<string> existingAgentDirs)
    {
        if (projectScope && !string.IsNullOrWhiteSpace(customBaseDir))
        {
            throw new InvalidOperationException("Cannot combine project scope with a custom base directory.");
        }

        if (!string.IsNullOrWhiteSpace(customBaseDir))
        {
            return [Path.Combine(customBaseDir, "rescribe-review", "SKILL.md")];
        }

        var root = projectScope ? workspaceRoot : userHome;
        var primary = Path.Combine(root, ".agents", "skills", "rescribe-review", "SKILL.md");
        var results = new List<string> { primary };
        var seen = new HashSet<string>(StringComparer.Ordinal) { primary };

        foreach (var agentDir in KnownAgentDirs)
        {
            if (existingAgentDirs.Contains(agentDir))
            {
                var candidate = Path.Combine(root, agentDir, "skills", "rescribe-review", "SKILL.md");
                if (seen.Add(candidate))
                {
                    results.Add(candidate);
                }
            }
        }

        return results;
    }
}
