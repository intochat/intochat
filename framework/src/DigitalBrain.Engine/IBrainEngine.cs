namespace DigitalBrain.Engine;

public readonly record struct ActiveImpulse(Impulse<Signal> Impulse, float Activation);

public readonly record struct ActivatedTarget(
    NeuronId NeuronId,
    float Activation,
    ReadOnlyMemory<Signal> Signals);

public interface IBrainEngine : IAsyncDisposable
{
    ValueTask RegisterNeuronAsync(NeuronId id, float? thresholdOverride = null, CancellationToken ct = default);

    ValueTask<bool> UnregisterNeuronAsync(NeuronId id, CancellationToken ct = default);

    ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default);

    ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default);

    ValueTask<ReadOnlyMemory<ActivatedTarget>> StepAsync(
        CauseId cause,
        ReadOnlyMemory<ActiveImpulse> impulses,
        int hopDepth,
        int maxFrontier,
        CancellationToken ct = default);

    ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default);
}
