using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Plasticity;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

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

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 160 && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

public readonly record struct SynapseWeight
{
    [JsonConstructor]
    public SynapseWeight(float baseWeight, float learnedDelta = 0f)
    {
        if (float.IsNaN(baseWeight) || float.IsNaN(learnedDelta))
        {
            throw new ArgumentOutOfRangeException(nameof(baseWeight), "Synapse weights cannot be NaN.");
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
        var clampedEffective = Math.Clamp(EffectiveWeight + step, -1f, 1f);
        return new SynapseWeight(BaseWeight, clampedEffective - BaseWeight);
    }
}

public enum ConductionOutcome : byte
{
    Silent = 0,
    Conducted = 1,
    Vetoed = 2,
}

public readonly record struct SynapseConduction(
    ConductionOutcome Outcome,
    float Current = 0f,
    string? VetoReason = null)
{
    public static SynapseConduction Silent => new(ConductionOutcome.Silent);

    public static SynapseConduction Conduct(float current)
        => MathF.Abs(current) > 1e-6f
            ? new SynapseConduction(ConductionOutcome.Conducted, current)
            : Silent;

    public static SynapseConduction Veto(string reason)
        => new(ConductionOutcome.Vetoed, -1f, reason);
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$synapse")]
[JsonDerivedType(typeof(WeightedSynapse), "weighted")]
[JsonDerivedType(typeof(VetoSynapse), "veto")]
public interface ISynapse
{
    SynapseId Id { get; }

    INeuronSpecification Source { get; }

    INeuronSpecification Target { get; }

    ISignalSpecification SignalFilter { get; }

    SynapseWeight Weight { get; }

    bool IsPlastic { get; }

    SynapseConduction Conduct(SignalEnvelope stimulus, float sourceActivation);

    bool TryApplyPlasticity(OutcomeValence outcome, float eligibility, float learningRate);

    ISynapse CloneSnapshot();
}
