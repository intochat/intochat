using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Invocation;

namespace IntoChat.Modules.Identity.Grants;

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

        if (caller.Actor is Actor.Kernel) { return; }

        ValidateCallerContractAccess(caller, target, call);

        var operation = $"{NeuronProxy.ContractName(call.Contract)}.{call.Method}";
        var request = new CallRequest { TargetNeuron = targetNeuron, Operation = operation, TargetScope = target.Brain.Value, EnforceTarget = true };
        var decision = await _source.AuthorizeAsync(caller, request, cancellationToken).ConfigureAwait(true)
            ?? throw new UnauthorizedAccessException($"No authorization stage returned a decision for '{targetNeuron}.{operation}'.");
        if (!decision.Allowed)
        {
            throw new UnauthorizedAccessException(decision.Explanation ?? $"Call to '{targetNeuron}.{call.Method}' denied: {decision.Denial}");
        }
    }

    private static void ValidateCallerContractAccess(Caller caller, NeuronId target, AccessCall call)
    {
        if (CapabilityGrantPolicy.IsAppCaller(caller) && CapabilityGrantPolicy.IsSecretContract(target, call))
        {
            throw new UnauthorizedAccessException(
                "Zero-token auth enforcement: sandbox and app callers cannot access raw credentials or unsealed secrets directly.");
        }

        if (call.Access == OperationAccess.Internal && (CapabilityGrantPolicy.IsAppCaller(caller) || caller.Actor is Actor.Agent))
        {
            throw new UnauthorizedAccessException(
                $"Internal contract '{call.Contract.Name}.{call.Method}' is not reachable by '{caller.Actor.GetType().Name}'.");
        }
    }
}
