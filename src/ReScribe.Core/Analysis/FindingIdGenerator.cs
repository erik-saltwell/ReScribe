using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ReScribe.Core.Analysis;

/// <summary>
/// Generates deterministic Git-style short finding IDs for acceptable `RS1001` semantic findings
/// (Functional Spec §10.2): <c>f-</c> + first 8 lowercase hex characters of
/// <c>SHA256_UTF8(memberDocId + "\0" + normalizedClaimText)</c>, extending to 12 hex characters
/// only if an in-run collision occurs.
/// </summary>
public static partial class FindingIdGenerator
{
    public static string NormalizeClaimText(string claimText)
    {
        if (string.IsNullOrWhiteSpace(claimText))
        {
            return string.Empty;
        }

        return WhitespaceRunRegex().Replace(claimText.Trim(), " ");
    }

    public static string GenerateId(
        string memberDocId,
        string claimText,
        ISet<string>? existingRunIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberDocId);

        var normalizedClaim = NormalizeClaimText(claimText);
        var input = $"{memberDocId}\0{normalizedClaim}";
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(input), digest);
        var hex = Convert.ToHexStringLower(digest);

        var shortId = "f-" + hex[..8];
        if (existingRunIds is null)
        {
            return shortId;
        }

        lock (existingRunIds)
        {
            if (existingRunIds.Add(shortId))
            {
                return shortId;
            }

            var extendedId = "f-" + hex[..12];
            existingRunIds.Add(extendedId);
            return extendedId;
        }
    }

    [GeneratedRegex(@"[ \t\r\n]+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRunRegex();
}
