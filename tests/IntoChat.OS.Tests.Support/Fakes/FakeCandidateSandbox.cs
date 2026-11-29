namespace IntoChat.OS.Modules.Apps.Flows;

// A local-slot workspace sandbox that boots candidates by answering with handler; isConfigured false boots none.
public sealed class FakeCandidateSandbox(
    Func<CandidateLiveVerificationRequest, CancellationToken, Task<EngineerLiveReport>> handler,
    bool isConfigured = true,
    string hostKind = "FakeCandidateHost") : IWorkspaceSandbox
{
    public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

    public string? CandidateHost { get; } = isConfigured ? hostKind : null;

    public async Task<EngineerLiveReport?> Verify(CandidateLiveVerificationRequest request, CancellationToken ct)
        => CandidateHost is null ? null : await handler(request, ct).ConfigureAwait(false);

    public static FakeCandidateSandbox Healthy(string summary = "Candidate verified.")
        => new((_, _) => Task.FromResult(new EngineerLiveReport(
            Succeeded: true,
            HostHealthy: true,
            McpProbesPassed: true,
            PlaywrightPassed: true,
            Http4xxCount: 0,
            Http5xxCount: 0,
            ErrorSpanCount: 0,
            ErrorLogCount: 0,
            Probes: [new EngineerLiveProbe("candidate-health", "host", true, 200, "GET /health -> 200")],
            TraceSummaries: ["span candidate.health status=OK"],
            Summary: summary)));
}
