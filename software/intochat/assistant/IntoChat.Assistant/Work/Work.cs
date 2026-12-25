using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Assistant.Work;

[GenerateSerializer, Alias("ai.work-state")]
public sealed class WorkState
{
    [Id(0)]
    public OrchestrationRunDto? Run { get; set; }
}

[GrainType("ai.work")]
public sealed class Work : Grain, IWork
{
    private readonly IPersistentState<WorkState> _state;
    private readonly EgmHarness _egm;
    private readonly TimeProvider _timeProvider;
    private readonly IBrain? _brain;

    [ActivatorUtilitiesConstructor]
    public Work(
        [PersistentState("work")] IPersistentState<WorkState> state,
        EgmHarness egm,
        TimeProvider timeProvider,
        IBrain? brain = null)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _egm = egm ?? throw new ArgumentNullException(nameof(egm));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _brain = brain;
    }

    public async Task<OrchestrationRunDto> Start(OrchestrationSpawnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var now = _timeProvider.GetUtcNow();
        var tier = DelegationTiers.Clamp(request.DelegationTier);
        var runId = this.GetPrimaryKeyString();
        var rawSteps = request.Steps is { Length: > 0 } ? request.Steps : [request.Goal];
        var steps = rawSteps
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select((title, idx) => new OrchestrationStepDto(
                Index: idx,
                Title: title.Trim(),
                Phase: idx == 0 ? OrchestrationPhases.Running : OrchestrationPhases.Queued,
                UpdatedAtUtc: now))
            .ToArray();

        var run = new OrchestrationRunDto(
            RunId: runId,
            Goal: request.Goal.Trim(),
            Phase: OrchestrationPhases.Running,
            DelegationTier: tier,
            ParentRunId: request.ParentRunId,
            Summary: $"Started as {DelegationTiers.Name(tier)} with {steps.Length} step(s).",
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            Steps: steps);

        if (request.RunEgmReview)
        {
            run = run with { EgmReview = _egm.Evaluate(run) };
        }

        _state.State.Run = run;
        await _state.WriteStateAsync(ct);
        await NotifyAsync(run, ct);
        return run;
    }

    public Task<OrchestrationRunDto?> Status(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_state.State.Run);
    }

    public async Task<OrchestrationRunDto?> Steer(OrchestrationSteerRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var current = _state.State.Run;
        if (current is null)
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        var action = request.Action?.Trim().ToLowerInvariant() ?? string.Empty;
        var updated = action switch
        {
            "pause" => current with
            {
                Phase = OrchestrationPhases.Paused,
                Summary = request.Note ?? "Paused by steering request.",
                UpdatedAtUtc = now,
            },
            "resume" => current with
            {
                Phase = OrchestrationPhases.Running,
                Summary = request.Note ?? "Resumed by steering request.",
                UpdatedAtUtc = now,
            },
            "cancel" => current with
            {
                Phase = OrchestrationPhases.Cancelled,
                Summary = request.Note ?? "Cancelled by steering request.",
                UpdatedAtUtc = now,
            },
            "complete" => current with
            {
                Phase = OrchestrationPhases.Completed,
                Summary = request.Note ?? "Completed.",
                UpdatedAtUtc = now,
                Steps = current.Steps
                    .Select(s => s with { Phase = OrchestrationPhases.Completed, UpdatedAtUtc = now })
                    .ToArray(),
            },
            "fail" => current with
            {
                Phase = OrchestrationPhases.Failed,
                Summary = request.Note ?? "Failed.",
                UpdatedAtUtc = now,
            },
            "reprioritize" => current with
            {
                DelegationTier = request.DelegationTier.HasValue
                    ? DelegationTiers.Clamp(request.DelegationTier.Value)
                    : current.DelegationTier,
                Summary = request.Note ?? $"Reprioritized to {DelegationTiers.Name(request.DelegationTier ?? current.DelegationTier)}.",
                UpdatedAtUtc = now,
            },
            "append-step" when !string.IsNullOrWhiteSpace(request.Note) => current with
            {
                Steps =
                [
                    .. current.Steps,
                    new OrchestrationStepDto(
                        Index: current.Steps.Length,
                        Title: request.Note.Trim(),
                        Phase: OrchestrationPhases.Queued,
                        UpdatedAtUtc: now),
                ],
                UpdatedAtUtc = now,
            },
            _ => current with
            {
                Summary = request.Note ?? current.Summary,
                UpdatedAtUtc = now,
            },
        };

        _state.State.Run = updated;
        await _state.WriteStateAsync(ct);
        await NotifyAsync(updated, ct);
        return updated;
    }

    public async Task<EgmReviewReportDto?> Review(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var current = _state.State.Run;
        if (current is null)
        {
            return null;
        }

        var report = _egm.Evaluate(current);
        var updated = current with
        {
            EgmReview = report,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        };

        _state.State.Run = updated;
        await _state.WriteStateAsync(ct);
        await NotifyAsync(updated, ct);
        return report;
    }

    private async Task NotifyAsync(OrchestrationRunDto run, CancellationToken ct)
    {
        if (GrainFactory is not null)
        {
            var orchestrator = GrainFactory.GetGrain<IOrchestrator>("index");
            await orchestrator.ReportState(run, ct);
        }

        if (_brain is not null)
        {
            await _brain.SendAsync(
                new OrchestrationChangedSignal(run.RunId, run.Phase, run.DelegationTier, run.Summary),
                ct);
        }
    }
}
