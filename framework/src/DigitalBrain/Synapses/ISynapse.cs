using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;

namespace DigitalBrain;

[JsonConverter(typeof(SynapseIdJsonConverter))]
public readonly record struct SynapseId
{
    public SynapseId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 160 || value.Any(char.IsControl))
        {
            throw new ArgumentException("SynapseId must be 1-160 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SynapseId Parse(string text) => new(text);

    public override string ToString() => Value ?? string.Empty;
}

public sealed class SynapseIdJsonConverter : JsonConverter<SynapseId>
{
    public override SynapseId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("SynapseId cannot be null."));

    public override void Write(Utf8JsonWriter writer, SynapseId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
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

[JsonConverter(typeof(LearningRateJsonConverter))]
public readonly record struct LearningRate
{
    public static LearningRate Default { get; } = new(0.18f);

    public LearningRate(float value)
    {
        if (float.IsNaN(value) || value <= 0f || value > 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "LearningRate must be in the range (0, 1.0].");
        }

        Value = value;
    }

    public float Value { get; }
}

public sealed class LearningRateJsonConverter : JsonConverter<LearningRate>
{
    public override LearningRate Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetSingle());

    public override void Write(Utf8JsonWriter writer, LearningRate value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Value);
    }
}

[JsonConverter(typeof(DecayFactorJsonConverter))]
public readonly record struct DecayFactor
{
    public static DecayFactor DefaultMembrane { get; } = new(0.60f);
    public static DecayFactor DefaultEligibilityHop { get; } = new(0.85f);

    public DecayFactor(float value)
    {
        if (float.IsNaN(value) || value < 0f || value >= 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "DecayFactor must be in the half-open range [0, 1.0).");
        }

        Value = value;
    }

    public float Value { get; }

    public float ApplyTo(float magnitude) => magnitude * Value;

    public float AtHopDepth(int hopDepth) => MathF.Pow(Value, Math.Max(0, hopDepth));
}

public sealed class DecayFactorJsonConverter : JsonConverter<DecayFactor>
{
    public override DecayFactor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetSingle());

    public override void Write(Utf8JsonWriter writer, DecayFactor value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Value);
    }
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

    ValueTask<SynapseConduction> ConductAsync(
        SignalEnvelope stimulus,
        float preSynapticActivation,
        CancellationToken ct = default);

    SynapseWeight ApplyPlasticity(OutcomeValence outcome, float eligibilityStrength, LearningRate learningRate);

    SynapseSnapshot ToSnapshot();
}
