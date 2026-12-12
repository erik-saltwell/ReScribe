using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReScribe.Core.Editing;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;

namespace ReScribe.Core.Analysis;

/// <summary>
/// Represents the outcome of Layer 1 validation for a candidate XML documentation block, indicating whether validation passed and listing any reported error messages.
/// </summary>
/// <param name="IsValid">
/// <see langword="true"/> if Layer 1 validation passed; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Errors">The validation error messages reported by Layer 1 validation.</param>
public sealed record Layer1ValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors);

/// <summary>
/// Validates generated and analyzed documentation responses against per-member applicability rules and section policies, returning a <see cref="Layer1ValidationResult"/> that lists any violations. Validation covers section tags, required and duplicate sections, parameter and type parameter names, allowlisting of langword keyword values, and Roslyn XML diagnostics on rendered output.
/// </summary>
public sealed class Layer1XmlValidator
{
    private static readonly HashSet<string> ValidCSharpLangwords = new(StringComparer.Ordinal)
    {
        "null", "true", "false", "void", "async", "await",
        "static", "abstract", "virtual", "override", "sealed", "readonly",
        "ref", "out", "in", "params", "default", "this", "base",
        "bool", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong",
        "nint", "nuint", "float", "double", "decimal", "char", "string", "object",
        "dynamic", "var", "new", "class", "struct", "interface", "enum", "delegate",
        "record", "required", "init", "get", "set", "throw", "try", "catch", "finally",
        "using", "lock", "checked", "unchecked", "nameof", "typeof", "sizeof",
        "is", "as", "not", "and", "or", "when", "where", "yield", "return",
        "break", "continue", "foreach", "for", "while", "do", "switch", "case",
        "if", "else", "const", "volatile", "unsafe", "fixed", "stackalloc",
        "extern", "partial", "public", "private", "protected", "internal", "file",
        "event", "operator", "implicit", "explicit"
    };

    /// <summary>
    /// Validates a generated documentation response for <paramref name="member"/> against its applicable sections and effective section policies, reporting every violation found. Throws <see cref="ArgumentNullException"/> if <paramref name="member"/> or <paramref name="response"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="member">
    /// The target member whose symbol, declaration, and effective section policies determine which sections are permitted and required.
    /// </param>
    /// <param name="response">
    /// The generated documentation response to validate, including its <c>use_inheritdoc</c> flag and sections.
    /// </param>
    /// <returns>
    /// A <see cref="Layer1ValidationResult"/> whose <c>IsValid</c> is <see langword="true"/> only when no validation errors were found, with all error messages listed in <c>Errors</c>.
    /// </returns>
    public Layer1ValidationResult ValidateGenerateResponse(TargetMember member, GenerateDocResponse response)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(response);

        var errors = new List<string>();
        var applicability = ApplicabilityAnalyzer.Analyze(member.Symbol, member.DeclarationNode);

        if (response.UseInheritDoc)
        {
            if (response.Sections.Count > 0)
            {
                errors.Add("When 'use_inheritdoc' is true, 'sections' must be empty.");
            }

            var (status, _, _, reason) = InheritDocResolver.FindImplicitTargets(member.Symbol);
            if (status != InheritDocStatus.Resolved)
            {
                errors.Add($"Cannot set 'use_inheritdoc: true': {reason ?? "no single resolvable inheritance target."}");
            }

            return new Layer1ValidationResult(errors.Count == 0, errors);
        }

        var expectedParamSet = new HashSet<string>(applicability.ExpectedParams, StringComparer.Ordinal);
        var expectedTypeParamSet = new HashSet<string>(applicability.ExpectedTypeParams, StringComparer.Ordinal);
        var seenParams = new HashSet<string>(StringComparer.Ordinal);
        var seenTypeParams = new HashSet<string>(StringComparer.Ordinal);
        var hasSummary = false;
        var hasReturns = false;
        var hasValue = false;

        var renderedSb = new StringBuilder();

