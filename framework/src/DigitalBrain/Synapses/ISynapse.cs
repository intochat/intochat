using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Plasticity;
using DigitalBrain.Propagation;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;

namespace DigitalBrain;

[JsonConverter(typeof(ParsableStringJsonConverter<SynapseId>))]
public readonly record struct SynapseId : IParsable<SynapseId>
{
    public SynapseId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("SynapseId must be 1-160 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SynapseId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SynapseId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SynapseId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new SynapseId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsPrintable(value, 160);

    public override string ToString() => Value ?? string.Empty;
}

public readonly record struct SynapseWeight
{
    [JsonConstructor]
    public SynapseWeight(float baseWeight, float learnedDelta = 0f)
    {
        if (!float.IsFinite(baseWeight) || !float.IsFinite(learnedDelta))
        {
            throw new ArgumentOutOfRangeException(nameof(baseWeight), "Synapse weights must be finite numbers.");
        }

        BaseWeight = Math.Clamp(baseWeight, -1f, 1f);
        LearnedDelta = Math.Clamp(learnedDelta, -2f, 2f);
    }

    public float BaseWeight { get; }

    public float LearnedDelta { get; }

    [JsonIgnore]
    public float EffectiveWeight => Math.Clamp(BaseWeight + LearnedDelta, -1f, 1f);

    [JsonIgnore]
    public bool HasLearnedDelta => MathF.Abs(LearnedDelta) > 1e-5f;

    public SynapseWeight WithAddedDelta(float step)
    {
        if (!float.IsFinite(step))
        {
            throw new ArgumentOutOfRangeException(nameof(step), "Plasticity delta step must be finite.");
        }

        var clampedEffective = Math.Clamp(EffectiveWeight + step, -1f, 1f);
        return new SynapseWeight(BaseWeight, clampedEffective - BaseWeight);
    }
}

public interface ISynapse
{
    SynapseId Id { get; }

    INeuronSpecification Source { get; }

    INeuronSpecification Target { get; }

    ISignalSpecification SignalFilter { get; }

    AuthorityRing Ring => AuthorityRing.Owner;

    PackId? PackId => null;

    ISynapse WithProvenance(AuthorityRing ring, PackId? packId);

    void Propagate(in SynapsePropagationContext context, ISynapseTargetAccumulator target);
}

public interface IWeightedSynapse : ISynapse
{
    SynapseWeight Weight { get; }
}

public interface IPlasticSynapse : IWeightedSynapse
{
    IPlasticSynapse Reinforce(OutcomeValence outcome, float eligibility, float learningRate);
}
