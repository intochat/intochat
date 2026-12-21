using DigitalBrain.Information;

namespace DigitalBrain.Dgi;

public sealed class WeightedSynapse : IDgiSynapse
{
    private readonly Func<SignalEnvelope, bool>? _predicate;
    private readonly Func<SignalEnvelope, Signal?>? _adapter;
    private readonly string? _vetoReason;

    public WeightedSynapse(
        string id,
        NeuronSelector from,
        NeuronSelector to,
        float baseWeight,
        SynapsePolarity polarity = SynapsePolarity.Excitatory,
        AuthorityRing ring = AuthorityRing.OwnerTrusted,
        PlasticityMode plasticity = PlasticityMode.ThreeFactorVerified,
        string? packId = null,
        InformationSpan? evidence = null,
        Func<SignalEnvelope, bool>? predicate = null,
        Func<SignalEnvelope, Signal?>? adapter = null,
        string? vetoReason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        Id = id;
        From = from;
        To = to;
        Polarity = polarity;
        Ring = ring;
        Plasticity = polarity == SynapsePolarity.HardVeto ? PlasticityMode.Frozen : plasticity;
        PackId = packId;
        Evidence = evidence;
        BaseWeight = NormalizeSignedWeight(baseWeight, polarity);
        _predicate = predicate;
        _adapter = adapter;
        _vetoReason = vetoReason;
    }

    public string Id { get; }

    public string? PackId { get; }

    public NeuronSelector From { get; }

    public NeuronSelector To { get; }

    public SynapsePolarity Polarity { get; }

    public AuthorityRing Ring { get; }

    public PlasticityMode Plasticity { get; }

    public float BaseWeight { get; }

    public float DeltaWeight { get; set; }

    public InformationSpan? Evidence { get; }

    public float EffectiveWeight => Polarity switch
    {
        SynapsePolarity.HardVeto => -1f,
        SynapsePolarity.Inhibitory => Math.Clamp(BaseWeight + DeltaWeight, -1f, -0.001f),
        _ => Math.Clamp(BaseWeight + DeltaWeight, -1f, 1f),
    };

    public ValueTask<SynapseConduction> EvaluateAsync(
        SignalEnvelope stimulus,
        float preActivation,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_predicate is not null && !_predicate(stimulus))
        {
            return ValueTask.FromResult(SynapseConduction.Silent);
        }

        if (Polarity == SynapsePolarity.HardVeto)
        {
            return ValueTask.FromResult(SynapseConduction.Veto(_vetoReason ?? $"HardVeto triggered by synapse '{Id}'."));
        }

        var transformed = _adapter?.Invoke(stimulus);
        var current = preActivation * EffectiveWeight;
        return ValueTask.FromResult(SynapseConduction.Pass(current, transformed, Evidence));
    }

    private static float NormalizeSignedWeight(float weight, SynapsePolarity polarity) => polarity switch
    {
        SynapsePolarity.HardVeto => -1f,
        SynapsePolarity.Inhibitory => -MathF.Abs(Math.Clamp(weight, -1f, 1f)),
        _ => Math.Clamp(weight, -1f, 1f),
    };
}

public sealed record PortableSynapseRecord(
    string Id,
    NeuronSelector From,
    NeuronSelector To,
    SynapsePolarity Polarity,
    PlasticityMode Plasticity,
    float BaseWeight,
    float DeltaWeight = 0f,
    InformationSpan? Evidence = null,
    string? VetoReason = null);

public sealed record PortableSynapseGraph(
    string PackId,
    string Version,
    string GaugeId,
    IReadOnlyList<PortableSynapseRecord> Synapses,
    IReadOnlyList<Cid> ReferencedInformationCids);

public sealed record SynapseDeltaPatch(
    string PackId,
    IReadOnlyDictionary<string, float> UpdatedDeltaWeights,
    IReadOnlyList<PortableSynapseRecord> AddedSynapses);

public sealed record SynapseExportQuery(
    string? PackId = null,
    bool IncludeOnlyModifiedDeltas = false,
    float MinAbsWeight = 0.05f);
