using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Invocation;

namespace IntoChat.OS.Modules.Identity.Grants;

// The one grant admission path. The framework AccessGate runs it for every bound neuron operation on both runtimes
// (the silo's NeuronHostGrainBase and TestOS), after the cross-brain wall, AccessPolicy, bindings and offers.
// It fails closed: no source, no caller or no decision is a refusal.
public sealed class GrantAccessAdmissionStage(
    IGrantPolicySource source,
    ICallerAmbient callers) : IAccessAdmissionStage
{
    private readonly IGrantPolicySource _source = source ?? throw new ArgumentNullException(nameof(source));
    private readonly ICallerAmbient _callers = callers ?? throw new ArgumentNullException(nameof(callers));

    public async ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
    {
        var targetNeuron = $"{target.Type}/{target.Brain.Value}/{target.Key}";
        var caller = _callers.Current
            ?? throw new UnauthorizedAccessException($"Unstamped call to '{targetNeuron}' carried no caller provenance.");

        if (caller.Actor is Actor.Kernel)
        {
            return;
        }

        if (CapabilityGrantPolicy.IsAppCaller(caller) && CapabilityGrantPolicy.IsSecretContract(target, call))
        {
            throw new UnauthorizedAccessException(
                "Zero-token auth enforcement: sandbox and app callers cannot access raw credentials or unsealed secrets directly.");
        }

        if (IsTrustedDomainTwinCollaboratorHop(caller, target, call))
        {
            return;
        }

        if (call.Access == OperationAccess.Internal && (CapabilityGrantPolicy.IsAppCaller(caller) || caller.Actor is Actor.Agent))
        {
            throw new UnauthorizedAccessException(
                $"Internal contract '{call.Contract.Name}.{call.Method}' is not reachable by '{caller.Actor.GetType().Name}'.");
        }

        // The contract as a proxy names it on the wire (its neuron alias, else its full name), so policy sees one form.
        var operation = $"{NeuronProxy.ContractName(call.Contract)}.{call.Method}";
        var request = new CallRequest
        {
            TargetNeuron = targetNeuron,
            Operation = operation,
            TargetScope = target.Brain.Value,
            EnforceTarget = true,
        };

        var decision = await _source.AuthorizeAsync(caller, request, cancellationToken).ConfigureAwait(true)
            ?? throw new UnauthorizedAccessException($"No authorization stage returned a decision for '{targetNeuron}.{operation}'.");

        if (!decision.Allowed)
        {
            throw new UnauthorizedAccessException(decision.Explanation ?? $"Call to '{targetNeuron}.{call.Method}' denied: {decision.Denial}");
        }
    }

    private static bool IsTrustedDomainTwinCollaboratorHop(Caller caller, NeuronId target, AccessCall call)
    {
        if (!caller.Inside || caller.Via is not { } via || via.Brain != target.Brain)
        {
            return false;
        }

        if (via.Type is "apps.app" or "behavior.host"
            || via.Type.StartsWith("app.", StringComparison.Ordinal)
            || via.Type.StartsWith("synapse.", StringComparison.Ordinal))
        {
            return false;
        }

        if (call.Access == OperationAccess.Internal
            && call.Contract != typeof(DigitalBrain.Capabilities.Connections.IConnection))
        {
            return true;
        }

        return (call.ReadOnly && string.Equals(target.Type, "integrations.accounts", StringComparison.Ordinal))
            || (call.Contract == typeof(DigitalBrain.Capabilities.Connections.Catalog.IConnectionCatalog)
                && string.Equals(call.Method, nameof(DigitalBrain.Capabilities.Connections.Catalog.IConnectionCatalog.Read), StringComparison.Ordinal));
    }
}
