using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

// The conversation's runs on an interleaving neuron: the write barrier and stale recovery (Fresh/Write/Persist/Abandon), the
// active run's lifecycle (admission, cancellation, timeout, masking, one turn skeleton and one closing write), race-guarded
// context-interrupt Reconsider, and trial-turn capability policy enforcement.
internal sealed partial class ConversationNeuron
{
    private const int KeptRuns = 64;
    private const string BusyMessage = "This conversation already has an active run.";

    private CancellationTokenSource? _active;
    private ParkedResponder? _parkedResponder;
    // Completed when the active run's scope ends. A turn that hands off writes its closing state but keeps its scope until its
    // turn returns, so an interleaved read can already show the conversation idle while the run is still finishing. The hand-off
    // run is started only after that, and only while no other run has been admitted in between.
    private TaskCompletionSource? _closed;
    private string? _cancelBeforeDrive;
    private bool _mutating;
    // The latest line this activation last told the sidebar.
    private string? _announcedLine;
    // The conversation as this activation holds it; the base's State is only what activation loaded.
    private ConversationState _state = new();
    // Set when a write's outcome is unknown: the next call reloads the stored state and closes what it left open.
    private bool _stale;
    // Whether a listed context holds a trusted interrupt, and its text; every write stores the flag.
    private bool _blocked;
    private string? _interrupt;
    // Context signals interleave: only the latest recompute decides the outcome.
    private long _reconsidering;
    private TurnRunner? _runner;
    // Commands still see the in-flight reservation (for admission and cancellation), but
    // interleaving readers must not expose a version before its write has committed.
    private ConversationState? _beforeWrite;
    private TaskCompletionSource? _write;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private sealed record ParkedResponder(
        string RunId,
        string AgentId,
        string Responder,
        TaskCompletionSource<ResponderReply> Reply,
        TaskCompletionSource Closed);

    private sealed record ResponderReply(string Text, EntryId EntryId, Visibility Visibility);

