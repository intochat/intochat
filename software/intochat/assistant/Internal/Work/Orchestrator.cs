using IntoChat.Sdk.Tools.Work;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal.Work;

[GenerateSerializer, Alias("assistant.orchestrator-state")]
internal sealed class OrchestratorState
{
    [Id(0)] public Dictionary<string, OrchestrationRunDto> Runs { get; set; } = new(StringComparer.Ordinal);
}

[GrainType("ai.orchestrator")]
internal sealed class Orchestrator(
    [PersistentState("orchestrator", "brain-state")] IPersistentState<OrchestratorState> state,
    TimeProvider clock)
    : Neuron<OrchestratorState>(state), IOrchestrator
{
    private const int MaxTerminalRuns = 50;

    public async Task<OrchestrationRunDto> Spawn(OrchestrationSpawnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var runId = Guid.NewGuid().ToString("N");
        var steps = (request.Steps ?? [])
            .Select((title, idx) => new OrchestrationStepDto(idx, title, OrchestrationPhases.Queued, UpdatedAtUtc: now))
            .ToArray();

        var run = new OrchestrationRunDto(
            RunId: runId,
            Goal: request.Goal,
            Phase: OrchestrationPhases.Running,
            DelegationTier: DelegationTiers.Clamp(request.DelegationTier),
            ParentRunId: request.ParentRunId,
            Summary: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            Steps: steps);

        State.Runs[runId] = run;
        PruneTerminalRuns();
        await Store(State);
        return run;
    }

    public Task<OrchestrationRunDto?> Get(string runId, CancellationToken ct = default)
        => Task.FromResult(State.Runs.TryGetValue(runId, out var run) ? run : null);

    public Task<OrchestrationRunDto[]> Active(CancellationToken ct = default)
        => Task.FromResult(State.Runs.Values.Where(static r => !OrchestrationPhases.IsTerminal(r.Phase)).ToArray());

    public async Task<OrchestrationRunDto?> Steer(string runId, OrchestrationSteerRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!State.Runs.TryGetValue(runId, out var run))
        {
            return null;
        }

        var nextPhase = request.Action.Trim().ToLowerInvariant() switch
        {
            "pause" => OrchestrationPhases.Paused,
            "resume" => OrchestrationPhases.Running,
            "cancel" => OrchestrationPhases.Cancelled,
            "complete" => OrchestrationPhases.Completed,
            _ => run.Phase,
        };

        var updated = run with
        {
            Phase = nextPhase,
            Summary = request.Note ?? run.Summary,
            DelegationTier = request.DelegationTier is { } tier ? DelegationTiers.Clamp(tier) : run.DelegationTier,
            UpdatedAtUtc = clock.GetUtcNow(),
        };

        State.Runs[runId] = updated;
        PruneTerminalRuns();
        await Store(State);
        return updated;
    }

    public async Task ReportState(OrchestrationRunDto snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        State.Runs[snapshot.RunId] = snapshot;
        PruneTerminalRuns();
        await Store(State);
    }

    private void PruneTerminalRuns()
    {
        var terminal = State.Runs.Values
            .Where(static r => OrchestrationPhases.IsTerminal(r.Phase))
            .OrderByDescending(static r => r.UpdatedAtUtc)
            .Skip(MaxTerminalRuns)
            .Select(static r => r.RunId)
            .ToArray();
        foreach (var id in terminal)
        {
            State.Runs.Remove(id);
        }
    }
}
