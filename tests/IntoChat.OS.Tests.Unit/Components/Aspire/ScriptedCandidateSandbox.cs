using IntoChat.Aspire;
using IntoChat.Aspire.Candidates;
using IntoChat.Aspire.Deployment;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

// A local-slot CandidateSandbox whose location steps are recorded in Calls ("publish:{sha}", "run:{sha}", ...): the
// gate, preparation and probing around them are the real CandidateSandbox's.
internal sealed class ScriptedCandidateSandbox(
    CandidateWorkspace? workspace,
    bool healthy = true,
    List<string>? timeline = null,
    int port = 51999,
    IClusterHost? cluster = null) : CandidateSandbox(workspace, cluster, null)
{
    public List<string> Calls { get; } = timeline ?? [];

    public List<string> RemovedShas { get; } = [];

    public string Endpoint => $"http://127.0.0.1:{port}";

    public override WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

    internal override Task<string> Publish(string sha, CancellationToken ct)
    {
        Calls.Add($"publish:{sha}");
        return Task.FromResult(Path.GetTempPath());
    }

    internal override Task<RunningCandidate> Run(string sha, CancellationToken ct)
    {
        Calls.Add($"run:{sha}");
        return Task.FromResult(new RunningCandidate(sha, new CandidateEndpoints(Endpoint, Endpoint), $"proc-{sha}"));
    }

    internal override Task WaitHealthy(string sha, TimeSpan budget, CancellationToken ct)
    {
        Calls.Add($"healthy:{sha}");
        return healthy ? Task.CompletedTask : throw new CandidateHostException("healthy", $"proc-{sha} exited with code 1");
    }

    internal override Task Remove(string sha, CancellationToken ct)
    {
        Calls.Add($"remove:{sha}");
        RemovedShas.Add(sha);
        return Task.CompletedTask;
    }

    internal override Task<string[]> Orphans(string[] known, CancellationToken ct) => Task.FromResult<string[]>([]);
}
