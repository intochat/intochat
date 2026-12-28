using IntoChat.Sdk.Tools.Work;
using IntoChat.Software.Assistant.Internal.Activity;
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
    TimeProvider clock,
    OrchestrationExecutionQueue? executionQueue = null,
    ActivityEventBroker? activityBroker = null)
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
            Steps: steps,
            ConversationId: request.ConversationId,
            AgentHandle: request.AgentHandle);

        State.Runs[runId] = run;
        PruneTerminalRuns();
        await Store(State);

        try
        {
            var runGrain = GrainFactory.GetGrain<IOrchestrationRun>(new NeuronId(Id.Brain, "ai.orchestration-run", runId).ToString());
            _ = await runGrain.StartAsync(request, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        if (executionQueue is not null)
        {
            _ = executionQueue.Writer.TryWrite(new OrchestrationWorkItem(Id.Brain, run, request));
        }

        activityBroker?.Publish(
            Id.Brain.Value,
            new ActivityEventDto(
                "orchestration",
                Item: new ActivityRunningItemDto(
                    Kind: "orchestration",
                    Id: run.RunId,
                    Title: run.Goal,
                    Phase: run.Phase,
                    Progress: 0.0,
                    Detail: $"Steps: {run.Steps.Length}",
                    CanPause: true,
                    CanResume: false,
                    CanCancel: true)));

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
