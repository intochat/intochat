using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Software.Assistant.Internal.Work;

/// <summary>
/// Per-conversation Orleans 10 <c>[Reentrant]</c> turn coordinator.
/// Owns activation-scoped <see cref="CancellationTokenSource"/> instances so <see cref="CancelAsync"/>
/// routes deterministically across silos to the exact activation running the turn and preempts in &lt;1 ms,
/// while <see cref="DispatchAsync"/> returns immediately via a one-shot <see cref="GrainTimerCreationOptions"/>
/// timer (zero <c>[ResponseTimeout]</c> hacks).
/// </summary>
[Reentrant]
[GrainType(IAgentTurnCoordinator.TypeName)]
internal sealed class AgentTurnCoordinator(
    TurnPipeline pipeline,
    TurnConcurrencyGate? concurrencyGate = null,
    ILogger<AgentTurnCoordinator>? logger = null) : Neuron, IAgentTurnCoordinator
{
    private readonly Dictionary<Guid, ActiveTurnEntry> _activeRuns = new();
    private readonly CancellationTokenSource _deactivationCts = new();

    public Task DispatchAsync(
        AgentTurnRequested turn,
        ChatTurnMessage[] history,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ct.ThrowIfCancellationRequested();

        var caller = OrleansCallerAmbient.Instance.Current ?? Caller.OfKernel(Id.Brain);
        var id = Guid.NewGuid();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_deactivationCts.Token);
        var entry = new ActiveTurnEntry(turn.UserEntryId, cts);
        _activeRuns[id] = entry;

        DelayDeactivation(TimeSpan.FromMinutes(10));

        entry.Timer = this.RegisterGrainTimer(
            static (state, _) => state.Coordinator.ExecuteScheduledTurnAsync(
                state.Id,
                state.Entry,
                state.Turn,
                state.History,
                state.Caller),
            new ScheduledTurnState(this, id, entry, turn, history ?? [], caller),
            new GrainTimerCreationOptions
            {
                DueTime = TimeSpan.Zero,
                Period = Timeout.InfiniteTimeSpan,
                Interleave = true,
            });

        return Task.CompletedTask;
    }

    public Task CancelAsync(string? runId = null, CancellationToken ct = default)
    {
        var snapshot = _activeRuns.Values.ToArray();
        foreach (var entry in snapshot)
        {
            if (string.IsNullOrWhiteSpace(runId)
                || string.Equals(entry.InitialRunId, runId, StringComparison.Ordinal)
                || string.Equals(entry.BoundRunId, runId, StringComparison.Ordinal))
            {
                CancelSafe(entry.Cts);
            }
        }

        return Task.CompletedTask;
    }

    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        CancelSafe(_deactivationCts);
        foreach (var entry in _activeRuns.Values.ToArray())
        {
            entry.Timer?.Dispose();
            CancelSafe(entry.Cts);
        }

        _deactivationCts.Dispose();
        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    private async Task ExecuteScheduledTurnAsync(
        Guid id,
        ActiveTurnEntry entry,
        AgentTurnRequested turn,
        ChatTurnMessage[] history,
        Caller caller)
    {
        entry.Timer?.Dispose();
        entry.Timer = null;

        using var callerScope = OrleansCallerAmbient.Instance.Enter(caller);
        var acquired = false;
        try
        {
            if (concurrencyGate is not null)
            {
                await concurrencyGate.WaitAsync(entry.Cts.Token);
                acquired = true;
            }

            var sink = turn.ReplySink is { } sinkId ? Get<IAgentTurnSink>(sinkId) : null;
            var gate = TryGetPeer<IDecisionGate>(IDecisionGate.DefaultKey);
            var memory = TryGetPeer<IMemory>(IMemory.DefaultKey);
            var models = TryGetPeer<IModelRegistry>(IModelRegistry.DefaultKey);

            _ = await pipeline.ExecuteTurnAsync(
                Id.Brain,
                () => gate ?? throw new ArgumentException("IDecisionGate is not hosted in this silo."),
                () => memory ?? throw new ArgumentException("IMemory is not hosted in this silo."),
                turn,
                history,
                sink,
                onReplyStarted: runId =>
                {
                    if (!string.IsNullOrWhiteSpace(runId))
                    {
                        entry.BoundRunId = runId;
                    }
                },
                getModels: models is not null ? () => models : null,
                ct: entry.Cts.Token);
        }
        catch (OperationCanceledException)
        {
            logger?.LogInformation("Agent turn cancelled for conversation '{ConversationId}'.", turn.ConversationId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger?.LogWarning(ex, "AgentTurnCoordinator turn execution failed for conversation '{ConversationId}'.", turn.ConversationId);
        }
        finally
        {
            if (acquired && concurrencyGate is not null)
            {
                concurrencyGate.Release();
            }

            _activeRuns.Remove(id);
            entry.Cts.Dispose();
        }
    }

    private T? TryGetPeer<T>(string key) where T : class, INeuron
    {
        try { return Get<T>(this.PeerId<T>(key)); }
        catch (ArgumentException) { return null; }
    }

    private static void CancelSafe(CancellationTokenSource cts)
    {
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private sealed class ActiveTurnEntry(string? initialRunId, CancellationTokenSource cts)
    {
        public string? InitialRunId { get; } = initialRunId;

        public string? BoundRunId { get; set; }

        public CancellationTokenSource Cts { get; } = cts;

        public IDisposable? Timer { get; set; }
    }

    private sealed record ScheduledTurnState(
        AgentTurnCoordinator Coordinator,
        Guid Id,
        ActiveTurnEntry Entry,
        AgentTurnRequested Turn,
        ChatTurnMessage[] History,
        Caller Caller);
}
