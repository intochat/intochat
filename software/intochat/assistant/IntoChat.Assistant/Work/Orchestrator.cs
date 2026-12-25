using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Assistant.Work;

[GenerateSerializer, Alias("ai.orchestrator-state")]
public sealed class OrchestratorState
{
    [Id(0)]
    public Dictionary<string, OrchestrationRunDto> Runs { get; set; } = new(StringComparer.Ordinal);
}

[GrainType("ai.orchestrator")]
public sealed class Orchestrator : Grain, IOrchestrator
{
    private readonly IPersistentState<OrchestratorState> _state;
    private readonly EgmHarness _egm;
    private readonly TimeProvider _timeProvider;
    private readonly IBrain? _brain;

    [ActivatorUtilitiesConstructor]
    public Orchestrator(
        [PersistentState("orchestrator")] IPersistentState<OrchestratorState> state,
        EgmHarness egm,
        TimeProvider timeProvider,
        IBrain? brain = null)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _egm = egm ?? throw new ArgumentNullException(nameof(egm));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _brain = brain;
    }

    public async Task<OrchestrationRunDto> Spawn(OrchestrationSpawnRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var runId = $"work-{Guid.NewGuid():N}";
        var work = GrainFactory.GetGrain<IWork>(runId);
        var snapshot = await work.Start(request, ct);

        _state.State.Runs[snapshot.RunId] = snapshot;
        await _state.WriteStateAsync(ct);

        if (_brain is not null)
        {
            await _brain.SendAsync(
                new OrchestrationChangedSignal(snapshot.RunId, snapshot.Phase, snapshot.DelegationTier, snapshot.Summary),
                ct);
        }

        return snapshot;
    }

    public Task<OrchestrationRunDto?> Get(string runId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(runId))
        {
            return Task.FromResult<OrchestrationRunDto?>(null);
        }

        return Task.FromResult(_state.State.Runs.TryGetValue(runId, out var run) ? run : null);
    }

    public Task<OrchestrationRunDto[]> Active(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var active = _state.State.Runs.Values
            .Where(static r => !OrchestrationPhases.IsTerminal(r.Phase))
            .OrderByDescending(static r => r.UpdatedAtUtc)
            .ToArray();
        return Task.FromResult(active);
    }

    public async Task<OrchestrationRunDto?> Steer(string runId, OrchestrationSteerRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(runId))
        {
            return null;
        }

        var work = GrainFactory.GetGrain<IWork>(runId);
        var updated = await work.Steer(request, ct);
        if (updated is not null)
        {
            _state.State.Runs[updated.RunId] = updated;
            await _state.WriteStateAsync(ct);
        }

        return updated;
    }

    public async Task ReportState(OrchestrationRunDto snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ct.ThrowIfCancellationRequested();

        _state.State.Runs[snapshot.RunId] = snapshot;
        await _state.WriteStateAsync(ct);
    }

    public async Task<EgmReviewReportDto?> RunEgmReview(string runId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(runId))
        {
            return null;
        }

        var work = GrainFactory.GetGrain<IWork>(runId);
        var report = await work.Review(ct);
        if (report is not null && _state.State.Runs.TryGetValue(runId, out var existing))
        {
            _state.State.Runs[runId] = existing with
            {
                EgmReview = report,
                UpdatedAtUtc = _timeProvider.GetUtcNow(),
            };
            await _state.WriteStateAsync(ct);
            return report;
        }

        if (_state.State.Runs.TryGetValue(runId, out var cached))
        {
            var evaluated = _egm.Evaluate(cached);
            _state.State.Runs[runId] = cached with
            {
                EgmReview = evaluated,
                UpdatedAtUtc = _timeProvider.GetUtcNow(),
            };
            await _state.WriteStateAsync(ct);
            return evaluated;
        }

        return null;
    }
}
