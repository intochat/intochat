using DigitalBrain.Capabilities;
using DigitalBrain.Information;

namespace DigitalBrain.Dgi;

public sealed record NeuronSelector(
    CapabilityId? Capability = null,
    string? NeuronType = null,
    string? Key = null,
    string? SignalType = null,
    ReadOnlyMemory<float> ConceptAnchor384 = default)
{
    public static NeuronSelector ByNeuron(NeuronId id) => new(NeuronType: id.Type, Key: id.Key);

    public static NeuronSelector ByType(string neuronType, string? key = null) => new(NeuronType: neuronType, Key: key);

    public static NeuronSelector ByCapability(CapabilityId capability, string? key = null) => new(Capability: capability, Key: key);

    public static NeuronSelector BySignal<TSignal>(string? neuronType = null) where TSignal : Signal
        => new(NeuronType: neuronType, SignalType: typeof(TSignal).Name);

    public bool Matches(IDgiNeuron neuron, Signal? signal = null, float anchorCosineThreshold = 0.72f)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (NeuronType is not null && !string.Equals(NeuronType, neuron.Id.Type, StringComparison.Ordinal)) { return false; }
        if (Key is not null && !string.Equals(Key, neuron.Id.Key, StringComparison.Ordinal)) { return false; }
        if (SignalType is not null && signal is not null && !string.Equals(SignalType, signal.GetType().Name, StringComparison.Ordinal)) { return false; }
        if (Capability is { } required && !neuron.Capabilities.Any(c => c.Satisfies(required))) { return false; }
        if (!ConceptAnchor384.IsEmpty && !neuron.SemanticAnchor384.IsEmpty)
        {
            return Cosine(ConceptAnchor384.Span, neuron.SemanticAnchor384.Span) >= anchorCosineThreshold;
        }

        return true;
    }

    private static float Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        float dot = 0f, na = 0f, nb = 0f;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        var denom = MathF.Sqrt(na * nb);
        return denom <= 1e-9f ? 0f : dot / denom;
    }
}

public readonly record struct SynapseConduction(
    bool Allowed,
    bool HardVetoTriggered,
    float PostCurrent,
    string? VetoReason = null,
    Signal? TransformedPayload = null,
    InformationSpan? AttachedEvidence = null)
{
    public static SynapseConduction Pass(float postCurrent, Signal? transformed = null, InformationSpan? evidence = null)
        => new(Allowed: MathF.Abs(postCurrent) > 1e-6f, HardVetoTriggered: false, PostCurrent: postCurrent, TransformedPayload: transformed, AttachedEvidence: evidence);

    public static SynapseConduction Veto(string reason)
        => new(Allowed: false, HardVetoTriggered: true, PostCurrent: -1f, VetoReason: reason);

    public static SynapseConduction Silent => new(Allowed: false, HardVetoTriggered: false, PostCurrent: 0f);
}

public interface IDgiSynapse
{
    string Id { get; }

    string? PackId { get; }

    NeuronSelector From { get; }

    NeuronSelector To { get; }

    SynapsePolarity Polarity { get; }

    AuthorityRing Ring { get; }

    PlasticityMode Plasticity { get; }

    float BaseWeight { get; }

    float DeltaWeight { get; set; }

    InformationSpan? Evidence => null;

    float EffectiveWeight => Math.Clamp(BaseWeight + DeltaWeight, -1f, 1f);

    ValueTask<SynapseConduction> EvaluateAsync(
        SignalEnvelope stimulus,
        float preActivation,
        CancellationToken ct = default);
}
