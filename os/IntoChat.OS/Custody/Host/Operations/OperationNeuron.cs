using System.Diagnostics.CodeAnalysis;
using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.Neurons;
using IntoChat.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Operations;

[Neuron("runtime.operation")]
public sealed partial class OperationNeuron(ILogger<OperationNeuron> logger, IOperationDriverLifetime? driverLifetime = null) : Neuron<OperationState>, IOperationNeuron, IDisposable
{
    public const string NeuronType = "runtime.operation";

    private readonly ILogger<OperationNeuron> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly SemaphoreSlim _settleGate = new(1, 1);
    private CancellationTokenSource? _runningCts;

    public void Dispose()
    {
        _runningCts?.Dispose();
        _settleGate.Dispose();
    }

    protected override Task OnActivate(CancellationToken cancellationToken) => Reconcile();

    public async Task Reconcile()
    {
        if (await TryFailInterruptedAsync().ConfigureAwait(true)) { return; }
        if (State.Phase == OperationPhase.AwaitingApproval && State.ApprovalPlanId is { } planId)
        {
            var outcome = await Context.Get<IConfirmations>(IConfirmations.Of(Id.Brain)).Get(planId).ConfigureAwait(true);
            if (outcome is not null) { await Settle(outcome).ConfigureAwait(true); return; }
            await Context.Wires.Ensure<ConfirmationAnswered>(IConfirmations.Of(Id.Brain)).ConfigureAwait(true);
        }
    }

    private async Task<bool> TryFailInterruptedAsync()
    {
        if (State.Phase == OperationPhase.Done) { return false; }
        var lifetime = driverLifetime ?? Seat.Services.GetService(typeof(IOperationDriverLifetime)) as IOperationDriverLifetime;
        bool? ended = State.DriverLifetime is { } token ? lifetime?.HasEnded(token) : null;
        if (ended is null && State.Driver is { } driver) { ended = lifetime?.HasDriverEnded(driver); }
        if (ended != true) { return false; }
        await Complete(new OperationResult.Failed("interrupted", "The process running this operation stopped. Inspect the destination before retrying.")).ConfigureAwait(true);
        return true;
    }

    public async Task<OperationState> Begin(OperationState initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        if (State.Exists) { return State; }
        if (initial.Id != Id.Key) { throw new ArgumentException($"Operation {initial.Id} does not belong to entity {Id}.", nameof(initial)); }
        await Save(initial, [new OperationStarted(new OperationId(initial.Id), initial.Kind, initial.Origin)]).ConfigureAwait(true);
        return State;
    }

    public async Task Prepared(OperationApproval? approval)
    {
        if (State.Phase != OperationPhase.Running) { return; }
        if (approval is null) { Drive(); return; }
        if (await Apply("operation.await-approval", State.AwaitApproval(approval.Question.Id, approval.Guard, Context.Time.GetUtcNow())).ConfigureAwait(true))
        {
            await Context.Wires.Ensure<ConfirmationAnswered>(IConfirmations.Of(Id.Brain)).ConfigureAwait(true);
            using (EnterConfirmationScope())
            {
                await Context.Get<IConfirmations>(IConfirmations.Of(Id.Brain)).Request(approval.Question).ConfigureAwait(true);
            }
        }
    }

    private IDisposable? EnterConfirmationScope()
    {
        if (Context.Caller is not { Actor: Actor.Agent } && Context.Caller?.IsApp != true)
        {
            return null;
        }

        var edge = (Context as INeuronSeat)?.Services.GetService<CallerAuthority>();
        return edge?.EnterKernel(Id.Brain);
    }

    [On]
    public async Task OnAnswered(ConfirmationAnswered answered)
    {
        ArgumentNullException.ThrowIfNull(answered);
        if (State.Phase != OperationPhase.AwaitingApproval || !string.Equals(answered.Answer.Id, State.ApprovalPlanId, StringComparison.Ordinal)) { return; }
        await Settle(answered.Answer).ConfigureAwait(true);
    }

