using DigitalBrain.Capabilities;
using DigitalBrain.Components;
using DigitalBrain.Kernel;

namespace DigitalBrain.Access;

internal sealed class AccessGate(
    ICallerAmbient callers,
    Func<NeuronId, string, CancellationToken, ValueTask<Role?>>? roleLookup = null,
    Func<IEnumerable<IAccessAdmissionStage>>? admissionStages = null)
{
    internal const string OffersType = "component.offers";
    private IAccessAdmissionStage[]? _stages;

    private IAccessAdmissionStage[] Stages => _stages ??= admissionStages is null ? [] : [.. admissionStages()];

    public ValueTask<Caller> Admit(NeuronId target, CallDescriptor call, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(call);
        var caller = callers.Current ?? throw new UnauthorizedAccessException($"{call.Contract.Name}.{call.Method.Name} on {target}: the call carries no caller.");
        if (call.PersonOnly && !caller.CanInvokePersonOnly(target.Brain))
        {
            throw new UnauthorizedAccessException($"person-only: {call.Contract.Name}.{call.Method.Name} on {target.Type} requires a present Person or Kernel caller (caller is {caller.Actor.GetType().Name}).");
        }
        if (caller.Actor is Actor.Kernel || caller.Brain == target.Brain) { return AdmitSameBrainAsync(caller, target, call, cancellationToken); }
        return AdmitCrossBrainAsync(caller, target, call, cancellationToken);
    }

    private ValueTask<Caller> AdmitSameBrainAsync(Caller caller, NeuronId target, CallDescriptor call, CancellationToken cancellationToken)
    {
        var decision = AccessPolicy.Decide(caller, target, call.Access);
        if (!decision.Allowed) { throw new UnauthorizedAccessException($"{decision.Explanation} ({call.Contract.Name}.{call.Method.Name} on {target.Type})"); }
        return Stages.Length == 0
            ? ValueTask.FromResult(caller)
            : RunStagesAsync(target, caller, new AccessCall(call.Contract, call.Method.Name, call.Access, call.ReadOnly), cancellationToken);
    }

    private ValueTask<Caller> AdmitCrossBrainAsync(Caller caller, NeuronId target, CallDescriptor call, CancellationToken cancellationToken)
    {
        if (!target.Brain.IsSystem) { EnsureCrossBrainWall(target, call); }
        var decision = AccessPolicy.Decide(caller, target, call.Access);
        if (!decision.Allowed) { throw new UnauthorizedAccessException($"{decision.Explanation} ({call.Contract.Name}.{call.Method.Name} on {target.Type})"); }
        var info = new AccessCall(call.Contract, call.Method.Name, call.Access, call.ReadOnly);
        if (!target.Brain.IsSystem && IsOffered(call) && !string.Equals(target.Type, OffersType, StringComparison.Ordinal))
        {
            return AdmitOfferedAsync(caller, target, info, cancellationToken);
        }
        return Stages.Length == 0 ? ValueTask.FromResult(caller) : RunStagesAsync(target, caller, info, cancellationToken);
    }

    public ValueTask<Caller> AdmitHearing(NeuronId publisher, CancellationToken cancellationToken = default)
    {
        if (callers.Current is not { } caller)
        {
            throw new UnauthorizedAccessException($"Hearing {publisher}: the call carries no caller.");
        }
        if (IsForeign(caller, publisher)) { throw CrossBrainViolation(caller.Brain, publisher.Brain); }
        var decision = AccessPolicy.Decide(caller, publisher, OperationAccess.Owner);
        if (!decision.Allowed) { throw new UnauthorizedAccessException($"{decision.Explanation} (hearing {publisher.Type})"); }
        return Stages.Length == 0
            ? ValueTask.FromResult(caller)
            : RunStagesAsync(publisher, caller, new AccessCall(typeof(Signal), "Hear", OperationAccess.Owner, ReadOnly: true), cancellationToken);
    }

    public void EnsureCrossBrainWall(NeuronId target, CallDescriptor call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (callers.Current is not { } caller || !IsForeign(caller, target)) { return; }

        var shareable = typeof(ShareableAttribute);
        var crosses = call.Access is OperationAccess.Public or OperationAccess.Shared
            && call.Contract.IsDefined(shareable, inherit: false)
            && (call.Method.DeclaringType == call.Contract || call.Method.DeclaringType?.IsDefined(shareable, inherit: false) == true);
        if (!crosses)
        {
            throw CrossBrainViolation(caller.Brain, target.Brain);
        }
    }

    internal static UnauthorizedAccessException CrossBrainViolation(BrainId callerBrain, BrainId targetBrain)
        => new($"Cross-brain security violation: Caller in brain '{callerBrain.Value}' cannot invoke grain in brain '{targetBrain.Value}'.");

    private static bool IsForeign(Caller caller, NeuronId target)
        => caller.Brain != target.Brain && !target.Brain.IsSystem && caller.Actor is not Actor.Kernel;

    private static bool IsOffered(CallDescriptor call)
        => call.Contract.IsDefined(typeof(OfferedAttribute), inherit: false)
            || (call.Method.DeclaringType is { } declaring && declaring.IsDefined(typeof(OfferedAttribute), inherit: false));

    private async ValueTask<Caller> AdmitOfferedAsync(Caller caller, NeuronId target, AccessCall call, CancellationToken cancellationToken)
    {
        var account = caller.For?.Account;
        if (string.IsNullOrWhiteSpace(account) || roleLookup is null)
        {
            throw new UnauthorizedAccessException($"offer.none: {call.Contract.Name}.{call.Method} on {target} has no offer for this caller.");
        }
        var role = await roleLookup(target, account, cancellationToken).ConfigureAwait(true)
            ?? throw new UnauthorizedAccessException($"offer.none: {call.Contract.Name}.{call.Method} on {target} has no offer for '{account}'.");
        if (role == Role.Viewer && !call.ReadOnly)
        {
            throw new UnauthorizedAccessException($"offer.read-only: {call.Contract.Name}.{call.Method} on {target} requires Editor role (caller '{account}' has Viewer).");
        }
        return Stages.Length > 0 ? await RunStagesAsync(target, caller, call, cancellationToken).ConfigureAwait(true) : caller;
    }

    private async ValueTask<Caller> RunStagesAsync(
        NeuronId target,
        Caller caller,
        AccessCall call,
        CancellationToken cancellationToken)
    {
        foreach (var stage in Stages)
        {
            await stage.AdmitAsync(target, call, cancellationToken).ConfigureAwait(true);
        }

        return caller;
    }
}
