using IntoChat.Assistant.Work;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Assistant.Internal.Work;

[GenerateSerializer]
internal sealed class WorkUnitState
{
    [Id(0)] public OrchestrationRunDto? Current { get; set; }
}

[GrainType("ai.work")]
internal sealed class WorkUnit(
    [PersistentState("work-unit", "brain-state")] IPersistentState<WorkUnitState> state,
    EgmHarness egmHarness,
    TimeProvider clock)
    : Neuron<WorkUnitState>(state), IWork
{
    public async Task<OrchestrationRunDto> Start(OrchestrationSpawnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow();
        var steps = (request.Steps ?? [])
            .Select((title, idx) => new OrchestrationStepDto(idx, title, OrchestrationPhases.Queued, UpdatedAtUtc: now))
            .ToArray();

        var run = new OrchestrationRunDto(
            RunId: this.GetPrimaryKeyString(),
            Goal: request.Goal,
            Phase: OrchestrationPhases.Running,
            DelegationTier: DelegationTiers.Clamp(request.DelegationTier),
            ParentRunId: request.ParentRunId,
            Summary: null,
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            Steps: steps);

        State.Current = run;
        await Store(State);
        return run;
    }

    public Task<OrchestrationRunDto?> Status(CancellationToken ct = default)
        => Task.FromResult(State.Current);

    public async Task<OrchestrationRunDto?> Steer(OrchestrationSteerRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.Current is null)
        {
            return null;
        }

        var nextPhase = request.Action.Trim().ToLowerInvariant() switch
        {
            "pause" => OrchestrationPhases.Paused,
            "resume" => OrchestrationPhases.Running,
            "cancel" => OrchestrationPhases.Cancelled,
            "complete" => OrchestrationPhases.Completed,
            _ => State.Current.Phase,
        };

        State.Current = State.Current with { Phase = nextPhase, Summary = request.Note ?? State.Current.Summary, UpdatedAtUtc = clock.GetUtcNow() };
        await Store(State);
        return State.Current;
    }

    public async Task<EgmReviewReportDto?> Review(CancellationToken ct = default)
    {
        if (State.Current is null)
        {
            return null;
        }

        var report = egmHarness.Evaluate(State.Current);
        State.Current = State.Current with { EgmReview = report, UpdatedAtUtc = clock.GetUtcNow() };
        await Store(State);
        return report;
    }
}
