using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Canonicalization;

public sealed record CacheKeyInputs(
    string PromptVersion,
    string SchemaVersion,
    string ExtractorVersion,
    string ModelIdentity,
    string? ExpiredAffirmationReason = null);

/// <summary>
/// Produces ReScribe's two distinct SHA-256 digests using length-prefixed framing so field
/// boundaries can never collide:
/// 1. <c>AffirmationCodeHash</c>: pure function of target code, sorted semantic dependencies,
///    and parse options (independent of current XML doc, model, prompt/schema version, and policy).
/// 2. <c>LlmCacheKey</c>: extends <c>AffirmationCodeHash</c> with canonical existing XML,
///    effective per-target section policy, structural findings, expired affirmation reason,
///    prompt/schema/extractor versions, and model identity.
/// </summary>
public static class HashBuilder
{
    public const string CurrentExtractorVersion = "extractor-v1";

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
            FeedField(
                hasher,
                "finding",
                $"{f.DiagnosticId}|{(int)f.Kind}|{f.Section}|{f.TargetName}|{f.ElementId}|{f.Message}");
        }

        Span<byte> digest = stackalloc byte[32];
        hasher.GetHashAndReset(digest);
        return "sha256:" + Convert.ToHexStringLower(digest);
    }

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
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, bytes.Length);
        hasher.AppendData(lenBuf);
        hasher.AppendData(bytes);
    }

    private static void FeedInt(IncrementalHash hasher, int value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, value);
        hasher.AppendData(buf);
    }
}
