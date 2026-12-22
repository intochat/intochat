using DigitalBrain.Engine.State;

namespace DigitalBrain.Engine;

public readonly record struct ActiveImpulse(Impulse<Signal> Impulse, float Activation);

public readonly record struct ActivatedTarget(
    NeuronId NeuronId,
    float Activation,
    ReadOnlyMemory<Signal> Signals);

public interface IBrainEngine
{
    ReadOnlyMemory<ActivatedTarget> EvaluateStep(
        BrainState state,
        CauseId cause,
        ReadOnlySpan<ActiveImpulse> frontier,
        int hopDepth,
        int maxFrontier);

    IReadOnlyList<SynapseId> Learn(
        BrainState state,
        CauseId cause,
        Outcome outcome);
}
