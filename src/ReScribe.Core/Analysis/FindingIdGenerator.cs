using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ReScribe.Core.Analysis;

/// <summary>
/// Provides static helpers that produce deterministic short finding identifiers from a member's documentation ID and claim text, using the <see cref="GenerateId"/> method and <see cref="NormalizeClaimText"/> whitespace normalization.
/// </summary>
public static partial class FindingIdGenerator
{
    /// <summary>
    /// Normalizes <paramref name="claimText"/> by trimming leading and trailing whitespace and collapsing each internal run of spaces, tabs, carriage returns, or line feeds into a single space. Returns <see cref="string.Empty"/> when <paramref name="claimText"/> is <see langword="null"/>, empty, or whitespace-only.
    /// </summary>
    /// <param name="claimText">The claim text to normalize.</param>
    /// <returns>
    /// The normalized claim text, or an empty string if the input is <see langword="null"/> or consists only of white-space characters.
    /// </returns>
    public static string NormalizeClaimText(string claimText)
    {
        if (string.IsNullOrWhiteSpace(claimText))
        {
            return string.Empty;
        }

        return WhitespaceRunRegex().Replace(claimText.Trim(), " ");
    }

    /// <summary>
    /// Generates a deterministic finding ID of the form <c>f-</c> followed by the first 8 lowercase hex characters of a SHA-256 hash over <paramref name="memberDocId"/> and the normalized <paramref name="claimText"/>. If <paramref name="existingRunIds"/> is provided and already contains that short ID, the 12-character form is returned instead and added to the set. Throws <see cref="ArgumentNullException"/> if <paramref name="memberDocId"/> is <see langword="null"/>, or <see cref="ArgumentException"/> if it is empty or whitespace-only.
    /// </summary>
    /// <param name="memberDocId">
    /// The documentation ID of the member the finding applies to. Must not be <see langword="null"/>, empty, or whitespace-only.
    /// </param>
    /// <param name="claimText">
    /// The claim text whose whitespace is normalized before hashing. <see langword="null"/> or whitespace-only text is treated as empty.
    /// </param>
    /// <param name="existingRunIds">
    /// An optional set of IDs already issued in the current run. When <see langword="null"/>, no collision check is performed. Otherwise the returned ID is added to the set, and access to the set is synchronized on it.
    /// </param>
    /// <returns>
    /// The 10-character ID <c>f-</c> plus 8 lowercase hex characters, or the 14-character ID <c>f-</c> plus 12 lowercase hex characters when the short ID collides with an entry in <paramref name="existingRunIds"/>.
    /// </returns>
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
