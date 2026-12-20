using System.Net.Sockets;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using IntoChat.Aspire.Bridge;
using IntoChat.Aspire.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Aspire;

[Neuron("aspire", State = "aspire")]
internal sealed partial class AspireNeuron : Neuron<AspireTelemetryState>, IAspire, IAspireFeed
{
    internal const string CommandKind = "aspire.command";
    private const int MaxPending = 16;
    private static readonly TimeSpan ConsoleLogTimeout = TimeSpan.FromSeconds(10);

    private IConfirmationRequests Confirmations => Brain.Get<IConfirmationRequests>(IConfirmations.ConfirmationsNeuronKey);
    private readonly AspireHostStore? _store;
    private readonly IAspireRuntimeBridge? _bridge;
    private readonly ILogger _logger;
    private readonly string? _self;
    private readonly AspireOptions _options;
    private readonly CandidateReportSelfUpgradeLeaseVerifier? _leaseVerifier;

    public AspireNeuron(
        AspireHostStore? store = null, IAspireRuntimeBridge? bridge = null, AspireInstance? self = null,
        IOptions<AspireOptions>? options = null, CandidateReportSelfUpgradeLeaseVerifier? leaseVerifier = null, ILogger<AspireNeuron>? logger = null)
    {
        _store = store;
        _bridge = bridge;
        _self = self?.Name;
        _options = options?.Value ?? new AspireOptions();
        _leaseVerifier = leaseVerifier;
        _logger = (ILogger?)logger ?? NullLogger<AspireNeuron>.Instance;
        AspireLiveTelemetry.EnsureListener();
    }