        foreach (var sec in response.Sections)
        {
            if (!DocSectionMatrix.TryParseSelector(sec.Tag, out var docSection) ||
                !DocSectionMatrix.IsSemanticSupported(docSection))
            {
                errors.Add($"Unsupported or unknown tag '{sec.Tag}' in generated sections.");
                continue;
            }

            var policy = member.EffectiveConfig.Sections[docSection].Value;
            if (policy is SectionPolicy.Ignore or SectionPolicy.Remove)
            {
                errors.Add($"Section '<{sec.Tag}>' has policy '{policy}' and must not be generated.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(sec.Content))
            {
                errors.Add($"Empty content for generated section '<{sec.Tag}>'.");
                continue;
            }

            var formatted = WriteTimeNormalizer.FormatSectionLines(
                docSection,
                sec.Name,
                sec.Content,
                indent: "    ",
                docPrefix: "/// ",
                eol: "\n");
            renderedSb.Append(formatted);

            ValidateXmlFragmentContent(sec.Tag, sec.Name, sec.Content, errors);

            switch (docSection)
            {
                case DocSection.Summary:
                    if (hasSummary)
                    {
                        errors.Add("Duplicate <summary> section emitted.");
                    }

                    hasSummary = true;
                    break;

                case DocSection.Param:
                    if (string.IsNullOrWhiteSpace(sec.Name))
                    {
                        errors.Add("Generated <param> section is missing 'name'.");
                    }
                    else if (!expectedParamSet.Contains(sec.Name))
                    {
                        errors.Add($"Generated <param name=\"{sec.Name}\"> does not exist on member '{member.Symbol.Name}'.");
                    }
                    else if (!seenParams.Add(sec.Name))
                    {
                        errors.Add($"Duplicate generated <param name=\"{sec.Name}\">.");
                    }
                    break;

                case DocSection.TypeParam:
                    if (string.IsNullOrWhiteSpace(sec.Name))
                    {
                        errors.Add("Generated <typeparam> section is missing 'name'.");
                    }
                    else if (!expectedTypeParamSet.Contains(sec.Name))
                    {
                        errors.Add($"Generated <typeparam name=\"{sec.Name}\"> does not exist on member '{member.Symbol.Name}'.");
                    }
                    else if (!seenTypeParams.Add(sec.Name))
                    {
                        errors.Add($"Duplicate generated <typeparam name=\"{sec.Name}\">.");
                    }
                    break;

                case DocSection.Returns:
                    if (!applicability.ReturnsRequiredWhenPolicyRequired)
                    {
                        errors.Add("Forbidden <returns> emitted on void, bare Task/ValueTask, property, indexer, constructor, type, field, or event.");
                    }
                    else if (hasReturns)
                    {
                        errors.Add("Duplicate <returns> section emitted.");
                    }

                    hasReturns = true;
                    break;

                case DocSection.Value:
                    if (!applicability.ValueApplicable)
                    {
                        errors.Add("Forbidden <value> emitted on non-property/non-indexer member.");
                    }
                    else if (hasValue)
                    {
                        errors.Add("Duplicate <value> section emitted.");
                    }

                    hasValue = true;
                    break;
            }
        }

        // Check required sections are all present.
        if (applicability.SummaryApplicable &&
            member.EffectiveConfig.Sections[DocSection.Summary].Value == SectionPolicy.Required &&
            !hasSummary)
        {
            errors.Add("Missing required <summary> section.");
        }

        if (member.EffectiveConfig.Sections[DocSection.TypeParam].Value == SectionPolicy.Required)
        {
            foreach (var tp in applicability.ExpectedTypeParams)
            {
                if (!seenTypeParams.Contains(tp))
                {
                    errors.Add($"Missing required <typeparam name=\"{tp}\">.");
                }
            }
        }

        if (member.EffectiveConfig.Sections[DocSection.Param].Value == SectionPolicy.Required)
        {
            foreach (var p in applicability.ExpectedParams)
            {
                if (!seenParams.Contains(p))
                {
                    errors.Add($"Missing required <param name=\"{p}\">.");
                }
            }
        }

        if (applicability.ReturnsRequiredWhenPolicyRequired &&
            member.EffectiveConfig.Sections[DocSection.Returns].Value == SectionPolicy.Required &&
            !hasReturns)
        {
            errors.Add("Missing required <returns> section.");
        }

        if (applicability.ValueApplicable &&
            member.EffectiveConfig.Sections[DocSection.Value].Value == SectionPolicy.Required &&
            !hasValue)
        {
            errors.Add("Missing required <value> section.");
        }

        if (renderedSb.Length > 0)
        {
            ValidateWithRoslynDiagnose(renderedSb.ToString(), errors);
        }

        return new Layer1ValidationResult(errors.Count == 0, errors);
    }

    /// <summary>
    /// Validates the claims and proposed edits in <paramref name="response"/> against the applicability rules, managed element identifiers, section policies, and XML fragment rules for <paramref name="member"/>. Returns a result that is valid only when no validation errors are reported.
    /// </summary>
    /// <param name="member">
    /// The target member whose applicable sections, managed element identifiers, and effective section policies are used for validation. Must not be <see langword="null"/>; otherwise <see cref="ArgumentNullException"/> is thrown.
    /// </param>
    /// <param name="response">
    /// The analysis response containing claims and proposed edits to validate. Must not be <see langword="null"/>; otherwise <see cref="ArgumentNullException"/> is thrown.
    /// </param>
    /// <returns>
    /// A <see cref="Layer1ValidationResult"/> whose <c>IsValid</c> is <see langword="true"/> when no errors were found, and whose errors list describes each rejected claim or edit.
    /// </returns>
    public Layer1ValidationResult ValidateAnalyzeResponse(TargetMember member, AnalyzeDocResponse response)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(response);

        var errors = new List<string>();
        var applicability = ApplicabilityAnalyzer.Analyze(member.Symbol, member.DeclarationNode);
        var managedIds = new HashSet<string>(
            member.ManagedElements.Select(e => e.ElementId),
            StringComparer.OrdinalIgnoreCase);
        var expectedParamSet = new HashSet<string>(applicability.ExpectedParams, StringComparer.Ordinal);
        var expectedTypeParamSet = new HashSet<string>(applicability.ExpectedTypeParams, StringComparer.Ordinal);

        foreach (var claim in response.Claims)
        {
            if (string.IsNullOrWhiteSpace(claim.ClaimText))
            {
                errors.Add("Claim is missing non-empty 'claim_text'.");
            }

            if (claim.Judgment is not ("Supported" or "Contradicted" or "Unverifiable"))
            {
                errors.Add($"Invalid claim judgment '{claim.Judgment}'. Expected Supported, Contradicted, or Unverifiable.");
            }

            if (managedIds.Count > 0 &&
                (string.IsNullOrWhiteSpace(claim.ElementId) || !managedIds.Contains(claim.ElementId)))
            {
                errors.Add($"Claim references unknown or unmanaged element_id '{claim.ElementId}'.");
            }
        }

        var renderedEditsSb = new StringBuilder();

        foreach (var edit in response.ProposedEdits)
        {
            if (edit.Action is not ("add_section" or "update_section" or "remove_section"))
            {
                errors.Add($"Invalid edit action '{edit.Action}'.");
                continue;
            }

            if (edit.Classification is not ("safe_additive" or "safe_structural" or "contract_change"))
            {
                errors.Add($"Invalid edit classification '{edit.Classification}'.");
                continue;
            }

            if (!DocSectionMatrix.TryParseSelector(edit.Tag, out var docSection) ||
                !DocSectionMatrix.IsSemanticSupported(docSection))
            {
                errors.Add($"Edit targets unsupported or non-semantic tag '{edit.Tag}'.");
                continue;
            }

            var policy = member.EffectiveConfig.Sections[docSection].Value;
            if (policy == SectionPolicy.Ignore)
            {
                errors.Add($"Edit targets ignored section '<{edit.Tag}>' which has no edit authority.");
                continue;
            }

            if (edit.Action is "update_section" or "remove_section")
            {
                if (string.IsNullOrWhiteSpace(edit.TargetElementId) || !managedIds.Contains(edit.TargetElementId))
                {
                    errors.Add($"Edit '{edit.Action}' references unknown or unmanaged target_element_id '{edit.TargetElementId}'.");
                    continue;
                }
            }

            if (edit.Action is "add_section" or "update_section")
            {
                if (string.IsNullOrWhiteSpace(edit.Content))
                {
                    errors.Add($"Edit '{edit.Action}' for '<{edit.Tag}>' has empty content.");
                    continue;
                }

                if (docSection == DocSection.Param &&
                    (string.IsNullOrWhiteSpace(edit.Name) || !expectedParamSet.Contains(edit.Name)))
                {
                    errors.Add($"Edit '{edit.Action}' for <param name=\"{edit.Name}\"> does not match any parameter on '{member.Symbol.Name}'.");
                }

                if (docSection == DocSection.TypeParam &&
                    (string.IsNullOrWhiteSpace(edit.Name) || !expectedTypeParamSet.Contains(edit.Name)))
                {
                    errors.Add($"Edit '{edit.Action}' for <typeparam name=\"{edit.Name}\"> does not match any type parameter on '{member.Symbol.Name}'.");
                }

                if (docSection == DocSection.Returns &&
                    !applicability.ReturnsRequiredWhenPolicyRequired)
                {
                    errors.Add("Forbidden <returns> added on void, bare Task/ValueTask, property, indexer, constructor, type, field, or event.");
                }

                if (docSection == DocSection.Value && !applicability.ValueApplicable)
                {
                    errors.Add("Forbidden <value> emitted on non-property/non-indexer member.");
                }

                ValidateXmlFragmentContent(edit.Tag, edit.Name, edit.Content, errors);

                var formatted = WriteTimeNormalizer.FormatSectionLines(
                    docSection,
                    edit.Name,
                    edit.Content,
                    indent: "    ",
                    docPrefix: "/// ",
                    eol: "\n");
                renderedEditsSb.Append(formatted);
            }
        }

        if (renderedEditsSb.Length > 0)
        {
            ValidateWithRoslynDiagnose(renderedEditsSb.ToString(), errors);
        }

        return new Layer1ValidationResult(errors.Count == 0, errors);
    }

