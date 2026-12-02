using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Apps.Trace;

namespace IntoChat.OS.Modules.Apps.Flows;

[JsonConverter(typeof(JsonStringEnumConverter<EngineeringHarnessKind>))]
[GenerateSerializer, Alias("engineer.harness-kind")]
public enum EngineeringHarnessKind
{
    InoNative = 0,
    ClaudeCli = 1,
    CodexCli = 2,
}

[GenerateSerializer, Alias("engineer.build-report")]
public sealed record EngineerBuildReport(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] bool DotnetBuildPassed,
    [property: Id(2)] bool FlutterAnalyzePassed,
    [property: Id(3)] bool DotnetTestPassed,
    [property: Id(4)] int PassedTests,
    [property: Id(5)] int FailedTests,
    [property: Id(6)] int WarningCount,
    [property: Id(7)] int ErrorCount,
    [property: Id(8)] string[] Diagnostics,
    [property: Id(9)] long DurationMs,
    [property: Id(10)] string Summary)
{
    public EngineerBuildReport() : this(false, false, false, false, 0, 0, 0, 0, [], 0, "") { }
}

[GenerateSerializer, Alias("engineer.live-probe")]
public sealed record EngineerLiveProbe(
    [property: Id(0)] string Name,
    [property: Id(1)] string Kind,
    [property: Id(2)] bool Passed,
    [property: Id(3)] int? HttpStatus,
    [property: Id(4)] string Detail)
{
    public EngineerLiveProbe() : this("", "mcp", false, null, "") { }
}

[GenerateSerializer, Alias("engineer.live-report")]
public sealed record EngineerLiveReport(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] bool HostHealthy,
    [property: Id(2)] bool McpProbesPassed,
    [property: Id(3)] bool PlaywrightPassed,
    [property: Id(4)] int Http4xxCount,
    [property: Id(5)] int Http5xxCount,
    [property: Id(6)] int ErrorSpanCount,
    [property: Id(7)] int ErrorLogCount,
    [property: Id(8)] EngineerLiveProbe[] Probes,
    [property: Id(9)] string[] TraceSummaries,
    [property: Id(10)] string Summary)
{
    public EngineerLiveReport() : this(false, false, false, false, 0, 0, 0, 0, [], [], "") { }
}

/// <summary>SHA-bound PR and live-verification receipt rendered by Ino and Tasks.</summary>
public sealed record EngineerVerificationReceipt(
    string CommitSha,
    string? PullRequestUrl,
    string? PushedRef,
    bool BuildVerified,
    bool LiveVerified,
    string? CandidateHostKind = null,
    string? VerificationSummary = null,
    bool SelfReviewPassed = false,
    string? SelfReviewSummary = null);

public sealed record LiveTarget(
    string Name,
    string Sha,
    string UiUrl,
    string McpUrl,
    Func<string, CancellationToken, Task<int>>? Spans = null);

public sealed record CandidateLiveVerificationRequest(
    string WorktreePath,
    string Goal,
    IReadOnlyList<string> ChangedFiles,
    Func<LiveTarget, CancellationToken, Task<EngineerLiveReport>> Probe,
    string? CommitSha = null,
    string? TraceId = null,
    string? BrainId = null);