    protected override Task OnActivate(CancellationToken cancellationToken) { _store?.Register(Id.Brain); return Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain)); }
    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken) { _store?.Unregister(Id.Brain); return Task.CompletedTask; }
    public Task<AspireResources> Resources() => Task.FromResult(AspireRedaction.Resources(_store?.Read() ?? new AspireResources(false, [])));

    public async Task<string[]> ConsoleLog(string resource, int tail = 50)
    {
        if (_store is null || _bridge is null) { return []; }
        var topology = _store.Snapshot();
        if (!topology.Connected || topology.Resolve(resource) is not ResolvedTarget resolved) { return []; }
        return AspireRedaction.Lines(await _bridge.ConsoleLogAsync(resolved.Instance.Id, tail, ConsoleLogTimeout, CancellationToken.None));
    }

    public Task<AspireTelemetrySnapshot> TelemetrySnapshot(string? resourceFilter = null, int limit = 100)
    {
        var cap = Math.Clamp(limit, 1, 200);
        var logs = (State.StructuredLogs ?? []).Where(l => string.IsNullOrWhiteSpace(resourceFilter) || l.Resource.Contains(resourceFilter, StringComparison.OrdinalIgnoreCase)).TakeLast(cap).ToArray();
        var traces = (State.Traces ?? []).Concat(AspireLiveTelemetry.SnapshotSpans()).Where(t => string.IsNullOrWhiteSpace(resourceFilter) || t.Resource.Contains(resourceFilter, StringComparison.OrdinalIgnoreCase)).TakeLast(cap).ToArray();
        var errLogs = logs.Count(static l => l.Exception is { Length: > 0 } || l.Severity.Equals("Error", StringComparison.OrdinalIgnoreCase) || l.Severity.Equals("Critical", StringComparison.OrdinalIgnoreCase));
        var errSpans = traces.Count(static t => t.Error is { Length: > 0 } || t.Status.Equals("Error", StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(new AspireTelemetrySnapshot(logs, traces, errLogs, errSpans));
    }

    public async Task Changed(AspireResourceChanged[] changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (Context.Caller is not { Actor: Actor.Module { Id: AspireModule.ManifestName } }) { throw new UnauthorizedAccessException("Only the aspire module may push resource change signals."); }
        foreach (var change in changes) { await Publish(change); }
    }

    public async Task<AspireCommandResult> Execute(string resource, string command)
        => AspireRedaction.Result(await Decide(resource, command));

    private async Task<AspireCommandResult> Decide(string resource, string command)
    {
        var topology = _store?.Snapshot() ?? RuntimeTopology.Disconnected;
        var verifiedLease = _leaseVerifier?.HasVerifiedLease(command) ?? false;
        var decision = CommandPolicy.Evaluate(
            topology, Context.Caller?.IsPersonInPerson(Id.Brain) == true, resource, command, _self, _options.PersonOnlyCommands, verifiedLease);
        if (decision is RefuseCommand refused) { return refused.ToResult(); }
        await DropStale();
        if (decision is AllowCommandNow allow) { return await RunCommand(allow.Instance.Id, allow.Command.Name, Pending(), planId: null); }
        return await RequestCommandApprovalAsync((RequireCommandApproval)decision);
    }

    private async Task<AspireCommandResult> RequestCommandApprovalAsync(RequireCommandApproval approval)
    {
        if (Pending().FirstOrDefault(p => p.InstanceId == approval.Instance.Id && p.Command == approval.Command.Name) is { } waiting)
        {
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Pending, Confirmation: waiting.PlanId);
        }

        if (Pending().Length >= MaxPending)
        {
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Declined,
                Message: $"{MaxPending} commands already wait for the person's answer.");
        }

        return await SubmitConfirmationPlanAsync(approval, approval.ToConfirmationPlan(CommandKind, _options.CommandConfirmationExpiry));
    }

    private async Task<AspireCommandResult> SubmitConfirmationPlanAsync(RequireCommandApproval approval, ConfirmationPlan plan)
    {
        ConfirmationResult? immediate;
        try { immediate = await Confirmations.Request(plan); }
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or DigitalBrain.Invocation.BindingException or ArgumentException)
        {
            LogConfirmationRequestFailed(_logger, error, approval.Instance.Id, approval.Command.Name);
            var message = AspireRedaction.Text(error.Message);
            await Save(State, new AspireCommandRefused(approval.Instance.Id, approval.Command.Name, RefusalReasons.Declined, message));
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Declined, Message: message);
        }

        if (immediate is not null)
        {
            await Save(State, new AspireCommandRefused(approval.Instance.Id, approval.Command.Name, RefusalReasons.Declined));
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Declined, Confirmation: plan.Id);
        }

        var entry = new AspirePendingCommand(plan.Id, approval.ModelName, approval.Instance.Id, approval.Command.Name, Context.Time.GetUtcNow());
        await Save(State with { PendingCommands = [.. Pending(), entry] }, new AspireCommandRequested(approval.Instance.Id, approval.Command.Name, plan.Id));
        return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Pending, Confirmation: plan.Id);
    }

    [On]
    public async Task OnCommandAnswered(ConfirmationResolved resolved, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ct.ThrowIfCancellationRequested();
        await DropStale();
        if (Pending().FirstOrDefault(p => p.PlanId == resolved.PlanId) is not { } pending) { return; }

        var (loaded, outcome) = await TryReadOutcomeAsync(pending);
        if (!loaded) { return; }
        await ApplyResolvedOutcomeAsync(pending, outcome);
    }

    private async Task<(bool Loaded, ConfirmationResult? Outcome)> TryReadOutcomeAsync(AspirePendingCommand pending)
    {
        try { return (true, await Confirmations.Outcome(pending.PlanId)); }
        catch (Exception error) when (error is InvalidOperationException or DigitalBrain.Invocation.BindingException)
        {
            LogConfirmationOutcomeFailed(_logger, error, pending.InstanceId, pending.Command);
            await Save(State, new AspireCommandRefused(pending.InstanceId, pending.Command, RefusalReasons.Failed, AspireRedaction.Text(error.Message)));
            return (false, null);
        }
    }

    private async Task ApplyResolvedOutcomeAsync(AspirePendingCommand pending, ConfirmationResult? outcome)
    {
        var rest = Without(pending.PlanId);
        if (outcome is not { Approved: true, Skipped: false, Approver.IsHuman: true })
        {
            await Save(State with { PendingCommands = rest }, new AspireCommandRefused(pending.InstanceId, pending.Command, RefusalReasons.Declined));
            return;
        }

        var topology = _store?.Snapshot() ?? RuntimeTopology.Disconnected;
        var verifiedLease = _leaseVerifier?.HasVerifiedLease(pending.Command) ?? false;
        var recheck = CommandPolicy.Evaluate(topology, isDirectPerson: false, pending.InstanceId, pending.Command, _self, _options.PersonOnlyCommands, verifiedLease);
        if (recheck is RefuseCommand refused)
        {
            await Save(State with { PendingCommands = rest }, new AspireCommandRefused(pending.InstanceId, pending.Command, refused.Reason, refused.Message));
            return;
        }

        _ = await RunCommand(pending.InstanceId, pending.Command, rest ?? [], pending.PlanId);
    }

    public async Task RecordLogAsync(AspireLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var nextLogs = State.StructuredLogs.Append(AspireRedaction.Log(entry)).TakeLast(200).ToArray();
        var next = State with { StructuredLogs = nextLogs };
        await Save(next, new AspireTelemetryChanged(next.StructuredLogs.Length, next.Traces.Length));
    }

    public async Task RecordTraceAsync(AspireTraceSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        var nextTraces = State.Traces.Append(AspireRedaction.Span(span)).TakeLast(200).ToArray();
        var next = State with { Traces = nextTraces };
        await Save(next, new AspireTelemetryChanged(next.StructuredLogs.Length, next.Traces.Length));
    }

    private async Task<AspireCommandResult> RunCommand(string instanceId, string commandName, AspirePendingCommand[] remaining, string? planId)
    {
        var nextState = State with { PendingCommands = remaining.Length == 0 ? null : remaining };
        if (_bridge is null || _store is not { Connected: true })
        {
            await Save(nextState, new AspireCommandRefused(instanceId, commandName, RefusalReasons.Unavailable));
            return new AspireCommandResult(instanceId, commandName, false, RefusalReasons.Unavailable, Confirmation: planId);
        }

        return await ExecuteBridgeCommandAsync(instanceId, commandName, nextState, planId);
    }

    private async Task<AspireCommandResult> ExecuteBridgeCommandAsync(string instanceId, string commandName, AspireTelemetryState nextState, string? planId)
    {
        BridgeCommandReply reply;
        try { reply = await _bridge!.ExecuteAsync(instanceId, commandName, _options.CommandTimeout, CancellationToken.None); }
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or IOException or SocketException or ArgumentException)
        {
            LogCommandExecutionFailed(_logger, error, commandName, instanceId);
            var message = AspireRedaction.Text(error.Message);
            await Save(nextState, new AspireCommandRefused(instanceId, commandName, RefusalReasons.Failed, message));
            return new AspireCommandResult(instanceId, commandName, false, RefusalReasons.Failed, Message: message, Confirmation: planId);
        }

        if (!reply.Succeeded)
        {
            var reason = _store!.Connected ? RefusalReasons.Failed : RefusalReasons.Unavailable;
            var message = AspireRedaction.Text(reply.Message);
            await Save(nextState, new AspireCommandRefused(instanceId, commandName, reason, message));
            return new AspireCommandResult(instanceId, commandName, false, reason, Message: message, Confirmation: planId);
        }

        await Save(nextState, new AspireCommandExecuted(instanceId, commandName, Context.Time.GetUtcNow()));
        return new AspireCommandResult(instanceId, commandName, true, Confirmation: planId);
    }

    private AspirePendingCommand[] Pending() => State.PendingCommands ?? [];
    private TimeSpan StaleAfter => 3 * _options.CommandConfirmationExpiry;

    private async Task DropStale()
    {
        var cutoff = Context.Time.GetUtcNow() - StaleAfter;
        var stale = Pending().Where(item => item.RequestedAt < cutoff).ToArray();
        if (stale.Length == 0) { return; }
        var kept = Pending().Except(stale).ToArray();
        await Save(State with { PendingCommands = kept.Length == 0 ? null : kept },
            [.. stale.Select(item => (Signal)new AspireCommandRefused(item.InstanceId, item.Command, RefusalReasons.Declined, "expired"))]);
    }

    private AspirePendingCommand[]? Without(string planId)
        => Pending().Where(item => item.PlanId != planId).ToArray() is { Length: > 0 } rest ? rest : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure requesting Aspire command confirmation for '{InstanceId}:{Command}'.")] private static partial void LogConfirmationRequestFailed(ILogger logger, Exception error, string instanceId, string command);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reading the person's answer for Aspire command '{InstanceId}:{Command}'.")] private static partial void LogConfirmationOutcomeFailed(ILogger logger, Exception error, string instanceId, string command);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure running Aspire command '{Command}' on '{InstanceId}'.")] private static partial void LogCommandExecutionFailed(ILogger logger, Exception error, string command, string instanceId);
}
