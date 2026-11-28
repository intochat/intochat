namespace IntoChat.OS.Modules.Apps.Flows;

public sealed class FakeEngineerCandidateHostVerifier(
    Func<CandidateLiveVerificationRequest, CancellationToken, Task<EngineerLiveReport>> handler,
    bool isConfigured = true,
    string hostKind = "FakeCandidateHost") : IEngineerCandidateHostVerifier
{
    public bool IsConfigured { get; } = isConfigured;

    public string HostKind { get; } = hostKind;

    public Task<EngineerLiveReport> VerifyCandidateAsync(
        CandidateLiveVerificationRequest request,
        CancellationToken ct = default)
        => handler(request, ct);

    public static FakeEngineerCandidateHostVerifier Healthy(string summary = "Candidate verified.")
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
