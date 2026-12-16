using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.Aspire.Bridge;
using IntoChat.Aspire.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Aspire;

internal sealed record AspirePendingCommand(
    string PlanId,
    string Resource,
    string InstanceId,
    string Command,
    DateTimeOffset RequestedAt = default);

[ExportableState]
internal sealed record AspireTelemetryState(
    AspireLogEntry[] StructuredLogs,
    AspireTraceSpan[] Traces)
{
    public AspireTelemetryState() : this([], [])
    {
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AspirePendingCommand[]? PendingCommands { get; init; }
}

internal static class AspireLiveTelemetry
{
    private const int MaxLiveSpans = 200;
    private static readonly ConcurrentQueue<AspireTraceSpan> LiveSpans = new();
    private static int _listenerInitialized;

    public static void EnsureListener()
    {
        if (Interlocked.Exchange(ref _listenerInitialized, 1) != 0)
        {
            return;
        }

        var listener = new ActivityListener
        {
            ShouldListenTo = static source =>
                source.Name.StartsWith("IntoChat", StringComparison.OrdinalIgnoreCase)
                || source.Name.StartsWith("DigitalBrain", StringComparison.OrdinalIgnoreCase)
                || source.Name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase),
            Sample = static (ref _) => ActivitySamplingResult.AllData,
            ActivityStopped = static activity =>
            {
                LiveSpans.Enqueue(ToSpan(activity));

                while (LiveSpans.Count > MaxLiveSpans && LiveSpans.TryDequeue(out _))
                {
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
    }

    internal static AspireTraceSpan ToSpan(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var status = activity.Status == ActivityStatusCode.Error ? "Error" : "Ok";
        var error = activity.Status == ActivityStatusCode.Error
            ? (activity.StatusDescription ?? activity.GetTagItem("error.type")?.ToString())
            : null;
        var resource = string.IsNullOrWhiteSpace(activity.Source.Name) ? KernelNames.Os : activity.Source.Name;
        return AspireRedaction.Span(new AspireTraceSpan(
            activity.TraceId.ToString(),
            activity.SpanId.ToString(),
            resource,
            activity.DisplayName ?? activity.OperationName,
            status,
            (long)Math.Round(activity.Duration.TotalMicroseconds),
            error));
    }

    public static AspireTraceSpan[] SnapshotSpans() => [.. LiveSpans];
}

[Neuron("aspire", State = "aspire")]
internal sealed partial class AspireNeuron : Neuron<AspireTelemetryState>, IAspire, IAspireFeed
{
    internal const string CommandKind = "aspire.command";
    private const int MaxPending = 16;
    private static readonly TimeSpan ConsoleLogTimeout = TimeSpan.FromSeconds(10);

    private IConfirmationRequests Confirmations
        => Brain.Get<IConfirmationRequests>(IConfirmations.ConfirmationsNeuronKey);

    private readonly AspireHostStore? _store;
    private readonly IAspireRuntimeBridge? _bridge;
    private readonly ILogger _logger;
    private readonly string? _self;
    private readonly AspireOptions _options;
    private readonly ISelfUpgradeLeaseVerifier? _leaseVerifier;

    public AspireNeuron(
        AspireHostStore? store = null,
        IAspireRuntimeBridge? bridge = null,
        AspireInstance? self = null,
        IOptions<AspireOptions>? options = null,
        ISelfUpgradeLeaseVerifier? leaseVerifier = null,
        ILogger<AspireNeuron>? logger = null)
    {
        _store = store;
        _bridge = bridge;
        _self = self?.Name;
        _options = options?.Value ?? new AspireOptions();
        _leaseVerifier = leaseVerifier;
        _logger = (ILogger?)logger ?? NullLogger<AspireNeuron>.Instance;
        AspireLiveTelemetry.EnsureListener();
    }

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        _store?.Register(Id.Brain);
        return Context.Wires.Ensure<ConfirmationResolved>(IConfirmationRequests.Of(Id.Brain));
    }

    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        _store?.Unregister(Id.Brain);
        return Task.CompletedTask;
    }

    // Every IAspire output leaves through AspireRedaction (AspireRedactionFacts enumerates them).
    public Task<AspireResources> Resources()
        => Task.FromResult(AspireRedaction.Resources(_store?.Read() ?? new AspireResources(false, [])));

    public async Task<string[]> ConsoleLog(string resource, int tail = 50)
    {
        if (_store is null || _bridge is null)
        {
            return [];
        }

        var topology = _store.Snapshot();
        if (!topology.Connected || topology.Resolve(resource) is not ResolvedTarget resolved)
        {
            return [];
        }

        return AspireRedaction.Lines(await _bridge.ConsoleLogAsync(resolved.Instance.Id, tail, ConsoleLogTimeout, CancellationToken.None));
    }

    public async Task Changed(AspireResourceChanged[] changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (Context.Caller is not { Actor: Actor.Module { Id: AspireModule.ManifestName } })
        {
            throw new UnauthorizedAccessException("Only the aspire module may push resource change signals.");
        }

        foreach (var change in changes)
        {
            await Publish(change);
        }
    }

    public async Task<AspireCommandResult> Execute(string resource, string command)
        => AspireRedaction.Result(await Decide(resource, command));

    private async Task<AspireCommandResult> Decide(string resource, string command)
    {
        var topology = _store?.Snapshot() ?? RuntimeTopology.Disconnected;
        var verifiedLease = _leaseVerifier?.HasVerifiedLease(Id.Brain, resource, command) ?? false;
        var decision = CommandPolicy.Evaluate(
            topology,
            Context.Caller?.IsPersonInPerson(Id.Brain) == true,
            resource,
            command,
            _self,
            _options.PersonOnlyCommands,
            verifiedLease);

        if (decision is RefuseCommand refused)
        {
            return refused.ToResult();
        }

        await DropStale();

        if (decision is AllowCommandNow allow)
        {
            return await RunCommand(allow.Instance.Id, allow.Command.Name, Pending(), planId: null);
        }

        var approval = (RequireCommandApproval)decision;
        if (Pending().FirstOrDefault(p => p.InstanceId == approval.Instance.Id && p.Command == approval.Command.Name) is { } waiting)
        {
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Pending, Confirmation: waiting.PlanId);
        }

        if (Pending().Length >= MaxPending)
        {
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Declined,
                Message: $"{MaxPending} commands already wait for the person's answer.");
        }

        var displayName = string.IsNullOrWhiteSpace(approval.Command.DisplayName) ? approval.Command.Name : approval.Command.DisplayName;
        var plan = new ConfirmationPlan(
            $"{CommandKind}:{approval.Instance.Id}:{approval.Command.Name}:{Guid.NewGuid():N}",
            ConfirmationAction.Other,
            false,
            approval.CardTitle,
            approval.CardBody,
            displayName,
            "Cancel",
            approval.Instance.Id)
        {
            RequiresPerson = true,
            Kind = CommandKind,
            Subject = $"{approval.Instance.Id}:{approval.Command.Name}",
            Expiry = _options.CommandConfirmationExpiry,
        };

        ConfirmationResult? immediate;
#pragma warning disable CA1031 // a refused question is a returned value and a signal, never a throw
        try
        {
            immediate = await Confirmations.Request(plan);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            LogConfirmationRequestFailed(_logger, error, approval.Instance.Id, approval.Command.Name);
            var message = AspireRedaction.Text(error.Message);
            await Save(State, new AspireCommandRefused(approval.Instance.Id, approval.Command.Name, RefusalReasons.Declined, message));
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Declined, Message: message);
        }