    private async Task Settle(ConfirmationAnswer outcome)
    {
        bool moved;
        await _settleGate.WaitAsync().ConfigureAwait(true);
        try { moved = await Apply("operation.answer", State.Answer(outcome, Context.Time.GetUtcNow())).ConfigureAwait(true); }
        finally { _settleGate.Release(); }
        await TryUnsubscribeConfirmationsAsync().ConfigureAwait(true);
        if (!moved) { return; }
        if (State.Stage.Value is OperationStages.Running) { Drive(); }
        else if (State.Stage.Value is OperationStages.Done { Result: var result }) { NotifyCompleted(result); }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Unsubscribe failure must not block operation completion.")]
    private async Task TryUnsubscribeConfirmationsAsync()
    {
        try { await Context.Wires.Remove(IConfirmations.Of(Id.Brain)).ConfigureAwait(true); }
        catch (Exception error) when (error is not OutOfMemoryException) { Warn_Unsubscribing_settled_operation_from(_logger, error); }
    }

    private void NotifyCompleted(OperationResult result)
    {
        OperationPlanRegistry.Remove(State.Id);
        if ((Seat.Services.GetService(typeof(OperationRegistry)) as OperationRegistry)?.TryGet(new OperationId(State.Id), out var handle) == true)
        {
            handle.NotifyDone(result);
        }
    }

    public Task<bool> Progress(double fraction) => Apply("operation.progress", State.Progress(fraction, Context.Time.GetUtcNow()));

    public async Task<OperationState> Complete(OperationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (State.Phase == OperationPhase.Done) { return State; }
        await Apply("operation.complete", State.Complete(result, Context.Time.GetUtcNow())).ConfigureAwait(true);
        _runningCts?.Cancel();
        NotifyCompleted(result);
        return State;
    }

    public Task<bool> RequestCancel()
    {
        if (State.Phase == OperationPhase.Done) { return Task.FromResult(false); }
        _runningCts?.Cancel();
        return Apply("operation.cancel", State.RequestCancel(_runningCts is not null, Context.Time.GetUtcNow()));
    }

    private async Task<bool> Apply(string operation, Outcome<OperationState> outcome)
    {
        switch (outcome)
        {
            case Transition<OperationState> { Signals.Count: > 0 } moved: await Save(moved.Next, moved.Signals).ConfigureAwait(true); return true;
            case Transition<OperationState> moved: await Store(moved.Next).ConfigureAwait(true); return true;
            case Refusal refusal: await PublishEphemeral(refusal.ToRejected(operation)).ConfigureAwait(true); return false;
            default: throw new InvalidOperationException($"{operation}: an outcome with no case.");
        }
    }

    public Task<OperationState?> Get() => Task.FromResult<OperationState?>(State.Exists ? State : null);

    private void Drive()
    {
        if ((Seat.Services.GetService(typeof(OperationHandlers)) as OperationHandlers)?.Find(State.Kind) is not { } execution) { return; }
        var runningCts = _runningCts = new CancellationTokenSource();
        var query = Seat.Services.GetService(typeof(IOperationsQuery)) as IOperationsQuery ?? new NeuronOperationsQuery(Seat.Services, Id.Brain);
        var scope = new OperationScope(Id.Brain, State.Origin, Seat.Services, State.Guard, query);
        var plan = OperationPlanRegistry.Take(State.Id) ?? State.Restore(execution.Deserialize(State.PlanJson));
        var self = Context.Get<IOperationNeuron>(Id);
        Context.Detach(ct => RunDetachedAsync(execution, plan, self, scope, runningCts.Token, ct));
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Detached operation exceptions settle as OperationResult.Failed.")]
    private static async Task RunDetachedAsync(
        IOperationExecution execution, OperationPlan plan, IOperationNeuron self, OperationScope scope, CancellationToken runToken, CancellationToken detachToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(runToken, detachToken);
        try
        {
            var result = await execution.Run(plan, self, scope, linked.Token).ConfigureAwait(true);
            await self.Complete(result).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { await self.Complete(new OperationResult.Cancelled()).ConfigureAwait(true); }
        catch (Exception error) when (error is not OutOfMemoryException) { await self.Complete(new OperationResult.Failed("error", error.Message)).ConfigureAwait(true); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unsubscribing settled operation from confirmation requests failed.")]
    private static partial void Warn_Unsubscribing_settled_operation_from(ILogger logger, Exception exception);
}
