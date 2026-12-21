using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(NeuronTypeJsonConverter))]
public readonly record struct NeuronType
{
    public NeuronType(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("NeuronType must be 1-128 printable characters without '/' or control characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static NeuronType Parse(string text)
        => TryParse(text, out var type) ? type : throw new FormatException($"'{text}' is not a valid NeuronType.");

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronType type)
    {
        type = default;
        if (!IsValid(text)) { return false; }
        type = new NeuronType(text);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 128
           && !value.Any(static c => char.IsControl(c) || c == '/');

    public override string ToString() => Value ?? string.Empty;
}

public sealed class NeuronTypeJsonConverter : JsonConverter<NeuronType>
{
    public override NeuronType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => NeuronType.TryParse(reader.GetString(), out var type)
            ? type
            : throw new JsonException("Invalid NeuronType JSON value.");

    public override void Write(Utf8JsonWriter writer, NeuronType value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(NeuronKeyJsonConverter))]
public readonly record struct NeuronKey
{
    public NeuronKey(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("NeuronKey must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static NeuronKey Parse(string text)
        => TryParse(text, out var key) ? key : throw new FormatException($"'{text}' is not a valid NeuronKey.");

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronKey key)
    {
        key = default;
        if (!IsValid(text)) { return false; }
        key = new NeuronKey(text);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 256
           && !value.StartsWith('/')
           && !value.EndsWith('/')
           && !value.Contains("//", StringComparison.Ordinal)
           && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

public sealed class NeuronKeyJsonConverter : JsonConverter<NeuronKey>
{
    public override NeuronKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => NeuronKey.TryParse(reader.GetString(), out var key)
            ? key
            : throw new JsonException("Invalid NeuronKey JSON value.");

    public override void Write(Utf8JsonWriter writer, NeuronKey value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(NeuronIdJsonConverter))]
public readonly record struct NeuronId
{
    public NeuronId(BrainId brain, NeuronType type, NeuronKey key)
    {
        if (string.IsNullOrEmpty(brain.Value)) { throw new ArgumentException("NeuronId requires a valid BrainId.", nameof(brain)); }
        if (string.IsNullOrEmpty(type.Value)) { throw new ArgumentException("NeuronId requires a valid NeuronType.", nameof(type)); }
        if (string.IsNullOrEmpty(key.Value)) { throw new ArgumentException("NeuronId requires a valid NeuronKey.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    public BrainId Brain { get; }

    public NeuronType Type { get; }

    public NeuronKey Key { get; }

    public static NeuronId Parse(string text)
        => TryParse(text, out var id) ? id : throw new FormatException($"'{text}' is not a valid NeuronId (expected 'brain/type/key').");

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        var first = text.IndexOf('/', StringComparison.Ordinal);
        if (first <= 0) { return false; }
        var second = text.IndexOf('/', first + 1);
        if (second <= first + 1 || second >= text.Length - 1) { return false; }

        if (!BrainId.TryParse(text[..first], out var brain)
            || !NeuronType.TryParse(text[(first + 1)..second], out var type)
            || !NeuronKey.TryParse(text[(second + 1)..], out var key))
        {
            return false;
        }

        id = new NeuronId(brain, type, key);
        return true;
    }

    public override string ToString() => Type.Value is null ? string.Empty : $"{Brain.Value}/{Type.Value}/{Key.Value}";
}

public sealed class NeuronIdJsonConverter : JsonConverter<NeuronId>
{
    public override NeuronId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => NeuronId.TryParse(reader.GetString(), out var id)
            ? id
            : throw new JsonException("Invalid NeuronId JSON value.");

    public override void Write(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(ActivationThresholdJsonConverter))]
public readonly record struct ActivationThreshold
{
    public static ActivationThreshold Default { get; } = new(0.25f);

    public ActivationThreshold(float value)
    {
        if (float.IsNaN(value) || value <= 0f || value >= 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "ActivationThreshold must lie strictly inside the tanh interval (0, 1).");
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