#pragma warning restore CA1031

        if (immediate is not null)
        {
            await Save(State, new AspireCommandRefused(approval.Instance.Id, approval.Command.Name, RefusalReasons.Declined));
            return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Declined, Confirmation: plan.Id);
        }

        var entry = new AspirePendingCommand(plan.Id, approval.ModelName, approval.Instance.Id, approval.Command.Name, Context.Time.GetUtcNow());
        await Save(State with { PendingCommands = [.. Pending(), entry] },
            new AspireCommandRequested(approval.Instance.Id, approval.Command.Name, plan.Id));
        return new AspireCommandResult(approval.Instance.Id, approval.Command.Name, false, RefusalReasons.Pending, Confirmation: plan.Id);
    }

    [On]
    public async Task OnCommandAnswered(ConfirmationResolved resolved, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ct.ThrowIfCancellationRequested();
        await DropStale();

        if (Pending().FirstOrDefault(p => p.PlanId == resolved.PlanId) is not { } pending)
        {
            return;
        }

        ConfirmationResult? outcome;
        try
        {
            outcome = await Confirmations.Outcome(resolved.PlanId);
        }
        catch (Exception error) when (error is InvalidOperationException or DigitalBrain.Invocation.BindingException)
        {
            // The person answered, but their answer could not be read. Keep the pending command rather
            // than record their approval as a decline, so the command stays retryable.
            LogConfirmationOutcomeFailed(_logger, error, pending.InstanceId, pending.Command);
            var message = AspireRedaction.Text(error.Message);
            await Save(State, new AspireCommandRefused(pending.InstanceId, pending.Command, RefusalReasons.Failed, message));
            return;
        }

        var rest = Without(pending.PlanId);

        if (outcome is not { Approved: true, Skipped: false, Approver.IsHuman: true })
        {
            await Save(State with { PendingCommands = rest }, new AspireCommandRefused(pending.InstanceId, pending.Command, RefusalReasons.Declined));
            return;
        }

        // Re-run policy steps 1–5 against the live topology before executing.
        var topology = _store?.Snapshot() ?? RuntimeTopology.Disconnected;
        var verifiedLease = _leaseVerifier?.HasVerifiedLease(Id.Brain, pending.InstanceId, pending.Command) ?? false;
        var recheck = CommandPolicy.Evaluate(
            topology,
            isDirectPerson: false,
            pending.InstanceId,
            pending.Command,
            _self,
            _options.PersonOnlyCommands,
            verifiedLease);

        if (recheck is RefuseCommand refused)
        {
            await Save(State with { PendingCommands = rest },
                new AspireCommandRefused(pending.InstanceId, pending.Command, refused.Reason, refused.Message));
            return;
        }

        await RunCommand(pending.InstanceId, pending.Command, rest ?? [], pending.PlanId);
    }

    public async Task RecordLogAsync(AspireLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var sanitized = AspireRedaction.Log(entry);
        var nextLogs = State.StructuredLogs.Append(sanitized).TakeLast(200).ToArray();
        var next = State with { StructuredLogs = nextLogs };
        await Save(next, new AspireTelemetryChanged(next.StructuredLogs.Length, next.Traces.Length));
    }

    public async Task RecordTraceAsync(AspireTraceSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        var sanitized = AspireRedaction.Span(span);
        var nextTraces = State.Traces.Append(sanitized).TakeLast(200).ToArray();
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

        BridgeCommandReply reply;
#pragma warning disable CA1031
        try
        {
            reply = await _bridge.ExecuteAsync(instanceId, commandName, _options.CommandTimeout, CancellationToken.None);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            LogCommandExecutionFailed(_logger, error, commandName, instanceId);
            var message = AspireRedaction.Text(error.Message);
            await Save(nextState, new AspireCommandRefused(instanceId, commandName, RefusalReasons.Failed, message));
            return new AspireCommandResult(instanceId, commandName, false, RefusalReasons.Failed, Message: message, Confirmation: planId);
        }
#pragma warning restore CA1031

        if (!reply.Succeeded)
        {
            var reason = _store.Connected ? RefusalReasons.Failed : RefusalReasons.Unavailable;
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
            [.. stale.Select(item => (DigitalBrain.Signal)new AspireCommandRefused(item.InstanceId, item.Command, RefusalReasons.Declined, "expired"))]);
    }

    private AspirePendingCommand[]? Without(string planId)
        => Pending().Where(item => item.PlanId != planId).ToArray() is { Length: > 0 } rest ? rest : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure requesting Aspire command confirmation for '{InstanceId}:{Command}'.")]
    private static partial void LogConfirmationRequestFailed(ILogger logger, Exception error, string instanceId, string command);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reading the person's answer for Aspire command '{InstanceId}:{Command}'.")]
    private static partial void LogConfirmationOutcomeFailed(ILogger logger, Exception error, string instanceId, string command);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure running Aspire command '{Command}' on '{InstanceId}'.")]
    private static partial void LogCommandExecutionFailed(ILogger logger, Exception error, string command, string instanceId);
}