    private new ConversationState State => _state;
    private string Scope => BrainKey.ScopeOf(FullKey) ?? Id.Brain.Value;
    private TurnRunner Runner => _runner ??= new(Context, Id, Redactor, Clock, Services, Logger);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        _state = base.State;
        _blocked = _state.Blocked;
        if (_state.Members.Length > 0)
        {
            await HearTheRosterAsync();
        }
        await SyncPersistedOffersAsync(cancellationToken);
        await Resume();
    }

    // A run the previous activation left open is interrupted: external tool outcomes may be unknown.
    private async Task Resume()
    {
        const string Error = "Activation ended before the run committed; external tool outcomes may be unknown.";
        await CloseRun(state => state.ActiveRun is { } open
            ? state with { ActiveRun = null, Replacing = null, Runs = Keep(state.Runs, Close(open, AgentRunStatus.Interrupted, Error)) }
            : null);
        // The stored flag is only a cache: the contexts may have changed while the conversation was away.
        await Reconsider();
    }

    [On]
    public Task OnContextUpdated(ContextUpdated signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Reconsidered();
    }

    [On]
    public Task OnContextRemoved(ContextRemoved signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Reconsidered();
    }

    private async Task Reconsidered()
    {
        await Fresh();
        await Reconsider();
    }

    // Re-reads every listed context; a newly found interrupt cancels the active run.
    private async Task Reconsider()
    {
        var turn = ++_reconsidering;
        var interrupt = await Runner.FirstInterrupt(AllContexts(_state));
        if (turn != _reconsidering) { return; }
        var blocked = interrupt is not null;
        var changed = blocked != _blocked;
        _blocked = blocked;
        _interrupt = interrupt?.Text;
        if (changed && blocked) { CancelActiveRun(); }
        // A write in flight or a run's own writes store the flag; only an idle conversation writes it here. The flag is a cache,
        // so it goes through the write barrier, not Mutate: a command that reads the new flag and then interleaves waits for this
        // write instead of being refused as busy (#822: Read said unblocked while Say still met the mutation).
        if (_state.Blocked != blocked && _active is null && !_mutating && _write is null && _state.ActiveRun is null)
        {
            await Write(state => state.Blocked != _blocked ? state : null);
        }
    }

    // After a write whose outcome is unknown the stored state is the truth: reload it and close the run it left open.
    private async Task Fresh()
    {
        if (!_stale || _active is not null || _mutating) { return; }
        _stale = false;
        _state = base.State;
        await Resume();
    }

    private async Task AwaitPendingWrite()
    {
        while (_write is { } pending)
        {
            await pending.Task;
        }
    }

    // The write barrier for calls that interleave: one at a time, after any write in flight, each derives its next state from
    // the committed one with no await between, so no interleaved write is lost even where calls run concurrently.
    // A change that returns null writes nothing.
    private async Task<bool> Write(Func<ConversationState, ConversationState?> change, bool announce = true, ActiveRunScope? ends = null)
    {
        await _writeGate.WaitAsync();
        try
        {
            await AwaitPendingWrite();
            if (change(_state) is not { } next) { return false; }
            await Persist(next, announce, ends);
            return true;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    // A new run's admission, the only one: on the write barrier, judged on the committed state, so of the runs admitted by calls
    // that interleave (an owner message, a regenerate, a hand-off) exactly one starts and none overwrites another. admit returns
    // null to decline. Returns false when the conversation is busy or admit declined; nothing is written then.
    private async Task<bool> AdmitRun(Func<ConversationState, ConversationState?> admit, string? activityText = null)
    {
        long? activityRevision = null;
        try
        {
            return await Write(state =>
            {
                if (_active is not null || state.ActiveRun is not null || admit(state) is not { } next) { return null; }
                if (activityText is not null)
                {
                    activityRevision = state.Revision + 1;
                    _pendingActivity = (activityRevision.Value, ActivityPreview(activityText));
                }
                return next;
            });
        }
        finally
        {
            if (activityRevision is { } revision && _pendingActivity is { } pending && pending.Revision == revision) { _pendingActivity = null; }
        }
    }

    private async Task EnsureContextWires(string[] contexts)
    {
        foreach (var ctxId in Runner.ContextIds(contexts))
        {
            await Context.Wires.Ensure(ctxId, typeof(ContextUpdated), typeof(ContextRemoved));
        }
    }

    // A run's closing write, the only one: on the write barrier, and the run's scope ends in the step that commits it, so a
    // caller that reads the closed run can start the next one at once while the run's own clean-up still holds its scope.
    // A room turn writes under the host module's authority when a friend's call started it.
    private Task<bool> CloseRun(Func<ConversationState, ConversationState?> close, ActiveRunScope? ends = null, bool asModule = false)
        => asModule ? WriteAsModule(close, ends: ends) : Write(close, ends: ends);

    // A closing write that must not replace the error the caller is already reporting. When it fails, the stored state no longer
    // matches what this activation holds: the next call reloads it from storage and Resume closes the run it left open.
    private async Task CloseRunOrAbandon(string runId, Func<ConversationState, ConversationState?> close, ActiveRunScope? ends = null, bool asModule = false)
    {
        try { await CloseRun(close, ends, asModule); }
        catch (Exception error)
        {
            Logger.LogError(error, "Conversation run {RunId} could not store its outcome; recovering from storage on next call.", runId);
            _stale = true;
        }
    }

    // One turn's lifecycle, for an owner turn and a room turn alike: the run's scope, its turn stream, and a run that ended
    // without committing its outcome closed as failed or cancelled. Prepare returns no plan when it closed the turn itself;
    // onEvent returns true once the turn committed its outcome. Returns whether the turn committed its outcome.
    private async Task<bool> RunTurn(
        AgentRun run,
        TimeSpan timeout,
        ITurnSink sink,
        Func<ActiveRunScope, TurnState, Task<TurnPlan?>> prepare,
        Func<AgentTurnEvent, ActiveRunScope, TurnState, Task<bool>> onEvent,
        Func<ConversationState, ClosedRunFailure, ConversationState?> closeFailed,
        bool asModule = false)
    {
        var committed = false;
        using var scope = BeginRun(run.RunId, timeout);
        var turnState = new TurnState(run);
        try
        {
            if (await prepare(scope, turnState) is not { } plan)
            {
                return committed = true;
            }

            await foreach (var ev in Runner.Stream(plan, turnState, sink, scope.Token))
            {
                if (ev is AgentTurnEvent.TurnFailed failed) { turnState.Failure = scope.NormalizeFailure(failed); }
                else if (await onEvent(ev, scope, turnState)) { committed = true; }
            }
        }
        catch (Exception error)
        {
            Logger.LogWarning(error, "Conversation turn {RunId} ended with an error.", run.RunId);
        }
        finally
        {
            if (!committed)
            {
                var closed = await FinalizeFailedRunAsync(scope, turnState, sink, run.RunId);
                await CloseRunOrAbandon(run.RunId, state => closeFailed(state, closed), scope, asModule);
            }
        }
        return committed;
    }

    // A command that finds a run which has written its end (no active run in the state) but whose scope has not ended yet waits
    // for it, briefly, instead of being refused as busy. Only a turn that hands off leaves that gap: its closing write keeps the
    // scope until the turn returns. A run still active in the state is not waited for.
    private async Task WhenFinishingRunEndedAsync()
    {
        if (_active is not null && _state.ActiveRun is null && _closed is { } closed)
        {
            // A run that is only starting (its scope begun, its state not yet written) is not finishing: the wait ends and the
            // command is refused as busy, as before.
            await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(true);
        }
    }

    private void EnsureIdle(string? message = null)
    {
        if (_active is not null || _mutating || _state.ActiveRun is not null)
        {
            throw new InvalidOperationException(message ?? BusyMessage);
        }
    }

    private void EnsureUnblocked()
    {
        if (_blocked) { throw new InvalidOperationException("Blocked: " + _interrupt); }
    }

    private void CancelActiveRun()
    {
        if (_active is { } active) { active.Cancel(); }
        // A started run whose driver has not picked it up yet is cancelled when it does.
        else if (_state.ActiveRun is { } pending) { _cancelBeforeDrive = pending.RunId; }
    }

    private async Task Mutate(Func<Task> action)
    {
        _mutating = true;
        try { await action(); }
        finally { _mutating = false; }
    }

    private ActiveRunScope BeginRun(string runId, TimeSpan timeoutDuration)
    {
        // The timeout has its own source, so a run that ran out of time is told apart from a cancelled one.
        var timeout = new CancellationTokenSource(timeoutDuration);
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        // Set before the first await, so an interleaved command sees this run.
        _active = lifetime;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _closed = closed;
        if (_cancelBeforeDrive == runId) { lifetime.Cancel(); }
        _cancelBeforeDrive = null;
        return new ActiveRunScope(this, timeout, lifetime, $"The run exceeded its {timeoutDuration} timeout.", closed);
    }

    private async Task<ClosedRunFailure> FinalizeFailedRunAsync(ActiveRunScope active, TurnState turnState, ITurnSink sink, string runId)
    {
        var expired = active.IsTimedOut;
        var failure = turnState.Failure;
        // A recorded failure is authoritative; the token only decides when none was recorded.
        var cancelled = !expired && (failure is not null ? failure.Cancelled : active.IsCancellationRequested);
        var error = expired
            ? active.TimedOutMessage
            : failure?.Message ?? "Execution failed before committing its result.";
        // The error and the text so far are masked; a redactor that fails leaves the held-back text and a generic error.
        try
        {
            await Runner.Refresh(turnState, final: true);
            await Runner.FlushShown(turnState, sink);
            error = await Runner.Mask(error);
        }
        catch (Exception maskError)
        {
            Logger.LogWarning(maskError, "Conversation run {RunId} could not mask its outcome.", runId);
            error = "Execution failed before committing its result.";
        }

        var failureKind = expired
            ? AgentFailure.TimedOut
            : (cancelled ? AgentFailure.Unknown : (failure?.Failure ?? AgentFailure.Unknown));
        var closedRun = Close(
            turnState.Streamed,
            cancelled ? AgentRunStatus.Cancelled : AgentRunStatus.Failed,
            error,
            cancelled ? "tool_cancelled" : "tool_interrupted") with
        {
            Failure = failureKind,
        };
        return new ClosedRunFailure(closedRun, cancelled);
    }

    private AgentRun Close(AgentRun run, AgentRunStatus status, string error, string openCallCode = "tool_interrupted") => run with
    {
        Status = status,
        EndedAt = Clock.GetUtcNow(),
        Error = error,
        ToolCalls = [.. run.ToolCalls.Select(call => call.Result is null && call.Code is null
            ? call with { Code = openCallCode, Error = "Execution ended before the tool call completed." } : call)],
    };

    private static AgentRun[] Keep(AgentRun[] runs, AgentRun run)
        => [.. runs.Where(item => item.RunId != run.RunId).TakeLast(KeptRuns - 1), run];

    private static (AiMessage[] Messages, string? Summary) BoundPreTurnHistory(
        AiMessage[] messages,
        AgentDefinition definition,
        AiMessage input,
        string? summary)
    {
        var preTurnMax = Math.Max(1, Math.Min(definition.MaxHistoryMessages, definition.CompactionThreshold) - 1);
        return AgentHistoryCompactor.BoundWindow(
            messages,
            definition with { MaxHistoryMessages = Math.Max(2, preTurnMax), CompactionThreshold = Math.Max(2, preTurnMax) },
            Math.Max(0, TurnRunner.MaxHistoryCharacters - AgentHistoryCompactor.MessageSize(input)),
            summary);
    }

    private Task<(AiMessage[] Messages, string Summary, int EvictedCount)> CompactHistoryAsync(
        AiMessage[] messages,
        AgentDefinition definition,
        string? existingSummary,
        string? focusInstructions,
        bool force,
        CancellationToken ct)
        => AgentHistoryCompactor.CompactAsync(messages, definition, existingSummary, focusInstructions, force, Scope, Services, Logger, ct);

    private static string FormatCompactReply(int previousCount, int evictedCount, int keptCount, string maskedSummary)
        => previousCount == 0
            ? "No conversation messages to compact yet."
            : $"Compacted {evictedCount} of {previousCount} message(s) ({keptCount} kept in active window).\n{maskedSummary}";

    // Neuron<TState>.Save always publishes a signal; the conversation persists through Store directly behind the write barrier
    // and publishes after commit, so a failed signal never undoes a write. A closing write passes its run's scope as ends.
    private async Task Persist(ConversationState next, bool announce = true, ActiveRunScope? ends = null)
    {
        var previous = _state;
        var writing = _write = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _beforeWrite = previous;
        _state = next with { Revision = announce ? previous.Revision + 1 : previous.Revision, Blocked = _blocked };
        try
        {
            await Store(_state);
            ends?.End();
        }
        catch
        {
            _state = previous;
            throw;
        }
        finally
        {
            _beforeWrite = null;
            _write = null;
            writing.TrySetResult();
        }

        var committed = _state;
        var activityText = _pendingActivity is { } pending && pending.Revision == committed.Revision ? pending.Text : null;
        if (activityText is not null) { _pendingActivity = null; }
        if (!announce) { return; }
        // The sidebar learns a new latest line once the conversation rests (a turn ended, a post): never mid-turn, when the
        // screens that redraw from the directory would wait on this busy conversation.
        string? latestLine = null;
        if (committed.ActiveRun is null && _active is null && LatestPreview() is var line && !string.Equals(line, _announcedLine ?? "", StringComparison.Ordinal))
        {
            latestLine = _announcedLine = line;
        }

        try { await Publish(new ConversationChanged(ConvId, committed.Revision) { ActivityText = activityText, LatestLine = latestLine }); }
        catch (Exception error) { Logger.LogWarning(error, "ConversationChanged signal delivery failed; consumers can reconcile through Read."); }
    }

    private async Task EnforceTrialTurnPolicyAsync()
    {
        var policy = Services.GetService<IBrainCapabilityPolicy>();
        if (policy is not null)
        {
            var decision = await policy.EvaluateAsync(Scope, BrainCapability.AssistantTurn, FullKey);
            if (!decision.Allowed)
            {
                throw new ClaimRequiredException(decision);
            }
        }

        var registry = Services.GetService<IBrainResidencyRegistry>();
        if (registry is not null && registry.TryGetEphemeral(Scope, out var ephemeral) && !registry.TryConsumeTurn(Scope, out _))
        {
            throw new ClaimRequiredException(CapabilityDecision.RequireClaim(
                BrainCapability.AssistantTurn,
                $"You've reached the {ephemeral.MaxTrialTurns}-turn trial limit. Sign in to claim this workspace and continue your conversation without losing anything.",
                FullKey,
                CapabilityDecision.TrialTurnsExhaustedCode,
                remainingTurns: 0));
        }
    }

    private readonly record struct ClosedRunFailure(AgentRun Run, bool Cancelled);

    private sealed class ActiveRunScope(
        ConversationNeuron host,
        CancellationTokenSource timeout,
        CancellationTokenSource lifetime,
        string timedOutMessage,
        TaskCompletionSource closed) : IDisposable
    {
        private bool _disposed;

        public CancellationToken Token => lifetime.Token;
        public string TimedOutMessage => timedOutMessage;
        // Only the run's own time limit is a timeout; Stop and an interrupt are cancellations.
        public bool IsTimedOut => timeout.IsCancellationRequested;
        public bool IsCancellationRequested => lifetime.IsCancellationRequested;

        public AgentTurnEvent.TurnFailed NormalizeFailure(AgentTurnEvent.TurnFailed failed)
            => failed.Cancelled && IsTimedOut
                ? new(timedOutMessage, Cancelled: false) { Failure = AgentFailure.TimedOut }
                : failed;

        // The run's outcome is committed: the conversation no longer counts it as active. A newer run's scope is left alone.
        public void End()
        {
            if (ReferenceEquals(host._active, lifetime))
            {
                host._active = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            End();
            lifetime.Dispose();
            timeout.Dispose();
            closed.TrySetResult();
        }
    }
}
