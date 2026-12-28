using IntoChat.Sdk.Tools.Work;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal.Work;

[GenerateSerializer, Alias("assistant.orchestration-run-state")]
internal sealed class OrchestrationRunState
{
    [Id(0)] public OrchestrationRunDto? Run { get; set; }
    [Id(1)] public string? SerializedSessionJson { get; set; }
    [Id(2)] public string? ContinuationTokenJson { get; set; }
}

/// <summary>
/// Per-run durable Orleans grain for long-running multi-step orchestrations.
/// Stores per-step checkpoints and serialized MAF <c>AgentSession</c> / continuation tokens
/// in <see cref="IPersistentState{TState}"/> and uses Orleans Reminders (<see cref="IRemindable"/>)
/// for crash/restart recovery heartbeats.
/// </summary>
[GrainType("ai.orchestration-run")]
internal sealed class OrchestrationRun(
    [PersistentState("orchestration-run", "brain-state")] IPersistentState<OrchestrationRunState> state,
    TimeProvider clock)
    : Neuron<OrchestrationRunState>(state), IOrchestrationRun, IRemindable
{
    public async Task<OrchestrationRunDto> StartAsync(OrchestrationSpawnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var runId = string.IsNullOrWhiteSpace(Id.Key) ? Guid.NewGuid().ToString("N") : Id.Key;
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

        State.Run = run;
        await Store(State);
        return run;
    }

    public Task<OrchestrationRunDto?> ReadAsync(CancellationToken ct = default)
        => Task.FromResult(State.Run);

    public async Task<OrchestrationRunDto?> SteerAsync(OrchestrationSteerRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.Run is null)
        {
            return null;
        }

        var nextPhase = request.Action.Trim().ToLowerInvariant() switch
        {
            "pause" => OrchestrationPhases.Paused,
            "resume" => OrchestrationPhases.Running,
            "cancel" => OrchestrationPhases.Cancelled,
            "complete" => OrchestrationPhases.Completed,
            _ => State.Run.Phase,
        };

        var updated = State.Run with
        {
            Phase = nextPhase,
            Summary = request.Note ?? State.Run.Summary,
            DelegationTier = request.DelegationTier is { } tier ? DelegationTiers.Clamp(tier) : State.Run.DelegationTier,
            UpdatedAtUtc = clock.GetUtcNow(),
        };

        State.Run = updated;
        await Store(State);
        return updated;
    }

    public async Task<OrchestrationRunDto> CheckpointAsync(
        OrchestrationRunDto snapshot,
        string? serializedSessionJson = null,
        string? continuationTokenJson = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        State.Run = snapshot with { UpdatedAtUtc = clock.GetUtcNow() };
        if (serializedSessionJson is not null)
        {
            State.SerializedSessionJson = serializedSessionJson;
        }

        if (continuationTokenJson is not null)
        {
            State.ContinuationTokenJson = continuationTokenJson;
        }

        await Store(State);
        return State.Run;
    }

    public Task ReceiveReminder(string reminderName, TickStatus status)
    {
        _ = reminderName;
        _ = status;
        return Task.CompletedTask;
    }
}
