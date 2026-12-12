using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Canonicalization;

/// <summary>
/// Captures the prompt, schema, extractor, and model identifiers that together form a cache key, with an optional reason for an expired affirmation.
/// </summary>
/// <param name="PromptVersion">The version identifier of the prompt used to produce the cached result.</param>
/// <param name="SchemaVersion">
/// The version identifier of the output schema used to produce the cached result.
/// </param>
/// <param name="ExtractorVersion">
/// The version identifier of the extractor used to produce the cached result.
/// </param>
/// <param name="ModelIdentity">The identifier of the model used to produce the cached result.</param>
/// <param name="ExpiredAffirmationReason">
/// The reason an affirmation associated with the cache entry has expired, or <see langword="null"/> if no expiration applies.
/// </param>
public sealed record CacheKeyInputs(
    string PromptVersion,
    string SchemaVersion,
    string ExtractorVersion,
    string ModelIdentity,
    string? ExpiredAffirmationReason = null);

/// <summary>
/// Computes deterministic SHA-256 affirmation code and LLM cache key hashes for a member from its canonical code, parse options, dependency entries, resolved policy, structural findings, and cache inputs. Throws <see cref="ArgumentNullException"/> if <paramref name="member"/>, <paramref name="packet"/>, <paramref name="parseOptions"/>, or <paramref name="cacheInputs"/> is <see langword="null"/>."
/// </summary>
public static class HashBuilder
{
    /// <summary>
    /// Identifies the version of the extractor whose output is incorporated into canonical hash computations. Changing this value alters the computed hashes so that outputs from different extractor versions remain distinguishable.
    /// </summary>
    public const string CurrentExtractorVersion = "extractor-v1";

    /// <summary>
    /// Computes the affirmation code hash and LLM cache key for <paramref name="member"/> from its canonical target code, dependency entries, existing XML, effective configuration, structural findings, and the supplied parse options and cache inputs. Throws <see cref="ArgumentNullException"/> if any argument is <see langword="null"/>.
    /// </summary>
    /// <param name="member">
    /// The target member whose effective configuration and structural findings contribute to the cache key.
    /// </param>
    /// <param name="packet">
    /// The context packet supplying the canonical target code, sorted dependency entries, and canonical existing XML.
    /// </param>
    /// <param name="parseOptions">The C# parse options whose header is included in the affirmation code hash.</param>
    /// <param name="cacheInputs">
    /// The prompt, schema, extractor, and model version identifiers included in the cache key.
    /// </param>
    /// <returns>A <see cref="MemberHashes"/> containing the affirmation code hash and the LLM cache key.</returns>
    public static MemberHashes ComputeHashes(
        TargetMember member,
        ContextPacket packet,
        CSharpParseOptions parseOptions,
        CacheKeyInputs cacheInputs)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(parseOptions);
        ArgumentNullException.ThrowIfNull(cacheInputs);

        var affirmationCodeHash = ComputeAffirmationCodeHash(
            packet.CanonicalTargetCode,
            packet.SortedDependencyEntries,
            CodeCanonicalizer.ExtractParseOptionsHeader(parseOptions));

        var llmCacheKey = ComputeLlmCacheKey(
            affirmationCodeHash,
            packet.CanonicalExistingXml,
            member.EffectiveConfig,
            member.StructuralFindings,
            cacheInputs);

