namespace IntoChat.Aspire.Candidates;

internal sealed record PreparedCandidate(string Sha, string Worktree);
internal sealed record RunningCandidate(string Sha, CandidateEndpoints Endpoints, string Container);

// Where a prepared, gated candidate boots: Process, AgentDevSlots or AcaJob. The git and dotnet steps that are the same
// for every runtime (Prepare, BuildGate, Commit, Uncommit) are CandidateWorkspace's.
internal interface ICandidateRuntime
{
    Task<string> Publish(string sha, CancellationToken ct);           // returns build folder {Workdir}/builds/{sha}
    Task<RunningCandidate> Run(string sha, CancellationToken ct);     // image + isolated fresh storage
    Task WaitHealthy(string sha, TimeSpan budget, CancellationToken ct); // throws TimeoutException
    Task Remove(string sha, CancellationToken ct);                    // what Run started: process, container, sidecars
    Task<string[]> Orphans(string[] known, CancellationToken ct);     // removes candidates not in known, returns removed
}

internal sealed class CandidateHostException(string stage, string message) : Exception(message)
{
    public string Stage { get; } = stage;
}
