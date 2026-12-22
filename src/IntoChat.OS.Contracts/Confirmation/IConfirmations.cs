using IntoChat.OS.Access;

namespace IntoChat.OS.Confirmation;

[Internal]
public interface IConfirmations
{
    const string NeuronType = "runtime.confirmations";

    const string ConfirmationsNeuronKey = "confirmations";

    const string ResolveOperation = "Resolve";

    ConfirmationPolicy Policy { get; }

    Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default);

    Task Resolve(string planId, bool approve, CancellationToken ct = default);

    Task<ConfirmationResult> Ask(string question, string[] options, int? recommended = null, CancellationToken ct = default)
        => Confirm(ConfirmationPlan.Ask(Guid.NewGuid().ToString("N"), question, options, recommended), ct);

    Task ResolveOption(string planId, int optionIndex, CancellationToken ct = default)
        => throw new NotSupportedException("This confirmation gate does not support multi-option resolution.");
}