    private static void ValidateXmlFragmentContent(string tag, string? name, string rawContent, List<string> errors)
    {
        var sanitized = WriteTimeNormalizer.UnwrapOuterTagIfPresent(
            WriteTimeNormalizer.SanitizeInnerXml(rawContent),
            tag);

        // Rule 5: Reject markdown backticks in emitted XML prose.
        if (sanitized.Contains('`'))
        {
            errors.Add($"Section '<{tag}>' contains markdown backticks (`); use <c>, <paramref/>, or <see/> instead.");
        }

        // Rule 1: Strict XML parse with DTD prohibited.
        var wrapped = $"<doc>{sanitized}</doc>";
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreComments = false
            };
            using var sr = new StringReader(wrapped);
            using var reader = XmlReader.Create(sr, settings);
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            var label = string.IsNullOrEmpty(name) ? $"<{tag}>" : $"<{tag} name=\"{name}\">";
            errors.Add($"Malformed XML in {label}: {ex.Message}");
            return;
        }

        // Rule 4: Validate C# <see langword="..."/> allowlist.
        foreach (var seeElem in doc.Descendants().Where(e => e.Name.LocalName.Equals("see", StringComparison.OrdinalIgnoreCase)))
        {
            var langword = seeElem.Attribute("langword")?.Value;
            if (langword is not null && !ValidCSharpLangwords.Contains(langword))
            {
                errors.Add($"Invalid <see langword=\"{langword}\"/> in <{tag}>: '{langword}' is not a valid C# keyword (use <c>{langword}</c> for literals/values).");
            }
        }
    }

    private static void ValidateWithRoslynDiagnose(string renderedDocLines, List<string> errors)
    {
        var dummyCode = $"public class __ReScribeValidate\n{{\n{renderedDocLines}    public void __M() {{ }}\n}}\n";
        var tree = CSharpSyntaxTree.ParseText(
            dummyCode,
            new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose));

        foreach (var diag in tree.GetDiagnostics())
        {
            if (diag.Severity == DiagnosticSeverity.Error ||
                diag.Id is "CS1570" or "CS1571" or "CS1572" or "CS1573")
            {
                errors.Add($"Roslyn XML/syntax diagnostic {diag.Id}: {diag.GetMessage()}");
            }
        }
    }
}
