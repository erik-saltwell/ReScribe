using System.Text.Json.Serialization;

namespace Spike17.WorkspaceLoading;

public sealed record EdgeCaseResult(
    string Id,
    string Name,
    bool Passed,
    string Summary,
    List<string> Details,
    List<string> WorkspaceDiagnostics,
    double ElapsedMs);

public sealed record TimingBreakdown(
    double LocatorRegisterMs,
    double DiscoveryAndPreCheckMs,
    double WorkspaceOpenMs,
    double CompilationMs,
    double PacketBuildMs,
    double TotalPipelineMs,
    double ProcessWallMs);

public sealed record MemoryStats(
    double MainPeakRssMb,
    double ChildPeakRssMb,
    double CombinedPeakRssMb,
    int MaxChildProcessCount);

public sealed record MemberPacket(
    string DocId,
    string FilePath,
    string CanonicalText,
    string Sha256Hex,
    int CharLength);

public sealed record BenchmarkRunResult(
    string Strategy,
    string WorkloadName,
    string RunKind, // "cold" or "warm"
    int RunIndex,
    int LoadedProjectCount,
    int CompiledProjectCount,
    int TargetFileCount,
    int TargetMemberCount,
    int WorkspaceErrorCount,
    int WorkspaceWarningCount,
    TimingBreakdown Timing,
    MemoryStats Memory,
    List<MemberPacketSummary> Packets);

public sealed record MemberPacketSummary(
    string DocId,
    string FilePath,
    string Sha256Hex,
    int CharLength);

public sealed record WorkloadSummary(
    string WorkloadName,
    string Strategy,
    int LoadedProjectCount,
    int CompiledProjectCount,
    int TargetMemberCount,
    BenchmarkRunResult ColdRun,
    List<BenchmarkRunResult> WarmRuns,
    double WarmMedianTotalMs,
    double WarmP95TotalMs,
    double WarmMedianOpenMs,
    double WarmMedianCompileMs,
    double WarmMedianPacketMs,
    double WarmMedianDiscoveryMs,
    double WarmMedianLocatorMs,
    double WarmMedianMainRssMb,
    double WarmMedianCombinedRssMb);

public sealed record SemanticEquivalenceReport(
    string WorkloadName,
    int StrategyAMemberCount,
    int StrategyBMemberCount,
    int ExactByteMatches,
    bool IsFullyEquivalent,
    List<string> Differences);

public sealed record FullSpikeReport(
    DateTimeOffset TimestampUtc,
    string DotNetVersion,
    string OsDescription,
    List<EdgeCaseResult> EdgeCases,
    List<WorkloadSummary> BenchmarkSummaries,
    List<SemanticEquivalenceReport> EquivalenceReports);
