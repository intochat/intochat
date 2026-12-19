using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Modules.Apps;

internal sealed class WorkspaceSandboxRouter(IEnumerable<IWorkspaceSandbox> sandboxes)
{
    public IReadOnlyList<IWorkspaceSandbox> Adapters { get; } = [.. sandboxes.Select(static (s, i) => (s, i)).OrderBy(static p => p.s.Kind).ThenByDescending(static p => p.i).Select(static p => p.s)];

    public string? CandidateHost => Adapters.Select(static a => a.CandidateHost).FirstOrDefault(static h => h is not null);

    public async Task<SandboxDispatchResult> Run(SandboxScript script, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        foreach (var adapter in Adapters)
        {
            if (await adapter.Run(script, ct).ConfigureAwait(false) is { } result) { return result; }
        }
        throw new InvalidOperationException("No workspace sandbox runs scripts in this installation.");
    }

    public async Task<EngineerLiveReport> Verify(CandidateLiveVerificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var host = Adapters.FirstOrDefault(static a => a.CandidateHost is not null)
            ?? throw new InvalidOperationException("No workspace sandbox boots candidates in this installation.");
        return await host.Verify(request, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"{host.CandidateHost} did not verify the candidate.");
    }
}
