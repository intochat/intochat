using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Identity.Contracts.Grants;

namespace IntoChat.OS.Modules.Identity.Grants;

// The one grant admission path. The framework AccessGate runs it for every bound neuron operation on both runtimes (the
// silo's NeuronHostGrainBase and TestOS), after the cross-brain wall, AccessPolicy, bindings and offers. It runs the
// registered ICallFilterStages in order and fails closed: no stage, no caller or no decision is a refusal. Only the kernel
// passes without a decision; a scheduler is decided like any other caller (BrainAuthorityDecisions admits it in its own brain).
public sealed class GrantAccessAdmissionStage(
    IEnumerable<ICallFilterStage> stages,
    ICallerAmbient callers) : IAccessAdmissionStage
{
    private readonly ICallFilterStage[] _stages = [.. (stages ?? throw new ArgumentNullException(nameof(stages))).OrderBy(static s => s.Order)];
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

        if (_stages.Length == 0)
        {
            throw new UnauthorizedAccessException("Fail-closed access policy: no ICallFilterStage is registered.");
        }

        // The contract as a proxy names it on the wire (its neuron alias, else its full name), so grant rules see one form.
        var operation = $"{NeuronProxy.ContractName(call.Contract)}.{call.Method}";
        var request = new CallRequest
        {
            TargetNeuron = targetNeuron,
            Operation = operation,
            TargetScope = target.Brain.Value,
            EnforceTarget = true,
        };

        foreach (var stage in _stages)
        {
            if (await stage.EvaluateAsync(caller, request, cancellationToken).ConfigureAwait(true) is not { } decision)
            {
                continue;
            }

            if (!decision.Allowed)
            {
                throw new UnauthorizedAccessException(decision.Explanation ?? $"Call to '{targetNeuron}.{call.Method}' denied: {decision.Denial}");
            }

            return;
        }

        throw new UnauthorizedAccessException($"No authorization stage returned a decision for '{targetNeuron}.{operation}'.");
    }
}
