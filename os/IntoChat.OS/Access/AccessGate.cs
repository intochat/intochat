using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Access;

internal sealed class AccessGate(
    ICallerAmbient callers,
    IAppGrantStore? appGrants = null)
{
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
        return EnforceAppGrantsAsync(target, caller, new AccessCall(call.Contract, call.Method.Name, call.Access, call.ReadOnly), IsExplicitInternal(call), cancellationToken);
    }

    private ValueTask<Caller> AdmitCrossBrainAsync(Caller caller, NeuronId target, CallDescriptor call, CancellationToken cancellationToken)
    {
        if (!target.Brain.IsSystem) { EnsureCrossBrainWall(target, call); }
        var decision = AccessPolicy.Decide(caller, target, call.Access);
        if (!decision.Allowed) { throw new UnauthorizedAccessException($"{decision.Explanation} ({call.Contract.Name}.{call.Method.Name} on {target.Type})"); }
        return EnforceAppGrantsAsync(target, caller, new AccessCall(call.Contract, call.Method.Name, call.Access, call.ReadOnly), IsExplicitInternal(call), cancellationToken);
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
        return EnforceAppGrantsAsync(publisher, caller, new AccessCall(typeof(Signal), "Hear", OperationAccess.Owner, ReadOnly: true), explicitInternal: false, cancellationToken);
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

    internal static bool IsSecretContract(NeuronId target, Type? contract)
        => string.Equals(target.Type, "identity.vault", StringComparison.Ordinal)
            || (contract is not null && contract.IsDefined(typeof(SecretAttribute), inherit: false));

    private static bool IsForeign(Caller caller, NeuronId target)
        => caller.Brain != target.Brain && !target.Brain.IsSystem && caller.Actor is not Actor.Kernel;

    private static bool IsExplicitInternal(CallDescriptor call)
        => call.Contract.IsDefined(typeof(InternalAttribute), inherit: false)
            || call.Contract.IsDefined(typeof(PerAccountAttribute), inherit: false)
            || call.Method.IsDefined(typeof(InternalAttribute), inherit: false)
            || call.Method.IsDefined(typeof(PerAccountAttribute), inherit: false);

    private async ValueTask<Caller> EnforceAppGrantsAsync(
        NeuronId target,
        Caller caller,
        AccessCall call,
        bool explicitInternal,
        CancellationToken cancellationToken)
    {
        if (caller.Actor is Actor.Kernel) { return caller; }

        if (caller.IsApp && IsSecretContract(target, call.Contract))
        {
            throw new UnauthorizedAccessException(
                "Zero-token auth enforcement: sandbox and app callers cannot access raw credentials or unsealed secrets directly.");
        }

        if (call.Access == OperationAccess.Internal
            && (caller.Actor is Actor.Agent || (caller.IsApp && (!caller.Inside || explicitInternal))))
        {
            throw new UnauthorizedAccessException(
                $"Internal contract '{call.Contract.Name}.{call.Method}' is not reachable by '{caller.Actor.GetType().Name}'.");
        }

        if (appGrants is not null && !await appGrants.IsAllowedAsync(caller, target, call, cancellationToken).ConfigureAwait(true))
        {
            throw new UnauthorizedAccessException($"Call to '{target}.{call.Method}' denied by grant policy.");
        }

        return caller;
    }
}
