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
    public SynapseWeight(float baseWeight, float learnedDelta = 0f)
    {
        BaseWeight = Math.Clamp(baseWeight, -1f, 1f);
        LearnedDelta = Math.Clamp(learnedDelta, -1f, 1f);
    }

    public float BaseWeight { get; }

    public float LearnedDelta { get; }

    public float EffectiveWeight => Math.Clamp(BaseWeight + LearnedDelta, -1f, 1f);

    public bool HasLearnedDelta => MathF.Abs(LearnedDelta) > 1e-5f;

    public SynapseWeight WithAddedDelta(float additionalDelta, float minEffective, float maxEffective)
    {
        var nextDelta = Math.Clamp(LearnedDelta + additionalDelta, -1f, 1f);
        var clampedEffective = Math.Clamp(BaseWeight + nextDelta, minEffective, maxEffective);
        return new SynapseWeight(BaseWeight, clampedEffective - BaseWeight);
    }
}

public readonly record struct SynapseConduction(
    bool DidConduct,
    bool IsVeto,
    float PostSynapticCurrent,
    string? VetoReason = null)
{
    public static SynapseConduction Silent => new(false, false, 0f);

    public static SynapseConduction Conduct(float postSynapticCurrent)
        => new(MathF.Abs(postSynapticCurrent) > 1e-6f, false, postSynapticCurrent);

    public static SynapseConduction Veto(string reason)
        => new(false, true, -1f, reason);
}

public interface ISynapse
{
    SynapseId Id { get; }

    INeuronSpecification Source { get; }

    INeuronSpecification Target { get; }

    ISignalSpecification SignalFilter { get; }

    SynapseWeight Weight { get; }

    bool IsPlastic { get; }

    bool IsExcitatory { get; }

    bool CanSnapshot { get; }

    ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default);

    SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate);

    SynapseSnapshot ToSnapshot();
}
