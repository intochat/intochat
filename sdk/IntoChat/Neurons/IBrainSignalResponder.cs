using DigitalBrain;

namespace IntoChat.Neurons;

/// <summary>
/// Allows software packages to handle brain-scoped signals routed through
/// <see cref="IBrain.PropagateAsync(Signal, CancellationToken)"/> and
/// <see cref="IBrain.SendAsync(Signal, CancellationToken)"/> without modifying
/// the frozen <c>DigitalBrain</c> runtime.
/// </summary>
public interface IBrainSignalResponder
{
    bool CanHandle(Signal signal);

    ValueTask<Signal?> HandleAsync(
        BrainId brainId,
        IBrain brain,
        Signal signal,
        CancellationToken ct = default);
}