        return new MemberHashes(affirmationCodeHash, llmCacheKey);
    }

    /// <summary>
    /// Computes a lowercase hexadecimal SHA-256 digest, prefixed with <c>sha256:</c>, over <paramref name="canonicalTargetCode"/>, <paramref name="parseOptionsHeader"/>, the count of <paramref name="sortedDependencyEntries"/>, and each dependency entry in the order provided.
    /// </summary>
    /// <param name="canonicalTargetCode">
    /// The canonical target code to include in the digest as a length-prefixed UTF-8 field.
    /// </param>
    /// <param name="sortedDependencyEntries">
    /// The dependency entries to include in the digest, in the order they are enumerated. Callers are responsible for sorting them if an order-independent digest is required.
    /// </param>
    /// <param name="parseOptionsHeader">
    /// The parse options header to include in the digest as a length-prefixed UTF-8 field.
    /// </param>
    /// <returns>
    /// The digest as a string in the form <c>sha256:</c> followed by 64 lowercase hexadecimal characters.
    /// </returns>
    public static string ComputeAffirmationCodeHash(
        string canonicalTargetCode,
        IReadOnlyList<string> sortedDependencyEntries,
        string parseOptionsHeader)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        FeedField(hasher, "target_code", canonicalTargetCode);
        FeedField(hasher, "parse_options", parseOptionsHeader);
        FeedInt(hasher, sortedDependencyEntries.Count);

        foreach (var dep in sortedDependencyEntries)
        {
            FeedField(hasher, "dep", dep);
        }

        Span<byte> digest = stackalloc byte[32];
        hasher.GetHashAndReset(digest);
        return "sha256:" + Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// Computes a SHA-256 cache key, prefixed with <c>sha256:</c> and rendered as lowercase hexadecimal, over the affirmation code hash, canonical existing XML, serialized effective policy, cache inputs, and structural findings. Changing any of these inputs produces a different key.
    /// </summary>
    /// <param name="affirmationCodeHash">Hash of the affirmation code, fed into the key as a labeled field.</param>
    /// <param name="canonicalExistingXml">
    /// Canonical existing XML documentation text fed into the key as a labeled field.
    /// </param>
    /// <param name="effectiveConfig">
    /// Resolved file configuration whose serialized policy is included in the key.
    /// </param>
    /// <param name="structuralFindings">
    /// Structural findings included in the key in order, with each finding's diagnostic ID, kind, section, target name, element ID, and message contributing to the result.
    /// </param>
    /// <param name="cacheInputs">
    /// Prompt, schema, extractor, and model version identifiers, along with the expired affirmation reason, included in the key; a <see langword="null"/> expired reason is treated as empty.
    /// </param>
    /// <returns>
    /// The cache key string in the form <c>sha256:</c> followed by 64 lowercase hexadecimal characters.
    /// </returns>
    public static string ComputeLlmCacheKey(
        string affirmationCodeHash,
        string canonicalExistingXml,
        ResolvedFileConfig effectiveConfig,
        IReadOnlyList<StructuralFinding> structuralFindings,
        CacheKeyInputs cacheInputs)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        FeedField(hasher, "affirmation_code_hash", affirmationCodeHash);
        FeedField(hasher, "canonical_xml", canonicalExistingXml);
        FeedField(hasher, "policy", SerializeEffectivePolicy(effectiveConfig));
        FeedField(hasher, "prompt_ver", cacheInputs.PromptVersion);
        FeedField(hasher, "schema_ver", cacheInputs.SchemaVersion);
        FeedField(hasher, "extractor_ver", cacheInputs.ExtractorVersion);
        FeedField(hasher, "model_id", cacheInputs.ModelIdentity);
        FeedField(hasher, "expired_reason", cacheInputs.ExpiredAffirmationReason ?? string.Empty);

        FeedInt(hasher, structuralFindings.Count);
        foreach (var f in structuralFindings)
        {
            // Each finding field is fed separately (length-prefixed) so delimiter characters in free text cannot collide.
            FeedField(hasher, "finding_diagnostic", f.DiagnosticId);
            FeedInt(hasher, (int)f.Kind);
            FeedField(hasher, "finding_section", f.Section?.ToString() ?? string.Empty);
            FeedField(hasher, "finding_target", f.TargetName ?? string.Empty);
            FeedField(hasher, "finding_element", f.ElementId ?? string.Empty);
            FeedField(hasher, "finding_message", f.Message);
        }

        Span<byte> digest = stackalloc byte[32];
        hasher.GetHashAndReset(digest);
        return "sha256:" + Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// Serializes the visibility level and the policy of every documentation section in <paramref name="config"/> into a single canonical policy string, with sections emitted in the order of <see cref="ReScribe.Core.Models.DocSectionMatrix.AllSections"/>.
    /// </summary>
    /// <param name="config">
    /// The resolved file configuration whose minimum visibility and section policies are serialized.
    /// </param>
    /// <returns>
    /// A semicolon-delimited string beginning with <c>vis=</c> followed by the visibility keyword and one <c>selector=policy</c> pair per documentation section.
    /// </returns>
    public static string SerializeEffectivePolicy(ResolvedFileConfig config)
    {
        var sb = new StringBuilder();
        sb.Append("vis=").Append(ConfigParsingHelpers.FormatVisibility(config.MinVisibility.Value));
        foreach (var section in DocSectionMatrix.AllSections)
        {
            sb.Append(';');
            sb.Append(DocSectionMatrix.ToSelectorName(section));
            sb.Append('=');
            sb.Append(ConfigParsingHelpers.FormatSectionPolicy(config.Sections[section].Value));
        }

        return sb.ToString();
    }

    private static void FeedField(IncrementalHash hasher, string label, string value)
    {
        FeedString(hasher, label);
        FeedString(hasher, value);
    }

    private static void FeedString(IncrementalHash hasher, string value)
    {
        var maxBytes = Encoding.UTF8.GetMaxByteCount(value.Length);
        if (maxBytes <= 256)
        {
            Span<byte> buf = stackalloc byte[4 + maxBytes];
            var written = Encoding.UTF8.GetBytes(value, buf[4..]);
            BinaryPrimitives.WriteInt32LittleEndian(buf[..4], written);
            hasher.AppendData(buf[..(4 + written)]);
        }
        else
        {
            var rented = ArrayPool<byte>.Shared.Rent(4 + maxBytes);
            try
            {
                var written = Encoding.UTF8.GetBytes(value, rented.AsSpan(4));
                BinaryPrimitives.WriteInt32LittleEndian(rented.AsSpan(0, 4), written);
                hasher.AppendData(rented.AsSpan(0, 4 + written));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static void FeedInt(IncrementalHash hasher, int value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, value);
        hasher.AppendData(buf);
    }
}
