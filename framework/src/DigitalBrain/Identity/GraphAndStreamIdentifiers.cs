using System.Text.Json;
using System.Text.Json.Serialization;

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

[JsonConverter(typeof(KnowledgePackIdJsonConverter))]
public readonly record struct KnowledgePackId
{
    public KnowledgePackId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 160 || value.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            throw new ArgumentException("KnowledgePackId must be 1-160 printable non-whitespace characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static KnowledgePackId Parse(string text) => new(text);

    public override string ToString() => Value ?? string.Empty;
}

public sealed class KnowledgePackIdJsonConverter : JsonConverter<KnowledgePackId>
{
    public override KnowledgePackId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("KnowledgePackId cannot be null."));

    public override void Write(Utf8JsonWriter writer, KnowledgePackId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(SubscriptionIdJsonConverter))]
public readonly record struct SubscriptionId
{
    public SubscriptionId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > 160 || value.Any(char.IsControl))
        {
            throw new ArgumentException("SubscriptionId must be 1-160 printable characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static SubscriptionId Parse(string text) => new(text);

    public static SubscriptionId NewEphemeral(SignalTypeId signalType)
        => new($"subscription:{signalType.Value}:{Guid.NewGuid():N}");

    public override string ToString() => Value ?? string.Empty;
}

public sealed class SubscriptionIdJsonConverter : JsonConverter<SubscriptionId>
{
    public override SubscriptionId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("SubscriptionId cannot be null."));

    public override void Write(Utf8JsonWriter writer, SubscriptionId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(ConcurrencyTokenJsonConverter))]
public readonly record struct ConcurrencyToken
{
    public static ConcurrencyToken Initial { get; } = new("v0");

    public ConcurrencyToken(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public static ConcurrencyToken NextUnique() => new($"etag:{Guid.NewGuid():N}");

    public override string ToString() => Value ?? string.Empty;
}

public sealed class ConcurrencyTokenJsonConverter : JsonConverter<ConcurrencyToken>
{
    public override ConcurrencyToken Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => new(reader.GetString() ?? throw new JsonException("ConcurrencyToken cannot be null."));

    public override void Write(Utf8JsonWriter writer, ConcurrencyToken value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
