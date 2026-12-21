namespace DigitalBrain;

public interface INeuron
{
    NeuronId Id { get; }

    float? Threshold => null;

    Embedding? Meaning => null;

    ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(IReadOnlyList<SignalEnvelope> stimuli, CancellationToken ct = default);
}

public abstract class NeuronBase(NeuronId id, float? threshold = null, Embedding? meaning = null) : INeuron
{
    public NeuronId Id { get; } = string.IsNullOrEmpty(id.Brain.Value)
        ? throw new ArgumentException("NeuronBase requires a valid NeuronId.", nameof(id))
        : id;

    public float? Threshold { get; } = threshold;

    public Embedding? Meaning { get; } = meaning;

    public virtual ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    public virtual ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    public abstract IAsyncEnumerable<Signal> ReactAsync(IReadOnlyList<SignalEnvelope> stimuli, CancellationToken ct = default);
}

public readonly record struct NeuronDescriptor
{
    public NeuronDescriptor(NeuronId id, float effectiveThreshold, Embedding? meaning = null)
    {
        if (string.IsNullOrEmpty(id.Brain.Value)) { throw new ArgumentException("NeuronDescriptor requires a valid NeuronId.", nameof(id)); }
        if (!float.IsFinite(effectiveThreshold) || effectiveThreshold <= 0f || effectiveThreshold >= 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(effectiveThreshold), "EffectiveThreshold must be in (0, 1).");
        }

        Id = id;
        EffectiveThreshold = effectiveThreshold;
        Meaning = meaning;
    }

    public NeuronId Id { get; }

    public float EffectiveThreshold { get; }

    public Embedding? Meaning { get; }

    public static NeuronDescriptor FromNeuron(INeuron neuron, float defaultThreshold)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        return new NeuronDescriptor(neuron.Id, neuron.Threshold ?? defaultThreshold, neuron.Meaning);
    }
}
