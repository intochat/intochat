using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(ActivationThresholdJsonConverter))]
public readonly record struct ActivationThreshold
{
    public static ActivationThreshold Default { get; } = new(0.25f);
    public static ActivationThreshold UnreachableSensory { get; } = new(2.0f);

    public ActivationThreshold(float value)
    {
        if (float.IsNaN(value) || value <= 0f || value > 2.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "ActivationThreshold must be in the range (0, 2.0].");
        }

        Value = value;
    }

    public float Value { get; }

    public bool IsReachedBy(float squashedActivation) => squashedActivation >= Value;
}

public sealed class ActivationThresholdJsonConverter : JsonConverter<ActivationThreshold>
{
    public override ActivationThreshold Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetSingle());

    public override void Write(Utf8JsonWriter writer, ActivationThreshold value, JsonSerializerOptions options)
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

[JsonConverter(typeof(StreamCursorJsonConverter))]
public readonly record struct StreamCursor : IComparable<StreamCursor>
{
    public static StreamCursor Start { get; } = new(0L);

    public StreamCursor(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        Sequence = sequence;
    }

    public long Sequence { get; }

    public static bool operator <(StreamCursor left, StreamCursor right) => left.Sequence < right.Sequence;
    public static bool operator <=(StreamCursor left, StreamCursor right) => left.Sequence <= right.Sequence;
    public static bool operator >(StreamCursor left, StreamCursor right) => left.Sequence > right.Sequence;
    public static bool operator >=(StreamCursor left, StreamCursor right) => left.Sequence >= right.Sequence;

    public StreamCursor Next() => new(Sequence + 1);

    public bool IsAfter(StreamCursor other) => Sequence > other.Sequence;

    public int CompareTo(StreamCursor other) => Sequence.CompareTo(other.Sequence);

    public override string ToString() => Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class StreamCursorJsonConverter : JsonConverter<StreamCursor>
{
    public override StreamCursor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, StreamCursor value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Sequence);
    }
}
