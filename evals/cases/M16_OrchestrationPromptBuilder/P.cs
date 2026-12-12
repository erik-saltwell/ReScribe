using System.Collections.Generic;

namespace EvalSubject;

public sealed record PromptRequest(
    string MemberId,
    IReadOnlyList<string> ExpectedParams,
    bool HasStructuralFindings,
    string Payload);

public static class PromptBuilder
{
    /// <summary>
    /// Builds the analysis user prompt for <paramref name="request"/> by combining its target identifier,
    /// expected parameter names, and structural-finding status with the context payload.
    /// </summary>
    /// <param name="request">The member metadata and context payload to assemble.</param>
    /// <returns>The assembled user prompt text.</returns>
    public static string BuildPrompt(PromptRequest request)
    {
        var paramLine = request.ExpectedParams.Count == 0 ? "(none)" : string.Join(", ", request.ExpectedParams);
        var findingFlag = request.HasStructuralFindings ? "YES" : "NO";
        return string.Join(
            System.Environment.NewLine,
            $"Target: {request.MemberId}",
            $"Params: {paramLine}",
            $"Structural findings: {findingFlag}",
            string.Empty,
            request.Payload);
    }
}
